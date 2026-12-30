#include "Jak2Lighting.h"

#include <algorithm>
#include <cmath>
#include <memory>
#include <unordered_map>

#include "common/log/log.h"

#include "game/external/jak2_trials.h"
#include "game/graphics/jak2_photo.h"
#include "game/graphics/jak2_sky.h"
#include "game/graphics/jak2_traffic.h"
#include "game/graphics/opengl_renderer/BucketRenderer.h"
#include "game/graphics/opengl_renderer/Jak2Fixtures.h"
#include "game/graphics/opengl_renderer/Jak2ShadowMap.h"

namespace {
constexpr int kLamps = 16;
constexpr float kUnits = 4096.f;

// This pass runs between buckets. In particular, the minimap and sprite
// renderers must inherit the original target, alpha, depth and stencil state.
struct WorldPass {
  static constexpr GLenum flags[] = {GL_DEPTH_TEST, GL_SCISSOR_TEST, GL_CULL_FACE, GL_STENCIL_TEST};
  GLboolean enabled[4], mask[4], blend;
  GLint read, draw, viewport[4], vao, program, active, textures[5], samplers[5];

  WorldPass() {
    glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &read);
    glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &draw);
    glGetIntegerv(GL_VIEWPORT, viewport);
    glGetIntegerv(GL_VERTEX_ARRAY_BINDING, &vao);
    glGetIntegerv(GL_CURRENT_PROGRAM, &program);
    glGetIntegerv(GL_ACTIVE_TEXTURE, &active);
    glGetBooleani_v(GL_COLOR_WRITEMASK, 0, mask);
    blend = glIsEnabledi(GL_BLEND, 0);
    for (int i = 0; i < 4; ++i) {
      enabled[i] = glIsEnabled(flags[i]);
      glDisable(flags[i]);
    }
    for (int i = 0; i < 5; ++i) {
      glActiveTexture(GL_TEXTURE0 + i);
      glGetIntegerv(GL_TEXTURE_BINDING_2D, &textures[i]);
      glGetIntegeri_v(GL_SAMPLER_BINDING, i, &samplers[i]);
      glBindSampler(i, 0);
    }
    glDisablei(GL_BLEND, 0);
    glColorMaski(0, GL_TRUE, GL_TRUE, GL_TRUE, GL_TRUE);
  }

  ~WorldPass() {
    glBindFramebuffer(GL_READ_FRAMEBUFFER, read);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, draw);
    glUseProgram(program);
    glBindVertexArray(vao);
    glViewport(viewport[0], viewport[1], viewport[2], viewport[3]);
    for (int i = 0; i < 5; ++i) {
      glActiveTexture(GL_TEXTURE0 + i);
      glBindTexture(GL_TEXTURE_2D, textures[i]);
      glBindSampler(i, samplers[i]);
    }
    for (int i = 0; i < 4; ++i) {
      if (enabled[i]) {
        glEnable(flags[i]);
      }
    }
    glActiveTexture(active);
    if (blend) {
      glEnablei(GL_BLEND, 0);
    }
    glColorMaski(0, mask[0], mask[1], mask[2], mask[3]);
  }
};

void allocate_texture(GLuint tex, int w, int h, GLenum internal, GLenum format, GLenum type,
                      GLenum filter) {
  glBindTexture(GL_TEXTURE_2D, tex);
  glTexImage2D(GL_TEXTURE_2D, 0, internal, w, h, 0, format, type, nullptr);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, filter);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, filter == GL_NEAREST ? GL_NEAREST : GL_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
}

struct SelectedLight {
  math::Vector4f position, color;
  float score;
};
}  // namespace

struct Jak2Lighting::Data {
  Shader program{"rejak2_lighting", GameVersion::Jak2};
  std::unique_ptr<Shader> course_shader, lens_shader;
  GLuint tex[4] = {};  // scene, reversed depth, surface depth/material, irradiance/occlusion pyramid
  GLuint scene = 0, pyramid = 0, surfaces = 0;
  int w = 0, h = 0, samples = 0;
  bool ready = false, has_view = false, has_surfaces = false;
  GLboolean surface_mask[4] = {}, surface_blend = false;
  std::array<math::Vector4f, 4> clip;
  math::Vector3f eye;
  Jak2ShadowMap shadow;
  GLuint shadow_sampler = 0;
  std::unordered_map<u64, std::vector<jak2_fixtures::Fixture>> cache;
  std::vector<SelectedLight> visible;
  int traffic_count = 0;

  GLint loc(const char* name) const { return glGetUniformLocation(GLuint(program.id()), name); }

  ~Data() {
    glDeleteTextures(4, tex);
    glDeleteFramebuffers(1, &scene);
    glDeleteFramebuffers(1, &pyramid);
    glDeleteRenderbuffers(1, &surfaces);
    glDeleteSamplers(1, &shadow_sampler);
    if (program.okay()) {
      glDeleteProgram(GLuint(program.id()));
    }
    if (course_shader && course_shader->okay()) {
      glDeleteProgram(GLuint(course_shader->id()));
    }
    if (lens_shader && lens_shader->okay()) {
      glDeleteProgram(GLuint(lens_shader->id()));
    }
  }

  void render_lens(GLuint framebuffer, s32 distance, ScopedProfilerNode& prof) {
    if (!lens_shader) {
      lens_shader = std::make_unique<Shader>("rejak2_lens", GameVersion::Jak2);
    }
    if (!lens_shader->okay()) {
      return;
    }
    // Keep the depth and reuse the color and bloom targets once all world
    // lighting is complete. Never sample the active draw attachment.
    glBindFramebuffer(GL_READ_FRAMEBUFFER, framebuffer);
    glReadBuffer(GL_COLOR_ATTACHMENT0);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, scene);
    glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
    lens_shader->activate();
    const auto id = GLuint(lens_shader->id());
    glUniformMatrix4fv(glGetUniformLocation(id, "clip_from_world"), 1, GL_FALSE, clip[0].data());
    glUniform1f(glGetUniformLocation(id, "focus"), float(distance) / kUnits);
    const auto pass = glGetUniformLocation(id, "pass_index");
    glActiveTexture(GL_TEXTURE3);
    glBindTexture(GL_TEXTURE_2D, 0);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, pyramid);
    glColorMaski(0, GL_TRUE, GL_TRUE, GL_TRUE, GL_TRUE);
    glViewport(0, 0, w / 2, h / 2);
    glUniform1i(pass, 0);
    glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);

    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, framebuffer);
    glBindTexture(GL_TEXTURE_2D, tex[3]);
    glGenerateMipmap(GL_TEXTURE_2D);
    glViewport(0, 0, w, h);
    glColorMaski(0, GL_TRUE, GL_TRUE, GL_TRUE, GL_FALSE);
    glUniform1i(pass, 1);
    glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);
    prof.add_draw_call(2);
    prof.add_tri(4);
  }

  void render_course(const rejak::trials::Markers& markers, float seconds, ScopedProfilerNode& prof) {
    if (!markers.course || (!markers.current.radius && !markers.pulse)) {
      return;
    }
    if (!course_shader) {
      course_shader = std::make_unique<Shader>("rejak2_gates", GameVersion::Jak2);
    }
    if (!course_shader->okay()) {
      return;
    }
    course_shader->activate();
    auto uniform = [&](const char* name) { return glGetUniformLocation(GLuint(course_shader->id()), name); };
    math::Vector4f gates[3] = {}, normals[3] = {};
    int i = 0;
    for (const auto& g : {markers.current, markers.next, markers.passed}) {
      if (g.radius) {
        const auto p = g.center - eye;
        gates[i] = {p.x(), p.y(), p.z(), g.radius};
        normals[i] = {g.direction.x(), g.direction.y(), g.direction.z(), g.finish ? 1.f : 0.f};
      }
      ++i;
    }
    glUniformMatrix4fv(uniform("clip_from_world"), 1, GL_FALSE, clip[0].data());
    glUniform4fv(uniform("gates[0]"), 3, gates[0].data());
    glUniform4fv(uniform("normals[0]"), 3, normals[0].data());
    glUniform2f(uniform("viewport"), float(w), float(h));
    glUniform1f(uniform("pulse"), markers.pulse);
    glUniform1f(uniform("seconds"), seconds);
    glUniform1i(uniform("course"), markers.course);
    int instances = 6;
    if (markers.ghost_opacity > 0.f) {
      std::array<math::Vector4f, 13> trace;
      for (size_t j = 0; j < trace.size(); ++j) {
        const auto p = markers.ghost[j] - eye;
        const float fade = 1.f - float(j) / float(trace.size());
        trace[j] = {p.x(), p.y() + 1.42f, p.z(), fade * markers.ghost_opacity};
      }
      glUniform4fv(uniform("trace[0]"), int(trace.size()), trace[0].data());
      instances += int(trace.size());
    }

    // Only the trials need alpha blending. Keep the GS blend equation and
    // factors intact for the HUD, which renders into this same attachment.
    GLint src, dst, src_a, dst_a, eq, eq_a;
    glGetIntegeri_v(GL_BLEND_SRC_RGB, 0, &src);
    glGetIntegeri_v(GL_BLEND_DST_RGB, 0, &dst);
    glGetIntegeri_v(GL_BLEND_SRC_ALPHA, 0, &src_a);
    glGetIntegeri_v(GL_BLEND_DST_ALPHA, 0, &dst_a);
    glGetIntegeri_v(GL_BLEND_EQUATION_RGB, 0, &eq);
    glGetIntegeri_v(GL_BLEND_EQUATION_ALPHA, 0, &eq_a);
    glEnablei(GL_BLEND, 0);
    glBlendEquationi(0, GL_FUNC_ADD);
    glBlendFunci(0, GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
    glDrawArraysInstanced(GL_TRIANGLE_STRIP, 0, 4, instances);
    glBlendEquationSeparatei(0, eq, eq_a);
    glBlendFuncSeparatei(0, src, dst, src_a, dst_a);
    glDisablei(GL_BLEND, 0);
    prof.add_draw_call();
    prof.add_tri(2 * instances);
  }

  void resize() {
    if (!scene) {
      glGenTextures(4, tex);
      glGenFramebuffers(1, &scene);
      glGenFramebuffers(1, &pyramid);
      glGenRenderbuffers(1, &surfaces);
      glGenSamplers(1, &shadow_sampler);
      glSamplerParameteri(shadow_sampler, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
      glSamplerParameteri(shadow_sampler, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
      glSamplerParameteri(shadow_sampler, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
      glSamplerParameteri(shadow_sampler, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
      glSamplerParameteri(shadow_sampler, GL_TEXTURE_COMPARE_MODE, GL_COMPARE_REF_TO_TEXTURE);
      glSamplerParameteri(shadow_sampler, GL_TEXTURE_COMPARE_FUNC, GL_LEQUAL);
    }
    GLint draw, bound, rb;
    glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &draw);
    glGetIntegerv(GL_TEXTURE_BINDING_2D, &bound);
    glGetIntegerv(GL_RENDERBUFFER_BINDING, &rb);
    glBindRenderbuffer(GL_RENDERBUFFER, surfaces);
    if (samples > 1) {
      glRenderbufferStorageMultisample(GL_RENDERBUFFER, samples, GL_RG32F, w, h);
    } else {
      glRenderbufferStorage(GL_RENDERBUFFER, GL_RG32F, w, h);
    }
    glBindRenderbuffer(GL_RENDERBUFFER, rb);
    allocate_texture(tex[0], w, h, GL_RGBA8, GL_RGBA, GL_UNSIGNED_BYTE, GL_LINEAR);
    allocate_texture(tex[1], w, h, GL_DEPTH24_STENCIL8, GL_DEPTH_STENCIL, GL_UNSIGNED_INT_24_8,
                     GL_NEAREST);
    allocate_texture(tex[2], w, h, GL_RG32F, GL_RG, GL_FLOAT, GL_NEAREST);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, scene);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, tex[0], 0);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_DEPTH_STENCIL_ATTACHMENT, GL_TEXTURE_2D, tex[1], 0);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT1, GL_TEXTURE_2D, tex[2], 0);
    glDrawBuffer(GL_COLOR_ATTACHMENT0);
    ready = glCheckFramebufferStatus(GL_DRAW_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;

    allocate_texture(tex[3], w / 2, h / 2, GL_RGBA16F, GL_RGBA, GL_HALF_FLOAT, GL_LINEAR_MIPMAP_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, 6);
    glGenerateMipmap(GL_TEXTURE_2D);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, pyramid);
    glFramebufferTexture2D(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, tex[3], 0);
    ready &= glCheckFramebufferStatus(GL_DRAW_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
    glBindTexture(GL_TEXTURE_2D, bound);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, draw);
    if (!ready) {
      lg::error("Jak II world lighting unavailable for this framebuffer ({}x{}, {} samples)", w, h,
                samples);
    }
  }

  // Maintain value copies only. The loader may retire and reuse a level slot
  // when the player crosses a streaming boundary, including while paused.
  void traffic_lights(const jak2_sky::Sample& sky, float day) {
    constexpr int kCars = 3;
    traffic_count = 0;
    const float ambient = std::clamp(1.f - day + .82f * sky.rain, 0.f, 1.17f);
    if (ambient < .01f) {
      glUniform1i(loc("traffic_count"), 0);
      return;
    }
    const auto vehicles = jak2_traffic::read();
    struct Candidate {
      const jak2_traffic::Sample* vehicle;
      float gain, priority;
    };
    std::array<Candidate, std::tuple_size_v<jak2_traffic::Snapshot>> ranked;
    int n = 0;
    const math::Vector3f forward{clip[0][3], clip[1][3], clip[2][3]};
    const auto view = forward / std::max(.00001f, forward.length());
    for (const auto& v : vehicles) {
      // Sky and vehicle snapshots can come from adjacent frames. The game clock
      // runs at 300 ticks/sec and stops on pause, unlike the renderer's clock.
      const auto age = s32(sky.game_ticks - v.ticks);
      if (!v.pid || age < -15 || age >= 36) {
        continue;
      }
      const auto relative = (v.front + v.rear) * .5f - eye;
      const float d2 = relative.squared_length();
      if (!(d2 < 54.f * 54.f)) {
        continue;
      }
      const float distance = std::sqrt(d2);
      const float fade = std::clamp((54.f - distance) / 14.f, 0.f, 1.f);
      const float enter = std::min(1.f, (float(v.ticks - v.first_tick) + 5.f) / 24.f);
      const float leave = std::min(1.f, float(36 - age) / 26.f);
      const float gain = v.intensity * ambient * fade * enter * leave;
      const float facing = std::clamp(view.dot(relative) / (distance + .01f), 0.f, 1.f);
      ranked[n++] = {&v, gain, gain * (.25f + facing) / (d2 + 24.f)};
    }
    std::partial_sort(ranked.begin(), ranked.begin() + std::min(n, kCars + 1), ranked.begin() + n,
                      [](const auto& a, const auto& b) { return a.priority > b.priority; });
    // Fade the last spot as two vehicles trade places in the selection.
    const float cutoff = n > kCars ? ranked[kCars].priority : 0.f;
    traffic_count = std::min(n, kCars);
    glUniform1i(loc("traffic_count"), traffic_count);
    if (!traffic_count) {
      return;
    }
    std::array<math::Vector4f, kCars> front, rear, axis;
    std::array<math::Vector3f, kCars> right;
    for (int i = 0; i < traffic_count; ++i) {
      const auto& item = ranked[i];
      const auto& car = *item.vehicle;
      const float weight =
          std::clamp(6.f * (item.priority - cutoff) / std::max(item.priority, 1e-8f), 0.f, 1.f);
      const auto f = car.front - eye;
      const auto r = car.rear - eye;
      front[i] = {f.x(), f.y(), f.z(), car.half_width};
      rear[i] = {r.x(), r.y(), r.z(), car.rear_half_width};
      axis[i] = {car.forward.x(), car.forward.y(), car.forward.z(), item.gain * weight};
      right[i] = car.right;
    }
    glUniform4fv(loc("traffic_front[0]"), traffic_count, front[0].data());
    glUniform4fv(loc("traffic_rear[0]"), traffic_count, rear[0].data());
    glUniform4fv(loc("traffic_axis[0]"), traffic_count, axis[0].data());
    glUniform3fv(loc("traffic_right[0]"), traffic_count, right[0].data());
  }

  void lights(const std::vector<LevelData*>& levels) {
    std::erase_if(cache, [&](const auto& binding) {
      return std::none_of(levels.begin(), levels.end(),
                          [&](const auto* l) { return binding.first == l->load_id; });
    });
    visible.clear();
    float interior = 0.f;
    math::Vector3f forward_dir{clip[0][3], clip[1][3], clip[2][3]};
    forward_dir = forward_dir * (1.f / std::max(.00001f, std::sqrt(forward_dir.dot(forward_dir))));
    for (const auto* active : levels) {
      if (!active->level) {
        continue;
      }
      const auto& level = *active->level;
      if (level.level_name.starts_with("pris")) {
        interior = 1.f;
      }
      auto [it, inserted] = cache.try_emplace(active->load_id);
      if (inserted) {
        it->second = jak2_fixtures::collect(level);
      }
      for (const auto& fixture : it->second) {
        auto rel = fixture.position - eye;
        float d2 = rel.dot(rel);
        if (d2 > 82.f * 82.f) {
          continue;
        }
        const float r = fixture.radius;
        const float forward = forward_dir.dot(rel);
        if (forward < -r) {
          continue;
        }
        // Keep large clusters to either side from crowding fixtures directly
        // ahead out of the limited per-pixel lighting budget.
        float alignment = std::clamp(forward / std::sqrt(d2 + .01f), 0.f, 1.f);
        visible.push_back({{rel.x(), rel.y(), rel.z(), r},
                           {fixture.color.x(), fixture.color.y(), fixture.color.z(),
                            std::clamp((82.f - std::sqrt(d2)) / 16.f, 0.f, 1.f)},
                           (.07f + alignment * alignment) * r * r / (d2 + 5.f)});
      }
    }
    int n = std::min(kLamps, int(visible.size()));
    std::partial_sort(visible.begin(), visible.begin() + n, visible.end(),
                      [](const auto& a, const auto& b) { return a.score > b.score; });
    std::array<math::Vector4f, kLamps> positions, colors;
    for (int i = 0; i < n; ++i) {
      positions[i] = visible[i].position;
      colors[i] = visible[i].color;
    }
    glUniform1i(loc("lamp_count"), n);
    if (n) {
      glUniform4fv(loc("lamp_position[0]"), n, positions[0].data());
      glUniform4fv(loc("lamp_tint[0]"), n, colors[0].data());
    }
    glUniform1f(loc("interior"), interior);
  }
};

Jak2Lighting::Jak2Lighting() : m(std::make_unique<Data>()) {}
Jak2Lighting::~Jak2Lighting() = default;

void Jak2Lighting::begin_frame(int width, int height, int samples) {
  m->has_view = m->has_surfaces = false;
  if (!m->program.okay() || width < 2 || height < 2) {
    return;
  }
  if (m->w != width || m->h != height || m->samples != samples) {
    m->w = width;
    m->h = height;
    m->samples = samples;
    m->resize();
  }
}

void Jak2Lighting::set_view(const std::array<math::Vector4f, 4>& camera,
                            const math::Vector4f& position) {
  if (!m->ready || m->has_view || std::abs(camera[3][2]) < 1e-8f) {
    return;
  }
  // Match the TFrag and TIE vertex transform, including the GS scissor scale.
  // Keep coordinates eye-relative in meters for precision across the entire city.
  for (int i = 0; i < 4; ++i) {
    m->clip[i] = camera[i] * (i == 3 ? -1.f : -kUnits);
    m->clip[i][1] *= 256.f / 416.f;
  }
  m->eye = {position[0] / kUnits, position[1] / kUnits, position[2] / kUnits};
  m->has_view = true;
}

void Jak2Lighting::begin_surfaces() {
  if (!m->ready) {
    return;
  }
  glFramebufferRenderbuffer(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT1, GL_RENDERBUFFER, m->surfaces);
  GLenum both[] = {GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT1};
  glDrawBuffers(2, both);
  m->surface_blend = glIsEnabledi(GL_BLEND, 1);
  glGetBooleani_v(GL_COLOR_WRITEMASK, 1, m->surface_mask);
  glDisablei(GL_BLEND, 1);
  glColorMaski(1, GL_TRUE, GL_TRUE, GL_TRUE, GL_TRUE);
  if (!m->has_surfaces) {
    const GLfloat clear[] = {0, 0, 0, 0};
    const bool scissor = glIsEnabled(GL_SCISSOR_TEST);
    glDisable(GL_SCISSOR_TEST);
    glClearBufferfv(GL_COLOR, 1, clear);
    if (scissor) {
      glEnable(GL_SCISSOR_TEST);
    }
    m->has_surfaces = true;
  }
}

void Jak2Lighting::end_surfaces() {
  if (!m->ready) {
    return;
  }
  if (m->surface_blend) {
    glEnablei(GL_BLEND, 1);
  }
  const auto* mask = m->surface_mask;
  glColorMaski(1, mask[0], mask[1], mask[2], mask[3]);
  glDrawBuffer(GL_COLOR_ATTACHMENT0);
  glFramebufferRenderbuffer(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT1, GL_RENDERBUFFER, 0);
}

void Jak2Lighting::composite(SharedRenderState& state, u32 screen_vao, ScopedProfilerNode& prof) {
  if (!m->has_view) {
    return;
  }
  WorldPass restore;
  const auto levels = state.loader->get_in_use_levels();
  const auto sky = jak2_sky::read();
  // Stabilize the penumbra around the horizon and let the green sun and
  // moon take over when Haven's main sun sets.
  const float day = std::clamp((sky.sun.y() + .12f) / .26f, 0.f, 1.f);
  auto key = sky.sun.y() > -.05f ? sky.sun :
             sky.green_sun.y() > .14f ? sky.green_sun : sky.moon;
  key.y() = std::max(.29f, key.y());
  key = key * (1.f / std::sqrt(key.dot(key)));
  const bool shadows = m->shadow.update(levels, m->eye, key, prof);
  const int w = m->w, h = m->h;
  glBindFramebuffer(GL_READ_FRAMEBUFFER, state.render_fb);
  glBindFramebuffer(GL_DRAW_FRAMEBUFFER, m->scene);
  glReadBuffer(GL_COLOR_ATTACHMENT0);
  glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT, GL_NEAREST);
  if (m->has_surfaces) {
    glFramebufferRenderbuffer(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT1, GL_RENDERBUFFER, m->surfaces);
    glReadBuffer(GL_COLOR_ATTACHMENT1);
    glDrawBuffer(GL_COLOR_ATTACHMENT1);
    glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, GL_COLOR_BUFFER_BIT, GL_NEAREST);
    glDrawBuffer(GL_COLOR_ATTACHMENT0);
    glReadBuffer(GL_COLOR_ATTACHMENT0);
    glFramebufferRenderbuffer(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT1, GL_RENDERBUFFER, 0);
  }

  m->program.activate();
  glBindVertexArray(screen_vao);
  glActiveTexture(GL_TEXTURE4);
  glBindTexture(GL_TEXTURE_2D, shadows ? m->shadow.texture() : 0);
  glBindSampler(4, m->shadow_sampler);
  glUniform1i(m->loc("shadow_enabled"), shadows);
  if (shadows) {
    glUniformMatrix4fv(m->loc("shadow_from_world"), 1, GL_FALSE, m->shadow.matrix()[0].data());
  }
  glUniform3fv(m->loc("key"), 1, key.data());
  glUniform3fv(m->loc("sun"), 1, sky.sun.data());
  glUniform3fv(m->loc("green_sun"), 1, sky.green_sun.data());
  glUniform1f(m->loc("day"), day);
  glUniform1f(m->loc("hour"), sky.hour);
  glUniform1f(m->loc("rain"), sky.rain);
  for (int i = 0; i < 4; ++i) {
    glActiveTexture(GL_TEXTURE0 + i);
    glBindTexture(GL_TEXTURE_2D, i == 3 ? 0 : m->tex[i]);
  }
  glUniformMatrix4fv(m->loc("clip_from_world"), 1, GL_FALSE, m->clip[0].data());
  glUniform3fv(m->loc("eye"), 1, m->eye.data());
  glUniform1f(m->loc("seconds"), float(sky.game_ticks) / 300.f);
  glUniform1i(m->loc("has_surfaces"), m->has_surfaces);
  glUniform1i(m->loc("multi_sampled"), m->samples > 1);
  glUniform3f(m->loc("haze"), state.fog_color[0] / 255.f, state.fog_color[1] / 255.f,
              state.fog_color[2] / 255.f);
  m->lights(levels);
  m->traffic_lights(sky, day);

  glBindFramebuffer(GL_DRAW_FRAMEBUFFER, m->pyramid);
  glViewport(0, 0, w / 2, h / 2);
  glUniform1i(m->loc("pass_index"), 0);
  glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);

  glBindFramebuffer(GL_DRAW_FRAMEBUFFER, state.render_fb);
  glBindTexture(GL_TEXTURE_2D, m->tex[3]);
  glGenerateMipmap(GL_TEXTURE_2D);
  glViewport(0, 0, w, h);
  glColorMaski(0, GL_TRUE, GL_TRUE, GL_TRUE, GL_FALSE);
  glUniform1i(m->loc("pass_index"), 1);
  glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);
  prof.add_draw_call(2);
  prof.add_tri(4);
  m->render_course(rejak::trials::snapshot(), float(sky.game_ticks) / 300.f, prof);
}

void Jak2Lighting::photo(SharedRenderState& state, u32 screen_vao, ScopedProfilerNode& prof) {
  const auto distance = jak2_photo::read();
  if (!distance || !m->has_view) {
    return;
  }
  WorldPass restore;
  glBindVertexArray(screen_vao);
  glActiveTexture(GL_TEXTURE0);
  glBindTexture(GL_TEXTURE_2D, m->tex[0]);
  glActiveTexture(GL_TEXTURE1);
  glBindTexture(GL_TEXTURE_2D, m->tex[1]);
  m->render_lens(state.render_fb, distance, prof);
}
