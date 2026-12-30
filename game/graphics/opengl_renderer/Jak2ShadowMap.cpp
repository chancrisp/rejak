#include "Jak2ShadowMap.h"

#include <algorithm>
#include <cmath>
#include <unordered_map>

#include "common/log/log.h"

#include "game/graphics/opengl_renderer/Profiler.h"
#include "game/graphics/opengl_renderer/Shader.h"
#include "game/graphics/opengl_renderer/loader/common.h"

namespace {
using math::Vector3f;
using math::Vector4f;
using Matrix = std::array<Vector4f, 4>;
constexpr int kResolution = 2048;
constexpr float kHalfWidth = 52.f;
constexpr float kTexel = (2.f * kHalfWidth) / kResolution;
constexpr float kHalfDepth = 128.f;
constexpr float kSunwardOffset = 48.f;  // 176 m towards the sun, 80 m behind the player.
constexpr float kRecenter = 5.f;
constexpr float kUnits = 4096.f;

// This pass uses conventional depth, independent of the game's reversed depth buffer.
// Only viewport 0 is used. The temporary VAO releases all loader-buffer references
// before the loader can retire a level.
struct ShadowPass {
  static constexpr GLenum flags[] = {GL_DEPTH_TEST,        GL_PRIMITIVE_RESTART,   GL_CULL_FACE,
                                     GL_STENCIL_TEST,      GL_POLYGON_OFFSET_FILL, GL_DEPTH_CLAMP,
                                     GL_RASTERIZER_DISCARD};
  GLboolean enabled[std::size(flags)], scissor, depth_write;
  GLint read, draw, program, vao, vbo, pbo, texture, depth_func, polygon_mode[2];
  GLint64 restart;
  GLfloat viewport[4];
  GLdouble depth_range[2];
  GLuint temporary_vao;

  ShadowPass() {
    glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &read);
    glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &draw);
    glGetIntegerv(GL_CURRENT_PROGRAM, &program);
    glGetIntegerv(GL_VERTEX_ARRAY_BINDING, &vao);
    glGetIntegerv(GL_ARRAY_BUFFER_BINDING, &vbo);
    glGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &pbo);
    glGetIntegerv(GL_TEXTURE_BINDING_2D, &texture);
    glGetIntegerv(GL_DEPTH_FUNC, &depth_func);
    glGetIntegerv(GL_POLYGON_MODE, polygon_mode);
    glGetInteger64v(GL_PRIMITIVE_RESTART_INDEX, &restart);
    glGetBooleanv(GL_DEPTH_WRITEMASK, &depth_write);
    glGetFloati_v(GL_VIEWPORT, 0, viewport);
    glGetDoublei_v(GL_DEPTH_RANGE, 0, depth_range);
    scissor = glIsEnabledi(GL_SCISSOR_TEST, 0);
    glDisablei(GL_SCISSOR_TEST, 0);
    for (size_t i = 0; i < std::size(flags); ++i) {
      enabled[i] = glIsEnabled(flags[i]);
      glDisable(flags[i]);
    }
    glGenVertexArrays(1, &temporary_vao);
    glBindVertexArray(temporary_vao);
    glEnableVertexAttribArray(0);
    glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
    glEnable(GL_DEPTH_TEST);
    glEnable(GL_PRIMITIVE_RESTART);
    glPrimitiveRestartIndex(UINT32_MAX);
    glDepthFunc(GL_LESS);
    glDepthMask(GL_TRUE);
    glDepthRangeIndexed(0, 0., 1.);
    glViewportIndexedf(0, 0.f, 0.f, kResolution, kResolution);
    glPolygonMode(GL_FRONT_AND_BACK, GL_FILL);
  }

  ~ShadowPass() {
    glBindFramebuffer(GL_READ_FRAMEBUFFER, read);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, draw);
    glUseProgram(program);
    glBindVertexArray(vao);
    glDeleteVertexArrays(1, &temporary_vao);
    glBindBuffer(GL_ARRAY_BUFFER, vbo);
    glBindBuffer(GL_PIXEL_UNPACK_BUFFER, pbo);
    glBindTexture(GL_TEXTURE_2D, texture);
    glDepthFunc(depth_func);
    glDepthMask(depth_write);
    glDepthRangeIndexed(0, depth_range[0], depth_range[1]);
    glViewportIndexedfv(0, viewport);
    glPolygonMode(GL_FRONT_AND_BACK, polygon_mode[0]);
    glPrimitiveRestartIndex(GLuint(restart));
    if (scissor) {
      glEnablei(GL_SCISSOR_TEST, 0);
    }
    for (size_t i = 0; i < std::size(flags); ++i) {
      if (enabled[i]) {
        glEnable(flags[i]);
      } else {
        glDisable(flags[i]);
      }
    }
  }
};

bool solid(const tfrag3::StripDraw& draw, const tfrag3::Level& level, std::vector<s8>& opaque) {
  const auto& mode = draw.mode;
  if (draw.tree_tex_id < 0 || size_t(draw.tree_tex_id) >= opaque.size() ||
      !mode.get_depth_write_enable() || mode.get_decal() ||
      (mode.get_at_enable() && mode.get_alpha_test() == DrawMode::AlphaTest::NEVER)) {
    return false;
  }
  // The normal TIE bucket sets ABE, but (src - src) * alpha + src is opaque.
  if (mode.get_ab_enable() && mode.get_alpha_blend() != DrawMode::AlphaBlend::DISABLED &&
      mode.get_alpha_blend() != DrawMode::AlphaBlend::SRC_SRC_SRC_SRC) {
    return false;
  }
  auto& cached = opaque[draw.tree_tex_id];
  if (cached < 0) {
    const auto& tex = level.textures[draw.tree_tex_id];
    // PS2 opaque alpha is 128. Reject a whole draw if its texture has holes, even
    // when alpha testing is off for one of its passes. Check once per load ID.
    cached = !tex.data.empty() && tex.debug_name.find("water") == std::string::npos &&
             tex.debug_name.find("ocean") == std::string::npos &&
             std::all_of(tex.data.begin(), tex.data.end(), [](u32 p) { return (p >> 24) >= 120; });
  }
  return cached != 0;
}
}  // namespace

struct Jak2ShadowMap::Data {
  Shader shader{"rejak2_shadow", GameVersion::Jak2};
  GLuint target = 0, depth = 0, terrain_indices = 0;
  bool ready = false, has_casters = false;
  Vector3f anchor, right, up, sun;
  Matrix sample{};
  std::unordered_map<u64, std::vector<s8>> opacity;
  std::vector<u8> visible;
  std::vector<GLsizei> counts;
  std::vector<const void*> offsets;

  Data() {
    if (!shader.okay()) {
      return;
    }
    glGenTextures(1, &depth);
    glBindTexture(GL_TEXTURE_2D, depth);
    glTexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT24, kResolution, kResolution, 0,
                 GL_DEPTH_COMPONENT, GL_UNSIGNED_INT, nullptr);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_MODE, GL_NONE);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    glGenFramebuffers(1, &target);
    glBindFramebuffer(GL_FRAMEBUFFER, target);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, depth, 0);
    glDrawBuffer(GL_NONE);
    glReadBuffer(GL_NONE);
    ready = glCheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
    if (!ready) {
      lg::error("Jak II sunlight shadow framebuffer is incomplete");
      return;
    }
    glGenBuffers(1, &terrain_indices);
  }

  ~Data() {
    glDeleteFramebuffers(1, &target);
    glDeleteTextures(1, &depth);
    glDeleteBuffers(1, &terrain_indices);
    if (shader.okay()) {
      glDeleteProgram(GLuint(shader.id()));
    }
  }

  Matrix projection(const Vector3f& origin) const {
    Matrix result;
    for (int i = 0; i < 3; ++i) {
      result[i] = {right[i] / kHalfWidth, up[i] / kHalfWidth, -sun[i] / kHalfDepth, 0.f};
    }
    const auto offset = origin - anchor;
    result[3] = {right.dot(offset) / kHalfWidth, up.dot(offset) / kHalfWidth,
                 (kSunwardOffset - sun.dot(offset)) / kHalfDepth, 1.f};
    return result;
  }

  void begin(const Vector3f& eye, const Vector3f& direction) {
    sun = direction;
    const auto axis = std::abs(sun.y()) < .99f ? Vector3f(0, 1, 0) : Vector3f(0, 0, 1);
    right = axis.cross(sun).normalized();
    up = sun.cross(right);
    // Quantize in the light's plane, independent of camera heading or zoom.
    anchor = right * (std::round(right.dot(eye) / kTexel) * kTexel) +
             up * (std::round(up.dot(eye) / kTexel) * kTexel) + sun * sun.dot(eye);

    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, target);
    const GLfloat far_depth = 1.f;
    glClearBufferfv(GL_DEPTH, 0, &far_depth);
    shader.activate();
    const auto program = GLuint(shader.id());
    const auto clip = projection(anchor);
    glUniformMatrix4fv(glGetUniformLocation(program, "clip_from_anchor"), 1, GL_FALSE,
                       clip[0].data());
    glUniform3fv(glGetUniformLocation(program, "anchor"), 1, anchor.data());
    has_casters = false;
  }

  // Cull against the light volume, never the camera. An off-screen tower can cast
  // a shadow onto a street in view.
  void cull(const tfrag3::BVH& bvh) {
    visible.clear();
    visible.reserve(bvh.vis_nodes.size());
    for (const auto& node : bvh.vis_nodes) {
      const auto& sphere = node.bsphere;
      const auto center = Vector3f(sphere.x(), sphere.y(), sphere.z()) / kUnits - anchor;
      const float radius = sphere.w() / kUnits;
      visible.push_back(std::abs(right.dot(center)) <= kHalfWidth + radius &&
                        std::abs(up.dot(center)) <= kHalfWidth + radius &&
                        std::abs(sun.dot(center) - kSunwardOffset) <= kHalfDepth + radius);
    }
  }

  template <typename Tree>
  void render_tree(const tfrag3::Level& level,
                   const Tree& tree,
                   const std::vector<tfrag3::StripDraw>& draws,
                   size_t first,
                   size_t end,
                   GLuint vbo,
                   GLuint ebo,
                   std::vector<s8>& opaque,
                   ScopedProfilerNode& prof) {
    if (!vbo || tree.unpacked.indices.empty() || first >= end || end > draws.size()) {
      return;
    }
    cull(tree.bvh);
    counts.clear();
    offsets.clear();
    size_t next = 0;
    int triangles = 0;
    for (size_t i = first; i < end; ++i) {
      const auto& draw = draws[i];
      if (!solid(draw, level, opaque)) {
        continue;
      }
      size_t index = draw.unpacked.idx_of_first_idx_in_full_buffer;
      for (const auto& group : draw.vis_groups) {
        const auto node = group.vis_idx_in_pc_bvh;
        if (node == UINT16_MAX || node >= visible.size() || visible[node]) {
          if (counts.empty() || next != index) {
            counts.push_back(0);
            offsets.push_back(reinterpret_cast<const void*>(index * sizeof(u32)));
          }
          counts.back() += GLsizei(group.num_inds);
          triangles += int(group.num_tris);
          next = index + group.num_inds;
        }
        index += group.num_inds;
      }
    }
    if (counts.empty()) {
      return;
    }
    glBindBuffer(GL_ARRAY_BUFFER, vbo);
    glVertexAttribPointer(0, 3, GL_FLOAT, GL_FALSE, sizeof(tfrag3::PreloadedVertex),
                          reinterpret_cast<const void*>(offsetof(tfrag3::PreloadedVertex, x)));
    glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, ebo ? ebo : terrain_indices);
    if (!ebo) {
      // Loader publishes the TFRAG vertex buffer only. Stream its existing indices
      // through one scratch EBO on redraws, without modifying the main renderer's VAOs.
      const auto& indices = tree.unpacked.indices;
      glBufferData(GL_ELEMENT_ARRAY_BUFFER, indices.size() * sizeof(u32), indices.data(),
                   GL_STREAM_DRAW);
    }
    glMultiDrawElements(tree.use_strips ? GL_TRIANGLE_STRIP : GL_TRIANGLES, counts.data(),
                        GL_UNSIGNED_INT, offsets.data(), GLsizei(counts.size()));
    prof.add_draw_call();
    prof.add_tri(triangles);
    has_casters = true;
  }

  void render(const LevelData& active, ScopedProfilerNode& prof) {
    const auto& level = *active.level;
    auto& opaque = opacity.try_emplace(active.load_id, level.textures.size(), s8(-1)).first->second;
    const auto& terrain = level.tfrag_trees[0];
    const auto& buffers = active.tfrag_vertex_data[0];
    for (size_t i = 0; i < std::min(terrain.size(), buffers.size()); ++i) {
      const auto& tree = terrain[i];
      if (tree.kind == tfrag3::TFragmentTreeKind::NORMAL) {
        render_tree(level, tree, tree.draws, 0, tree.draws.size(), buffers[i], 0, opaque, prof);
      }
    }
    const auto& props = level.tie_trees[0];
    const auto& gpu = active.tie_data[0];
    for (size_t i = 0; i < std::min(props.size(), gpu.size()); ++i) {
      const auto& tree = props[i];
      constexpr auto normal = size_t(tfrag3::TieCategory::NORMAL);
      const auto& starts = tree.category_draw_indices;
      if (gpu[i].index_buffer) {
        render_tree(level, tree, tree.static_draws, starts[normal], starts[normal + 1],
                    gpu[i].vertex_buffer, gpu[i].index_buffer, opaque, prof);
      }
    }
  }
};

Jak2ShadowMap::Jak2ShadowMap() = default;
Jak2ShadowMap::~Jak2ShadowMap() = default;

bool Jak2ShadowMap::update(const std::vector<LevelData*>& levels,
                           const Vector3f& eye,
                           const Vector3f& sun,
                           ScopedProfilerNode& prof) {
  if (levels.empty() || !(sun.squared_length() > .001f) || (m && !m->ready)) {
    return false;
  }
  const auto direction = sun.normalized();
  const auto known = [&](const LevelData* data) {
    return data && data->level && m->opacity.contains(data->load_id);
  };
  if (m && levels.size() == m->opacity.size() && std::all_of(levels.begin(), levels.end(), known) &&
      direction.dot(m->sun) > .99995f &&
      (eye - m->anchor).squared_length() < kRecenter * kRecenter) {
    // Keep the baked projection fixed in the world as the eye moves inside its cache region.
    m->sample = m->projection(eye);
    return m->has_casters;
  }

  ShadowPass restore;
  if (!m) {
    m = std::make_unique<Data>();
    if (!m->ready) {
      return false;
    }
  }
  std::erase_if(m->opacity, [&](const auto& entry) {
    return std::none_of(levels.begin(), levels.end(), [&](const auto* data) {
      return data && data->level && data->load_id == entry.first;
    });
  });
  m->begin(eye, direction);
  for (const auto* data : levels) {
    if (data && data->level) {
      m->render(*data, prof);
    }
  }
  m->sample = m->projection(eye);
  return m->has_casters;
}

u32 Jak2ShadowMap::texture() const {
  return m ? m->depth : 0;
}

const std::array<math::Vector4f, 4>& Jak2ShadowMap::matrix() const {
  static const Matrix empty{};
  return m ? m->sample : empty;
}
