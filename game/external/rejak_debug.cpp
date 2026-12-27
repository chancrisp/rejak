#include "rejak_debug.h"

#ifdef _WIN32
#include <windows.h>
#endif

namespace rejak::debug {
namespace {
std::string launch_point;

// A directory junction on Windows can cross profiles without being a symlink.
bool isolated_entry(const fs::path& path) {
#ifdef _WIN32
  const auto attrs = GetFileAttributesW(path.wstring().c_str());
  if (attrs == INVALID_FILE_ATTRIBUTES || (attrs & FILE_ATTRIBUTE_REPARSE_POINT)) {
    return false;
  }
#endif
  const auto status = fs::symlink_status(path);
  return fs::is_directory(status) ||
         (fs::is_regular_file(status) && fs::hard_link_count(path) == 1);
}
}  // namespace

bool start_session(const std::string& point, const fs::path& project, const fs::path& profile) {
  // GOAL resolves the ID against the actual continue points in the game.
  if (!launch_point.empty() || point.empty() || point.size() > 63 ||
      point.find_first_not_of("abcdefghijklmnopqrstuvwxyz0123456789-") != std::string::npos ||
      !project.is_absolute() || profile != project / ".rejak-debug") {
    return false;
  }
  try {
    if (!fs::is_directory(project)) {
      return false;
    }
    if (fs::exists(fs::symlink_status(profile))) {
      if (!isolated_entry(profile) || !fs::is_directory(profile)) {
        return false;
      }
      for (const auto& entry : fs::recursive_directory_iterator(profile)) {
        if (!isolated_entry(entry.path())) {
          return false;
        }
      }
    }
  } catch (const fs::filesystem_error&) {
    return false;
  }
  launch_point = point;
  return true;
}

const std::string& checkpoint() {
  return launch_point;
}

}  // namespace rejak::debug
