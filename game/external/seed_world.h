#pragma once

#include <array>
#include <string>
#include <vector>

#include "common/common_types.h"

namespace tfrag3 {
struct Level;
}

namespace rejak::journey {

enum class Path { Undecided, Sun, Rain };

// Each moving piece gets a separate terrain tree. The render and collision
// threads read the same pose, without rewriting the level or its GPU buffers.
enum class Layer : u8 {
  Still,
  SunSprout,
  RainSprout,
  Key,
  Gate,
  Garden,
  FirstSeal,
  SecondSeal,
  ThirdSeal
};
struct Pose {
  bool visible = true;
  float height = 0;
};

Layer scenery_layer(const std::string& level, size_t from_end);
Pose pose(Layer layer);

struct Point {
  float x, y, z;
};

struct Face {
  std::array<Point, 3> vertices;
  Point min, max;
  u32 pat;
};

struct Vertex {
  Point position;
  float s, t;
  u32 tint;
};

struct Batch {
  std::string texture;
  std::vector<Vertex> vertices;
  Layer layer;
};

struct Section {
  Point min, max;
  size_t first, end;
  Layer layer;
};

struct Perch {
  Point center;
  float radius;
};

struct World {
  std::string level;
  std::vector<Batch> batches;
  std::vector<Layer> layers;
  std::vector<Face> solid;
  std::vector<Section> sections;
  std::vector<Perch> perches;
  std::array<Point, 3> lights{};
  std::array<Point, 3> alternate{};
  std::array<Point, 2> beds{};

  void add_to(tfrag3::Level& target) const;
};

World make_world(int chapter, Path branch);

}  // namespace rejak::journey
