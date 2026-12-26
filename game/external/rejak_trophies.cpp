#include "rejak_trophies.h"

#include <atomic>
#include <cerrno>
#include <cstdio>
#include <mutex>
#include <string>
#include <system_error>

#include "common/log/log.h"
#include "common/util/FileUtil.h"

namespace rejak::trophies {
namespace {

constexpr int FIRST_ID = static_cast<int>(Id::OpenSezMe);
constexpr int LAST_ID = static_cast<int>(Id::Count) - 1;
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
  errno = 0;
  FILE* fp = file_util::open_file(path, "wbx");
  if (!fp) {
    // Windows doesn't report EEXIST for a directory, so also check for that directly.
    return (errno == EEXIST || fs::exists(path, ec)) ? SaveResult::AlreadyExists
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

}  // namespace

void earn(int id) noexcept {
  if (id < FIRST_ID || id > LAST_ID) {
    return;
  }

  const auto bit = id_bit(id);
  try {
    std::lock_guard<std::mutex> lock(g_earn_mutex);
    if (g_saved & bit) {
      return;
    }

    const auto result = try_save(id);
    const bool first_this_session = !(g_earned & bit);
    g_earned |= bit;
    if (result != SaveResult::Failed) {
      g_saved |= bit;
    }

    // If saving failed the player still earned it, so notify, but only once per session.
    if (first_this_session && result != SaveResult::AlreadyExists) {
      g_notifications.fetch_or(bit, std::memory_order_release);
      if (result == SaveResult::Failed) {
        log_save_failure(id);
      }
    }
  } catch (...) {
    // std::mutex::lock can throw
  }
}

std::optional<Id> next_notification() noexcept {
  const auto pending = g_notifications.load(std::memory_order_acquire);
  if (!pending) {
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
