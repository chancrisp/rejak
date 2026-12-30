#include <algorithm>
#include <map>

#include "common/custom_data/pack_helpers.h"
#include "common/log/log.h"
#include "common/util/gltf_util.h"

#include "game/external/seed_world.h"

namespace rejak::journey {
namespace {
// Jak 1 interpolates snapshots. Jak II and 3 add ambient, four directional
// contributions, and local effects. Full brightness in every slot blows out
// the wood and sandstone as soon as a second light reaches them.
using Palette = std::array<float, 8>;
constexpr Palette sandover{1, 1, 1, 1, 1, 1, 1, 1};
constexpr Palette ruins{.94f, .22f, .51f, .40f, .23f, 0, .06f, 0};
constexpr Palette shelter{.83f, .075f, .19f, .14f, .06f, 0, 0, 0};
constexpr Palette gallery{1.f, .16f, .25f, .22f, 0, 0, .08f, .08f};
constexpr Palette inlay{1.f, .44f, .59f, .51f, .28f, 0, .15f, 0};

const Palette& illumination(const World& world, const Batch& batch) {
  if (world.level == "village1")
    return sandover;
  if (batch.layer == Layer::Key || batch.layer == Layer::Garden ||
      batch.texture == "ruins-lamp-bulb" || batch.texture == "grunt-gem-01" ||
      batch.texture == "temple_sandstone_steptop01")
    return inlay;
  if (world.level == "ruins")
    return batch.texture == "ruins-wood" ? shelter : ruins;
  return batch.texture == "temple_sandstone_ground02" ||
                 batch.texture == "temple_sandstone_star01" || batch.texture == "temple-waterfall"
             ? gallery
             : shelter;
}
}  // namespace

// Each layer uses the same packed format, depth testing, fog and texture
// pages as the surrounding room. No changes to disc data.
static void add_layer(tfrag3::Level& target, const World& world, Layer layer) {
  tfrag3::TfragTree tree{};
  tree.kind = tfrag3::TFragmentTreeKind::NORMAL;
  tree.use_strips = false;
  std::vector<tfrag3::PreloadedVertex> vertices;
  std::map<std::pair<const Palette*, u32>, u16> tints;
  for (const auto& batch : world.batches) {
    if (batch.layer != layer)
      continue;
    auto found = std::find_if(target.textures.begin(), target.textures.end(),
                              [&](const auto& t) { return t.debug_name == batch.texture; });
    if (found == target.textures.end()) {
      lg::warn("ReJak: {} is missing {}", world.level, batch.texture);
      // An older extraction can lack a material. Keep the entire landing visible.
      tfrag3::Texture plain{};
      plain.w = plain.h = 1;
      plain.data = {0x809dbadb};
      plain.debug_name = batch.texture;
      target.textures.emplace_back(std::move(plain));
      found = target.textures.end() - 1;
    }
    auto& draw = tree.draws.emplace_back();
    draw.mode = gltf_util::make_default_draw_mode();
    draw.mode.enable_filt();
    draw.tree_tex_id = static_cast<int>(found - target.textures.begin());
    const auto* palette = &illumination(world, batch);
    for (const auto& v : batch.vertices) {
      draw.plain_indices.push_back(static_cast<u32>(vertices.size()));
      auto& out = vertices.emplace_back();
      out.x = v.position.x * 4096.f;
      out.y = v.position.y * 4096.f;
      out.z = v.position.z * 4096.f;
      out.s = v.s;
      out.t = v.t;
      out.color_index =
          tints.emplace(std::make_pair(palette, v.tint), static_cast<u16>(tints.size()))
              .first->second;
    }
    draw.num_triangles = static_cast<u32>(draw.plain_indices.size() / 3);
    auto& group = draw.vis_groups.emplace_back();
    group.num_inds = static_cast<u32>(draw.plain_indices.size());
    group.num_tris = draw.num_triangles;
    group.vis_idx_in_pc_bvh = UINT16_MAX;
  }
  pack_tfrag_vertices(&tree.packed_vertices, vertices);
  tree.colors.color_count = (static_cast<u32>(tints.size()) + 3) & ~3u;
  tree.colors.data.resize(tree.colors.color_count * 32);
  for (const auto& [key, index] : tints) {
    const auto& [palette, color] = key;
    for (int time = 0; time < 8; ++time) {
      for (int ch = 0; ch < 3; ++ch) {
        auto c = (color >> (16 - 8 * ch)) & 255;
        tree.colors.read(index, time, ch) = static_cast<u8>(c * (*palette)[time] + .5f);
      }
      tree.colors.read(index, time, 3) = 128;
    }
  }
  for (auto& lod : target.tfrag_trees) {
    if (!lod.empty()) {
      lod.push_back(tree);
    }
  }
}

void World::add_to(tfrag3::Level& target) const {
  for (auto layer : layers)
    add_layer(target, *this, layer);
}
}  // namespace rejak::journey
