#include "rejak_journey.h"

#include <array>
#include <atomic>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <system_error>

#include "common/log/log.h"

#include "game/external/rejak_debug.h"
#include "game/external/seed_world.h"
#include "game/kernel/common/Ptr.h"

namespace rejak::journey {
namespace {
// Constructed before the game starts. Both the background loader and the
// collision queries use this same immutable mesh, including across retries.
World world;
int chapter = 0;
Path route = Path::Undecided;
fs::path progress;
unsigned int lit = 0;
Path planted = Path::Undecided;
int display_time = 0;
bool have_perch = false;
Point last_perch{};
int save_warning = 0;

// Advance once per unpaused simulation tick. A single snapshot keeps a moving
// stone's draw position and contact surface in step even during a slow frame.
struct Animation {
  u8 phase, gate, bloom, lights;
  Path choice;
};
static_assert(sizeof(Animation) == 8);
std::atomic<Animation> animation{Animation{}};
constexpr u8 gate_ticks = 76;
constexpr u8 bloom_ticks = 53;

float ease(u8 progress, u8 duration) {
  float x = float(progress) / duration;
  return x * x * (3.f - 2.f * x);
}

bool near_xz(Point a, Point b, float radius) {
  float x = a.x - b.x, z = a.z - b.z;
  return x * x + z * z <= radius * radius;
}

fs::path marker(Path choice, int part) {
  return progress / ((choice == Path::Sun ? "sun-" : "rain-") + std::to_string(part) + ".seed");
}

bool earned(Path choice, int part) {
  std::error_code ec;
  const auto path = marker(choice, part);
  const auto type = fs::symlink_status(path, ec);
  if (ec || !fs::is_regular_file(type) || fs::hard_link_count(path, ec) != 1 || ec) {
    return false;
  }
  auto* file = file_util::open_file(path, "rb");
  if (!file) {
    return false;
  }
  char data[64]{};
  const auto count = std::fread(data, 1, sizeof(data), file);
  std::fclose(file);
  return std::string(data, count) ==
         fmt::format("rejak-seed 1 {} {}\n", part, static_cast<int>(choice));
}

// GOAL collide-cache-tri is three homogeneous points and one metadata quad.
// All three games store the PAT first. The primitive index is always zero
// (background). The sequels set the source pointer in GOAL after the call.
struct CacheFace {
  float vertices[3][4];
  u32 pat;
  u32 extra[3];
};
static_assert(sizeof(CacheFace) == 64);
}  // namespace

bool begin(const std::string& id,
           const fs::path& project,
           const fs::path& profile,
           GameVersion game) {
  std::string mission;
  Path path = Path::Undecided;
  int part = 0;
  if (game == GameVersion::Jak1 && id == "sandover") {
    part = 1;
    mission = "11";
  } else if (game == GameVersion::Jak2 && (id == "dead-town-sun" || id == "dead-town-rain")) {
    part = 2;
    mission = "ruins-tower";
    path = id == "dead-town-sun" ? Path::Sun : Path::Rain;
  } else if (game == GameVersion::Jak3 && (id == "temple-sun" || id == "temple-rain")) {
    part = 3;
    mission = "temple-climb";
    path = id == "temple-sun" ? Path::Sun : Path::Rain;
  } else {
    return false;
  }
  if (!session::begin(mission, false, project, profile, game, true)) {
    return false;
  }
  progress = profile;
  for (int i = 1; i < part; ++i) {
    if (!earned(path, i)) {
      return false;
    }
  }
  world = make_world(part, path);
  if (world.perches.empty()) {
    return false;
  }
  route = path;
  chapter = part;
  lit = 0;
  planted = Path::Undecided;
  display_time = 0;
  have_perch = false;
  save_warning = 0;
  animation.store({});
  return true;
}

bool active() {
  return chapter != 0;
}

u64 branch() {
  return static_cast<u64>(route);
}

Layer scenery_layer(const std::string& level, size_t from_end) {
  if (!active() || level != world.level || from_end == 0 || from_end > world.layers.size()) {
    return Layer::Still;
  }
  return world.layers[world.layers.size() - from_end];
}

Pose pose(Layer layer) {
  const auto state = animation.load();
  switch (layer) {
    case Layer::SunSprout:
    case Layer::RainSprout:
      return {state.choice == (layer == Layer::SunSprout ? Path::Sun : Path::Rain),
              -1.45f * (1.f - ease(state.bloom, bloom_ticks))};
    case Layer::Key:
      return {state.choice == Path::Undecided, .14f * std::sin(state.phase * .09817477f)};
    case Layer::Gate:
      return {true, 10.2f * ease(state.gate, gate_ticks)};
    case Layer::Garden:
      return {state.choice != Path::Undecided, -2.8f * (1.f - ease(state.bloom, bloom_ticks))};
    case Layer::FirstSeal:
      return {state.lights >= 1, 0};
    case Layer::SecondSeal:
      return {state.lights >= 2, 0};
    case Layer::ThirdSeal:
      return {state.lights >= 3, 0};
    case Layer::Still:
      return {};
  }
  return {};
}

static bool finish(u32 choice) {
  if (!active() || (choice != 1 && choice != 2) ||
      (route != Path::Undecided && choice != branch())) {
    return false;
  }
  // One exclusive marker per chapter on each path, following the same rule
  // as local trophies. Replaying a chapter cannot erase either ending.
  try {
    auto selected = static_cast<Path>(choice);
    if (auto* f = file_util::open_file(marker(selected, chapter), "wbx")) {
      std::fprintf(f, "rejak-seed 1 %d %u\n", chapter, choice);
      std::fclose(f);
    }
    if (earned(selected, chapter)) {
      lg::info("ReJak: The Last Seed saved chapter {}, path {}", chapter, choice);
      return true;
    }
  } catch (const std::exception& e) {
    lg::warn("Could not record chapter: {}", e.what());
  }
  return false;
}

// Called once per unpaused frame. Contacts are in metres, the same space
// used by make_world. A press at a bed is the only way to record a choice.
u64 tick(u32 position, u32 interact) {
  if (!active() || !position) {
    return 0;
  }
  const auto* xyz = Ptr<float>(position).c();
  Point pos{xyz[0] / 4096.f, xyz[1] / 4096.f, xyz[2] / 4096.f};
  auto state = animation.load();
  ++state.phase;
  state.choice = planted;
  state.lights = static_cast<u8>(lit);
  if (lit == 3 && state.gate < gate_ticks)
    ++state.gate;
  if (planted != Path::Undecided && state.bloom < bloom_ticks)
    ++state.bloom;
  animation.store(state);
  for (const auto& perch : world.perches) {
    if (std::abs(pos.y - perch.center.y) < .25f && near_xz(pos, perch.center, perch.radius)) {
      last_perch = perch.center;
      have_perch = true;
      break;
    }
  }
  // Catch a missed jump well before the death plane. Walking back out
  // through the entrance must not pull the player onto the course again.
  if (have_perch) {
    if (!near_xz(pos, last_perch, 17.f)) {
      have_perch = false;
    } else if (pos.y < last_perch.y - 5.5f) {
      have_perch = false;
      return 11;
    }
  }
  // Keep the last safe landing active while the player looks around after
  // taking the key or opening the garden.
  if (planted != Path::Undecided) {
    if (display_time > 0) {
      --display_time;
    } else if (interact) {
      return 10;
    }
    return 5 + static_cast<unsigned>(planted);
  }
  if (lit < world.lights.size()) {
    const auto& light = world.lights[lit];
    if (near_xz(pos, light, 1.85f) && pos.y >= light.y - .35f && pos.y < light.y + 2.65f) {
      ++lit;
      lg::info("ReJak: The Last Seed lit {}/3", lit);
    } else if (chapter == 3 && near_xz(pos, world.alternate[lit], 1.95f) &&
               std::abs(pos.y - world.alternate[lit].y) < .65f) {
      return 12;
    }
  }
  if (save_warning > 0) {
    --save_warning;
    return 8;
  }
  for (unsigned i = 0; i < world.beds.size(); ++i) {
    if (route != Path::Undecided && i + 1 != branch()) {
      continue;
    }
    const auto& bed = world.beds[i];
    if (near_xz(pos, bed, 2.15f) && std::abs(pos.y - bed.y) < .65f) {
      if (lit != world.lights.size()) {
        return 9;
      }
      if (interact) {
        if (!finish(i + 1)) {
          save_warning = 90;
          return 8;
        }
        planted = static_cast<Path>(i + 1);
        display_time = 36;
        return 6 + i;
      }
      return 4 + i;
    }
  }
  return lit;
}

// Keep particle emitters in register with the geometry. The GOAL side
// owns the effects and uses its own physics routines for a missed jump.
u64 guide(u32 position, u32 index) {
  if (!active() || !position || index > 5) {
    return 0;
  }
  Point p{};
  if (index == 5) {
    p = last_perch;
    p.y += .55f;
  } else if (index < world.lights.size()) {
    if (index != lit) {
      return 0;
    }
    p = world.lights[index];
    p.y += 1.05f;
  } else {
    if (lit < world.lights.size() || (route != Path::Undecided && index != 2 + branch()) ||
        (planted != Path::Undecided && index != 2 + static_cast<unsigned>(planted))) {
      return 0;
    }
    p = world.beds[index - 3];
    p.y += .35f;
  }
  auto* xyz = Ptr<float>(position).c();
  xyz[0] = 4096.f * p.x;
  xyz[1] = 4096.f * p.y;
  xyz[2] = 4096.f * p.z;
  xyz[3] = 1.f;
  return 1;
}

void load_scenery(const std::string& name, tfrag3::Level& level) {
  if (active() && name == world.level) {
    world.add_to(level);
    lg::info("ReJak: loaded The Last Seed in {}, {} surfaces", name, world.solid.size());
  }
}

u64 add_collision(u32 box, u32 output, u32 count, u32 ignore_pat) {
  constexpr unsigned int max_faces = 460;
  if (!active() || count >= max_faces || !box || !output) {
    return 0;
  }
  const float* bounds = Ptr<float>(box).c();
  auto* cache = Ptr<CacheFace>(output).c();
  unsigned int added = 0;
  // The game uses 4096 units per metre, with a fourth lane for w.
  for (const auto& section : world.sections) {
    const auto motion = section.layer == Layer::Still ? Pose{} : pose(section.layer);
    const float dy = 4096.f * motion.height;
    if (!motion.visible || section.max.x < bounds[0] || section.min.x > bounds[4] ||
        section.max.y + dy < bounds[1] || section.min.y + dy > bounds[5] ||
        section.max.z < bounds[2] || section.min.z > bounds[6]) {
      continue;
    }
    for (auto i = section.first; i < section.end; ++i) {
      const auto& face = world.solid[i];
      if (face.max.x < bounds[0] || face.min.x > bounds[4] || face.max.y + dy < bounds[1] ||
          face.min.y + dy > bounds[5] || face.max.z < bounds[2] || face.min.z > bounds[6] ||
          (face.pat & ignore_pat)) {
        continue;
      }
      auto& tri = cache[count + added];
      for (int j = 0; j < 3; ++j) {
        const auto& v = face.vertices[j];
        tri.vertices[j][0] = v.x;
        tri.vertices[j][1] = v.y + dy;
        tri.vertices[j][2] = v.z;
        tri.vertices[j][3] = 1.f;
      }
      tri.pat = face.pat;
      std::memset(tri.extra, 0, sizeof(tri.extra));
      if (++added + count == max_faces) {
        return added;
      }
    }
  }
  return added;
}

}  // namespace rejak::journey
