// Read-only check of a local Jak II import. No game launch, profile or disc files needed.
#include <cstdio>
#include <stdexcept>
#include <string>

#include "common/custom_data/TFrag3Data.h"
#include "common/util/FileUtil.h"
#include "common/util/compress.h"

namespace {
using namespace tfrag3;

void require(bool condition, const std::string& message) {
  if (!condition) {
    throw std::runtime_error(message);
  }
}

Level load(const fs::path& file) {
  require(fs::is_regular_file(file), "Missing package " + file.string());
  const auto compressed = file_util::read_binary_file(file);
  const auto bytes = compression::decompress_zstd(compressed.data(), compressed.size());
  Serializer input(bytes.data(), bytes.size());
  Level level;
  level.serialize(input);
  require(input.get_load_finished(), "Trailing data in " + file.string());
  return level;
}

const MercModel& model(const Level& level, const std::string& name) {
  for (const auto& m : level.merc_data.models) {
    if (m.name == name) {
      return m;
    }
  }
  throw std::runtime_error("Missing " + name + " in " + level.level_name);
}

// Use complete copies of the same effects on this disc as the reference. A valid
// in-range index alone would also accept the unrelated texture at slot zero.
void compare_effects(const Level& level,
                     const Level& reference,
                     const std::string& name,
                     size_t count) {
  const auto& actual = model(level, name).effects;
  const auto& expected = model(reference, name).effects;
  auto compare = [&](u32 i, u32 j) {
    const auto& a = level.textures.at(i);
    const auto& b = reference.textures.at(j);
    require(a.debug_name == b.debug_name && a.w == b.w && a.h == b.h && a.data == b.data,
            name + " expected " + b.debug_name + ", got " + a.debug_name);
  };
  for (size_t i = 0; i < count; ++i) {
    const auto& a = actual.at(i);
    const auto& b = expected.at(i);
    require(a.has_envmap == b.has_envmap && a.all_draws.size() == b.all_draws.size(),
            "Effect mismatch for " + name);
    if (b.has_envmap) {
      compare(a.envmap_texture, b.envmap_texture);
    }
    for (size_t j = 0; j < b.all_draws.size(); ++j) {
      compare(a.all_draws[j].tree_tex_id, b.all_draws[j].tree_tex_id);
    }
  }
}

void check_plain(const Level& level, const std::string& name, int expected) {
  int plain = 0;
  for (const auto& effect : model(level, name).effects) {
    for (const auto& draw : effect.all_draws) {
      if (draw.tree_tex_id >= 0 &&
          level.textures.at(draw.tree_tex_id).debug_name == "placeholder-white") {
        ++plain;
      }
    }
  }
  require(plain == expected, "Incorrect untextured surface count for " + name);
}

void check_import(const fs::path& dir) {
  {
    const auto game = load(dir / "GAME.fr3");
    for (const std::string name : {"common-white", "bomb-gradient", "skull-gem-dest"}) {
      int copies = 0;
      for (const auto& tex : game.textures) {
        if (tex.debug_name == name) {
          require(tex.load_to_pool, "Private copy of " + name);
          ++copies;
        }
      }
      require(copies == 1, "Expected one shared " + name);
    }
    check_plain(game, "blocking-plane-lod0", 1);
  }
  {
    const auto wide = load(dir / "lwidec.fr3");
    const auto castle = load(dir / "castle.fr3");
    compare_effects(wide, castle, "roboguard-explode-lod0", 5);
    compare_effects(wide, castle, "crimson-guard-lod0", 2);
  }
  compare_effects(load(dir / "lashgrd.fr3"), load(dir / "ctyasha.fr3"), "crimson-guard-lowres-lod0",
                  2);
  {
    const auto blimp = load(dir / "stadblmp.fr3");
    check_plain(blimp, "samos-lod0", 2);
    check_plain(blimp, "samos-lod1", 2);
    check_plain(blimp, "brutter-balloon-lod0", 1);
  }
  const auto farm = load(dir / "ctyfarmb.fr3");
  const auto& fur = model(farm, "yakow-lod0").effects.at(0).all_draws.at(2);
  require(farm.textures.at(fur.tree_tex_id).debug_name == "yak-medfur-end", "Missing fur material");
  const auto consite = load(dir / "consiteb.fr3");
  const auto& eyes = model(consite, "kor-break-lod0").effects.at(5).all_draws;
  require(eyes.size() == 2 && eyes[0].eye_id == 0xff && eyes[1].eye_id == 0xff,
          "Kor's breakaway model has no eye controller");
}
}  // namespace

int main(int argc, char** argv) {
  if (argc != 2) {
    std::fprintf(stderr, "Usage: rejak-jak2-textures-test <path to out/jak2/fr3>\n");
    return 2;
  }
  try {
    check_import(argv[1]);
    std::puts("Jak II texture bindings passed.");
    return 0;
  } catch (const std::exception& e) {
    std::fprintf(stderr, "Jak II texture check failed: %s\n", e.what());
    return 1;
  }
}
