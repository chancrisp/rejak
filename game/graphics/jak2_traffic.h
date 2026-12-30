#pragma once

#include <algorithm>
#include <array>
#include <mutex>

#include "common/common_types.h"
#include "common/math/Vector.h"

namespace jak2_traffic {
// A value copy of one occupied zoomer's lamp mounts. Neither a GOAL pointer
// nor the vehicle's stack matrix may outlive the call from draw-thrusters.
struct Sample {
  math::Vector3f front{}, rear{}, forward{}, right{};
  float half_width = 0.f;
  float rear_half_width = 0.f;
  float intensity = 0.f;
  u32 pid = 0;
  u32 ticks = 0;
  u32 first_tick = 0;
};

using Snapshot = std::array<Sample, 16>;
inline Snapshot latest{};
inline std::mutex lock;

inline void publish(const math::Vector4f* transform,
                    const math::Vector4f* headlights,
                    const math::Vector4f* taillights,
                    u32 head_count,
                    u32 tail_count,
                    u32 pid,
                    u32 ticks,
                    float intensity) {
  if (!pid || !head_count || !tail_count || !(intensity > 0.f)) {
    return;
  }
  const auto x = transform[0].xyz();
  const auto y = transform[1].xyz();
  const auto z = transform[2].xyz();
  if (!(x.squared_length() > .01f && z.squared_length() > .01f)) {
    return;
  }
  const auto world = [&](const math::Vector4f& local) {
    return (transform[3].xyz() + x * local.x() + y * local.y() + z * local.z()) / 4096.f;
  };
  // A bike has one central lamp. For a car, use the left/right pair at the
  // nose. A third, raised running light is already drawn by the sprite pass.
  const auto front_a = world(headlights[0]);
  const auto front_b = head_count > 1 ? world(headlights[1]) : front_a;
  const auto rear_a = world(taillights[0]);
  const auto rear_b = tail_count > 1 ? world(taillights[1]) : rear_a;
  Sample next;
  next.front = (front_a + front_b) * .5f;
  next.rear = (rear_a + rear_b) * .5f;
  next.half_width = (front_a - front_b).length() * .5f;
  next.rear_half_width = (rear_a - rear_b).length() * .5f;
  next.forward = z.normalized();
  next.right = x.normalized();
  next.intensity = std::min(1.f, intensity);
  next.pid = pid;
  next.ticks = next.first_tick = ticks;

  std::lock_guard guard(lock);
  auto* slot = &latest.front();
  for (auto& current : latest) {
    if (current.pid == pid) {
      slot = &current;
      if (ticks - current.ticks <= 36) {
        next.first_tick = current.first_tick;
      }
      break;
    }
    if (!current.pid || (slot->pid && ticks - current.ticks > ticks - slot->ticks)) {
      slot = &current;
    }
  }
  *slot = next;
}

inline Snapshot read() {
  std::lock_guard guard(lock);
  return latest;
}
}  // namespace jak2_traffic
