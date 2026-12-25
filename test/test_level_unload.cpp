// Run from the project root after extracting Jak 1. This process owns the GL context and
// intercepts calls only to count names. The driver still creates and deletes every object.
#include <cstdlib>
#include <set>

#include "game/graphics/opengl_renderer/loader/Loader.h"
#include <SDL3/SDL.h>

namespace {
std::set<GLuint> live_buffers;
int buffers_deleted = 0;
int textures_deleted = 0;
PFNGLGENBUFFERSPROC generate_buffers;
PFNGLDELETEBUFFERSPROC delete_buffers;
PFNGLDELETETEXTURESPROC delete_textures;

void check(bool ok, const char* message) {
  if (!ok) {
    fmt::print(stderr, "Level unload test failed: {}\n", message);
    std::exit(EXIT_FAILURE);
  }
}

void APIENTRY track_buffers(GLsizei count, GLuint* ids) {
  generate_buffers(count, ids);
  for (int i = 0; i < count; ++i) {
    check(live_buffers.insert(ids[i]).second, "reused a live buffer");
  }
}

void APIENTRY release_buffers(GLsizei count, const GLuint* ids) {
  for (int i = 0; i < count; ++i) {
    check(live_buffers.erase(ids[i]) == 1, "unknown or duplicate buffer deletion");
  }
  buffers_deleted += count;
  delete_buffers(count, ids);
}

void APIENTRY release_textures(GLsizei count, const GLuint* ids) {
  textures_deleted += count;
  delete_textures(count, ids);
}

void check_unload(Loader& loader, TexturePool& pool, const std::string& name) {
  fmt::print("Checking {}\n", name);
  loader.set_want_levels({name});
  loader.update_blocking(pool);
  const auto* level = loader.get_tfrag3_level(name);
  check(level && !live_buffers.empty(), "level did not load");
  const auto buffers = live_buffers;
  const auto textures = level->textures;
  for (auto id : buffers) {
    check(glIsBuffer(id), "missing level buffer");
  }
  for (auto id : textures) {
    check(glIsTexture(id), "missing level texture");
  }

  loader.set_want_levels({});
  // The first 180 unused frames must leave the level intact. Allow enough additional
  // updates to drain even the largest level, with buffers taking priority over textures.
  const size_t updates = 181 + (buffers.size() + 4) / 5 + (textures.size() + 19) / 20;
  for (size_t frame = 1; frame <= updates; ++frame) {
    buffers_deleted = textures_deleted = 0;
    loader.update(pool);
    if (frame <= 180) {
      check(!buffers_deleted && !textures_deleted, "premature eviction");
    } else if (frame == 181) {
      check(buffers_deleted > 0, "stale level was not evicted");
    }
    check(buffers_deleted <= 5 && textures_deleted <= 20 && !(buffers_deleted && textures_deleted),
          "exceeded per-frame deletion budget");
  }
  check(!loader.get_tfrag3_level(name) && live_buffers.empty(), "level buffers still live");
  for (auto id : buffers) {
    check(!glIsBuffer(id), "driver still recognizes a deleted buffer");
  }
  for (auto id : textures) {
    check(!glIsTexture(id), "driver still recognizes a deleted texture");
  }
  check(glGetError() == GL_NO_ERROR, "GL error loading or unloading level");
}

void check_common_reload(Loader& loader, TexturePool& pool) {
  loader.load_common(pool, "GAME");
  check(live_buffers.size() == 2, "expected two common model buffers");
  for (int i = 0; i < 4; ++i) {
    buffers_deleted = 0;
    loader.request_reload_common();
    loader.update(pool);
    // Names can be reused immediately, so checking the old names alone is insufficient.
    check(buffers_deleted == 2 && live_buffers.size() == 2, "common model buffers leaked");
    for (auto id : live_buffers) {
      check(glIsBuffer(id), "missing replacement model buffer");
    }
    check(glGetError() == GL_NO_ERROR, "GL error reloading common data");
  }
}
}  // namespace

int main() {
  const fs::path dir = "out/jak1/fr3";
  const char* levels[] = {"title", "village1",   "beach",    "jungle",
                          "ogre",  "firecanyon", "lavatube", "citadel"};
  check(fs::exists(dir / "GAME.fr3"), "run from the project root after extracting Jak 1");
  for (auto name : levels) {
    check(fs::exists(dir / fmt::format("{}.fr3", name)), "missing extracted level");
  }
  check(SDL_Init(SDL_INIT_VIDEO), "SDL video initialization");
  SDL_GL_SetAttribute(SDL_GL_CONTEXT_MAJOR_VERSION, 4);
#ifdef __APPLE__
  SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 1);
#else
  SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 3);
#endif
  SDL_GL_SetAttribute(SDL_GL_CONTEXT_PROFILE_MASK, SDL_GL_CONTEXT_PROFILE_CORE);
  auto* window =
      SDL_CreateWindow("Level unload test", 32, 32, SDL_WINDOW_OPENGL | SDL_WINDOW_HIDDEN);
  check(window, "hidden SDL window");
  auto context = SDL_GL_CreateContext(window);
  check(context && SDL_GL_MakeCurrent(window, context), "OpenGL context");
  check(gladLoadGLLoader((GLADloadproc)SDL_GL_GetProcAddress), "OpenGL functions");
  GLuint vao;
  glGenVertexArrays(1, &vao);
  glBindVertexArray(vao);
  {
    auto pool = std::make_unique<TexturePool>(GameVersion::Jak1);
    generate_buffers = glad_glGenBuffers;
    delete_buffers = glad_glDeleteBuffers;
    delete_textures = glad_glDeleteTextures;
    glad_glGenBuffers = track_buffers;
    glad_glDeleteBuffers = release_buffers;
    glad_glDeleteTextures = release_textures;
    Loader loader(dir, 1);
    for (auto name : levels) {
      check_unload(loader, *pool, name);
    }
    check_common_reload(loader, *pool);
  }
  glDeleteVertexArrays(1, &vao);
  SDL_GL_DestroyContext(context);
  SDL_DestroyWindow(window);
  SDL_Quit();
  fmt::print("Passed 8 level unloads and 4 common reloads.\n");
}
