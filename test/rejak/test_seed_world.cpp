// Geometry checks use the exact triangles sent to GOAL. No ISO or player save required.
#include <cmath>
#include <cstdio>
#include <stdexcept>

#include "game/external/seed_world.h"

namespace {
using namespace rejak::journey;
constexpr float unit = 4096.f;
void check(bool ok, const char* message) {
  if (!ok)
    throw std::runtime_error(message);
}

bool contains(Point lo, Point hi, Point v) {
  return lo.x <= v.x && v.x <= hi.x && lo.y <= v.y && v.y <= hi.y && lo.z <= v.z && v.z <= hi.z;
}

// A vertical line through the landing must meet an upward floor first and
// allow the character to stand upright after a recovery.
void support(const World& world, Point at, int chapter) {
  bool floor = false, blocked = false;
  for (const auto& f : world.solid) {
    const auto& [a, b, c] = f.vertices;
    const double x = at.x * unit - a.x, z = at.z * unit - a.z;
    const double bx = b.x - a.x, bz = b.z - a.z, cx = c.x - a.x, cz = c.z - a.z;
    const double det = bx * cz - bz * cx;
    if (std::abs(det) < .01)
      continue;
    const double u = (x * cz - z * cx) / det, v = (bx * z - bz * x) / det;
    if (u < -.0001 || v < -.0001 || u + v > 1.0001)
      continue;
    double gap = (a.y + u * (b.y - a.y) + v * (c.y - a.y)) / unit - at.y;
    const auto mode = (f.pat >> (chapter == 1 ? 3 : 7)) & 7;
    if (det < 0 && mode == 0 && std::abs(gap) < .12)
      floor = true;
    if (gap > .17 && gap < 2.3)
      blocked = true;
  }
  if (!floor || blocked) {
    std::fprintf(stderr, "Chapter %d (%.2f, %.2f, %.2f) floor %d, blocked %d\n", chapter, at.x,
                 at.y, at.z, floor, blocked);
    throw std::runtime_error("Unsafe recovery point");
  }
}

void verify(int chapter, Path path, const char* level) {
  const auto world = make_world(chapter, path);
  check(world.level == level && !world.batches.empty(), "Wrong or missing scenery");
  check(world.perches.size() >= 3, "Missing recovery points");
  size_t cursor = 0;
  for (const auto& section : world.sections) {
    check(
        section.first == cursor && section.first < section.end && section.end <= world.solid.size(),
        "Invalid collision range");
    for (size_t n = section.first; n < section.end; ++n) {
      const auto& f = world.solid[n];
      for (auto v : f.vertices) {
        check(contains(section.min, section.max, v) && contains(f.min, f.max, v),
              "Triangle would be culled by its bounding box");
      }
    }
    cursor = section.end;
  }
  check(cursor == world.solid.size(), "Missing collision section");
  for (const auto& batch : world.batches) {
    check(!batch.texture.empty() && !batch.vertices.empty() && batch.vertices.size() % 3 == 0,
          "Incomplete material");
    for (const auto& v : batch.vertices) {
      check(std::isfinite(v.position.x + v.position.y + v.position.z) && std::abs(v.s) < 32.f &&
                std::abs(v.t) < 32.f,
            "Invalid packed vertex");
    }
  }
  for (const auto& p : world.perches) {
    check(p.radius > .5f, "Recovery point too small");
    for (int i = 0; i < 9; ++i) {
      auto q = p.center;
      q.x += (i % 3 - 1) * .38f;
      q.z += (i / 3 - 1) * .38f;
      support(world, q, chapter);
    }
  }
  for (const auto& p : world.lights)
    support(world, p, chapter);
  if (path != Path::Rain)
    support(world, world.beds[0], chapter);
  if (path != Path::Sun)
    support(world, world.beds[1], chapter);
  std::printf("%s route %d: %zu safe landings, %zu surfaces, %zu materials\n", level,
              static_cast<int>(path), world.perches.size(), world.solid.size(),
              world.batches.size());
}
}  // namespace

int main() {
  try {
    verify(1, Path::Undecided, "village1");
    for (auto path : {Path::Sun, Path::Rain}) {
      verify(2, path, "ruins");
      verify(3, path, "templex");
    }
    return 0;
  } catch (const std::exception& e) {
    std::fprintf(stderr, "%s\n", e.what());
    return 1;
  }
}
