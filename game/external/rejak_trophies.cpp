#include "rejak_trophies.h"

#include <atomic>
#include <cstdio>
#include <mutex>
#include <string>
#include <system_error>

#include "common/log/log.h"
#include "common/util/FileUtil.h"

#include "game/external/rejak_debug.h"

namespace rejak::trophies {
namespace {

constexpr int FIRST_ID = static_cast<int>(Id::OpenSezMe);
constexpr int PLATINUM = static_cast<int>(Id::TopOfTheHeap);
constexpr int LAST_ID = static_cast<int>(Id::Count) - 1;
static_assert(PLATINUM == LAST_ID);
static_assert(LAST_ID < 64);

constexpr u64 id_bit(int id) {
  return u64{1} << id;
}

enum class SaveResult { Created, AlreadyExists, Failed };

std::mutex g_earn_mutex;
u64 g_earned = 0;  // earned this session or known from disk, guarded by g_earn_mutex
u64 g_saved = 0;   // known to be on disk, guarded by g_earn_mutex
std::atomic<u64> g_notifications{0};

fs::path trophy_dir() {
  // get_user_config_dir() ignores --config-path, so using it would share trophies between editions.
  return file_util::get_user_settings_dir(GameVersion::Jak1).parent_path() / "trophies";
}

/*!
 * The existence of the file is the unlock, and creating it exclusively is atomic. An interrupted
 * write therefore can't lose the trophy, and an existing file is never opened or modified.
 */
SaveResult save(int id) {
  const auto dir = trophy_dir();
  std::error_code ec;
  fs::create_directories(dir, ec);  // on failure, creating the file below fails too

  const auto path = dir / (std::to_string(id) + ".trophy");
  FILE* fp = file_util::open_file(path, "wbx");
  if (!fp) {
    // Match the launcher and Platinum checks. Never cache a folder or link as a saved trophy.
    return fs::is_regular_file(fs::symlink_status(path, ec)) ? SaveResult::AlreadyExists
                                                             : SaveResult::Failed;
  }
  // Informational only, so a failed write doesn't matter.
  fprintf(fp, "rejak-trophy 1 %d\n", id);
  fclose(fp);
  return SaveResult::Created;
}

SaveResult try_save(int id) noexcept {
  try {
    return save(id);
  } catch (...) {
    return SaveResult::Failed;
  }
}

void log_save_failure(int id) noexcept {
  try {
    lg::warn("Could not save trophy {}, it will be retried if earned again", id);
  } catch (...) {
  }
}

// Called with g_earn_mutex held. A failed write may be retried without a second popup.
bool record(int id) {
  const auto bit = id_bit(id);
  const auto result = try_save(id);
  const bool first_this_session = !(g_earned & bit);
  g_earned |= bit;
  if (result != SaveResult::Failed) {
    g_saved |= bit;
  }
  if (first_this_session && result != SaveResult::AlreadyExists) {
    g_notifications.fetch_or(bit, std::memory_order_release);
    if (result == SaveResult::Failed) {
      log_save_failure(id);
    }
  }
  return result != SaveResult::Failed;
}

// Check durable markers across all slots and previous sessions. Stop at the first missing
// prerequisite. A directory or link colliding with a marker can't satisfy Platinum.
bool collection_complete() {
  const auto dir = trophy_dir();
  for (int id = FIRST_ID; id < PLATINUM; ++id) {
    std::error_code ec;
    if (!fs::is_regular_file(fs::symlink_status(dir / (std::to_string(id) + ".trophy"), ec))) {
      return false;
    }
  }
  return true;
}

}  // namespace

void recover_platinum() noexcept {
  if (!debug::checkpoint().empty()) {
    return;
  }
  try {
    std::lock_guard<std::mutex> lock(g_earn_mutex);
    // An interruption between the final two writes must not require replaying a mission.
    std::error_code ec;
    const auto status =
        fs::symlink_status(trophy_dir() / (std::to_string(PLATINUM) + ".trophy"), ec);
    if (status.type() == fs::file_type::not_found && collection_complete()) {
      record(PLATINUM);
    }
  } catch (...) {
    // A profile error must not prevent startup.
  }
}

void earn(int id) noexcept {
  if (id < FIRST_ID || id >= PLATINUM || !debug::checkpoint().empty()) {
    return;
  }

  const auto bit = id_bit(id);
  try {
    std::lock_guard<std::mutex> lock(g_earn_mutex);
    const auto platinum = id_bit(PLATINUM);
    const bool retry_platinum = (g_earned & platinum) && !(g_saved & platinum);
    if (g_saved & bit) {
      if (retry_platinum && collection_complete()) {
        record(PLATINUM);
      }
      return;
    }
    if (record(id) && !(g_saved & platinum) && collection_complete()) {
      record(PLATINUM);
    }
  } catch (...) {
    // std::mutex::lock can throw
  }
}

std::optional<Id> next_notification() noexcept {
  const auto pending = g_notifications.load(std::memory_order_acquire);
  if (!pending || !debug::checkpoint().empty()) {
    return std::nullopt;
  }
  for (int id = FIRST_ID; id <= LAST_ID; id++) {
    const auto bit = id_bit(id);
    if ((pending & bit) && (g_notifications.fetch_and(~bit, std::memory_order_acq_rel) & bit)) {
      return static_cast<Id>(id);
    }
  }
  return std::nullopt;
}

}  // namespace rejak::trophies
