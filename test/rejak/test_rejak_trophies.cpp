/*!
 * @file test_rejak_trophies.cpp
 * Standalone test for game/external/rejak_trophies.cpp. Has its own main().
 *
 * Usage: rejak-trophy-test <new scratch directory> [--jak3]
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

#include "game/external/rejak_debug.h"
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
static_assert(static_cast<int>(trophies::Id::BattleHardened) == 38);
static_assert(static_cast<int>(trophies::Id::TopOfTheHeap) == 39);
static_assert(static_cast<int>(trophies::Id::Count) == 40);

constexpr int kFirstId = static_cast<int>(trophies::Id::OpenSezMe);
constexpr int kLastEarnableId = static_cast<int>(trophies::Id::BattleHardened);
constexpr int kPlatinumId = static_cast<int>(trophies::Id::TopOfTheHeap);
constexpr int kCount = static_cast<int>(trophies::Id::Count);
constexpr int kLastId = kCount - 1;

static_assert(kFirstId == 1);
static_assert(kLastEarnableId == 38);
static_assert(kPlatinumId == 39);
static_assert(kLastId == kPlatinumId);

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

std::string id_range(int from, int to) {
  std::ostringstream out;
  const int step = (from <= to) ? 1 : -1;
  bool first = true;
  for (int id = from;; id += step) {
    if (!first) {
      out << ' ';
    }
    first = false;
    out << id;
    if (id == to) {
      break;
    }
  }
  return out.str();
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

void write_ordinary_markers(const fs::path& dir, int from, int to) {
  for (int id = from; id <= to; id++) {
    write_file(trophy_file(dir, id), expected_trophy_content(id));
  }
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

// Run a session with this config path ("-" for none) which executes these commands, and return its
// output. Commands: integer trophy IDs, "pop" (single next_notification, 0 if empty), "drain"
// (drain all pending now), "mark" (emit "|"), "unblock" (rename profile blocker aside).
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

  std::ostringstream result;
  for (int i = 4; i < argc; i++) {
    const std::string cmd = argv[i];
    if (cmd == "pop") {
      const auto next = trophies::next_notification();
      result << (next ? static_cast<int>(*next) : 0) << ' ';
    } else if (cmd == "drain") {
      const auto chunk = drain();
      if (!chunk.empty()) {
        result << chunk << ' ';
      }
    } else if (cmd == "jak3") {
      trophies::select_game(GameVersion::Jak3);
    } else if (cmd == "debug3") {
      if (!rejak::debug::start_session("wasstada-jump-training", fs::path(profile).parent_path(),
                                       profile, GameVersion::Jak3)) {
        return 5;
      }
    } else if (cmd == "debug") {
      if (!rejak::debug::start_session("swamp-dock1", fs::path(profile).parent_path(), profile)) {
        return 5;
      }
    } else if (cmd == "recover") {
      trophies::recover_platinum();
    } else if (cmd == "mark") {
      result << "| ";
    } else if (cmd == "unblock") {
      std::error_code ec;
      fs::rename(fs::path(profile), fs::path(profile + "-moved"), ec);
      if (ec) {
        return 4;
      }
    } else {
      trophies::earn(static_cast<int>(std::strtoll(cmd.c_str(), nullptr, 10)));
    }
  }
  auto pending = drain();
  auto text = result.str();
  if (pending.empty() && !text.empty()) {
    text.pop_back();
  }
  return write_file(argv[3], text + pending) ? 0 : 3;
}

void test_jak3(const fs::path& root) {
  static_assert(trophies::JAK3_PLATINUM == 47);
  const auto profile = root / ".rejak-jak3-player";
  const auto debug = root / ".rejak-jak3-debug";
  const auto dir = profile / "OpenGOAL" / "jak3" / "trophies";
  CHECK_EQ(session(debug, "jak3 debug3 1 41 44 recover"), "");
  CHECK_EQ(file_count(debug), 0);
  CHECK_EQ(session(profile, "jak3 -1 0 47 48 1 1 41 44"), "1 41 44");
  CHECK_EQ(session(profile, "jak3 1 41 44 recover"), "");
  CHECK_EQ(file_count(dir), 3);
  CHECK_EQ(fs::exists(trophy_dir(profile)), false);
  CHECK_EQ(fs::exists(profile / "OpenGOAL" / "jak2"), false);
  write_ordinary_markers(dir, 2, 40);
  write_ordinary_markers(dir, 42, 43);
  CHECK_EQ(session(profile, "jak3 45 recover"), "45");
  CHECK_EQ(fs::exists(trophy_file(dir, 47)), false);
  CHECK_EQ(session(profile, "jak3 46 46 recover"), "46 47");
  CHECK_EQ(session(profile, "jak3 46 recover"), "");
  CHECK_EQ(file_count(dir), 47);
  for (int id = 1; id <= 47; ++id) {
    CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
  }

  const auto recovered = root / "recovery" / ".rejak-jak3-player";
  write_ordinary_markers(recovered / "OpenGOAL" / "jak3" / "trophies", 1, 46);
  CHECK_EQ(session(recovered, "jak3 recover recover"), "47");
  CHECK_EQ(session(recovered, "jak3 recover"), "");
}

void test_debug_session(const fs::path& root) {
  const auto profile = root / ".rejak-debug";
  const auto dir = trophy_dir(profile);
  CHECK_EQ(rejak::debug::start_session("swamp-dock1", root, root / ".rejak-player"), false);
  CHECK_EQ(rejak::debug::start_session("swamp-dock1", root, root / ".rejak-reimagined"), false);
  CHECK_EQ(rejak::debug::start_session("", root, profile), false);
  CHECK_EQ(rejak::debug::start_session("../bad", root, profile), false);
  CHECK_EQ(rejak::debug::start_session(std::string(64, 'a'), root, profile), false);
  CHECK_EQ(rejak::debug::checkpoint().empty(), true);

  const auto linked_root = root / "linked profile";
  const auto linked_profile = linked_root / ".rejak-debug";
  const auto original = linked_root / ".rejak-player" / "save.bin";
  const auto linked_save = linked_profile / "OpenGOAL" / "jak1" / "saves" / "save.bin";
  CHECK_EQ(write_file(original, "protected"), true);
  fs::create_directories(linked_save.parent_path());
  fs::create_hard_link(original, linked_save);
  CHECK_EQ(rejak::debug::start_session("beach-start", linked_root, linked_profile), false);
  CHECK_EQ(read_file(original), "protected");
  CHECK_EQ(rejak::debug::checkpoint().empty(), true);

  // No markers or notifications, including an interrupted Platinum recovery.
  CHECK_EQ(session(profile, "debug " + id_range(1, 38) + " recover pop"), "0");
  CHECK_EQ(fs::exists(dir), false);
  write_ordinary_markers(dir, 1, 38);
  CHECK_EQ(session(profile, "debug recover 1 38 pop"), "0");
  CHECK_EQ(fs::exists(trophy_file(dir, kPlatinumId)), false);
  CHECK_EQ(file_count(dir), 38);
  CHECK_EQ(session(root / "retail after debug", "1 2"), "1 2");
}

void test_invalid_id_boundaries(const fs::path& root) {
  const auto invalid_only = root / "invalid boundaries";

  // Nothing earned, direct Platinum (39), or out-of-range IDs (0, negatives, Count=40, shift
  // boundaries 63/64/65, INT_MIN/INT_MAX): no notifications and no profile directory created.
  CHECK_EQ(session(invalid_only, ""), "");
  CHECK_EQ(session(invalid_only, std::to_string(kPlatinumId)), "");
  CHECK_EQ(session(invalid_only, "0 -1 -10 " + std::to_string(kPlatinumId) + " " +
                                     std::to_string(kCount) + " " + std::to_string(kCount + 1) +
                                     " 63 64 65 100 2147483647 -2147483648"),
           "");
  CHECK_EQ(fs::exists(invalid_only), false);

  // Mix valid boundaries (1, 10, 11, 32-bit shift boundary 31/32/33, last earnable 38) with
  // adjacent invalid IDs including direct Platinum (39) and Count (40).
  const auto mixed = root / "boundary mix";
  CHECK_EQ(session(mixed, "0 -1 " + std::to_string(kPlatinumId) + " " + std::to_string(kCount) +
                              " 38 64 33 11 31 1 32 10 63 65 2147483647 -2147483648"),
           "1 10 11 31 32 33 38");
  const auto dir = trophy_dir(mixed);
  CHECK_EQ(file_count(dir), 7);
  for (int id : {1, 10, 11, 31, 32, 33, 38}) {
    CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
  }
  CHECK_EQ(fs::exists(trophy_file(dir, 0)), false);
  CHECK_EQ(fs::exists(trophy_file(dir, kPlatinumId)), false);
  CHECK_EQ(fs::exists(trophy_file(dir, kCount)), false);
  CHECK_EQ(fs::exists(trophy_file(dir, 64)), false);

  // Direct earn(39) while 37 ordinary trophies are earned is still ignored and does not prevent
  // Platinum from auto-unlocking once the 38th ordinary trophy is earned.
  const auto direct_plat = root / "direct platinum";
  const auto direct_dir = trophy_dir(direct_plat);
  CHECK_EQ(session(direct_plat, id_range(1, 37) + " 39 39"), id_range(1, 37));
  CHECK_EQ(session(direct_plat, "39"), "");
  CHECK_EQ(file_count(direct_dir), 37);
  CHECK_EQ(fs::exists(trophy_file(direct_dir, kPlatinumId)), false);
  CHECK_EQ(session(direct_plat, "39 38 39"), "38 39");
  CHECK_EQ(session(direct_plat, "39 38"), "");
  CHECK_EQ(file_count(direct_dir), kLastId);
  CHECK_EQ(read_file(trophy_file(direct_dir, kPlatinumId)), expected_trophy_content(kPlatinumId));
}

void test_sessions_and_editions(const fs::path& root) {
  const auto a = root / "edition a";
  const auto b = root / "edition b";
  const auto c = root / "edition c";
  const auto d = root / "edition d";

  // Repeats in a session notify once (original and new mission IDs).
  CHECK_EQ(session(a, "1 1 1"), "1");
  CHECK_EQ(read_file(trophy_file(trophy_dir(a), 1)), expected_trophy_content(1));
  CHECK_EQ(session(a, "1"), "");

  // Spread all 38 ordinary trophies across multiple sessions with duplicates and out-of-order IDs.
  // Platinum must not unlock until the 38th distinct ordinary marker is in place.
  CHECK_EQ(session(a, "3 1 2 3"), "2 3");
  CHECK_EQ(session(a, "10 4 6 5 9 7 8 4 10 1"), "4 5 6 7 8 9 10");
  CHECK_EQ(session(a, id_range(25, 11) + " 11 25 1 10"), id_range(11, 25));
  CHECK_EQ(session(a, id_range(37, 26) + " 32 37 26"), id_range(26, 37));
  CHECK_EQ(file_count(trophy_dir(a)), 37);
  CHECK_EQ(fs::exists(trophy_file(trophy_dir(a), kPlatinumId)), false);

  // Earning the 38th ordinary trophy in a new session auto-unlocks Platinum after it.
  CHECK_EQ(session(a, "38 38"), "38 39");
  CHECK_EQ(session(a, id_range(1, kPlatinumId)), "");
  CHECK_EQ(file_count(trophy_dir(a)), kLastId);
  for (int id = kFirstId; id <= kLastId; id++) {
    CHECK_EQ(read_file(trophy_file(trophy_dir(a), id)), expected_trophy_content(id));
  }

  // Editions are independent: Edition A's 39 trophies do not affect Edition B.
  // Completing Edition B with ID 1 as the final missing trophy also auto-unlocks Platinum.
  CHECK_EQ(session(b, "38 38"), "38");
  CHECK_EQ(fs::exists(trophy_file(trophy_dir(b), kPlatinumId)), false);
  CHECK_EQ(session(b, id_range(37, 2)), id_range(2, 37));
  CHECK_EQ(file_count(trophy_dir(b)), 37);
  CHECK_EQ(fs::exists(trophy_file(trophy_dir(b), kPlatinumId)), false);
  CHECK_EQ(session(b, "1 1"), "1 39");
  CHECK_EQ(session(b, id_range(1, kPlatinumId)), "");
  CHECK_EQ(file_count(trophy_dir(b)), kLastId);
  for (int id = kFirstId; id <= kLastId; id++) {
    CHECK_EQ(read_file(trophy_file(trophy_dir(b), id)), expected_trophy_content(id));
  }

  // Complementary trophies split across two editions never combine to unlock Platinum in either.
  CHECK_EQ(session(c, id_range(1, 37)), id_range(1, 37));
  CHECK_EQ(session(d, "38"), "38");
  CHECK_EQ(fs::exists(trophy_file(trophy_dir(c), kPlatinumId)), false);
  CHECK_EQ(fs::exists(trophy_file(trophy_dir(d), kPlatinumId)), false);
  CHECK_EQ(file_count(trophy_dir(c)), 37);
  CHECK_EQ(file_count(trophy_dir(d)), 1);

  // No --config-path: default location (a fake one, set in main) works for original and new IDs.
  CHECK_EQ(session("-", "2"), "2");
  CHECK_EQ(session("-", "2"), "");
  CHECK_EQ(session("-", "38 11 32 39 10 10"), "10 11 32 38");
  CHECK_EQ(session("-", "2 10 11 32 38 39"), "");
  const auto default_dir = file_util::get_user_config_dir() / "jak1" / "trophies";
  CHECK_EQ(file_count(default_dir), 5);
  for (int id : {2, 10, 11, 32, 38}) {
    CHECK_EQ(read_file(trophy_file(default_dir, id)), expected_trophy_content(id));
  }
  CHECK_EQ(fs::exists(trophy_file(default_dir, kPlatinumId)), false);
}

void test_simultaneous_and_platinum_ordering(const fs::path& root) {
  // All 38 ordinary IDs earned simultaneously in reverse order drain as 1..38 followed by 39.
  const auto all_rev = root / "simultaneous all";
  CHECK_EQ(session(all_rev, id_range(kLastEarnableId, kFirstId)), id_range(kFirstId, kPlatinumId));
  CHECK_EQ(session(all_rev, id_range(kFirstId, kPlatinumId)), "");
  CHECK_EQ(file_count(trophy_dir(all_rev)), kLastId);
  for (int id = kFirstId; id <= kLastId; id++) {
    CHECK_EQ(read_file(trophy_file(trophy_dir(all_rev), id)), expected_trophy_content(id));
  }

  // Gameplay-like simultaneous unlocks across collectible milestones and mission trophies.
  const auto combos = root / "simultaneous combos";
  CHECK_EQ(session(combos, "38 8 6 11 5 4"), "4 5 6 8 11 38");
  CHECK_EQ(session(combos, "32 10 6 9 2"), "2 9 10 32");
  CHECK_EQ(session(combos, id_range(1, 38)),
           "1 3 7 " + id_range(12, 31) + " " + id_range(33, 37) + " 39");
  CHECK_EQ(file_count(trophy_dir(combos)), kLastId);

  // Interleaved earn() and single next_notification() pops preserve ascending ID priority across
  // both old and new IDs.
  const auto interleave = root / "simultaneous interleave";
  CHECK_EQ(session(interleave,
                   "pop 38 11 4 pop 0 -1 39 40 38 11 4 2 32 pop pop pop pop 2 4 11 32 38 pop"),
           "0 4 2 11 32 38 0");
  const auto dir = trophy_dir(interleave);
  CHECK_EQ(file_count(dir), 5);
  for (int id : {2, 4, 11, 32, 38}) {
    CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
  }

  // Last unlock is always queued before Platinum, regardless of which ID completes the set.
  {
    const auto last_38 = root / "order last 38";
    write_ordinary_markers(trophy_dir(last_38), 1, 37);
    CHECK_EQ(session(last_38, "38 pop pop pop"), "38 39 0");
    CHECK_EQ(file_count(trophy_dir(last_38)), kLastId);
  }
  {
    const auto last_1 = root / "order last 1";
    write_ordinary_markers(trophy_dir(last_1), 2, 38);
    CHECK_EQ(session(last_1, "1 pop pop pop"), "1 39 0");
    CHECK_EQ(file_count(trophy_dir(last_1)), kLastId);
  }
  {
    const auto last_mid = root / "order last mid";
    write_ordinary_markers(trophy_dir(last_mid), 1, 19);
    write_ordinary_markers(trophy_dir(last_mid), 21, 38);
    CHECK_EQ(session(last_mid, "20 pop pop pop"), "20 39 0");
    CHECK_EQ(file_count(trophy_dir(last_mid)), kLastId);
  }
  {
    // Two remaining IDs unlocked one at a time: first does not trigger Platinum, second queues
    // before Platinum.
    const auto last_two = root / "order last two";
    write_ordinary_markers(trophy_dir(last_two), 1, 10);
    write_ordinary_markers(trophy_dir(last_two), 12, 37);
    CHECK_EQ(session(last_two, "38 pop pop 11 pop pop pop"), "38 0 11 39 0");
    CHECK_EQ(file_count(trophy_dir(last_two)), kLastId);
  }
}

void test_existing_files_and_old_profiles(const fs::path& root) {
  // Pre-existing empty, truncated, binary-corrupt, directory-collision, and future files stay
  // untouched.
  const auto profile = root / "existing";
  const auto dir = trophy_dir(profile);
  const std::string junk("\0\xffjunk", 6);
  const std::string truncated = "rejak-trophy 1";  // partial write without id/newline
  write_file(trophy_file(dir, 1), "");             // interrupted write
  write_file(trophy_file(dir, 2), junk);
  fs::create_directories(trophy_file(dir, 3));
  write_file(trophy_file(dir, 4), "");  // interrupted write on collectible ID
  write_file(trophy_file(dir, 7), junk);
  fs::create_directories(trophy_file(dir, 10));
  write_file(trophy_file(dir, 11), truncated);  // partial write on mission ID
  write_file(trophy_file(dir, 32), "");         // interrupted write at 32-bit boundary
  fs::create_directories(trophy_file(dir, 38));
  write_file(trophy_file(dir, 40), "from boundary version");
  write_file(trophy_file(dir, 99), "from a newer version");

  // Directory collisions are failed writes. Notify once per session and keep them retryable.
  CHECK_EQ(session(profile, "1 2 3 4 7 10 11 32 38 3 10 38"), "3 10 38");
  CHECK_EQ(session(profile, "1 2 3 4 5 6 7 8 9 10 11 12 32 37 38"), "3 5 6 8 9 10 12 37 38");
  CHECK_EQ(session(profile, "1 2 3 4 5 6 7 8 9 10 11 12 32 37 38"), "3 10 38");

  CHECK_EQ(read_file(trophy_file(dir, 1)), std::string());
  CHECK_EQ(read_file(trophy_file(dir, 2)), junk);
  CHECK_EQ(fs::is_directory(trophy_file(dir, 3)), true);
  CHECK_EQ(read_file(trophy_file(dir, 4)), std::string());
  CHECK_EQ(read_file(trophy_file(dir, 7)), junk);
  CHECK_EQ(fs::is_directory(trophy_file(dir, 10)), true);
  CHECK_EQ(read_file(trophy_file(dir, 11)), truncated);
  CHECK_EQ(read_file(trophy_file(dir, 32)), std::string());
  CHECK_EQ(fs::is_directory(trophy_file(dir, 38)), true);
  CHECK_EQ(read_file(trophy_file(dir, 40)), std::string("from boundary version"));
  CHECK_EQ(read_file(trophy_file(dir, 99)), std::string("from a newer version"));
  for (int id : {5, 6, 8, 9, 12, 37}) {
    CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
  }
  CHECK_EQ(fs::exists(trophy_file(dir, kPlatinumId)), false);
  CHECK_EQ(file_count(dir), 17);

  // A directory with a marker name must not count as a Platinum prerequisite.
  {
    const auto profile = root / "blocked ordinary";
    const auto dir = trophy_dir(profile);
    write_ordinary_markers(dir, 1, 36);
    fs::create_directories(trophy_file(dir, 37));
    CHECK_EQ(session(profile, "37 38 recover"), "37 38");
    CHECK_EQ(fs::exists(trophy_file(dir, kPlatinumId)), false);
  }

  // Partial / interrupted ordinary marker files still count as unlocked for Platinum.
  {
    const auto partial = root / "partial markers platinum";
    const auto pdir = trophy_dir(partial);
    write_ordinary_markers(pdir, 1, 37);
    write_file(trophy_file(pdir, 1), "");
    write_file(trophy_file(pdir, 11), truncated);
    write_file(trophy_file(pdir, 32), junk);

    CHECK_EQ(session(partial, "1 11 32"), "");
    CHECK_EQ(session(partial, "38"), "38 39");
    CHECK_EQ(session(partial, id_range(1, kPlatinumId)), "");
    CHECK_EQ(read_file(trophy_file(pdir, 1)), std::string());
    CHECK_EQ(read_file(trophy_file(pdir, 11)), truncated);
    CHECK_EQ(read_file(trophy_file(pdir, 32)), junk);
    CHECK_EQ(read_file(trophy_file(pdir, 38)), expected_trophy_content(38));
    CHECK_EQ(read_file(trophy_file(pdir, kPlatinumId)), expected_trophy_content(kPlatinumId));
    CHECK_EQ(file_count(pdir), kLastId);
  }

  // An empty marker is valid. A directory collision stays untouched but cannot save Platinum.
  {
    const auto existing_plat_file = root / "existing platinum partial";
    const auto epdir = trophy_dir(existing_plat_file);
    write_ordinary_markers(epdir, 1, 37);
    write_file(trophy_file(epdir, kPlatinumId), "");
    CHECK_EQ(session(existing_plat_file, "38"), "38");
    CHECK_EQ(read_file(trophy_file(epdir, kPlatinumId)), std::string());
    CHECK_EQ(read_file(trophy_file(epdir, 38)), expected_trophy_content(38));
    CHECK_EQ(file_count(epdir), kLastId);
  }
  {
    const auto existing_plat_dir = root / "existing platinum dir";
    const auto epdir = trophy_dir(existing_plat_dir);
    write_ordinary_markers(epdir, 1, 37);
    fs::create_directories(trophy_file(epdir, kPlatinumId));
    CHECK_EQ(session(existing_plat_dir, "38 38"), "38 39");
    CHECK_EQ(fs::is_directory(trophy_file(epdir, kPlatinumId)), true);
    CHECK_EQ(session(existing_plat_dir, "recover"), "");
    fs::rename(trophy_file(epdir, kPlatinumId), existing_plat_dir / "blocked-marker");
    CHECK_EQ(session(existing_plat_dir, "recover recover"), "39");
    CHECK_EQ(session(existing_plat_dir, "recover"), "");
    CHECK_EQ(read_file(trophy_file(epdir, 38)), expected_trophy_content(38));
    CHECK_EQ(file_count(epdir), kLastId);
  }

  // Profile with all 38 ordinary markers on disk (no 39.trophy): an idle session or direct
  // earn(39) does not touch disk or notify.
  {
    const auto all_38_only = root / "existing all 38 no plat";
    const auto adir = trophy_dir(all_38_only);
    write_ordinary_markers(adir, kFirstId, kLastEarnableId);
    CHECK_EQ(session(all_38_only, ""), "");
    CHECK_EQ(session(all_38_only, "39 39"), "");
    CHECK_EQ(fs::exists(trophy_file(adir, kPlatinumId)), false);
    CHECK_EQ(file_count(adir), kLastEarnableId);
    CHECK_EQ(session(all_38_only, "recover"), "39");
    CHECK_EQ(read_file(trophy_file(adir, kPlatinumId)), expected_trophy_content(kPlatinumId));
    CHECK_EQ(session(all_38_only, "recover"), "");
    const auto fresh = root / "fresh at startup";
    CHECK_EQ(session(fresh, "recover"), "");
    CHECK_EQ(fs::exists(trophy_dir(fresh)), false);
  }

  // Old 3-trophy prototype profile (1..3 on disk + sibling save).
  {
    const auto upgrade3 = root / "existing upgrade 3";
    const auto udir = trophy_dir(upgrade3);
    const auto sibling_save = upgrade3 / "OpenGOAL" / "jak1" / "saves" / "slot0.sav";
    write_file(sibling_save, "existing 3-trophy save data");
    write_ordinary_markers(udir, 1, 3);

    CHECK_EQ(session(upgrade3, id_range(1, 10)), id_range(4, 10));
    CHECK_EQ(session(upgrade3, id_range(1, 37)), id_range(11, 37));
    CHECK_EQ(fs::exists(trophy_file(udir, kPlatinumId)), false);
    CHECK_EQ(session(upgrade3, "38"), "38 39");
    CHECK_EQ(session(upgrade3, id_range(1, kPlatinumId)), "");
    CHECK_EQ(file_count(udir), kLastId);
    for (int id = kFirstId; id <= kLastId; id++) {
      CHECK_EQ(read_file(trophy_file(udir, id)), expected_trophy_content(id));
    }
    CHECK_EQ(read_file(sibling_save), std::string("existing 3-trophy save data"));
  }

  // Old 10-trophy profile (1..10 on disk + sibling save).
  {
    const auto upgrade10 = root / "existing upgrade 10";
    const auto udir = trophy_dir(upgrade10);
    const auto sibling_save = upgrade10 / "OpenGOAL" / "jak1" / "saves" / "slot0.sav";
    write_file(sibling_save, "existing 10-trophy save data");
    write_ordinary_markers(udir, 1, 10);

    CHECK_EQ(session(upgrade10, id_range(1, 10)), "");
    CHECK_EQ(fs::exists(trophy_file(udir, kPlatinumId)), false);
    CHECK_EQ(session(upgrade10, id_range(1, 38)), id_range(11, kPlatinumId));
    CHECK_EQ(session(upgrade10, id_range(1, kPlatinumId)), "");
    CHECK_EQ(file_count(udir), kLastId);
    for (int id = kFirstId; id <= kLastId; id++) {
      CHECK_EQ(read_file(trophy_file(udir, id)), expected_trophy_content(id));
    }
    CHECK_EQ(read_file(sibling_save), std::string("existing 10-trophy save data"));
  }
}

void test_failed_writes(const fs::path& root) {
  // Regular file blocking the trophies directory itself: notifications fire once per session,
  // blocker stays untouched, and a later session after removing the blocker persists normally.
  {
    const auto profile = root / "blocked trophies dir";
    const auto blocker = trophy_dir(profile);
    write_file(blocker, "trophies-dir-blocker");

    CHECK_EQ(session(profile, "1 1 11 32 38 38 39"), "1 11 32 38");
    CHECK_EQ(read_file(blocker), std::string("trophies-dir-blocker"));

    fs::rename(blocker, root / "trophies-blocker-moved");
    CHECK_EQ(session(profile, id_range(1, 38)), id_range(1, kPlatinumId));
    CHECK_EQ(file_count(blocker), kLastId);
    for (int id = kFirstId; id <= kLastId; id++) {
      CHECK_EQ(read_file(trophy_file(blocker, id)), expected_trophy_content(id));
    }
  }

  // Blocked profile earning all 38 ordinary trophies, then unblocking in the same session and
  // retrying: ordinary IDs notify once before unblock and never duplicate after, Platinum notifies
  // exactly once overall (after 38), and all 39 marker files exist on disk after retry.
  {
    const auto profile = root / "blocked all then unblock";
    write_file(profile, "all-blocker");

    const auto out = session(profile, id_range(1, 38) + " drain mark unblock " + id_range(1, 38));
    CHECK_EQ(out, id_range(1, kLastEarnableId) + " | 39");
    CHECK_EQ(read_file(fs::path(profile.string() + "-moved")), std::string("all-blocker"));
    const auto dir = trophy_dir(profile);
    CHECK_EQ(file_count(dir), kLastId);
    for (int id = kFirstId; id <= kLastId; id++) {
      CHECK_EQ(read_file(trophy_file(dir, id)), expected_trophy_content(id));
    }
  }
}

void test_concurrent_processes(const fs::path& root) {
  // Eight concurrent processes racing on a single trophy notify exactly once.
  {
    std::atomic<int> notified{0};
    std::atomic<int> unexpected{0};
    std::vector<std::thread> threads;
    for (int i = 0; i < 8; i++) {
      threads.emplace_back([&] {
        const auto out = session(root / "processes single", "1");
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

  // Eight concurrent processes racing across all 38 ordinary trophies in opposing orders (plus
  // direct 39 attempts): each ID 1..38 and Platinum 39 notifies exactly once across all processes,
  // and Platinum is always last in whichever process receives it.
  {
    const auto profile = root / "processes all 39";
    std::atomic<int> counts[kCount] = {};
    std::atomic<int> unexpected{0};
    std::atomic<int> plat_order_errors{0};
    std::vector<std::thread> threads;
    const std::string asc = id_range(kFirstId, kLastEarnableId) + " 39";
    const std::string desc = "39 " + id_range(kLastEarnableId, kFirstId);
    for (int i = 0; i < 8; i++) {
      const std::string ids = (i % 2 == 0) ? asc : desc;
      threads.emplace_back([&, ids] {
        const auto out = session(profile, ids);
        if (!out.empty() && out.front() == '<') {
          unexpected++;
          return;
        }
        std::istringstream in(out);
        bool saw_plat = false;
        for (int id; in >> id;) {
          if (saw_plat) {
            plat_order_errors++;
          }
          if (id == kPlatinumId) {
            saw_plat = true;
          }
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
    CHECK_EQ(plat_order_errors.load(), 0);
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

  // Eight concurrent processes racing on the 38th trophy when 1..37 already exist on disk:
  // both 38 and Platinum 39 notify exactly once across all processes, and if delivered in the same
  // process, 38 precedes 39.
  {
    const auto profile = root / "processes final platinum";
    const auto dir = trophy_dir(profile);
    write_ordinary_markers(dir, 1, 37);

    std::atomic<int> counts[kCount] = {};
    std::atomic<int> unexpected{0};
    std::atomic<int> plat_order_errors{0};
    std::vector<std::thread> threads;
    for (int i = 0; i < 8; i++) {
      threads.emplace_back([&] {
        const auto out = session(profile, "38 39");
        if (!out.empty() && out.front() == '<') {
          unexpected++;
          return;
        }
        std::istringstream in(out);
        bool saw_plat = false;
        for (int id; in >> id;) {
          if (saw_plat) {
            plat_order_errors++;
          }
          if (id == kPlatinumId) {
            saw_plat = true;
          }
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
    CHECK_EQ(plat_order_errors.load(), 0);
    for (int id = 0; id <= 37; id++) {
      CHECK_EQ(counts[id].load(), 0);
    }
    CHECK_EQ(counts[38].load(), 1);
    CHECK_EQ(counts[kPlatinumId].load(), 1);
    CHECK_EQ(file_count(dir), kLastId);
    CHECK_EQ(read_file(trophy_file(dir, 38)), expected_trophy_content(38));
    CHECK_EQ(read_file(trophy_file(dir, kPlatinumId)), expected_trophy_content(kPlatinumId));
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
  trophies::earn(32);
  trophies::earn(32);
  trophies::earn(kLastEarnableId);
  trophies::earn(kLastEarnableId);
  trophies::earn(0);
  trophies::earn(kPlatinumId);
  trophies::earn(kCount);
  CHECK_EQ(drain(), "1 32 38");
  CHECK_EQ(read_file(profile), std::string("blocker"));

  // Once saving works again they are stored without notifying twice.
  fs::rename(profile, root / "blocked-moved");
  trophies::earn(1);
  trophies::earn(32);
  trophies::earn(kLastEarnableId);
  trophies::earn(kPlatinumId);
  CHECK_EQ(drain(), "");
  CHECK_EQ(read_file(trophy_file(trophy_dir(profile), 1)), expected_trophy_content(1));
  CHECK_EQ(read_file(trophy_file(trophy_dir(profile), 32)), expected_trophy_content(32));
  CHECK_EQ(read_file(trophy_file(trophy_dir(profile), kLastEarnableId)),
           expected_trophy_content(kLastEarnableId));
  CHECK_EQ(fs::exists(trophy_file(trophy_dir(profile), kPlatinumId)), false);

  // Threads earning all valid, direct-Platinum, and boundary invalid IDs while consumers poll:
  // each remaining ordinary trophy and auto-unlocked Platinum arrives exactly once.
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
      for (int n = 0; n < 4000; n++) {
        trophies::earn(n % (kCount + 4) - 2);  // -2..41 (includes 39 and 40)
        if (n % 64 == 0) {
          trophies::earn(kPlatinumId);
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
  CHECK_EQ(counts[32].load(), 0);
  CHECK_EQ(counts[kLastEarnableId].load(), 0);
  for (int id = 2; id < kLastEarnableId; id++) {
    if (id == 32) {
      continue;
    }
    CHECK_EQ(counts[id].load(), 1);
  }
  CHECK_EQ(counts[kPlatinumId].load(), 1);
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
  const bool jak3 = argc == 3 && std::string(argv[2]) == "--jak3";
  if ((!jak3 && argc != 2) || fs::exists(argv[1])) {
    printf("usage: %s <scratch directory that does not exist yet> [--jak3]\n", argv[0]);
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

  if (jak3) {
    test_jak3(root);
    printf("%d Jak 3 checks, %d failures\n", g_checks, g_failures);
    return g_failures ? 1 : 0;
  }
  test_debug_session(root);
  test_invalid_id_boundaries(root);
  test_sessions_and_editions(root);
  test_simultaneous_and_platinum_ordering(root);
  test_existing_files_and_old_profiles(root);
  test_failed_writes(root);
  test_concurrent_processes(root);
  test_in_process(root);

  printf("%d checks, %d failures\n", g_checks, g_failures);
  return g_failures ? 1 : 0;
}
