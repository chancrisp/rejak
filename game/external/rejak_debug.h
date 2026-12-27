#pragma once

#include <string>

#include "common/util/FileUtil.h"

namespace rejak::debug {

// Set once before starting the game threads. A runtime reboot must never
// turn a sandbox into a trophy-earning session.
bool start_session(const std::string& point,
                   const fs::path& project,
                   const fs::path& profile);
const std::string& checkpoint();

}  // namespace rejak::debug
