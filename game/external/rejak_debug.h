#pragma once

#include <string>

#include "common/util/FileUtil.h"

namespace rejak::debug {

// Set once before starting the game threads. A runtime reboot must never
// turn a sandbox into a trophy-earning session.
bool start_session(const std::string& point,
                   const fs::path& project,
                   const fs::path& profile,
                   GameVersion game = GameVersion::Jak1);
const std::string& checkpoint();

}  // namespace rejak::debug

namespace rejak::session {

// Session options are separate from GOAL save data, including across soft boots.
bool begin(const std::string& mission,
           bool checkpoints,
           const fs::path& project,
           const fs::path& profile,
           GameVersion game,
           bool adventure = false);
const std::string& mission();
bool checkpoints();
bool trophies_disabled();

}  // namespace rejak::session
