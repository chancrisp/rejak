// Deterministic tests of the same course and clock logic used by the GOAL HUD.
#include <cmath>
#include <cstdio>
#include <stdexcept>

#include "game/external/jak2_trials.h"

namespace {
using namespace rejak::trials;

void check(bool condition, const char* message) {
  if (!condition) {
    throw std::runtime_error(message);
  }
}

void complete(Run& run, const Course& course, u32 dt, int medal, bool personal_best) {
  run.restart();
  u32 now = 3000;
  auto pos = course.start;
  check(run.tick(pos, now, 0) == Ready && run.value(2) == 0, "spawn should arm the course");
  check(run.value(8) == course.medal_cs[0], "wrong target time");
  int passed = 0;
  for (const Gate& g : course.gates) {
    auto markers = run.markers();
    check(std::abs(markers.current.radius - g.radius) < .01f, "wrong radius");
    check(std::abs(markers.current.direction.squared_length() - 1.f) < .001f, "bad gate plane");
    check(markers.current.finish == (passed + 1 == run.value(1)), "finish flag");
    const auto start = pos;
    for (int step = 1; step <= 8; ++step) {
      now += dt;
      pos = start + (g.floor - start) * (float(step) / 8.f);
      auto before = run.value(0);
      run.tick(pos, now, 0);
      if (before != run.value(0)) {
        check(run.markers().pulse == 1.f, "new gate must flash");
      }
    }
    check(run.value(0) == ++passed, "one gate per leg");
  }
  check(run.tick(pos, now + 300, 0) == Finished, "finish state");
  check(!run.markers().current.radius && !run.markers().pulse, "finish flash should expire");
  check(run.value(6) == medal && bool(run.value(7)) == personal_best, "medal or personal best");
  const int cs = run.value(2);
  check(cs > 0 && run.value(3) <= cs, "time ordering");
  run.tick(pos, now + 1000, Respawn);
  check(run.value(2) == cs, "timer should stop after finish");
}

void test_course(const char* id, int count) {
  const Course* c = course_for(id);
  check(c && int(c->gates.size()) == count, "unexpected route length");
  Run run;
  run.start(c);
  auto pos = c->start;
  check(run.tick(pos + Vector3f{99, 0, 99}, 8, 0) == Ready && !run.markers().course,
        "stream-in position must not arm the course");
  run.tick(pos, 0xffffffd0u, 0);
  check(run.tick(pos + Vector3f{0, 2, 0}, 0xfffffff0u, 0) == Ready, "stationary jump");
  const auto dir = run.markers().current.direction;
  pos = pos + dir * 2.f;
  check(run.tick(pos, 14, 0) == Running && run.value(2) == 10, "unsigned clock rollover");
  run.tick(pos, 500, Paused);
  check(!run.markers().course, "menu should hide markers");
  run.tick(pos, 2000, 0);
  check(run.value(2) == 10 && run.value(0) == 0, "menu time should not count");
  pos = c->gates.front().floor + dir * 7.f + Vector3f{0, 2, 0};
  run.tick(pos, 2030, 0);
  check(run.value(0) == 1 && run.value(2) == 20, "swept airborne crossing");
  check(run.tick(pos, 2040, Respawn) == Respawned, "fall should end the attempt");
  run.restart();
  run.tick(c->start, 50, 0);
  check(run.tick(c->start, 55, Pilot) == Vehicle, "vehicle shortcuts should not count");
  run.restart();
  run.tick(c->start, 60, 0);
  check(run.tick(c->start + Vector3f{0, 0, 49}, 70, 0) == Respawned, "teleport guard");
  complete(run, *c, 30, 1, true);
  const auto best = run.value(3);
  const auto saved = run.record();
  check(saved.size() > 5 + c->gates.size() + 8 && saved[0] == 0x31544a52 && saved[3] == u32(count),
        "missing record header or samples");
  run.start(course_for(count == 8 ? "ctysluma-start" : "prison-start"));
  check(!run.restore(saved) && !run.value(3), "ghost from another course");
  run.start(c);
  check(run.restore(saved) && run.value(3) == best && !run.value(7), "best from previous session");
  const auto samples = size_t(5 + count);
  auto reject = [&](size_t index, u32 value) {
    auto bad = saved;
    bad[index] = value;
    check(!run.restore(bad) && run.record() == saved, "malformed record changed the best");
  };
  reject(0, 0);                       // version
  reject(4, 0xffffffffu);             // hostile allocation size
  reject(5, saved[6] + 1);            // unsorted splits
  reject(samples - 1, saved[2] - 1);  // incorrect finish
  reject(samples + 1, 0x7fc00000u);   // non-finite position
  reject(samples + 4, 0);             // duplicate sample tick
  reject(saved.size() - 4, saved[2] + 1);
  check(!run.restore(std::span<const u32>(saved).first(saved.size() - 1)), "truncated path");
  run.tick(c->start, 0, 0);
  check(!run.markers().ghost_opacity, "no ghost while waiting to start");
  const auto slow = c->start + (c->gates.front().floor - c->start) * .1f;
  run.tick(slow, 90, 0);
  const auto ghost = run.markers();
  const auto expected = c->start + (c->gates.front().floor - c->start) * .375f;
  check(ghost.ghost_opacity == 1.f && (ghost.ghost.front() - expected).squared_length() < .0001f,
        "ghost must replay the previous best by timestamp");
  check((ghost.ghost.back() - c->start).squared_length() < .0001f, "trail before start");
  run.tick(slow, 100, Paused);
  check(!run.markers().ghost_opacity, "pause hides the ghost");
  run.tick(slow, 800, 0);
  check((run.markers().ghost.front() - expected).squared_length() < .0001f,
        "pause moved the ghost");
  run.tick(c->gates.front().floor, 1100, 0);
  check(run.value(10) && run.value(9) > 0, "gate split should show the time lost");
  run.tick(c->gates.front().floor, 1530, 0);
  check(!run.value(10), "split should expire");
  run.tick(c->gates.front().floor, 1535, Respawn);
  check(!run.markers().ghost_opacity && run.value(3) == best, "interrupted retry changed the best");
  complete(run, *c, count == 8 ? 65 : 83, 2, false);
  complete(run, *c, count == 8 ? 92 : 120, 3, false);
  complete(run, *c, 165, 4, false);
  check(run.value(3) == best, "slower attempts must preserve best");
  complete(run, *c, 25, 1, true);
  check(run.value(3) < best, "faster attempt must replace the existing ghost");
  run.start(nullptr);
  check(run.tick(pos, 0, 0) == Off && !run.value(3), "end session");
}
}  // namespace

int main() {
  try {
    test_course("prison-start", 8);
    test_course("ctysluma-start", 11);
    check(!launch("ctyport-start") && !enabled(), "non-course launch");
    check(launch("prison-start"), "activate a course");
    tick(course_for("prison-start")->start, 120, 0);
    check(snapshot().current.radius > 0, "renderer did not receive markers");
    action(1);
    check(enabled() && !snapshot().course && !value(0), "Retry should wait for spawn");
    action(0);
    check(!enabled() && !snapshot().course, "Travel must dismiss the course");
    std::puts("Jak II time trials passed for both courses.");
    return 0;
  } catch (const std::exception& error) {
    std::fprintf(stderr, "Jak II trial check failed: %s\n", error.what());
    return 1;
  }
}
