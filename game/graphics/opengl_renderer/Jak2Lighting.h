#pragma once

#include <array>
#include <memory>

#include "common/common_types.h"
#include "common/math/Vector.h"

struct SharedRenderState;
class ScopedProfilerNode;

// World-only lighting for the Jak II Reimagined edition. All resources belong to
// the renderer's GL context, including the surface tags written by water and terrain.
class Jak2Lighting {
 public:
  Jak2Lighting();
  ~Jak2Lighting();

  void begin_frame(int width, int height, int samples);
  void set_view(const std::array<math::Vector4f, 4>& camera, const math::Vector4f& position);
  void begin_surfaces();
  void end_surfaces();
  void composite(SharedRenderState& state, u32 screen_vao, ScopedProfilerNode& prof);
  void photo(SharedRenderState& state, u32 screen_vao, ScopedProfilerNode& prof);

 private:
  struct Data;
  std::unique_ptr<Data> m;
};
