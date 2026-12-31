/*!
 * @file main.cpp
 * Main for the game. Launches the runtime.
 */

#define STBI_WINDOWS_UTF8

#ifdef REJAK_DESKTOP
#include <cstdio>
#include <io.h>
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif
#include <string>

#include "runtime.h"

#include "common/global_profiler/GlobalProfiler.h"
#include "common/log/log.h"
#include "common/util/FileUtil.h"
#include "common/util/dialogs.h"
#include "common/util/os.h"
#include "common/util/term_util.h"
#include "common/util/unicode_util.h"
#include "common/versions/versions.h"

#include "game/common/game_common_types.h"
#include "game/external/jak2_trials.h"
#include "game/external/rejak_debug.h"
#include "game/external/rejak_journey.h"
#include "game/external/rejak_trophies.h"
#include "graphics/gfx.h"
#include "graphics/gfx_test.h"
#include "system/hid/controller_listener.h"

#include "third-party/CLI11.hpp"

#ifdef _WIN32
extern "C" {
__declspec(dllexport) unsigned long NvOptimusEnablement = 0x00000001;
__declspec(dllexport) int AmdPowerXpressRequestHighPerformance = 1;
}
#endif

/*!
 * Set up logging system to log to file.
 * @param verbose : should we print debug-level messages to stdout?
 */
void setup_logging(const std::string& game_name, bool verbose, bool disable_ansi_colors) {
  lg::set_file(game_name);
  if (verbose) {
    lg::set_file_level(lg::level::debug);
    lg::set_stdout_level(lg::level::debug);
    lg::set_flush_level(lg::level::debug);
  } else {
    lg::set_file_level(lg::level::debug);
    lg::set_stdout_level(lg::level::info);
    lg::set_flush_level(lg::level::warn);
  }
  if (disable_ansi_colors) {
    lg::disable_ansi_colors();
  }
  lg::initialize();
}

std::string game_arg_documentation() {
  // clang-format off
  std::string output = fmt::format(fmt::emphasis::bold, "Game Args (passed through to the game runtime after '--')\n");
  output += fmt::format(fmt::fg(fmt::color::gray), "Order matters, some args will negate others (see kmachine.cpp for details)\n");
  output += fmt::format(fmt::fg(fmt::color::gray), "Args with `*` are not well supported\n\n");
  // Common args
  output += fmt::format(fmt::emphasis::bold, "Common:\n");
  output += "  -cd          * Use the DVD drive for everything. This is how the game runs in retail\n";
  output += "  -cddata      * Use the DVD drive for everything but IOP modules\n";
  output += "  -deviso      * One of two modes for testing without the need for DVDs\n";
  output += "  -fakeiso       The other of two modes for testing without the need for DVDs\n";
  output += "  -boot          Used to set GOAL up for running the game in retail mode\n";
  output += "  -debug         Used to set GOAL up for debugging/development\n";
  output += "  -debug-mem     Used to set up GOAL in debug mode, but not to load debug-segments\n";
  output += "  -nokernel      An added mode to allow booting without a KERNEL.CGO for testing\n";
  output += "  -level [name]  Used to inform the game to boot a specific level the default level is `#f`\n";
  // Jak 1 Related
  output += fmt::format(fmt::emphasis::bold | fmt::fg(fmt::color::orange), "Jak 1:\n");
  output += "  -demo          Boot the game in demo mode\n";
  // Jak 2 only
  output += fmt::format(fmt::emphasis::bold | fmt::fg(fmt::color::purple), "Jak 2:\n");
  output += "  -demo          Boot the game in demo mode\n";
  output += "  -kiosk         Boot the game in kiosk demo mode\n";
  output += "  -preview       Boot the game in preview demo mode\n";
  output += "  -debug-boot    Used to boot the game in retail mode, but with debug segments\n";
  output += "  -user [name]   Specify the debugging username, the default is `unknown`\n";
  output += "  -art [name]    Specify the art-group name to set `DebugBootArtGroup`, there is no default\n";
  // clang-format on
  return output;
}

/*!
 * Entry point for the game.
 */
int main(int argc, char** argv) {
#ifdef REJAK_DESKTOP
  // Explorer launches GUI programs without console streams. fmt::print throws
  // on invalid descriptors, so provide sinks while preserving redirected logs.
  if (_fileno(stdout) < 0) {
    std::freopen("NUL", "w", stdout);
  }
  if (_fileno(stderr) < 0) {
    std::freopen("NUL", "w", stderr);
  }
#endif
  ArgumentGuard u8_guard(argc, argv);

  // CLI flags
  bool show_version = false;
#if defined(REJAK_SHARED_DESKTOP)
  extern const char* rejak_desktop_game();
  std::string game_name = rejak_desktop_game();
#elif defined(REJAK_JAK3_DESKTOP)
  std::string game_name = "jak3";
#elif defined(REJAK_JAK2_DESKTOP)
  std::string game_name = "jak2";
#else
  std::string game_name = "jak1";
#endif
  bool verbose_logging = false;
  bool disable_avx2 = false;
  bool disable_display = false;
  bool listen_for_controllers = false;
  bool enable_profiling = false;
  bool enable_portable = false;
  bool disable_save_location_override = false;
  std::string debug_checkpoint;
  bool time_trial = false;
  std::string replay_mission;
  std::string adventure;
  bool extra_checkpoints = false;
  std::string profile_until_event = "";
  std::string gpu_test = "";
  std::string gpu_test_out_path = "";
  int port_number = -1;
  fs::path project_path_override;
  fs::path user_config_dir_override;
  std::vector<std::string> game_args;
  CLI::App app{"OpenGOAL Game Runtime"};
  app.add_flag("--version", show_version, "Display the built revision");
  app.add_option("-g,--game", game_name, "The game name: 'jak1', 'jak2' or 'jak3'");
  app.add_flag("-v,--verbose", verbose_logging, "Enable verbose logging on stdout");
  app.add_flag(
      "--port", port_number,
      "Specify port number for listener connection (default is 8112 for Jak 1 and 8113 for Jak 2)");
  app.add_flag("--no-avx2", disable_avx2, "Disable AVX2 for testing");
  app.add_flag("--no-display", disable_display, "Disable video display");
  app.add_flag("--listen-controllers", listen_for_controllers,
               "Print gamepad presses until stdin closes, without starting the game");
  app.add_flag("--reimagined-terrain", Gfx::g_global_settings.reimagined_terrain,
               "Enable the Reimagined terrain detail prototype for Jak 1");
  app.add_flag("--jak2-reimagined", Gfx::g_global_settings.jak2_reimagined,
               "Enable Jak II Reimagined lighting, surfaces and handling");
  app.add_option("--rejak-ps2-look", Gfx::g_global_settings.ps2_look,
                 "Match the PS2 picture: 0 = off, 1 = PS2, 2 = PS2 on a TV")
      ->check(CLI::Range(0, 2));
  app.add_flag("--rejak-trial", time_trial, "Run a Jak II Reimagined Debug Mode time trial");
  auto* debug_mode = app.add_option("--rejak-debug", debug_checkpoint,
                                    "Start a checkpoint in the selected game's dedicated debug profile");
  auto* replay = app.add_option("--rejak-replay", replay_mission,
                                "Replay a mission in a separate practice profile");
  auto* journey = app.add_option("--rejak-journey", adventure, "Play a chapter of The Last Seed");
  app.add_flag("--rejak-checkpoints", extra_checkpoints, "Enable extra mission retries in Jak II");
  app.add_flag("--profile", enable_profiling, "Enables profiling immediately from startup");
  app.add_flag("--portable", enable_portable,
               "Save settings and saves relative to the game's executable, takes precedence over "
               "--config-path");
  app.add_flag("--disable_save_location_override", disable_save_location_override,
               "If --config-path is provided along with this flag, saves will still be loaded and "
               "stored to the default location");
  app.add_option("--profile-until-event", profile_until_event,
                 "Stops recording profile events once an event with this name is seen");
  app.add_option("--gpu-test", gpu_test,
                 "Tests for minimum graphics requirements.  Valid Options are: [opengl]");
  app.add_option("--gpu-test-out-path", gpu_test_out_path,
                 "Where to store the gpu test result file");
  app.add_option("--proj-path", project_path_override,
                 "Specify the location of the 'data/' folder");
  app.add_option("--config-path", user_config_dir_override,
                 "Override the location where all user configuration and saves are saved");
  app.footer(game_arg_documentation());
  app.add_option("Game Args", game_args,
                 "Remaining arguments (after '--') that are passed-through to the game itself");
  define_common_cli_arguments(app);
  app.allow_extras();
  CLI11_PARSE(app, argc, argv);
  if (Gfx::g_global_settings.jak2_reimagined && game_name != "jak2") {
    lg::error("--jak2-reimagined requires --game jak2.");
    return 1;
  }

#ifdef REJAK_DESKTOP
  // Explorer and taskbar pins can start the desktop executable without a shortcut.
  if (argc == 1) {
    // Opening it from inside the zip unpacks this file alone.
    std::error_code error;
    const auto folder = fs::path(file_util::get_current_executable_path()).parent_path();
    const bool in_checkout =
        folder.filename() == "bin" && !fs::is_directory(folder / "data", error);
    if (!in_checkout && !fs::is_regular_file(folder / "launcher" / "ReJak.Launcher.exe", error)) {
      MessageBoxW(nullptr,
                  L"Unzip the whole ReJak download first, then open ReJak.exe in the new folder.",
                  L"ReJak", MB_OK | MB_ICONINFORMATION);
      return 1;
    }
    if (!file_util::setup_project_path({})) {
      MessageBoxW(nullptr, L"Keep ReJak.exe in the project's Release bin folder.", L"ReJak",
                  MB_OK | MB_ICONERROR);
      return 1;
    }
    const auto& root = file_util::get_jak_project_dir();
    const bool side_build = in_checkout && (game_name == "jak2" || game_name == "jak3");
    const auto launcher = (in_checkout ? root / "out" : folder) /
                          (side_build ? "launcher-" + game_name : "launcher") / "ReJak.Launcher.exe";
    // The launcher supplies explicit game arguments. Standalone native builds
    // still boot directly when the optional edition picker isn't installed.
    error.clear();
    const bool has_launcher = fs::is_regular_file(launcher, error);
    if (error && error != std::errc::no_such_file_or_directory) {
      MessageBoxW(nullptr, L"Cannot access the ReJak launcher. Check the out folder permissions.",
                  L"ReJak", MB_OK | MB_ICONERROR);
      return 1;
    }
    if (has_launcher) {
      STARTUPINFOW startup{};
      startup.cb = sizeof(startup);
      PROCESS_INFORMATION child{};
      if (!CreateProcessW(launcher.c_str(), nullptr, nullptr, nullptr, false, 0, nullptr,
                          root.c_str(), &startup, &child)) {
        MessageBoxW(nullptr,
                    L"Could not open the ReJak launcher. Rebuild it, then try again.",
                    L"ReJak", MB_OK | MB_ICONERROR);
        return 1;
      }
      CloseHandle(child.hThread);
      CloseHandle(child.hProcess);
      return 0;
    }
    user_config_dir_override = root / (side_build ? ".rejak-" + game_name + "-player" : ".rejak-player");
    game_args = {"-boot", "-fakeiso"};
  }
#endif

  if (listen_for_controllers) {
    if (!file_util::setup_project_path(project_path_override.empty()
                                           ? std::nullopt
                                           : std::make_optional(project_path_override))) {
      return 1;
    }
    return listen_to_controllers();
  }

#ifdef REJAK_DESKTOP
  // Alt+Tab would open it over the game.
  Gfx::g_global_settings.developer_overlay = debug_mode->count() > 0;
#endif

  // Log the version the game is compiled against so we don't have to guess
  lg::info("Compiled Version: {}", build_revision());

  if (journey->count()) {
    if (debug_mode->count() || time_trial || extra_checkpoints || replay->count() ||
        enable_portable || disable_save_location_override || user_config_dir_override.empty() ||
        (game_name != "jak1" && game_name != "jak2" && game_name != "jak3") ||
        game_args != std::vector<std::string>{"-boot", "-fakeiso"} ||
        !rejak::journey::begin(adventure, project_path_override, user_config_dir_override,
                               game_name_to_version(game_name))) {
      lg::error("Invalid ReJak session. Select an unlocked chapter of The Last Seed.");
      return 1;
    }
    lg::info("ReJak: The Last Seed / {} (trophies disabled)", adventure);
  }

  if (replay->count() || extra_checkpoints) {
    const bool reimagined_start = replay->count() && game_name == "jak1" &&
                                  Gfx::g_global_settings.reimagined_terrain &&
                                  game_args == std::vector<std::string>{"-boot", "-fakeiso", "-reimagined"};
    if (debug_mode->count() || (replay->count() && replay_mission.empty()) ||
        (game_name != "jak1" && game_name != "jak2" && game_name != "jak3") ||
        enable_portable || disable_save_location_override || user_config_dir_override.empty() ||
        (!reimagined_start && game_args != std::vector<std::string>{"-boot", "-fakeiso"}) ||
        !rejak::session::begin(replay_mission, extra_checkpoints, project_path_override,
                               user_config_dir_override, game_name_to_version(game_name))) {
      lg::error("Invalid ReJak session. Replays require a separate local profile.");
      return 1;
    }
    if (replay->count()) {
      lg::info("ReJak mission replay: {} (trophies disabled)", replay_mission);
    }
    if (extra_checkpoints) {
      lg::info("ReJak mission checkpoints enabled");
    }
  }

  if (debug_mode->count()) {
    if ((game_name != "jak1" && game_name != "jak2" && game_name != "jak3") || enable_portable ||
        disable_save_location_override ||
        game_args != std::vector<std::string>{"-boot", "-debug", "-fakeiso"} ||
        !rejak::debug::start_session(debug_checkpoint, project_path_override,
                                     user_config_dir_override, game_name_to_version(game_name))) {
      lg::error("Debug Mode requires a checkpoint and an isolated {} profile.",
                game_name == "jak1" ? ".rejak-debug" : ".rejak-" + game_name + "-debug");
      return 1;
    }
    lg::info("ReJak Debug Mode: {} (trophies disabled)", debug_checkpoint);
  }
  if (time_trial &&
      (!Gfx::g_global_settings.jak2_reimagined || !debug_mode->count() ||
       !rejak::trials::launch(rejak::debug::checkpoint(), user_config_dir_override))) {
    lg::error("Select a Jak II Reimagined course in Debug Mode to start a time trial.");
    return 1;
  }

  // Override the user's config dir, potentially (either because it was explicitly provided
  // or because it's portable mode)
  if (enable_portable) {
    lg::info("Portable mod enabled");
    user_config_dir_override = fs::path(file_util::get_current_executable_path()).parent_path();
  }
  if (!user_config_dir_override.empty()) {
    lg::info("Overriding config directory with: {}", user_config_dir_override.string());
    file_util::override_user_config_dir(user_config_dir_override, !disable_save_location_override);
  }

  if (show_version) {
    lg::print("{}", build_revision());
    return 0;
  }

  if (!gpu_test.empty() && !gpu_test_out_path.empty()) {
    const auto output = tests::run_gpu_test(gpu_test);
    json data = output;
    try {
      file_util::write_text_file(gpu_test_out_path, data.dump(2));
    } catch (std::exception& e) {
      return 1;
    }
    return 0;
  }

  prof().set_enable(enable_profiling);
  prof().set_waiting_for_event(profile_until_event);

  // Create struct with all non-kmachine handled args to pass to the runtime
  GameLaunchOptions game_options;
  game_options.disable_display = disable_display;
  game_options.game_version = game_name_to_version(game_name);
  rejak::trophies::select_game(game_options.game_version);
  game_options.server_port =
      port_number == -1 ? DECI2_PORT - 1 + (int)game_options.game_version : port_number;

  // Figure out if the CPU has AVX2 to enable higher performance AVX2 versions of functions.
  setup_cpu_info();
  // If the CPU doesn't have AVX, GOAL code won't work and we exit.
  if (!get_cpu_info().has_avx) {
// Check if we are on a modern enough version of macOS so that AVX can be
// emulated via rosetta
#ifdef __APPLE__
    auto macos_major_version = get_macos_major_version();
    if (macos_major_version < 15.0) {
      lg::info(
          "Your CPU does not support AVX. But the newer version of Rosetta supports it, update to "
          "atleast Sequoia to run OpenGOAL!");
      dialogs::create_error_message_dialog(
          "Unmet Requirements",
          "Your CPU does not support AVX. But the newer version of Rosetta supports it, update to "
          "atleast Sequoia to run OpenGOAL!");
      return -1;
    }
#else
    lg::info("Your CPU does not support AVX, which is required for OpenGOAL.");
    dialogs::create_error_message_dialog(
        "Unmet Requirements", "Your CPU does not support AVX, which is required for OpenGOAL.");
    return -1;
#endif
  }

  // set up file paths for resources. This is the full repository when developing, and the data
  // directory (a subset of the full repo) in release versions
  if (project_path_override.empty()) {
    lg::info("No project path provided, looking for data/ folder in current directory");
    if (!file_util::setup_project_path({})) {
      return 1;
    }
  } else if (!file_util::setup_project_path(project_path_override)) {
    return 1;
  }

  if (disable_avx2) {
    // for debugging the non-avx2 code paths, there's a flag to manually disable.
    lg::info("Note: AVX2 code has been manually disabled.");
    get_cpu_info().has_avx2 = false;
  }

#ifndef __AVX2__
  if (get_cpu_info().has_avx2) {
    // printf("Note: your CPU supports AVX2, but this build was not compiled with AVX2 support\n");
    get_cpu_info().has_avx2 = false;
  }
#endif

  if (get_cpu_info().has_avx2) {
    lg::info("AVX2 mode enabled");
  } else {
    lg::info("AVX2 mode disabled");
  }

  try {
    setup_logging(game_name, verbose_logging, _cli_flag_disable_ansi);
  } catch (const std::exception& e) {
    lg::error("Failed to setup logging: {}", e.what());
    return 1;
  }

  bool force_debug_next_time = false;
  bool force_retail_next_time = false;
  // always start with an empty arg, as internally kmachine starts at `1` not `0`
  std::vector<const char*> arg_ptrs = {""};
  for (auto& str : game_args) {
    arg_ptrs.push_back(str.data());
  }

  while (true) {
    if (force_debug_next_time) {
      // I'd like to check and not add duplicates, unfortunately since the game
      // cares about ordering...that's likely error prone if the user passed args in the wrong order
      // ie. -debug -boot (we'd skip adding things, but the order would be wrong).
      game_args.push_back("-boot");
      game_args.push_back("-debug");
      force_debug_next_time = false;
      arg_ptrs = {""};  // see above for rationale
      for (auto& str : game_args) {
        arg_ptrs.push_back(str.data());
      }
    }
    if (force_retail_next_time) {
      force_retail_next_time = false;
      arg_ptrs = {""};  // see above for rationale
      for (auto& str : game_args) {
        if (str != "-debug") {
          arg_ptrs.push_back(str.data());
        }
      }
    }

    // run the runtime in a loop so we can reset the game and have it restart cleanly
    lg::info("OpenGOAL Runtime {}.{}", versions::GOAL_VERSION_MAJOR, versions::GOAL_VERSION_MINOR);
    try {
      MasterExit = RuntimeExitStatus::RUNNING;
      auto exit_status = exec_runtime(game_options, arg_ptrs.size(), arg_ptrs.data());
      switch (exit_status) {
        case RuntimeExitStatus::EXIT:
          return 0;
        case RuntimeExitStatus::RESTART_RUNTIME:
        case RuntimeExitStatus::RUNNING:
          break;
        case RuntimeExitStatus::RESTART_IN_DEBUG:
          force_debug_next_time = true;
          break;
        case RuntimeExitStatus::RESTART_IN_RETAIL:
          force_retail_next_time = true;
          break;
      }
    } catch (std::exception& ex) {
      lg::error("Unexpected exception occurred - {}", ex.what());
      throw ex;
    }
  }
  return 0;
}
