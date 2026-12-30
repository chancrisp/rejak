#include "rejak_debug.h"

#ifdef _WIN32
#include <windows.h>
#endif

namespace {
std::string launch_point;
std::string replay_mission;
bool modern_checkpoints = false;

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
bool isolated_launch(const std::string& id,
                     const fs::path& project,
                     const fs::path& profile,
                     const std::string& folder) {
  if (!launch_point.empty() || !replay_mission.empty() || id.empty() || id.size() > 63 ||
      id.find_first_not_of("abcdefghijklmnopqrstuvwxyz0123456789-") != std::string::npos ||
      !project.is_absolute() || project.lexically_normal() != project || profile != project / folder) {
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
  return true;
}
}  // namespace

namespace rejak::debug {
bool start_session(const std::string& point,
                   const fs::path& project,
                   const fs::path& profile,
                   GameVersion game) {
  if (game != GameVersion::Jak1 && game != GameVersion::Jak2 && game != GameVersion::Jak3) {
    return false;
  }
  const auto* folder = game == GameVersion::Jak3 ? ".rejak-jak3-debug"
                       : game == GameVersion::Jak2 ? ".rejak-jak2-debug"
                                                   : ".rejak-debug";
  if (!isolated_launch(point, project, profile, folder)) {
    return false;
  }
  launch_point = point;
  return true;
}

const std::string& checkpoint() {
  return launch_point;
}

}  // namespace rejak::debug

namespace rejak::session {
bool begin(const std::string& mission,
           bool checkpoints,
           const fs::path& project,
           const fs::path& profile,
           GameVersion game,
           bool adventure) {
  if ((game != GameVersion::Jak1 && game != GameVersion::Jak2 && game != GameVersion::Jak3) ||
      (checkpoints && game != GameVersion::Jak2) || !launch_point.empty() ||
      !replay_mission.empty() || modern_checkpoints ||
      (adventure && (mission.empty() || checkpoints))) {
    return false;
  }
  if (!mission.empty()) {
    const auto* folder = adventure ? ".rejak-journey"
                         : game == GameVersion::Jak3 ? ".rejak-jak3-replays"
                         : game == GameVersion::Jak2 ? ".rejak-jak2-replays"
                                                     : ".rejak-jak1-replays";
    if (!isolated_launch(mission, project, profile, folder)) {
      return false;
    }
    replay_mission = mission;
  }
  modern_checkpoints = checkpoints;
  return true;
}

const std::string& mission() {
  return replay_mission;
}

bool checkpoints() {
  return modern_checkpoints;
}

bool trophies_disabled() {
  return !launch_point.empty() || !replay_mission.empty();
}
}  // namespace rejak::session
