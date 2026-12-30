#pragma once

#include <array>
#include <span>
#include <string_view>
#include <vector>

#include "common/common_types.h"
#include "common/math/Vector.h"
#include "common/util/FileUtil.h"

namespace rejak::trials {
using math::Vector3f;

// World positions are at floor level, in meters. The contact volume follows
// the horizontal gate plane and has clearance for jumps and the Jet-Board.
struct Gate {
  Vector3f floor;
  float radius;
};
struct Course {
  int id;
  Vector3f start;
  std::span<const Gate> gates;
  std::array<int, 3> medal_cs;
};
const Course* course_for(std::string_view checkpoint);

enum Phase : int { Off, Ready, Running, Finished, Respawned, Vehicle };
enum Input : int { Paused = 1, Respawn = 2, Pilot = 4 };

struct RenderGate {
  Vector3f center = {};
  Vector3f direction = {};
  float radius = 0;
  bool finish = false;
};
struct Markers {
  RenderGate current, next, passed;
  // Last half-second of the best attempt, newest first.
  std::array<Vector3f, 13> ghost = {};
  float ghost_opacity = 0;
  float pulse = 0;
  int course = 0;
};

// One attempt at a time on the GOAL thread. The course record is separate
// from campaign saves, replay data and the in-memory game state.
class Run {
 public:
  void start(const Course* course);
  void restart();
  Phase tick(const Vector3f& pos, u32 ticks, int flags);
  int value(int index) const;
  Markers markers() const;
  std::vector<u32> record() const;
  bool restore(std::span<const u32> words);
  bool enabled() const { return m_course != nullptr; }

 private:
  struct Sample {
    u32 tick;
    Vector3f position;
  };
  RenderGate gate(int index) const;
  void playback(Markers& out) const;
  const Course* m_course = nullptr;
  Phase m_phase = Off;
  Vector3f m_previous = {};
  u32 m_ticks = 0, m_elapsed = 0, m_flash = 0, m_best = 0;
  int m_passed = 0;
  bool m_seen = false, m_new_best = false, m_paused = false;
  std::vector<Sample> m_path, m_fastest;
  std::vector<u32> m_splits, m_fastest_splits;
};

bool launch(std::string_view checkpoint, const fs::path& debug_profile = {});
bool enabled();
int tick(const Vector3f& pos, u32 ticks, int flags);
int value(int index);
void action(int restart);
Markers snapshot();
}  // namespace rejak::trials
