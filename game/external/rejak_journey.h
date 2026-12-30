#pragma once

#include <string>

#include "common/util/FileUtil.h"

namespace tfrag3 {
struct Level;
}

namespace rejak::journey {

// Start only from the chapter picker. A chapter never changes the profile,
// checkpoint or trophies of any campaign.
bool begin(const std::string& chapter,
           const fs::path& project,
           const fs::path& profile,
           GameVersion game);
bool active();
void load_scenery(const std::string& name, tfrag3::Level& level);

// PC functions called from GOAL. All pointers are 32-bit offsets in the game heap.
u64 branch();
u64 tick(u32 position, u32 interact);
u64 guide(u32 position, u32 index);
u64 add_collision(u32 box, u32 output, u32 count, u32 ignore_pat);
}  // namespace rejak::journey
