#pragma once

#include <mutex>

#include "common/common_types.h"
#include "common/math/Vector.h"

// Snapshot at the same point that GOAL updates the two suns, moon and cloud
// positions. The renderer may consume the frame on a different thread.
namespace jak2_sky {
struct Sample {
  math::Vector3f sun = {-.567f, .764f, .309f};
  math::Vector3f green_sun = {0.f, -1.f, 0.f};
  math::Vector3f moon = {0.f, -1.f, 0.f};
  float hour = 12.f;
  u32 game_ticks = 0;
  float rain = 0.f;
};

inline std::mutex lock;
inline Sample latest;

inline void publish(const Sample& frame) {
  std::lock_guard guard(lock);
  latest = frame;
}

inline Sample read() {
  std::lock_guard guard(lock);
  return latest;
}
}  // namespace jak2_sky
