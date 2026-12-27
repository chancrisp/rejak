// The runtime initializes the debug username even on a normal Jak 1 boot.
// Use a fresh project root so this never reads or changes a developer's settings.
#include <cstdio>
#include <exception>
#include <string>

#include "common/repl/repl_wrapper.h"
#include "common/util/FileUtil.h"

int main(int argc, char** argv) {
  if (argc != 2 || !fs::create_directories(argv[1])) {
    std::fprintf(stderr, "usage: rejak-startup-test <new scratch directory>\n");
    return 2;
  }
  file_util::setup_project_path(fs::path(argv[1]), true);
  const auto source = file_util::get_jak_project_dir() / "goal_src";
  const auto users = source / "user";
  int failures = 0;
  auto check = [&](const char* scenario, const std::string& expected) {
    try {
      const auto actual = REPL::find_repl_username();
      if (actual == expected) {
        return;
      }
      std::fprintf(stderr, "%s: expected %s, got %s\n", scenario, expected.c_str(), actual.c_str());
    } catch (const std::exception& e) {
      std::fprintf(stderr, "%s: %s\n", scenario, e.what());
    }
    ++failures;
  };

  check("no source tree", "unknown");
  fs::create_directory(source);
  check("playtest without goal_src/user", "unknown");
  if (fs::exists(users)) {
    std::fprintf(stderr, "Username lookup created a developer folder\n");
    return 1;
  }
  fs::create_directory(users);
  check("empty user directory", "unknown");
  fs::create_directory(users / "local");
  check("single user directory", "local");
  fs::create_directory(users / "second");
  check("ambiguous user directories", "unknown");
  file_util::write_text_file(users / "user.txt", "second\n");
  check("explicit username", "second");
  std::printf("Startup checks: %d failed\n", failures);
  return failures != 0;
}
