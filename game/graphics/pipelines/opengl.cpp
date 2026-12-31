/*!
 * @file opengl.cpp
 * Lower-level OpenGL interface. No actual rendering is performed here!
 */

#include "opengl.h"

#include <atomic>
#include <condition_variable>
#include <memory>
#include <mutex>
#include <sstream>

#include "common/dma/dma_copy.h"
#include "common/global_profiler/GlobalProfiler.h"
#include "common/goal_constants.h"
#include "common/log/log.h"
#include "common/util/FileUtil.h"
#include "common/util/FrameLimiter.h"
#include "common/util/Timer.h"
#include "common/util/compress.h"

#include "game/graphics/display.h"
#include "game/graphics/gfx.h"
#include "game/graphics/jak2_photo.h"
#include "game/graphics/opengl_renderer/OpenGLRenderer.h"
#include "game/graphics/opengl_renderer/debug_gui.h"
#include "game/graphics/screenshot.h"
#include "game/graphics/texture/TexturePool.h"
#include "game/graphics/trophy_popup.h"
#include "game/runtime.h"
#include "game/sce/libscf.h"
#include "game/system/hid/input_manager.h"
#include "game/system/hid/sdl_util.h"

#include "fmt/format.h"
#include "third-party/SDL/include/SDL3/SDL.h"
#include "third-party/SDL/include/SDL3/SDL_hints.h"
#include "third-party/SDL/include/SDL3/SDL_version.h"
#include "third-party/imgui/imgui.h"
#include "third-party/imgui/imgui_freetype.h"
#include "third-party/imgui/imgui_impl_opengl3.h"
#include "third-party/imgui/imgui_impl_sdl3.h"
#include "third-party/imgui/imgui_style.h"
#define STBI_WINDOWS_UTF8
#include "common/util/dialogs.h"
#include "common/util/string_util.h"

#include "third-party/stb_image/stb_image.h"

constexpr bool run_dma_copy = false;

constexpr PerGameVersion<int> fr3_level_count(jak1::LEVEL_TOTAL,
                                              jak2::LEVEL_TOTAL,
                                              jak3::LEVEL_TOTAL,
                                              jakx::LEVEL_TOTAL);

struct GraphicsData {
  // Both waits depend on the same frame handoff. Publish the frame index,
  // pending flag and engine timer under the lock used by their waiters.
  std::mutex sync_mutex;
  std::condition_variable sync_cv;

  // dma chain transfer
  std::condition_variable dma_cv;
  u64 frame_idx = 0;
  u64 frame_idx_of_input_data = 0;
  bool has_data_to_render = false;
  bool stopping = false;
  std::shared_ptr<const VideoFrame> movie_frame;
  u32 movie_caption_chain = 0;
  bool discard_next_chain = false;
  FixedChunkDmaCopier dma_copier;

  // texture pool
  std::shared_ptr<TexturePool> texture_pool;

  std::shared_ptr<Loader> loader;

  // temporary opengl renderer
  OpenGLRenderer ogl_renderer;

  OpenGlDebugGui debug_gui;

  FrameLimiter frame_limiter;
  Timer engine_timer;
  std::atomic<double> last_engine_time{1. / 60.};
  float pmode_alp = 1.f;

  std::string imgui_log_filename, imgui_filename;
  GameVersion version;

  GraphicsData(GameVersion version)
      : dma_copier(EE_MAIN_MEM_SIZE),
        texture_pool(std::make_shared<TexturePool>(version)),
        loader(std::make_shared<Loader>(
            file_util::get_jak_project_dir() / "out" / game_version_names[version] / "fr3",
            fr3_level_count[version])),
        ogl_renderer(texture_pool, loader, version),
        debug_gui(),
        version(version) {}
};

std::unique_ptr<GraphicsData> g_gfx_data;

// Splits slow frames into consecutive steps, measured from one swap returning to the next.
// Only used by the graphics thread, and only active with REJAK_DISPLAY_TIMING=1.
struct FrameTiming {
  enum Step { PREPARE, DMA_WAIT, RENDER, OVERLAY, LIMITER, SWAP, STEP_COUNT };
  static constexpr u64 REPORT_WINDOW_NS = 1'000'000'000;
  static constexpr int MAX_REPORTS_PER_WINDOW = 8;

  bool active = false;
  bool got_chain = false;
  u64 frame_start = 0;
  u64 last_mark = 0;
  u64 steps[STEP_COUNT] = {};
  u64 last_release = 0;  // when the frame limiter last returned
  u64 release_late = 0;  // excess between submissions, including prior swap and current rendering
  u64 window_start = 0;
  int reports = 0;
  int skipped = 0;

  void mark(Step step, u64 now) {
    steps[step] += now - last_mark;
    last_mark = now;
  }

  void mark(Step step) {
    if (active) {
      mark(step, SDL_GetTicksNS());
    }
  }

  void limiter_released(u64 now, u64 target_ns) {
    const u64 elapsed = now - last_release;
    release_late = last_release && target_ns && elapsed > target_ns ? elapsed - target_ns : 0;
    last_release = now;
  }

  // True if the frame ending now took over 1.5x the target and is within the report limit.
  // Frames without game data are ignored: those are DMA wait timeouts during loads.
  bool should_report(u64 now, u64 target_ns) {
    if (!got_chain || !target_ns || now - frame_start <= target_ns + target_ns / 2) {
      return false;
    }
    if (now - window_start >= REPORT_WINDOW_NS) {
      window_start = now;
      reports = 0;
    }
    if (reports >= MAX_REPORTS_PER_WINDOW) {
      skipped++;
      return false;
    }
    reports++;
    return true;
  }

  void begin(u64 now) {
    active = true;
    got_chain = false;
    frame_start = last_mark = now;
    release_late = 0;
    for (auto& step : steps) {
      step = 0;
    }
  }
};

static FrameTiming g_frame_timing;

static bool gl_inited = false;
static int gl_init(GfxGlobalSettings& settings) {
  prof().instant_event("ROOT");
  Timer gl_init_timer;
  // Initialize SDL
  {
    auto p = scoped_prof("startup::sdl::init_sdl");
    // remove SDL garbage from hooking signal handler.
    SDL_SetHint(SDL_HINT_NO_SIGNAL_HANDLERS, "1");
    if (!SDL_Init(SDL_INIT_VIDEO)) {
      sdl_util::log_error("Could not initialize SDL, exiting");
      dialogs::create_error_message_dialog("Critical Error Encountered",
                                           "Could not initialize SDL, exiting");
      return 1;
    }
  }

  {
    auto p = scoped_prof("startup::sdl::get_version_info");

    auto compiled_sdl_version = SDL_VERSION;
    auto linked_sdl_version = SDL_GetVersion();
    lg::info("SDL Initialized, compiled with version - {} | linked with version - {}",
             compiled_sdl_version, linked_sdl_version);
  }

  {
    auto p = scoped_prof("startup::sdl::set_gl_attributes");

    SDL_GL_SetAttribute(SDL_GL_DOUBLEBUFFER, 1);
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_PROFILE_MASK, SDL_GL_CONTEXT_PROFILE_CORE);
    if (settings.debug) {
      SDL_GL_SetAttribute(SDL_GL_CONTEXT_FLAGS, SDL_GL_CONTEXT_DEBUG_FLAG);
    } else {
      SDL_GL_SetAttribute(SDL_GL_CONTEXT_FLAGS, 0);
    }
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MAJOR_VERSION, 4);
#ifndef __APPLE__
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 3);
#else
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 1);
#endif
    SDL_GL_SetAttribute(SDL_GL_DEPTH_SIZE, 24);
    SDL_GL_SetAttribute(SDL_GL_STENCIL_SIZE, 8);
    SDL_GL_SetAttribute(SDL_GL_ALPHA_SIZE, 8);
  }
  lg::info("gl init took {:.3f}s\n", gl_init_timer.getSeconds());
  return 0;
}

static void gl_stop_rendering() {
  if (g_gfx_data) {
    std::lock_guard<std::mutex> lock(g_gfx_data->sync_mutex);
    g_gfx_data->stopping = true;
    g_gfx_data->sync_cv.notify_all();
  }
}

static void gl_exit() {
  g_gfx_data.reset();
  gl_inited = false;
}

static void init_imgui(SDL_Window* window,
                       SDL_GLContext gl_context,
                       const std::string& glsl_version) {
  // check that version of the library is okay
  IMGUI_CHECKVERSION();

  // this does initialization for stuff like the font data
  ImGui::CreateContext();

  // Init ImGui settings
  g_gfx_data->imgui_filename = file_util::get_file_path({"imgui.ini"});
  g_gfx_data->imgui_log_filename = file_util::get_file_path({"imgui_log.txt"});
  ImGuiIO& io = ImGui::GetIO();
  io.ConfigFlags |= ImGuiConfigFlags_NoMouseCursorChange;
  io.IniFilename = g_gfx_data->imgui_filename.c_str();
  io.LogFilename = g_gfx_data->imgui_log_filename.c_str();

  if (Gfx::g_debug_settings.alternate_style) {
    ImGui::applyAlternateStyle();
  }

  ImGui::applyFontStyle();

  // set up to get inputs for this window
  ImGui_ImplSDL3_InitForOpenGL(window, gl_context);

  // NOTE: imgui's setup calls functions that may fail intentionally, and attempts to disable error
  // reporting so these errors are invisible. But it does not work, and some weird X11 default
  // cursor error is set here that we clear.
  SDL_ClearError();

  // set up the renderer
  ImGui_ImplOpenGL3_Init(glsl_version.c_str());
}

static std::shared_ptr<GfxDisplay> gl_make_display(int width,
                                                   int height,
                                                   const char* title,
                                                   GfxGlobalSettings& /*settings*/,
                                                   GameVersion game_version,
                                                   bool is_main) {
  // Setup the window
  prof().instant_event("ROOT");
  prof().begin_event("startup::sdl::create_window");
  SDL_Window* window =
      SDL_CreateWindow(title, width, height,
                       SDL_WINDOW_OPENGL | SDL_WINDOW_RESIZABLE | SDL_WINDOW_HIGH_PIXEL_DENSITY);
  prof().end_event();
  if (!window) {
    sdl_util::log_error("gl_make_display failed - Could not create display window");
    dialogs::create_error_message_dialog(
        "Critical Error Encountered",
        "Unable to create OpenGL window.\nOpenGOAL requires OpenGL 4.3.\nEnsure your GPU "
        "supports this and your drivers are up to date.");
    return NULL;
  }

  // Make an OpenGL Context
  prof().begin_event("startup::sdl::create_context");
  SDL_GLContext gl_context = SDL_GL_CreateContext(window);
  prof().end_event();
  if (!gl_context) {
    sdl_util::log_error("gl_make_display failed - Could not create OpenGL Context");
    dialogs::create_error_message_dialog(
        "Critical Error Encountered",
        "Unable to create OpenGL context.\nOpenGOAL requires OpenGL 4.3.\nEnsure your GPU "
        "supports this and your drivers are up to date.");
    return NULL;
  }

  {
    auto p = scoped_prof("startup::sdl::assign_context");
    if (!SDL_GL_MakeCurrent(window, gl_context)) {
      sdl_util::log_error("gl_make_display failed - Could not associated context with window");
      dialogs::create_error_message_dialog("Critical Error Encountered",
                                           "Unable to create OpenGL window with context.\nOpenGOAL "
                                           "requires OpenGL 4.3.\nEnsure your GPU "
                                           "supports this and your drivers are up to date.");
      return NULL;
    }
  }

  if (!gl_inited) {
    {
      auto p = scoped_prof("startup::sdl::glad_init");
      gladLoadGLLoader((GLADloadproc)SDL_GL_GetProcAddress);
      if (!gladLoadGL()) {
        lg::error("GL init fail");
        dialogs::create_error_message_dialog("Critical Error Encountered",
                                             "Unable to initialize OpenGL API.\nOpenGOAL requires "
                                             "OpenGL 4.3.\nEnsure your GPU "
                                             "supports this and your drivers are up to date.");
        return NULL;
      }
    }
    {
      auto p = scoped_prof("startup::sdl::gfx_data_init");
      g_gfx_data = std::make_unique<GraphicsData>(game_version);
    }
    gl_inited = true;
    const char* gl_version = (const char*)glGetString(GL_VERSION);
    lg::info("OpenGL initialized - v{}.{} | Renderer: {}", GLVersion.major, GLVersion.minor,
             gl_version);
  }

  {
    auto p = scoped_prof("startup::sdl::window_extras");
    float dpi = 1.0f;
    float display_scale = SDL_GetWindowDisplayScale(window);
    if (display_scale > 0.0) {
      dpi = display_scale * 96.0f;
    }

    // Setup Window Icon
    const auto icon_dir =
        file_util::get_jak_project_dir() / "game" / "assets" / version_to_game_name(game_version);
    auto image_path = icon_dir / (dpi == 1.0f ? "app64.png" : "app256.png");
    if (game_version == GameVersion::Jak1) {
      const auto rejak_icon_path = icon_dir / "rejak.png";
      image_path = fs::exists(rejak_icon_path) ? rejak_icon_path : icon_dir / "app256.png";
    }
    if (fs::exists(image_path)) {
      int icon_width;
      int icon_height;

      auto icon_data = stbi_load(image_path.string().c_str(), &icon_width, &icon_height, nullptr,
                                 STBI_rgb_alpha);
      if (icon_data) {
        SDL_Surface* icon_surf = SDL_CreateSurfaceFrom(
            icon_width, icon_height, SDL_PIXELFORMAT_RGBA32, (void*)icon_data, 4 * icon_width);
        if (!icon_surf) {
          sdl_util::log_error("unable to generate surface from app icon data");
        } else {
          if (!SDL_SetWindowIcon(window, icon_surf)) {
            sdl_util::log_error("unable to set window icon");
          }
          SDL_DestroySurface(icon_surf);
        }
        stbi_image_free(icon_data);
      } else {
        lg::error("Could not load icon for OpenGL window, couldn't load image data");
      }
    } else {
      lg::error("Could not load icon for OpenGL window, {} does not exist", image_path.string());
    }
  }

  prof().begin_event("startup::sdl::create_GLDisplay");
  auto display = std::make_shared<GLDisplay>(window, gl_context, is_main);
  display->set_imgui_visible(Gfx::g_global_settings.developer_overlay &&
                             Gfx::g_debug_settings.show_imgui);
  prof().end_event();

  {
    auto p = scoped_prof("startup::sdl::init_imgui");
    // setup imgui
#ifdef __APPLE__
    init_imgui(window, gl_context, "#version 410");
#else
    init_imgui(window, gl_context, "#version 430");
#endif
  }

  return std::static_pointer_cast<GfxDisplay>(display);
}

GLDisplay::GLDisplay(SDL_Window* window, SDL_GLContext gl_context, bool is_main)
    : m_window(window),
      m_gl_context(gl_context),
      m_display_manager(std::make_shared<DisplayManager>(window)),
      m_input_manager(std::make_shared<InputManager>(window)) {
  m_main = is_main;
  // This limit belongs to the current GL context, including for screenshot overrides.
  glGetIntegerv(GL_MAX_SAMPLES, &m_max_samples);
  if (is_main) {
    g_frame_timing = {};
    if (g_gfx_data->version != GameVersion::JakX) {
      m_trophy_popup = std::make_unique<rejak::TrophyPopup>();
    }
  }
  m_display_manager->set_input_manager(m_input_manager);
  // Register commands
  m_input_manager->register_command(
      CommandBinding::Source::KEYBOARD,
      CommandBinding(Gfx::g_debug_settings.hide_imgui_key, [&](const SDL_Event& event) {
        if (event.type == SDL_EVENT_KEY_DOWN && event.key.repeat == 0) {
          if (Gfx::g_global_settings.developer_overlay &&
              !Gfx::g_debug_settings.ignore_hide_imgui) {
            set_imgui_visible(!is_imgui_visible());
          }
        }
      }));
  ;
  m_input_manager->register_command(
      CommandBinding::Source::KEYBOARD,
      CommandBinding(SDLK_F2, [&]() { m_take_screenshot_next_frame = true; }));
  if (is_main && g_game_version == GameVersion::Jak2 && Gfx::g_global_settings.jak2_reimagined) {
    m_input_manager->register_command(
        CommandBinding::Source::KEYBOARD,
        CommandBinding(SDLK_F6, [this](const SDL_Event& event) {
          // A player's own action always takes priority over the shortcut.
          if (!event.key.repeat && !m_input_manager->is_key_bound(SDLK_F6)) {
            jak2_photo::toggle_requested = true;
          }
        }));
  }

  const auto& bind = Gfx::g_debug_settings.toggle_fullscreen_key;

  m_input_manager->register_command(
      CommandBinding::Source::KEYBOARD,
      CommandBinding(bind.key, bind.modifiers, [&](const SDL_Event& event) {
        if (event.type == SDL_EVENT_KEY_DOWN && event.key.repeat == 0 &&
            bind.modifiers.has_necessary_modifiers(SDL_GetModState())) {
          m_display_manager->toggle_display_mode();
        }
      }));
}

void GLDisplay::init_splash() {
  if (m_splash_program)
    return;
  if (!Gfx::g_splash.ready.load())
    return;

  auto shader_folder = "game/graphics/opengl_renderer/shaders";
  auto vert_src =
      file_util::read_text_file(file_util::get_file_path({shader_folder, "splash.vert"}));
  auto frag_src =
      file_util::read_text_file(file_util::get_file_path({shader_folder, "splash.frag"}));

  constexpr int len = 1024;
  GLint compile_ok;
  char err[len];

  auto compile_shader = [](GLenum type, const char* src, GLint& compile_ok, char* err) -> GLuint {
    GLuint s = glCreateShader(type);
    glShaderSource(s, 1, &src, nullptr);
    glCompileShader(s);
    glGetShaderiv(s, GL_COMPILE_STATUS, &compile_ok);
    if (!compile_ok) {
      glGetShaderInfoLog(s, len, nullptr, err);
      lg::error("splash shader compile failed: {}\n", err);
      glDeleteShader(s);
      return 0;
    }
    return s;
  };

  GLuint vs = compile_shader(GL_VERTEX_SHADER, vert_src.c_str(), compile_ok, err);
  GLuint fs = compile_shader(GL_FRAGMENT_SHADER, frag_src.c_str(), compile_ok, err);
  if (!vs || !fs) {
    glDeleteShader(vs);
    glDeleteShader(fs);
    return;
  }

  m_splash_program = glCreateProgram();
  glAttachShader(m_splash_program, vs);
  glAttachShader(m_splash_program, fs);
  glLinkProgram(m_splash_program);
  glDeleteShader(vs);
  glDeleteShader(fs);

  glGetProgramiv(m_splash_program, GL_LINK_STATUS, &compile_ok);
  if (!compile_ok) {
    glGetProgramInfoLog(m_splash_program, len, nullptr, err);
    lg::error("Failed to link splash shader:\n{}", err);
    glDeleteProgram(m_splash_program);
    m_splash_program = 0;
    return;
  }

  if (!Gfx::g_splash.data.empty()) {
    glGenTextures(1, &m_splash_texture);
    glBindTexture(GL_TEXTURE_2D, m_splash_texture);
    glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, Gfx::g_splash.width, Gfx::g_splash.height, 0, GL_RGBA,
                 GL_UNSIGNED_BYTE, Gfx::g_splash.data.data());
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    glBindTexture(GL_TEXTURE_2D, 0);
    Gfx::g_splash.data.clear();
    Gfx::g_splash.data.shrink_to_fit();
  }

  glGenVertexArrays(1, &m_splash_vao);
}

void GLDisplay::draw_splash(int fb_w, int fb_h) {
  if (!m_splash_program || !m_splash_texture)
    return;
  glBindFramebuffer(GL_FRAMEBUFFER, 0);
  glClearColor(0.f, 0.f, 0.f, 1.f);
  glClear(GL_COLOR_BUFFER_BIT);
  glViewport(0, 0, fb_w, fb_h);
  glDisable(GL_DEPTH_TEST);
  glDisable(GL_BLEND);
  glUseProgram(m_splash_program);
  glActiveTexture(GL_TEXTURE0);
  glBindTexture(GL_TEXTURE_2D, m_splash_texture);
  glUniform1i(glGetUniformLocation(m_splash_program, "splash_tex"), 0);
  glUniform2f(glGetUniformLocation(m_splash_program, "u_res"), fb_w, fb_h);
  glUniform2f(glGetUniformLocation(m_splash_program, "u_tex"), Gfx::g_splash.width,
              Gfx::g_splash.height);
  glBindVertexArray(m_splash_vao);
  glDrawArrays(GL_TRIANGLE_STRIP, 0, 4);
  glBindVertexArray(0);
}

GLDisplay::~GLDisplay() {
  m_trophy_popup.reset();  // Release textures while the display's GL context is current.
  if (m_splash_texture)
    glDeleteTextures(1, &m_splash_texture);
  if (m_splash_program)
    glDeleteProgram(m_splash_program);
  if (m_splash_vao)
    glDeleteVertexArrays(1, &m_splash_vao);
  // Cleanup ImGUI
  ImGuiIO& io = ImGui::GetIO();
  io.IniFilename = nullptr;
  io.LogFilename = nullptr;
  ImGui_ImplOpenGL3_Shutdown();
  ImGui_ImplSDL3_Shutdown();
  ImGui::DestroyContext();
  // Cleanup SDL
  SDL_GL_DestroyContext(m_gl_context);
  SDL_DestroyWindow(m_window);
  // cleanup SDL related sub-systems before we quit SDL
  if (m_display_manager) {
    m_display_manager.reset();
  }
  if (m_input_manager) {
    m_input_manager.reset();
  }
  // now quit SDL
  SDL_Quit();
  if (m_main) {
    gl_exit();
  }
}

void render_game_frame(int game_width,
                       int game_height,
                       int window_fb_width,
                       int window_fb_height,
                       int draw_region_width,
                       int draw_region_height,
                       int msaa_samples,
                       int msaa_max,
                       int brightness_contrast_color,
                       int brightness_contrast_alpha,
                       bool take_screenshot) {
  // wait for a copied chain.
  bool got_chain = false;
  std::shared_ptr<const VideoFrame> movie_frame;
  u32 movie_caption_chain = 0;
  {
    auto p = scoped_prof("wait-for-dma");
    std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
    // there's a timeout here, so imgui can still be responsive even if we don't render anything
    got_chain = g_gfx_data->dma_cv.wait_for(lock, std::chrono::milliseconds(40),
                                            [=] { return g_gfx_data->has_data_to_render; });
    if (got_chain) {
      movie_frame = std::move(g_gfx_data->movie_frame);
      movie_caption_chain = g_gfx_data->movie_caption_chain;
      g_gfx_data->frame_idx_of_input_data = g_gfx_data->frame_idx;
    }
  }
  g_frame_timing.got_chain = got_chain;
  g_frame_timing.mark(FrameTiming::DMA_WAIT);
  // render that chain.
  if (got_chain) {
    RenderOptions options;
    options.game_res_w = game_width;
    options.game_res_h = game_height;
    options.window_framebuffer_width = window_fb_width;
    options.window_framebuffer_height = window_fb_height;
    options.draw_region_width = draw_region_width;
    options.draw_region_height = draw_region_height;
    options.msaa_samples = msaa_samples;
    const bool ps2_look = Gfx::g_global_settings.ps2_look != GfxGlobalSettings::Ps2Look::Off;
    if (ps2_look) {
      // Jak 1 drew 224 lines per field. Together the two fields made 448.
      // The PS2 drew 512 pixels across 4:3. Wider pictures get more pixels of the same shape.
      const float aspect =
          draw_region_height > 0 ? (float)draw_region_width / draw_region_height : 4.f / 3.f;
      options.game_res_w = std::clamp((int)std::lround(512.f * aspect * 3.f / 4.f), 320, 4096);
      options.game_res_h = g_game_version == GameVersion::Jak1 ? 448 : 416;
      options.msaa_samples = 1;
    }
    options.brightness_contrast_color = brightness_contrast_color;
    options.brightness_contrast_alpha = brightness_contrast_alpha;
    options.draw_render_debug_window = g_gfx_data->debug_gui.should_draw_render_debug();
    options.draw_profiler_window = g_gfx_data->debug_gui.should_draw_profiler();
    options.draw_loader_window = g_gfx_data->debug_gui.should_draw_loader_menu();
    options.draw_subtitle_editor_window = g_gfx_data->debug_gui.should_draw_subtitle_editor();
    options.draw_filters_window = g_gfx_data->debug_gui.should_draw_filters_menu();
    options.save_screenshot = false;
    options.quick_screenshot = false;
    options.internal_res_screenshot = false;
    options.gpu_sync = g_gfx_data->debug_gui.should_gl_finish();

    if (take_screenshot) {
      options.save_screenshot = true;
      options.quick_screenshot = true;
      options.screenshot_path = file_util::make_screenshot_filepath(g_game_version);
    }
    // note : it's important we call get_screenshot_flag first because it modifies state
    if (g_gfx_data->debug_gui.get_screenshot_flag() || g_want_screenshot) {
      g_want_screenshot = false;
      options.save_screenshot = true;
      if (!ps2_look) {
        options.internal_res_screenshot = true;
        options.game_res_w = g_screen_shot_settings->width;
        options.game_res_h = g_screen_shot_settings->height;
        options.window_framebuffer_width = options.game_res_w;
        options.window_framebuffer_height = options.game_res_h;
        options.draw_region_width = options.game_res_w;
        options.draw_region_height = options.game_res_h;
        options.msaa_samples = g_screen_shot_settings->msaa;
      }
      options.screenshot_path =
          file_util::make_screenshot_filepath(g_game_version, get_screen_shot_name());
    }
    if (g_game_version == GameVersion::Jak2 && jak2_photo::capture_requested.exchange(false)) {
      // Record exactly the photographed frame at the player's resolution.
      // The renderer owns the filename and does not touch F2's clipboard path.
      const auto stem = "jak2-photo-" + str_util::current_local_timestamp_no_colons();
      auto path = file_util::make_screenshot_filepath(g_game_version, stem);
      for (int i = 2; file_util::file_exists(path); ++i) {
        path = file_util::make_screenshot_filepath(g_game_version, fmt::format("{}-{}", stem, i));
      }
      options.screenshot_path = path;
      options.save_screenshot = true;
      // The PS2 look only has square pixels once it reaches the window.
      options.internal_res_screenshot = !ps2_look;
      options.quick_screenshot = false;
    }

    options.draw_small_profiler_window =
        g_gfx_data->debug_gui.master_enable && g_gfx_data->debug_gui.small_profiler;
    options.pmode_alp_register = movie_frame ? 1.f : g_gfx_data->pmode_alp;

    if (options.msaa_samples > msaa_max) {
      options.msaa_samples = msaa_max;
    }

    if constexpr (run_dma_copy) {
      auto& chain = g_gfx_data->dma_copier.get_last_result();
      g_gfx_data->ogl_renderer.render(DmaFollower(chain.data.data(), chain.start_offset), options,
                                      movie_frame, movie_caption_chain);
    } else {
      auto p = scoped_prof("ogl-render");
      g_gfx_data->ogl_renderer.render(DmaFollower(g_gfx_data->dma_copier.get_last_input_data(),
                                                  g_gfx_data->dma_copier.get_last_input_offset()),
                                      options, movie_frame, movie_caption_chain);
    }
  }

  // A chain submitted after a timeout belongs to the next frame. Only
  // acknowledge data that this call actually consumed.
  if (got_chain) {
    std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
    g_gfx_data->engine_timer.start();
    g_gfx_data->has_data_to_render = false;
    g_gfx_data->sync_cv.notify_all();
  }
}

// SDL may block before it delivers a display event. Time polling separately from
// the handler, rendering and presentation to locate long monitor-change stalls.
static void log_slow_display_step(const char* step, u64 start) {
  if (start) {
    const u64 end = SDL_GetTicksNS();
    if (end - start >= 20'000'000) {
      lg::info("[DISPLAY TIMING] {} at {:.3f}ms took {:.3f}ms", step, start / 1.0e6,
               (end - start) / 1.0e6);
    }
  }
}

// From swap return to swap return. Logging and any debug glFinish after presentation
// count towards the next frame's prepare step.
static void log_slow_frame(u64 target_ns, u64 now) {
  auto& t = g_frame_timing;
  bool report = false;
  if (t.active) {
    t.mark(FrameTiming::SWAP, now);
    report = t.should_report(now, target_ns);
  }
  const FrameTiming frame = t;
  t.begin(now);
  if (report) {
    t.skipped = 0;
    lg::info(
        "[DISPLAY TIMING] slow frame at {:.3f}ms: total {:.3f}ms, prepare {:.3f}, dma wait {:.3f}, "
        "render {:.3f}, overlay {:.3f}, limiter {:.3f}, swap {:.3f}, "
        "submission overrun {:.3f}, unreported {}",
        frame.frame_start / 1.0e6, (now - frame.frame_start) / 1.0e6,
        frame.steps[FrameTiming::PREPARE] / 1.0e6, frame.steps[FrameTiming::DMA_WAIT] / 1.0e6,
        frame.steps[FrameTiming::RENDER] / 1.0e6, frame.steps[FrameTiming::OVERLAY] / 1.0e6,
        frame.steps[FrameTiming::LIMITER] / 1.0e6, frame.steps[FrameTiming::SWAP] / 1.0e6,
        frame.release_late / 1.0e6, frame.skipped);
  }
}

void GLDisplay::process_sdl_events() {
  SDL_Event evt;
  const bool timing = m_display_manager->timing_enabled();
  while (true) {
    const u64 start = timing ? SDL_GetTicksNS() : 0;
    const bool pending = SDL_PollEvent(&evt);
    log_slow_display_step("SDL_PollEvent", start);
    if (!pending) {
      break;
    }
    if (evt.type == SDL_EVENT_QUIT) {
      m_should_quit = true;
    }
    {
      auto p = scoped_prof("sdl-display-manager");
      m_display_manager->process_sdl_event(evt);
    }
    if (!m_should_quit) {
      {
        auto p = scoped_prof("imgui-sdl-process");
        ImGui_ImplSDL3_ProcessEvent(&evt);
      }
    }
    {
      auto p = scoped_prof("sdl-input-monitor-process-event");
      m_input_manager->process_sdl_event(evt);
    }
  }
}

/*!
 * Main function called to render graphics frames. This is called in a loop.
 */
void GLDisplay::render() {
  // Before we process the current frames SDL events we for keyboard/mouse button inputs.
  //
  // This technically means that keyboard/mouse button inputs will be a frame behind but the
  // event-based code is limiting (there aren't enough events to achieve a totally stateless
  // approach). Binding handling is still taken care of by the event code though.
  {
    auto p = scoped_prof("sdl-input-monitor-poll-for-kb-mouse");
    ImGuiIO& io = ImGui::GetIO();
    if (io.WantCaptureKeyboard) {
      m_input_manager->clear_keyboard_actions();
    } else {
      m_input_manager->poll_keyboard_data();
    }
    if (io.WantCaptureMouse) {
      m_input_manager->clear_mouse_actions();
    } else {
      m_input_manager->poll_mouse_data();
    }
    m_input_manager->finish_polling();
  }
  // Now process SDL Events
  process_sdl_events();
  // Also process any display related events received from the EE (the game)
  // this is done here so they run from the perspective of the graphics thread
  {
    auto p = scoped_prof("display-manager-ee-events");
    m_display_manager->process_ee_events();
  }
  {
    auto p = scoped_prof("input-manager-ee-events");
    m_input_manager->process_ee_events();
  }

  // imgui start of frame
  {
    auto p = scoped_prof("imgui-new-frame");
    ImGui_ImplOpenGL3_NewFrame();
    ImGui_ImplSDL3_NewFrame();
    ImGui::NewFrame();
  }

  // framebuffer size
  int fbuf_w, fbuf_h;
  SDL_GetWindowSizeInPixels(m_window, &fbuf_w, &fbuf_h);

  // render game!
  g_gfx_data->debug_gui.master_enable = is_imgui_visible();
  if (g_gfx_data->debug_gui.should_advance_frame()) {
    auto p = scoped_prof("game-render");
    int game_res_w = Gfx::g_global_settings.game_res_w;
    int game_res_h = Gfx::g_global_settings.game_res_h;
    if (game_res_w <= 0 || game_res_h <= 0) {
      // if the window size reports 0, the game will ask for a 0 sized window, and nothing likes
      // that.
      game_res_w = 640;
      game_res_h = 480;
    }
    // set the size of the visible/playable portion of the game in the window
    get_display_manager()->set_game_size(Gfx::g_global_settings.lbox_w,
                                         Gfx::g_global_settings.lbox_h);

    // draw splash screen on startup if requested
    if (SplashScreen && DiskBoot && !m_splash_program) {
      init_splash();
    }
    if (SplashScreen && Gfx::g_splash.ready.load() &&
        SplashTimer.getSeconds() < SPLASH_SCREEN_TIME) {
      draw_splash(fbuf_w, fbuf_h);
    }

    g_frame_timing.mark(FrameTiming::PREPARE);
    const u64 render_start = m_display_manager->timing_enabled() ? SDL_GetTicksNS() : 0;
    render_game_frame(
        game_res_w, game_res_h, fbuf_w, fbuf_h, Gfx::g_global_settings.lbox_w,
        Gfx::g_global_settings.lbox_h, Gfx::g_global_settings.msaa_samples, m_max_samples,
        Gfx::g_global_settings.brightness_contrast_color,
        Gfx::g_global_settings.brightness_contrast_alpha,
        m_take_screenshot_next_frame && g_gfx_data->debug_gui.screenshot_hotkey_enabled);
    g_frame_timing.mark(FrameTiming::RENDER);
    log_slow_display_step("render_game_frame", render_start);
    // If we took a screenshot, stop taking them now!
    if (m_take_screenshot_next_frame) {
      m_take_screenshot_next_frame = false;
    }
  }

  // render debug
  if (is_imgui_visible()) {
    auto p = scoped_prof("debug-gui");
    g_gfx_data->debug_gui.draw(g_gfx_data->dma_copier.get_last_result().stats);
  }
  {
    auto p = scoped_prof("imgui-render");
    if (m_trophy_popup) {
      m_trophy_popup->draw();
    }
    ImGui::Render();
    ImGui_ImplOpenGL3_RenderDrawData(ImGui::GetDrawData());
  }

  // actual vsync
  g_gfx_data->debug_gui.finish_frame();
  g_frame_timing.mark(FrameTiming::OVERLAY);
  if (Gfx::g_global_settings.framelimiter) {
    auto p = scoped_prof("frame-limiter");
    g_gfx_data->frame_limiter.run(Gfx::g_global_settings.target_fps,
                                  Gfx::g_global_settings.experimental_accurate_lag,
                                  Gfx::g_global_settings.sleep_in_frame_limiter,
                                  g_gfx_data->last_engine_time.load(std::memory_order_relaxed));
  }
  u64 target_ns = 0;
  if (g_frame_timing.active) {
    const float target_fps = Gfx::g_global_settings.target_fps;
    if (target_fps >= 1.f) {
      target_ns = static_cast<u64>(1.0e9 / target_fps);
    }
    g_frame_timing.mark(FrameTiming::LIMITER);
    // the accurate lag option uses a different target
    const bool fixed_target =
        Gfx::g_global_settings.framelimiter && !Gfx::g_global_settings.experimental_accurate_lag;
    g_frame_timing.limiter_released(g_frame_timing.last_mark, fixed_target ? target_ns : 0);
  }

  {
    auto p = scoped_prof("swap-buffers");
    const u64 swap_start = m_display_manager->timing_enabled() ? SDL_GetTicksNS() : 0;
    SDL_GL_SwapWindow(m_window);
    const u64 swap_end = m_display_manager->timing_enabled() ? SDL_GetTicksNS() : 0;
    log_slow_display_step("SDL_GL_SwapWindow", swap_start);
    if (swap_end) {
      log_slow_frame(target_ns, swap_end);
    }
  }

  // actually wait for vsync
  if (g_gfx_data->debug_gui.should_gl_finish()) {
    glFinish();
  }

  // switch vsync modes, if requested
  if (Gfx::g_global_settings.vsync != Gfx::g_global_settings.old_vsync) {
    Gfx::g_global_settings.old_vsync = Gfx::g_global_settings.vsync;
    // NOTE - -1 can be used for adaptive vsync, maybe useful for Jak 2+?
    // https://wiki.libsdl.org/SDL3/SDL_GL_SetSwapInterval
    SDL_GL_SetSwapInterval(Gfx::g_global_settings.vsync);
  }

  // Start timing for the next frame.
  g_gfx_data->debug_gui.start_frame();
  prof().instant_event("ROOT");

  // toggle even odd and wake up engine waiting on vsync.
  // TODO: we could play with moving this earlier, right after the final bucket renderer.
  //       it breaks the VIF-interrupt profiling though.
  {
    prof().instant_event("engine-notify");
    std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
    g_gfx_data->frame_idx++;
    g_gfx_data->sync_cv.notify_all();
  }

  // reboot whole game, if requested
  if (g_gfx_data->debug_gui.want_reboot_in_debug) {
    g_gfx_data->debug_gui.want_reboot_in_debug = false;
    MasterExit = RuntimeExitStatus::RESTART_IN_DEBUG;
  }
  if (g_gfx_data->debug_gui.want_reboot_in_retail) {
    g_gfx_data->debug_gui.want_reboot_in_retail = false;
    MasterExit = RuntimeExitStatus::RESTART_IN_RETAIL;
  }

  {
    auto p = scoped_prof("check-close-window");
    // exit if display window was closed
    if (m_should_quit) {
      std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
      MasterExit = RuntimeExitStatus::EXIT;
      g_gfx_data->sync_cv.notify_all();
    }
  }
}

/*!
 * Wait for the next vsync. Returns 0 or 1 depending on if frame is even or odd.
 * Called from the game thread, on a GOAL stack.
 */
u32 gl_vsync() {
  if (!g_gfx_data) {
    return 0;
  }
  std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
  auto init_frame = g_gfx_data->frame_idx_of_input_data;
  g_gfx_data->sync_cv.wait(
      lock, [=] { return g_gfx_data->stopping || g_gfx_data->frame_idx > init_frame; });
  return g_gfx_data->frame_idx & 1;
}

u32 gl_sync_path() {
  if (!g_gfx_data) {
    return 0;
  }
  std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
  g_gfx_data->last_engine_time.store(g_gfx_data->engine_timer.getSeconds(),
                                     std::memory_order_relaxed);
  g_gfx_data->sync_cv.wait(lock,
                           [] { return !g_gfx_data->has_data_to_render || g_gfx_data->stopping; });
  return 0;
}

/*!
 * Send DMA to the renderer.
 * Called from the game thread, on a GOAL stack.
 */
void gl_send_chain(const void* data, u32 offset) {
  if (g_gfx_data) {
    std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
    if (g_gfx_data->has_data_to_render) {
      lg::error(
          "Gfx::send_chain called when the graphics renderer has pending data. Was this called "
          "multiple times per frame?");
      return;
    }
    if (g_gfx_data->discard_next_chain) {
      g_gfx_data->discard_next_chain = false;
      return;
    }

    // we copy the dma data and give a copy of it to the render.
    // the copy has a few advantages:
    // - if the game code has a bug and corrupts the DMA buffer, the renderer won't see it.
    // - the copied DMA is much smaller than the entire game memory, so it can be dumped to a
    // file
    //    separate of the entire RAM.
    // - it verifies the DMA data is valid early on.
    // but it may also be pretty expensive. Both the renderer and the game wait on this to
    // complete.

    // The renderers should just operate on DMA chains, so eliminating this step in the future
    // may be easy.

    g_gfx_data->dma_copier.set_input_data(data, offset, run_dma_copy);

    g_gfx_data->has_data_to_render = true;
    g_gfx_data->dma_cv.notify_all();
  }
}

void gl_send_movie_frame(std::shared_ptr<const VideoFrame> frame, u32 caption_chain) {
  if (g_gfx_data) {
    gl_sync_path();
    std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
    g_gfx_data->movie_frame = std::move(frame);
    g_gfx_data->movie_caption_chain = caption_chain;
    g_gfx_data->has_data_to_render = true;
    g_gfx_data->dma_cv.notify_all();
  }
}

void gl_discard_next_chain() {
  if (g_gfx_data) {
    std::unique_lock<std::mutex> lock(g_gfx_data->sync_mutex);
    g_gfx_data->discard_next_chain = true;
  }
}

/*!
 * Upload texture outside of main DMA chain.
 * We trust the game to not remove textures that are currently being used, but if the game is messed
 * up, there is a possible race to updating this texture.
 */
void gl_texture_upload_now(const u8* tpage, int mode, u32 s7_ptr) {
  // block
  if (g_gfx_data) {
    // just pass it to the texture pool.
    // the texture pool will take care of locking.
    // we don't want to lock here for the entire duration of the conversion.
    g_gfx_data->texture_pool->handle_upload_now(tpage, mode, g_ee_main_mem, s7_ptr, false);
  }
}

/*!
 * Handle a local->local texture copy. The texture pool can just update texture pointers.
 * This is called from the main thread and the texture pool itself will handle locking.
 */
void gl_texture_relocate(u32 destination, u32 source, u32 format) {
  if (g_gfx_data) {
    g_gfx_data->texture_pool->relocate(destination, source, format);
  }
}

void gl_set_levels(const std::vector<std::string>& levels) {
  g_gfx_data->loader->set_want_levels(levels);
}

void gl_set_active_levels(const std::vector<std::string>& levels) {
  g_gfx_data->loader->set_active_levels(levels);
}

void gl_force_reload_all() {
  g_gfx_data->loader->request_reload_all();
}

void gl_force_reload_level(const std::string& name) {
  g_gfx_data->loader->request_reload_level(name);
}

void gl_force_reload_common() {
  g_gfx_data->loader->request_reload_common();
}

void gl_set_pmode_alp(float val) {
  g_gfx_data->pmode_alp = val;
}

const GfxRendererModule gRendererOpenGL = {
    gl_init,                 // init
    gl_make_display,         // make_display
    gl_stop_rendering,       // stop_rendering
    gl_exit,                 // exit
    gl_vsync,                // vsync
    gl_sync_path,            // sync_path
    gl_send_chain,           // send_chain
    gl_texture_upload_now,   // texture_upload_now
    gl_texture_relocate,     // texture_relocate
    gl_set_levels,           // set_levels
    gl_set_active_levels,    // set_active_levels
    gl_force_reload_all,     // force_reload_all
    gl_force_reload_level,   // force_reload_level
    gl_force_reload_common,  // force_reload_common
    gl_set_pmode_alp,        // set_pmode_alp
    gl_send_movie_frame,     // send_movie_frame
    gl_discard_next_chain,   // discard_next_chain
    GfxPipeline::OpenGL,     // pipeline
    "OpenGL 4.3"             // name
};
