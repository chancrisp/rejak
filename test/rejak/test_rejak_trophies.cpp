/*!
 * @file test_rejak_trophies.cpp
 * Standalone test for game/external/rejak_trophies.cpp. Has its own main().
 *
 * Usage: rejak-trophy-test <new scratch directory>
 *
 * Trophy state lasts for the life of a process, so each game session is a real child process. The
 * scratch directory must not exist yet. It is left behind for inspection.
 */

#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <limits>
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
// Persistent trophy IDs must never be renumbered.
static_assert(static_cast<int>(trophies::Id::OpenSezMe) == 1);
static_assert(static_cast<int>(trophies::Id::TheOrbist) == 2);
static_assert(static_cast<int>(trophies::Id::Buzzin) == 3);
static_assert(static_cast<int>(trophies::Id::PowerLunch) == 4);
static_assert(static_cast<int>(trophies::Id::PowerChords) == 5);
static_assert(static_cast<int>(trophies::Id::MaximumPower) == 6);
static_assert(static_cast<int>(trophies::Id::Buzzed) == 7);
static_assert(static_cast<int>(trophies::Id::TotallyBuzzedOut) == 8);
static_assert(static_cast<int>(trophies::Id::TheOrberator) == 9);
static_assert(static_cast<int>(trophies::Id::TheSuperOrberator) == 10);

constexpr int kFirstId = static_cast<int>(trophies::Id::OpenSezMe);
constexpr int kCount = static_cast<int>(trophies::Id::Count);
constexpr int kLastId = kCount - 1;

int g_failures = 0;
int g_checks = 0;
std::string g_exe;
fs::path g_results_dir;
std::atomic<int> g_session_seq{0};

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

bool write_file(const fs::path& path, const std::string& text) {
  fs::create_directories(path.parent_path());
  std::ofstream out(path.string(), std::ios::binary);
  out << text;
  return out.good();
}

fs::path trophy_dir(const fs::path& profile) {
  return profile / "OpenGOAL" / "jak1" / "trophies";
}

fs::path trophy_file(const fs::path& dir, int id) {
  return dir / (std::to_string(id) + ".trophy");
}

std::string expected_trophy_content(int id) {
  return "rejak-trophy 1 " + std::to_string(id) + "\n";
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

// Space-separated notification IDs in drain order (handles multi-digit IDs and >255 counts without
// relying on POSIX 8-bit exit codes).
std::string drain() {
  std::ostringstream out;
  bool first = true;
  while (auto id = trophies::next_notification()) {
    if (!first) {
      out << ' ';
    }
    first = false;
    out << static_cast<int>(*id);
  }
  return out.str();
}

int run_child(std::vector<std::string> args) {
#ifdef _WIN32
  // The Windows CRT assembles the command line by joining the arguments with spaces.
  args[0] = "\"" + args[0] + "\"";
  args[2] = "\"" + args[2] + "\"";
  args[3] = "\"" + args[3] + "\"";
#endif
  std::vector<char*> argv;
  argv.reserve(args.size() + 1);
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

// Run a session with this config path ("-" for none) which earns these ids, and return its drain().
std::string session(const fs::path& profile, const std::string& ids) {
  const auto out_file =
      g_results_dir / ("session_" + std::to_string(g_session_seq.fetch_add(1)) + ".txt");
  // Start the child directly. Scratch paths may contain shell metacharacters.
  std::vector<std::string> args{g_exe, "--session", profile.string(), out_file.string()};
  std::istringstream input(ids);
  for (std::string id; input >> id;) {
    args.push_back(id);
  }
  const int rc = run_child(std::move(args));
  if (rc != 0) {
    return "<exit:" + std::to_string(rc) + ">";
  }
  return fs::is_regular_file(out_file) ? read_file(out_file) : "<missing result>";
}

int session_main(int argc, char** argv) {
  const std::string profile = argv[2];
  if (profile != "-") {
    file_util::override_user_config_dir(profile, true);
  }

  // "pop" samples the queue between unlocks. Zero records an empty queue.
  std::ostringstream result;
  for (int i = 4; i < argc; i++) {
    if (std::string(argv[i]) == "pop") {
      const auto next = trophies::next_notification();
      result << (next ? static_cast<int>(*next) : 0) << ' ';
    } else {
      trophies::earn(static_cast<int>(std::strtoll(argv[i], nullptr, 10)));
    }
  }
  auto pending = drain();
  auto text = result.str();
  if (pending.empty() && !text.empty()) {
    text.pop_back();
  }
  return write_file(argv[3], text + pending) ? 0 : 3;
}

void test_invalid_id_boundaries(const fs::path& root) {
  const auto invalid_only = root / "invalid boundaries";

  // Nothing earned or only out-of-range IDs (0, negatives, Count=11, shift boundaries 32/64,
  // INT_MIN/INT_MAX): no notifications and no profile directory created.
  CHECK_EQ(session(invalid_only, ""), "");
  CHECK_EQ(session(invalid_only, "0 -1 -10 " + std::to_string(kCount) + " " +
                                     std::to_string(kCount + 1) +
                                     " 31 32 33 63 64 65 100 2147483647 -2147483648"),
           "");
  CHECK_EQ(fs::exists(invalid_only), false);

  // Mix valid boundaries (FIRST_ID=1, previously-invalid 4, LAST_ID=10) with adjacent invalid IDs.
  const auto mixed = root / "boundary mix";
  CHECK_EQ(
      session(mixed, "0 -1 " + std::to_string(kCount) + " 10 64 4 1 63 65 2147483647 -2147483648"),
      "1 4 10");
  const auto dir = trophy_dir(mixed);
  CHECK_EQ(file_count(dir), 3);
  CHECK_EQ(read_file(trophy_file(dir, 1)), expected_trophy_content(1));
  CHECK_EQ(read_file(trophy_file(dir, 4)), expected_trophy_content(4));
  CHECK_EQ(read_file(trophy_file(dir, 10)), expected_trophy_content(10));
  CHECK_EQ(fs::exists(trophy_file(dir, 0)), false);
  CHECK_EQ(fs::exists(trophy_file(dir, kCount)), false);
  CHECK_EQ(fs::exists(trophy_file(dir, 64)), false);
}

void test_sessions_and_editions(const fs::path& root) {
  const auto a = root / "edition a";
  const auto b = root / "edition b";

  // Repeats in a session notify once.
  CHECK_EQ(session(a, "1 1 1"), "1");
  CHECK_EQ(read_file(trophy_file(trophy_dir(a), 1)), expected_trophy_content(1));

  // Restart / another save slot: old ID is silent, new ones still work.
  CHECK_EQ(session(a, "1"), "");
  CHECK_EQ(session(a, "3 1 2 3"), "2 3");
  CHECK_EQ(session(a, "1 2 3"), "");
  CHECK_EQ(file_count(trophy_dir(a)), 3);

  // New IDs 4..10 across slots/restarts with duplicates and out-of-order triggers.
  CHECK_EQ(session(a, "6 4 1 5 4 6 2"), "4 5 6");
  CHECK_EQ(session(a, "4 5 6"), "");
  CHECK_EQ(session(a, "10 7 9 8 10 7 4 3"), "7 8 9 10");
  CHECK_EQ(session(a, "1 2 3 4 5 6 7 8 9 10"), "");
  CHECK_EQ(file_count(trophy_dir(a)), kLastId);
  for (int id = kFirstId; id <= kLastId; id++) {
    CHECK_EQ(read_file(trophy_file(trophy_dir(a), id)), expected_trophy_content(id));
  }

  // Editions are independent across both original and new IDs.
  CHECK_EQ(session(b, "1 2 3"), "1 2 3");
  CHECK_EQ(session(b, "1 2 3"), "");
  CHECK_EQ(session(b, "10 9 8 7 6 5 4"), "4 5 6 7 8 9 10");
  CHECK_EQ(session(b, "1 2 3 4 5 6 7 8 9 10"), "");
  CHECK_EQ(file_count(trophy_dir(b)), kLastId);

  // No --config-path: default location (a fake one, set in main) works for original and new IDs.
  CHECK_EQ(session("-", "2"), "2");
  CHECK_EQ(session("-", "2"), "");
  CHECK_EQ(session("-", "10 10"), "10");
  CHECK_EQ(session("-", "2 10"), "");
  const auto default_dir = file_util::get_user_config_dir() / "jak1" / "trophies";
  CHECK_EQ(file_count(default_dir), 2);
  CHECK_EQ(read_file(trophy_file(default_dir, 2)), expected_trophy_content(2));
  CHECK_EQ(read_file(trophy_file(default_dir, 10)), expected_trophy_content(10));
}

void test_simultaneous_notifications(const fs::path& root) {
  // All 10 IDs earned simultaneously in reverse order drain in ascending ID order.
  const auto all_rev = root / "simultaneous all";
  CHECK_EQ(session(all_rev, "10 9 8 7 6 5 4 3 2 1"), "1 2 3 4 5 6 7 8 9 10");
  CHECK_EQ(session(all_rev, "1 2 3 4 5 6 7 8 9 10"), "");
  CHECK_EQ(file_count(trophy_dir(all_rev)), kLastId);

  // Gameplay-like simultaneous unlocks (e.g. 112th Scout Fly + 101st Power Cell, or orb batch).
  const auto combos = root / "simultaneous combos";
  CHECK_EQ(session(combos, "8 6 5 4"), "4 5 6 8");
  CHECK_EQ(session(combos, "10 6 9 2"), "2 9 10");
  CHECK_EQ(session(combos, "1 2 3 4 5 6 7 8 9 10"), "1 3 7");
  CHECK_EQ(file_count(trophy_dir(combos)), kLastId);

  // Interleaved earn() and single next_notification() pops preserve ascending ID priority.
  const auto interleave = root / "simultaneous interleave";
  CHECK_EQ(session(interleave, "pop 10 4 pop 0 -1 10 4 2 7 pop pop pop pop 2 4 7 10 pop"),
           "0 4 2 7 10 0 0");
  const auto dir = trophy_dir(interleave);
  CHECK_EQ(file_count(dir), 4);
  for (int id : {2, 4, 7, 10}) {
    CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
  }
}

void test_existing_files_untouched(const fs::path& root) {
  // Pre-existing empty, binary-corrupt, directory-collision, and future files stay untouched.
  const auto profile = root / "existing";
  const auto dir = trophy_dir(profile);
  const std::string junk("\0\xffjunk", 6);
  write_file(trophy_file(dir, 1), "");  // interrupted write
  write_file(trophy_file(dir, 2), junk);
  fs::create_directories(trophy_file(dir, 3));
  write_file(trophy_file(dir, 4), "");  // interrupted write on new ID
  write_file(trophy_file(dir, 7), junk);
  fs::create_directories(trophy_file(dir, 10));
  write_file(trophy_file(dir, 11), "from boundary version");
  write_file(trophy_file(dir, 99), "from a newer version");

  CHECK_EQ(session(profile, "1 2 3"), "");
  CHECK_EQ(session(profile, "1 2 3 4 5 6 7 8 9 10"), "5 6 8 9");
  CHECK_EQ(session(profile, "1 2 3 4 5 6 7 8 9 10"), "");

  CHECK_EQ(read_file(trophy_file(dir, 1)), std::string());
  CHECK_EQ(read_file(trophy_file(dir, 2)), junk);
  CHECK_EQ(fs::is_directory(trophy_file(dir, 3)), true);
  CHECK_EQ(read_file(trophy_file(dir, 4)), std::string());
  CHECK_EQ(read_file(trophy_file(dir, 7)), junk);
  CHECK_EQ(fs::is_directory(trophy_file(dir, 10)), true);
  CHECK_EQ(read_file(trophy_file(dir, 11)), std::string("from boundary version"));
  CHECK_EQ(read_file(trophy_file(dir, 99)), std::string("from a newer version"));
  for (int id : {5, 6, 8, 9}) {
    CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
  }
  CHECK_EQ(file_count(dir), 12);

  // Existing save profile upgraded from the 3-trophy prototype (1..3 already on disk).
  const auto upgrade = root / "existing upgrade";
  const auto upgrade_dir = trophy_dir(upgrade);
  const auto sibling_save = upgrade / "OpenGOAL" / "jak1" / "saves" / "slot0.sav";
  write_file(sibling_save, "existing save data");
  for (int id : {1, 2, 3}) {
    write_file(trophy_file(upgrade_dir, id), expected_trophy_content(id));
  }

  CHECK_EQ(session(upgrade, "1 2 3 4 5 6 7 8 9 10"), "4 5 6 7 8 9 10");
  CHECK_EQ(session(upgrade, "1 2 3 4 5 6 7 8 9 10"), "");
  CHECK_EQ(file_count(upgrade_dir), kLastId);
  for (int id = kFirstId; id <= kLastId; id++) {
    CHECK_EQ(read_file(trophy_file(upgrade_dir, id)), expected_trophy_content(id));
  }
  CHECK_EQ(read_file(sibling_save), std::string("existing save data"));
}

void test_concurrent_processes(const fs::path& root) {
  // Eight concurrent processes racing on a single trophy notify exactly once.
  {
    std::atomic<int> notified{0};
    std::atomic<int> unexpected{0};
    std::vector<std::thread> threads;
    for (int i = 0; i < 8; i++) {
      threads.emplace_back([&] {
        const auto out = session(root / "processes", "1");
        if (out == "1") {
          notified++;
        } else if (!out.empty()) {
          unexpected++;
        }
      });
    }
    for (auto& thread : threads) {
      thread.join();
    }
    CHECK_EQ(unexpected.load(), 0);
    CHECK_EQ(notified.load(), 1);
  }

  // Eight concurrent processes racing across all 10 trophies in opposing orders: each ID notifies
  // exactly once across all processes combined.
  {
    const auto profile = root / "processes all";
    std::atomic<int> counts[kCount] = {};
    std::atomic<int> unexpected{0};
    std::vector<std::thread> threads;
    for (int i = 0; i < 8; i++) {
      const std::string ids = (i % 2 == 0) ? "1 2 3 4 5 6 7 8 9 10" : "10 9 8 7 6 5 4 3 2 1";
      threads.emplace_back([&, ids] {
        const auto out = session(profile, ids);
        if (!out.empty() && out.front() == '<') {
          unexpected++;
          return;
        }
        std::istringstream in(out);
        for (int id; in >> id;) {
          if (id >= 0 && id < kCount) {
            counts[id]++;
          } else {
            unexpected++;
          }
        }
      });
    }
    for (auto& thread : threads) {
      thread.join();
    }
    CHECK_EQ(unexpected.load(), 0);
    CHECK_EQ(counts[0].load(), 0);
    for (int id = kFirstId; id <= kLastId; id++) {
      CHECK_EQ(counts[id].load(), 1);
    }
    const auto dir = trophy_dir(profile);
    CHECK_EQ(file_count(dir), kLastId);
    for (int id = kFirstId; id <= kLastId; id++) {
      CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
    }
  }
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
  trophies::earn(kLastId);
  trophies::earn(kLastId);
  trophies::earn(0);
  trophies::earn(kCount);
  CHECK_EQ(drain(), "1 10");
  CHECK_EQ(read_file(profile), std::string("blocker"));

  // Once saving works again they are stored without notifying twice.
  fs::rename(profile, root / "blocked-moved");
  trophies::earn(1);
  trophies::earn(kLastId);
  CHECK_EQ(drain(), "");
  CHECK_EQ(read_file(trophy_file(trophy_dir(profile), 1)), expected_trophy_content(1));
  CHECK_EQ(read_file(trophy_file(trophy_dir(profile), kLastId)), expected_trophy_content(kLastId));

  // Threads earning all valid and boundary invalid IDs while consumers poll: each remaining valid
  // notification arrives exactly once.
  std::atomic<bool> done{false};
  std::atomic<int> counts[kCount] = {};
  std::atomic<int> out_of_range{0};
  auto poll = [&] {
    while (auto id = trophies::next_notification()) {
      const int idx = static_cast<int>(*id);
      if (idx >= 0 && idx < kCount) {
        counts[idx]++;
      } else {
        out_of_range++;
      }
    }
  };
  std::vector<std::thread> consumers;
  for (int i = 0; i < 2; i++) {
    consumers.emplace_back([&] {
      while (!done) {
        poll();
      }
      poll();
    });
  }
  std::vector<std::thread> producers;
  for (int i = 0; i < 8; i++) {
    producers.emplace_back([] {
      for (int n = 0; n < 2000; n++) {
        trophies::earn(n % (kCount + 4) - 2);  // -2..12
        if (n % 64 == 0) {
          trophies::earn(63);
          trophies::earn(64);
          trophies::earn(std::numeric_limits<int>::max());
          trophies::earn(std::numeric_limits<int>::min());
        }
      }
    });
  }
  for (auto& thread : producers) {
    thread.join();
  }
  done = true;
  for (auto& thread : consumers) {
    thread.join();
  }
  poll();

  CHECK_EQ(out_of_range.load(), 0);
  CHECK_EQ(counts[0].load(), 0);
  CHECK_EQ(counts[1].load(), 0);
  for (int id = 2; id < kLastId; id++) {
    CHECK_EQ(counts[id].load(), 1);
  }
  CHECK_EQ(counts[kLastId].load(), 0);
  CHECK_EQ(file_count(trophy_dir(profile)), kLastId);
  for (int id = kFirstId; id <= kLastId; id++) {
    CHECK_EQ(read_file(trophy_file(trophy_dir(profile), id)), expected_trophy_content(id));
  }
}
}  // namespace

int main(int argc, char** argv) {
  if (argc >= 4 && std::string(argv[1]) == "--session") {
    return session_main(argc, argv);
  }
  if (argc != 2 || fs::exists(argv[1])) {
    printf("usage: %s <scratch directory that does not exist yet>\n", argv[0]);
    return 2;
  }

  g_exe = fs::absolute(argv[0]).string();
  const auto root = fs::absolute(argv[1]);
  g_results_dir = root / "_results";
  fs::create_directories(g_results_dir);

  // Keep the real user profile out of reach, including for child sessions.
  const auto fake_home = (root / "default home").string();
  for (const char* name : {"APPDATA", "XDG_CONFIG_HOME", "HOME", "USERPROFILE"}) {
    set_env(name, fake_home);
  }

  test_invalid_id_boundaries(root);
  test_sessions_and_editions(root);
  test_simultaneous_notifications(root);
  test_existing_files_untouched(root);
  test_concurrent_processes(root);
  test_in_process(root);

  printf("%d checks, %d failures\n", g_checks, g_failures);
  return g_failures ? 1 : 0;
}
