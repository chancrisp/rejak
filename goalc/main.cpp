#include <cstdio>
#include <filesystem>
#include <iostream>
#include <regex>
#include <sstream>
#include <unordered_map>

#include "common/log/log.h"
#include "common/repl/nrepl/ReplServer.h"
#include "common/repl/repl_wrapper.h"
#include "common/util/FileUtil.h"
#include "common/util/diff.h"
#include "common/util/font/font_utils_korean.h"
#include "common/util/string_util.h"
#include "common/util/term_util.h"
#include "common/util/unicode_util.h"
#include "common/versions/versions.h"

#include "goalc/compiler/Compiler.h"
#include "goalc/debugger/DebugServer.h"

#include "fmt/color.h"
#include "fmt/format.h"
#include "third-party/CLI11.hpp"

void setup_logging(const bool disable_ansi_colors) {
  lg::set_file_level(lg::level::info);
  lg::set_stdout_level(lg::level::info);
  lg::set_flush_level(lg::level::info);
  if (disable_ansi_colors) {
    lg::disable_ansi_colors();
  }
  lg::set_file("compiler");
  lg::initialize();
}

// Keep the type environment between builds, just like a REPL, without
// listening on a port or accepting code. One line is one request, containing
// one or more targets relative to out/<game>. EOF ends the session.
static int build_from_stdin(const std::string& game,
                            GameVersion version,
                            emitter::InstructionSet instr_set) {
  if (game != "jak1" && game != "jak2" && game != "jak3") {
    lg::error("Select jak1, jak2 or jak3 for --build-stdin.");
    return 1;
  }
  namespace disk = std::filesystem;
  const std::string folder = "goal_src/" + game + "/";
  const std::vector<std::string> bootstrap = {
      "goal_src/goos-lib.gs",       "goal_src/goal-lib.gc",    "goal_src/common/lib/vf-macros.gc",
      folder + "compiler-setup.gc", folder + "kernel-defs.gc", folder + "game.gp",
      folder + "lib/project-lib.gp"};
  auto project_files = [&]() {
    std::vector<disk::file_time_type> times;
    for (const auto& file : bootstrap) {
      const disk::path path((file_util::get_jak_project_dir() / file).native());
      times.push_back(disk::exists(path) ? disk::last_write_time(path) : disk::file_time_type{});
    }
    return times;
  };
  std::unique_ptr<Compiler> compiler;
  std::unordered_map<std::string, MakeSystem::PackageInputs> graphs;
  std::vector<disk::file_time_type> loaded;
  const std::regex target(R"((iso/[A-Za-z0-9_-]+\.[CD]GO|obj/[A-Za-z0-9_-]+\.o))");
  std::string line;
  int last_status = 0;
  while (std::getline(std::cin, line)) {
    if (line == ":quit") {
      break;
    }
    try {
      std::istringstream tokens(line);
      std::vector<std::string> requested;
      bool list_inputs = false;
      size_t reuse = 0;
      std::string name;
      while (tokens >> name) {
        if (name == ":inputs" && requested.empty() && !reuse) {
          list_inputs = true;
        } else if (name == ":reuse" && requested.empty() && !list_inputs && !reuse) {
          if (!(tokens >> reuse) || !reuse) {
            throw std::runtime_error("Expected a verified object count after :reuse.");
          }
        } else if (name == ":reset" && requested.empty() && !reuse) {
          compiler.reset();
          graphs.clear();
        } else if (std::regex_match(name, target)) {
          requested.push_back(name);
        } else {
          throw std::runtime_error("Use iso/GAME.CGO, obj/name.o, :reset or :quit.");
        }
      }
      if (!requested.empty()) {
        const auto files = project_files();
        if (!compiler || loaded != files) {
          compiler.reset();
          graphs.clear();
          reuse = 0;
          compiler = std::make_unique<Compiler>(version, instr_set);
          // compiler-setup.gc has already loaded this title's game.gp.
          compiler->make_system().enable_dgo_cache();
          loaded = files;
        }
        auto& make = compiler->make_system();
        if (list_inputs) {
          for (const auto& file : bootstrap) {
            if (fs::exists(file_util::get_jak_project_dir() / file)) {
              fmt::print("[input] {}\n", file);
              fmt::print("[bootstrap] {}\n", file);
            }
          }
        }
        for (const auto& path : requested) {
          const auto output = "out/" + game + "/" + path;
          if (list_inputs) {
            if (auto inputs = make.package_inputs(output)) {
              for (const auto& file : inputs->files) {
                fmt::print("[input] {}\n", file);
              }
              for (const auto& [source, object] : inputs->objects) {
                fmt::print("[unit] {}\t{}\n", source, object);
              }
              graphs[output] = std::move(*inputs);
            } else {
              graphs.erase(output);
              fmt::print("[uncached] {}\n", path);
            }
          } else {
            // Only the first package may seed a fresh compiler. Subsequent
            // requests use normal live dependency tracking.
            if (reuse) {
              make.restore_compiler_objects(graphs.at(output), reuse);
              fmt::print("[restored] {}\n", reuse);
              reuse = 0;
            }
            graphs.clear();
            if (!make.make(output, false, false, false)) {
              throw std::runtime_error("Could not build " + output);
            }
          }
        }
      }
      last_status = 0;
    } catch (const std::exception& e) {
      // A partially parsed file may have defined new types and macros. Never
      // use these for the next request, even if it is for a different package.
      compiler.reset();
      graphs.clear();
      lg::error("Build failed: {}", e.what());
      last_status = 1;
    }
    fmt::print("\n[build-stdin] {}\n", last_status == 0 ? "ok" : "failed");
    std::fflush(stdout);
  }
  return last_status;
}

int main(int argc, char** argv) {
  ArgumentGuard u8_guard(argc, argv);

  bool auto_find_user = false;
  std::string cmd = "";
  bool build_stdin = false;
  std::string username = "#f";
  std::string game = "jak1";
  int nrepl_port = -1;
  int debug_port = -1;
  fs::path project_path_override;
  fs::path iso_path_override;

#if defined(__aarch64__) || defined(_M_ARM64)
  std::string instr_set_name = "arm64";
#else
  std::string instr_set_name = "x86";
#endif

  // TODO - a lot of these flags could be deprecated and moved into `repl-config.json`
  CLI::App app{"OpenGOAL Compiler / REPL"};
  auto* command =
      app.add_option("-c,--cmd", cmd, "Specify a command to run, no REPL is launched in this mode");
  app.add_flag("--build-stdin", build_stdin, "Build targets from stdin without opening a REPL")
      ->excludes(command);
  app.add_option("-u,--user", username,
                 "Specify the username to use for your user profile in 'goal_src/user/'");
  app.add_option("-p,--port", nrepl_port, "Specify the nREPL port.  Defaults to 8181");
  app.add_option("--debug-port", debug_port,
                 "Specify the port for the JSON debug server that external debuggers (such as the "
                 "VS Code extension) connect to.  Defaults to 8128 for jak1, 8129 for jak2, 8130 "
                 "for jak3");
  app.add_flag("--user-auto", auto_find_user,
               "Attempt to automatically deduce the user, overrides '--user'");
  app.add_option("-g,--game", game, "The game name: 'jak1' or 'jak2'");
  app.add_option("--proj-path", project_path_override,
                 "Specify the location of the 'data/' folder");
  app.add_option("--iso-path", iso_path_override, "Specify the location of the 'iso_data/' folder");
  app.add_option("--instruction-set", instr_set_name,
                 "Select the x86 or ARM64 code generation backend.");
  define_common_cli_arguments(app);
  app.validate_positionals();
  CLI11_PARSE(app, argc, argv);

  GameVersion game_version = game_name_to_version(game);

  emitter::InstructionSet instr_set;
  if (instr_set_name == "x86") {
    instr_set = emitter::InstructionSet::X86;
  } else if (instr_set_name == "arm64") {
    instr_set = emitter::InstructionSet::ARM64;
  } else {
    lg::error("Instruction set '{}' must be 'x86' or 'arm64'", instr_set_name);
    return 1;
  }

  if (!project_path_override.empty()) {
    if (!fs::exists(project_path_override)) {
      lg::error("Error: project path override '{}' does not exist", project_path_override.string());
      return 1;
    }
    if (!file_util::setup_project_path(project_path_override, true)) {
      lg::error("Could not setup project path!");
      return 1;
    }
  } else if (!file_util::setup_project_path(std::nullopt, true)) {
    return 1;
  }

  try {
    setup_logging(_cli_flag_disable_ansi);
  } catch (const std::exception& e) {
    lg::error("Failed to setup logging: {}", e.what());
    return 1;
  }

  // Figure out the username
  if (auto_find_user) {
    username = REPL::find_repl_username();
  }
  // Load the user's startup file
  auto startup_file = REPL::load_user_startup_file(username, game_version);
  // Load the user's REPL config
  auto repl_config = REPL::load_repl_config(username, game_version, nrepl_port);
  repl_config.temp_debug_port = debug_port;

  // Check for a custom ISO path before we instantiate the compiler.
  if (!iso_path_override.empty()) {
    if (!fs::exists(iso_path_override)) {
      lg::error("Error: iso path override '{}' does not exist", iso_path_override.string());
      return 1;
    }
    file_util::set_iso_data_dir(iso_path_override);
    repl_config.iso_path = iso_path_override.string();
  }

  // Init Compiler
  std::unique_ptr<Compiler> compiler;
  std::mutex compiler_mutex;
  // if a command is provided on the command line, no REPL just run the compiler on it
  try {
    if (build_stdin) {
      return build_from_stdin(game, game_version, instr_set);
    }
    if (!cmd.empty()) {
      compiler = std::make_unique<Compiler>(game_version, instr_set);
      compiler->run_front_end_on_string(cmd);
      return 0;
    }
  } catch (std::exception& e) {
    lg::error("Compiler Fatal Error: {}", e.what());
    return 1;
  }

  // Otherwise, start the REPL normally
  ReplStatus status = ReplStatus::OK;
  std::function<void()> repl_startup_func = [&]() {
    // Run automatic forms if applicable
    std::lock_guard<std::mutex> lock(compiler_mutex);
    for (const auto& cmd : startup_file.run_before_listen) {
      status = compiler->handle_repl_string(cmd);
    }
  };

  // Initialize nREPL server socket
  std::function<bool()> shutdown_callback = [&]() { return status == ReplStatus::WANT_EXIT; };
  ReplServer repl_server(shutdown_callback, repl_config.get_nrepl_port());
  bool nrepl_server_ok = repl_server.init_server(true);
  std::thread nrepl_thread;

  // Initialize the debug server socket for external debuggers to connect to
  DebugServer debug_server(shutdown_callback, repl_config.get_debug_port());
  bool debug_server_ok = debug_server.init_server(true);
  std::thread debug_thread;

  // the compiler may throw an exception if it fails to load its standard library.
  try {
    compiler = std::make_unique<Compiler>(
        game_version, instr_set, std::make_optional(repl_config), username,
        std::make_unique<REPL::Wrapper>(username, repl_config, startup_file, nrepl_server_ok));

    if (debug_server_ok) {
      debug_server.set_compiler(compiler.get(), &compiler_mutex);
      debug_thread = std::thread([&]() {
        while (!shutdown_callback()) {
          debug_server.run_once();
        }
      });
    }

    // Start nREPL Server if it spun up successfully
    if (nrepl_server_ok) {
      nrepl_thread = std::thread([&]() {
        while (!shutdown_callback()) {
          auto resp = repl_server.get_msg();
          if (resp) {
            std::lock_guard<std::mutex> lock(compiler_mutex);
            status = compiler->handle_repl_string(resp.value());
            // Print out the prompt, just for better UX
            compiler->print_to_repl(compiler->get_prompt());
          }
          std::this_thread::sleep_for(std::chrono::microseconds(50000));
        }
      });
    }
    repl_startup_func();

    // Poll Terminal
    while (status != ReplStatus::WANT_EXIT) {
      if (status == ReplStatus::WANT_RELOAD) {
        lg::info("Reloading compiler...");
        std::lock_guard<std::mutex> lock(compiler_mutex);
        if (compiler) {
          compiler->save_repl_history();
        }
        compiler = std::make_unique<Compiler>(
            game_version, instr_set, std::make_optional(repl_config), username,
            std::make_unique<REPL::Wrapper>(username, repl_config, startup_file, nrepl_server_ok));
        if (debug_server_ok) {
          debug_server.set_compiler(compiler.get(), &compiler_mutex);
        }
        status = ReplStatus::OK;
      }
      // process user input
      std::string input_from_stdin = compiler->get_repl_input();
      if (!input_from_stdin.empty()) {
        // lock, while we compile
        std::lock_guard<std::mutex> lock(compiler_mutex);
        status = compiler->handle_repl_string(input_from_stdin);
      }
    }
  } catch (std::exception& e) {
    lg::error("Compiler Fatal Error: {}", e.what());
    status = ReplStatus::WANT_EXIT;
  }

  // TODO - investigate why there is such a delay when exitting

  // Cleanup
  if (nrepl_server_ok) {
    repl_server.shutdown_server();
    nrepl_thread.join();
  }
  if (debug_server_ok) {
    debug_server.shutdown_server();
    debug_thread.join();
  }
  return 0;
}
