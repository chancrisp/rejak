#pragma once

#include <atomic>

#include "common/common_types.h"

// One value crosses the GOAL/render thread boundary. Positive distances
// are Portrait, negative distances are Macro. Zero bypasses the lens pass.
namespace jak2_photo {
inline std::atomic<s32> distance{0};
inline std::atomic<bool> capture_requested{false};
inline std::atomic<bool> toggle_requested{false};

inline void focus(s32 units, int aperture) {
  if (units < 1 || units > 4096 * 32 || (aperture != 1 && aperture != 2)) {
    distance.store(0, std::memory_order_relaxed);
    return;
  }
  distance.store(aperture == 2 ? -units : units, std::memory_order_relaxed);
}

inline s32 read() {
  return distance.load(std::memory_order_relaxed);
}
}  // namespace jak2_photo
