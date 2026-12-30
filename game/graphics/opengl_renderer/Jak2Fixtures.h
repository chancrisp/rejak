#pragma once

#include <algorithm>
#include <string_view>
#include <vector>

#include "common/custom_data/TFrag3Data.h"
#include "common/math/Vector.h"

namespace jak2_fixtures {
struct Fixture {
  math::Vector3f position;
  math::Vector3f color;
  float radius;
};

namespace detail {
using math::Vector3f;

struct Lamp {
  Vector3f color;
  float reach;
};

// Bounce colors retain some white even for saturated warning bulbs. Only accept known
// luminous surfaces. "city-slum-lightwall", for example, is an entire plaster facade.
inline Lamp lamp_for(std::string_view name) {
  if (name.ends_with("-hall-light-01") || name == "city-farm-lamp") {
    return {{1.f, .89f, .62f}, 5.9f};
  }
  if (name == "prison-lamp-01" || name == "ruins-lamp-bulb" || name == "stdmb-light-05") {
    return {{.67f, .87f, 1.f}, 4.1f};
  }
  if (name == "prison-green-light" || name == "fort-green-light") {
    return {{.33f, 1.f, .71f}, 3.3f};
  }
  if (name == "prison-glow-panel-01" || name == "prison-glow-panel-02" ||
      name == "consite-drill-orange-light") {
    return {{1.f, .41f, .16f}, 4.6f};
  }
  if (name == "city-bluelight" || name == "city-lamp-bluelight" || name == "cty-ind-blue-light" ||
      name == "city-ind-buldge-light-self-illuminated-01" || name == "gen-bluelight" ||
      name == "vin-blue-light") {
    return {{.27f, .79f, 1.f}, 4.4f};
  }
  if (name == "city-greenlight") {
    return {{.52f, 1.f, .38f}, 3.9f};
  }
  if (name == "city-ind-redlight" || name == "city-redlight" || name == "city-mark-redlight" ||
      name == "fort-tredlight01" || name == "dconst-red-light-01" || name == "stdm-redlight") {
    return {{1.f, .28f, .17f}, 3.2f};
  }
  if (name == "city-mark-ball-light") {
    return {{1.f, .53f, .42f}, 4.3f};
  }
  if (name == "ctyn-light-amber" || name == "city-light-yellow") {
    return {{1.f, .78f, .44f}, 4.f};
  }
  return {{0.f, 0.f, 0.f}, 0.f};
}

struct Bounds {
  Vector3f lo, hi;

  bool touches(const Bounds& other) const {
    const auto gap = lo.max(other.lo) - hi.min(other.hi);
    return gap.x() < .15f && gap.y() < .15f && gap.z() < .15f;
  }
};

inline void add_fixture(std::vector<Fixture>& lights, const Bounds& box, const Lamp& lamp) {
  const float size = (box.hi - box.lo).length();
  if (!(size >= .12f && size <= 6.5f)) {
    return;
  }
  const Fixture source{(box.hi + box.lo) * .5f, lamp.color, std::min(9.f, lamp.reach + size)};
  // A lens, cage and glow can be in different draws. Keep a single, stronger emitter.
  for (auto& light : lights) {
    if ((source.position - light.position).squared_length() < 2.f * 2.f) {
      if (light.radius < source.radius) {
        light = source;
      }
      return;
    }
  }
  lights.push_back(source);
}
}  // namespace detail

// Called once per loaded level. LOD 0 is enough, as lower LODs repeat the same fixtures.
inline std::vector<Fixture> collect(const tfrag3::Level& level) {
  std::vector<Fixture> lights;
  std::vector<detail::Bounds> parts;
  const auto read_draw = [&](const auto& tree, const tfrag3::StripDraw& draw) {
    if (draw.tree_tex_id < 0 || size_t(draw.tree_tex_id) >= level.textures.size()) {
      return;
    }
    const auto lamp = detail::lamp_for(level.textures[draw.tree_tex_id].debug_name);
    if (!lamp.reach) {
      return;
    }
    const auto& mesh = tree.unpacked;
    size_t cursor = draw.unpacked.idx_of_first_idx_in_full_buffer;
    for (const auto& group : draw.vis_groups) {
      const size_t end = cursor + group.num_inds;
      if (end > mesh.indices.size()) {
        return;
      }
      // A visibility group can cover an entire block. Split at primitive restarts,
      // then join touching strips so a multi-sided bulb has one center.
      parts.clear();
      while (cursor < end) {
        detail::Bounds box{};
        int count = 0;
        while (cursor < end) {
          const u32 index = mesh.indices[cursor++];
          if (index == UINT32_MAX) {
            break;
          }
          if (index >= mesh.vertices.size()) {
            return;
          }
          const auto& v = mesh.vertices[index];
          const auto p = math::Vector3f(v.x, v.y, v.z) * (1.f / 4096.f);
          if (count++ == 0) {
            box = {p, p};
          } else {
            box.lo.min_in_place(p);
            box.hi.max_in_place(p);
          }
          if (!tree.use_strips && count == 3) {
            break;
          }
        }
        if (count < 3) {
          continue;
        }
        for (size_t i = parts.size(); i > 0; --i) {
          const auto& other = parts[i - 1];
          if (box.touches(other)) {
            box.lo.min_in_place(other.lo);
            box.hi.max_in_place(other.hi);
            parts[i - 1] = parts.back();
            parts.pop_back();
          }
        }
        parts.push_back(box);
      }
      for (const auto& box : parts) {
        detail::add_fixture(lights, box, lamp);
      }
    }
  };

  for (const auto& tree : level.tfrag_trees[0]) {
    if (tree.kind == tfrag3::TFragmentTreeKind::NORMAL ||
        tree.kind == tfrag3::TFragmentTreeKind::TRANS) {
      for (const auto& draw : tree.draws) {
        read_draw(tree, draw);
      }
    }
  }
  for (const auto& tree : level.tie_trees[0]) {
    constexpr auto category = size_t(tfrag3::TieCategory::NORMAL);
    const auto end =
        std::min<size_t>(tree.category_draw_indices[category + 1], tree.static_draws.size());
    for (size_t i = tree.category_draw_indices[category]; i < end; ++i) {
      read_draw(tree, tree.static_draws[i]);
    }
  }
  return lights;
}
}  // namespace jak2_fixtures
