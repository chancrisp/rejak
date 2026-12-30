#pragma once

#include <array>
#include <memory>
#include <vector>

#include "common/common_types.h"
#include "common/math/Vector.h"

struct LevelData;
class ScopedProfilerNode;

// Allocates GL resources on the first update with a valid sun and active levels.
class Jak2ShadowMap {
 public:
  Jak2ShadowMap();
  ~Jak2ShadowMap();

  // Eye in absolute meters, sun pointing towards the light.
  bool update(const std::vector<LevelData*>& levels,
              const math::Vector3f& eye,
              const math::Vector3f& sun,
              ScopedProfilerNode& prof);
  u32 texture() const;
  // Column-major, eye-relative meters to conventional OpenGL NDC (near = -1).
  const std::array<math::Vector4f, 4>& matrix() const;

 private:
  struct Data;
  std::unique_ptr<Data> m;
};
