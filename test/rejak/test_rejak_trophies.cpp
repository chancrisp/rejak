/*!
 * @file test_rejak_trophies.cpp
 * Standalone test for game/external/rejak_trophies.cpp. Has its own main().
 *
 * Usage: test_rejak_trophies <new scratch directory>
 *
 * Trophy state lasts for the life of a process, so each game session is a real child process. The
 * scratch directory must not exist yet. It is left behind for inspection.
 */

#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <sstream>
#include <string>
#include <thread>
#include <vector>

#ifdef _WIN32
#include <process.h>
#else
#include <spawn.h>

#include <sys/wait.h>
extern char** environ;
#endif

#include "common/util/FileUtil.h"

#include "game/external/rejak_trophies.h"

namespace trophies = rejak::trophies;

namespace {
int g_failures = 0;
int g_checks = 0;
std::string g_exe;

#define CHECK_EQ(actual, expected)                                                            \
  do {                                                                                        \
    const auto a_ = (actual);                                                                 \
    const decltype(a_) e_ = (expected);                                                       \
    g_checks++;                                                                               \
    if (!(a_ == e_)) {                                                                        \
      g_failures++;                                                                           \
      std::ostringstream ss_;                                                                 \
      ss_ << "FAIL line " << __LINE__ << ": " #actual " was [" << a_ << "], expected [" << e_ \
          << "]";                                                                             \
      printf("%s\n", ss_.str().c_str());                                                      \
    }                                                                                         \
  } while (0)

void set_env(const char* name, const std::string& value) {
#ifdef _WIN32
  _putenv_s(name, value.c_str());
#else
  setenv(name, value.c_str(), 1);
#endif
}

std::string read_file(const fs::path& path) {
  std::ifstream in(path.string(), std::ios::binary);
  return {std::istreambuf_iterator<char>(in), {}};
}

void write_file(const fs::path& path, const std::string& text) {
  fs::create_directories(path.parent_path());
  std::ofstream(path.string(), std::ios::binary) << text;
}

fs::path trophy_dir(const fs::path& profile) {
  return profile / "OpenGOAL" / "jak1" / "trophies";
}

int file_count(const fs::path& dir) {
  int count = 0;
  if (fs::exists(dir)) {
    for ([[maybe_unused]] const auto& entry : fs::recursive_directory_iterator(dir)) {
      count++;
    }
  }
  return count;
}

// Notifications in order, as decimal digits. 1 then 3 is 13. Fits in a POSIX exit code.
int drain() {
  int result = 0;
  while (auto id = trophies::next_notification()) {
    result = result * 10 + static_cast<int>(*id);
  }
  return result;
}

// Run a session with this config path ("-" for none) which earns these ids, and return its drain().
int session(const fs::path& profile, const std::string& ids) {
  // Start the child directly. Scratch paths may contain shell metacharacters.
  std::vector<std::string> args{g_exe, "--session", profile.string()};
  std::istringstream input(ids);
  for (std::string id; input >> id;) {
    args.push_back(id);
  }
#ifdef _WIN32
  // The Windows CRT assembles the command line by joining the arguments with spaces.
  args[0] = "\"" + args[0] + "\"";
  args[2] = "\"" + args[2] + "\"";
#endif
  std::vector<char*> argv;
  for (auto& arg : args) {
    argv.push_back(arg.data());
  }
  argv.push_back(nullptr);
#ifdef _WIN32
  return static_cast<int>(_spawnv(_P_WAIT, g_exe.c_str(), argv.data()));
#else
  pid_t pid;
  int status;
  if (posix_spawn(&pid, g_exe.c_str(), nullptr, nullptr, argv.data(), environ) != 0 ||
      waitpid(pid, &status, 0) != pid) {
    return -1;
  }
  return WIFEXITED(status) ? WEXITSTATUS(status) : -1;
#endif
}

int session_main(int argc, char** argv) {
  const std::string profile = argv[2];
  if (profile != "-") {
    file_util::override_user_config_dir(profile, true);
  }
  for (int i = 3; i < argc; i++) {
    trophies::earn(std::atoi(argv[i]));
  }
  return drain();
}

void test_sessions(const fs::path& root) {
  const auto a = root / "edition a";
  const auto b = root / "edition b";

  // nothing earned, or only invalid ids: no files at all
  CHECK_EQ(session(a, ""), 0);
  CHECK_EQ(session(a, "0 -1 4 32 33 2147483647 -2147483648"), 0);
  CHECK_EQ(fs::exists(a), false);

  // repeats in a session notify once
  CHECK_EQ(session(a, "1 1 1"), 1);
  CHECK_EQ(read_file(trophy_dir(a) / "1.trophy"), std::string("rejak-trophy 1 1\n"));

  // restart: the old one is silent, new ones still work
  CHECK_EQ(session(a, "1"), 0);
  CHECK_EQ(session(a, "3 1 2 3"), 23);
  CHECK_EQ(session(a, "1 2 3"), 0);
  CHECK_EQ(file_count(trophy_dir(a)), 3);

  // editions are independent
  CHECK_EQ(session(b, "1 2 3"), 123);
  CHECK_EQ(session(b, "1 2 3"), 0);

  // no --config-path: default location (a fake one, set in main)
  CHECK_EQ(session("-", "2"), 2);
  CHECK_EQ(session("-", "2"), 0);
  CHECK_EQ(read_file(file_util::get_user_config_dir() / "jak1" / "trophies" / "2.trophy"),
           std::string("rejak-trophy 1 2\n"));
}

void test_existing_files_untouched(const fs::path& root) {
  const auto dir = trophy_dir(root / "existing");
  const std::string junk("\0\xffjunk", 6);
  write_file(dir / "1.trophy", "");  // interrupted write
  write_file(dir / "2.trophy", junk);
  fs::create_directories(dir / "3.trophy");
  write_file(dir / "99.trophy", "from a newer version");

  CHECK_EQ(session(root / "existing", "1 2 3"), 0);
  CHECK_EQ(read_file(dir / "1.trophy"), std::string());
  CHECK_EQ(read_file(dir / "2.trophy"), junk);
  CHECK_EQ(fs::is_directory(dir / "3.trophy"), true);
  CHECK_EQ(read_file(dir / "99.trophy"), std::string("from a newer version"));
  CHECK_EQ(file_count(dir), 4);
}

void test_concurrent_processes(const fs::path& root) {
  std::atomic<int> notified{0};
  std::vector<std::thread> threads;
  for (int i = 0; i < 8; i++) {
    threads.emplace_back([&] { notified += session(root / "processes", "1"); });
  }
  for (auto& thread : threads) {
    thread.join();
  }
  CHECK_EQ(notified.load(), 1);
}

// These use this process's own trophy state, so they run once and in this order.
void test_in_process(const fs::path& root) {
  // A regular file where the profile should be makes every save fail.
  const auto profile = root / "blocked";
  write_file(profile, "blocker");
  file_util::override_user_config_dir(profile, true);

  CHECK_EQ(trophies::next_notification().has_value(), false);
  trophies::earn(1);
  trophies::earn(1);
  CHECK_EQ(drain(), 1);
  CHECK_EQ(read_file(profile), std::string("blocker"));

  // Once saving works again it is stored without notifying twice.
  fs::rename(profile, root / "blocked-moved");
  trophies::earn(1);
  CHECK_EQ(drain(), 0);
  CHECK_EQ(fs::exists(trophy_dir(profile) / "1.trophy"), true);

  // Threads earning while another polls: each notification arrives exactly once.
  std::atomic<bool> done{false};
  std::atomic<int> counts[4] = {};
  auto poll = [&] {
    while (auto id = trophies::next_notification()) {
      counts[static_cast<int>(*id)]++;
    }
  };
  std::thread consumer([&] {
    while (!done) {
      poll();
    }
    poll();
  });
  std::vector<std::thread> producers;
  for (int i = 0; i < 8; i++) {
    producers.emplace_back([] {
      for (int n = 0; n < 1000; n++) {
        trophies::earn(n % 6 - 1);
      }
    });
  }
  for (auto& thread : producers) {
    thread.join();
  }
  done = true;
  consumer.join();
  CHECK_EQ(counts[1].load(), 0);
  CHECK_EQ(counts[2].load(), 1);
  CHECK_EQ(counts[3].load(), 1);
}
}  // namespace

int main(int argc, char** argv) {
  if (argc >= 3 && std::string(argv[1]) == "--session") {
    return session_main(argc, argv);
  }
  if (argc != 2 || fs::exists(argv[1])) {
    printf("usage: %s <scratch directory that does not exist yet>\n", argv[0]);
    return 2;
  }

  g_exe = fs::absolute(argv[0]).string();
  const auto root = fs::absolute(argv[1]);
  fs::create_directories(root);

  // Keep the real user profile out of reach, including for child sessions.
  const auto fake_home = (root / "default home").string();
  for (const char* name : {"APPDATA", "XDG_CONFIG_HOME", "HOME", "USERPROFILE"}) {
    set_env(name, fake_home);
  }

  test_sessions(root);
  test_existing_files_untouched(root);
  test_concurrent_processes(root);
  test_in_process(root);

  printf("%d checks, %d failures\n", g_checks, g_failures);
  return g_failures ? 1 : 0;
}
