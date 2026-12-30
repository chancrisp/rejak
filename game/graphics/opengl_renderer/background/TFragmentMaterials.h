#pragma once

#include <initializer_list>
#include <string_view>
#include <vector>

#include "common/custom_data/TFrag3Data.h"

#include "third-party/glad/include/glad/glad.h"

// TFRAG and static TIE draw from the same level texture table. Resolve the material
// when that table is loaded so a draw only has to look up its texture index.
class Jak2Materials {
 public:
  void init(u64 program) {
    m_location = glGetUniformLocation(static_cast<GLuint>(program), "jak2_material");
  }

  void load(const tfrag3::Level& level) {
    if (m_location < 0) {
      return;
    }
    m_ids.clear();
    m_ids.reserve(level.textures.size());
    for (const auto& tex : level.textures) {
      m_ids.push_back(classify(tex));
    }
  }

  void bind(s32 index, bool opaque, GLint& previous) const {
    if (m_location < 0) {
      return;
    }
    // Negative texture ids refer to animation slots, which have their own lighting.
    const GLint id = (index >= 0 && opaque) ? m_ids.at(index) : NONE;
    if (id != previous) {
      glUniform1i(m_location, id);
      previous = id;
    }
  }

 private:
  // Matching constants in shaders/tfrag3.frag.
  enum Material : u8 {
    NONE = 0,
    METAL = 1,
    STONE = 2,
    PAVING = 3,
    WOOD = 4,
    PLASTER = 5,
    LAMP = 6
  };

  static Material classify(const tfrag3::Texture& tex) {
    if (!tex.debug_tpage_name.ends_with("-vis-tfrag")) {
      return NONE;
    }
    const std::string_view name = tex.debug_name;
    const auto has = [name](std::initializer_list<std::string_view> parts) {
      for (auto part : parts) {
        if (name.find(part) != std::string_view::npos) {
          return true;
        }
      }
      return false;
    };
    if (has({"background", "shadow", "decal", "water", "sky-", "glass", "windowblack", "sign",
             "cloth", "flag-", "reflec", "rubber", "logo", "environment-", "-dest"})) {
      return NONE;
    }
    if (has({"hall-light", "green-light", "redlight", "bluelight", "greenlight", "litwindow",
             "lamp-bulb", "lightbank", "panel-litup", "tredlight", "prison-reactor"})) {
      return LAMP;
    }
    if (has({"wood", "plank", "timber", "boarded"})) {
      return WOOD;
    }
    if (has({"metal",      "pipe",   "bolt",      "steel", "-met-",     "tmet",
             "-rail-",     "girder", "plate-",    "grate", "grating",   "chain",
             "door-frame", "copper", "exhaust",   "-panl", "-panel",    "blade",
             "mech",       "-beam",  "wall-trim", "claw-", "tech-wall", "prison-door"})) {
      return METAL;
    }
    if (has({"-ground", "-grnd", "-path-", "walkway", "pavmnt", "cobl", "cobble", "floor", "asphlt",
             "asphalt", "-road-", "stone-walk"})) {
      return PAVING;
    }
    if (has({"brick", "stone", "marble", "seawall", "ditch-", "canal-", "concrete", "conc-wall",
             "rock-", "cliff", "roof", "column", "pillar"})) {
      return STONE;
    }
    if (has({"wall", "stucco", "plaster"})) {
      return PLASTER;
    }
    return NONE;
  }

  GLint m_location = -1;
  std::vector<Material> m_ids;
};
