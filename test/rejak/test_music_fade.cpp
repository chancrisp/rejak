/*!
 * @file test_music_fade.cpp
 * Standalone test for Jak 1 music fade timing. Has its own main().
 *
 * Calls the real jak1::VBlank_Handler. No EE info address is registered, so the handler returns
 * right after the fade update and never touches audio playback.
 */

#include <cmath>
#include <cstdio>
#include <cstdlib>

#include "game/graphics/gfx.h"
#include "game/overlord/common/srpc.h"
#include "game/overlord/common/ssound.h"
#include "game/overlord/jak1/srpc.h"

namespace {

constexpr s32 FULL = 0x10000;
int g_failures = 0;

void check(bool ok, const char* what, float fps) {
  printf("%s  %s @%g\n", ok ? "pass" : "FAIL", what, fps);
  g_failures += !ok;
}

void start(s32 fade, s32 dir, float fps) {
  gMusicFade = fade;
  gMusicFadeDir = dir;
  gMusicFadeHack = 0;
  Gfx::g_global_settings.target_fps = fps;
}

void vblank() {
  jak1::VBlank_Handler(nullptr);
}

//! The original per-vblank update.
void original(s32& fade, s32& dir, u32 hack) {
  if (dir > 0) {
    fade += FULL / 64;
    if (fade > FULL || (hack & 1)) {
      fade = FULL;
      dir = 0;
    }
  } else if (dir < 0) {
    fade -= FULL / 128;
    if (fade < 0 || (hack & 2)) {
      fade = 0;
      dir = 0;
    }
  }
}

bool matches_original(s32 fade, s32 dir, u32 hack, float fps) {
  start(fade, dir, fps);
  gMusicFadeHack = hack;
  for (int i = 0; i < 140; i++) {
    original(fade, dir, hack);
    vblank();
    if (gMusicFade != fade || gMusicFadeDir != dir) {
      return false;
    }
  }
  return true;
}

void test_original_rates() {
  for (float fps : {30.f, 50.f, 60.f}) {
    bool ok = true;
    for (u32 hack = 0; hack < 4; hack++) {
      for (s32 dir : {-1, 0, 1}) {
        for (s32 fade : {0, 1, 511, 512, 12345, FULL - 1024, FULL - 1, FULL}) {
          ok &= matches_original(fade, dir, hack, fps);
        }
      }
    }
    check(ok, "every vblank matches the original", fps);
  }
}

void test_duration(float fps) {
  for (s32 dir : {1, -1}) {
    const s32 from = dir > 0 ? 0 : FULL;
    const s32 per_second = dir > 0 ? FULL * 60 / 64 : FULL * 60 / 128;
    start(from, dir, fps);
    bool on_curve = true;
    int target = 0, n = 0;
    while (gMusicFadeDir && n < 10000) {
      vblank();
      n++;
      if (!target && gMusicFade == FULL - from) {
        target = n;
      }
      if (gMusicFadeDir) {
        const s32 expected =
            from + dir * static_cast<s32>(static_cast<double>(per_second) * n / fps);
        on_curve &= gMusicFade == expected;
      }
    }
    // At 60 the end value is reached on step 64 or 128, and the next step ends the fade.
    const double seconds = (dir > 0 ? 64 : 128) / 60.0;
    check(on_curve, dir > 0 ? "fade in follows the 60 Hz ramp" : "fade out follows the 60 Hz ramp",
          fps);
    check(!gMusicFadeDir && target > 0 && std::abs(target / fps - seconds) < 1.0 / fps &&
              n - target <= 1,
          dir > 0 ? "fade in lasts 64/60 s" : "fade out lasts 128/60 s", fps);
  }
}

void test_forced(float fps) {
  start(0, 1, fps);
  gMusicFadeHack = 1;
  vblank();
  check(gMusicFade == FULL && gMusicFadeDir == 0, "forced fade in ends in one vblank", fps);
  start(FULL, -1, fps);
  gMusicFadeHack = 2;
  vblank();
  check(gMusicFade == 0 && gMusicFadeDir == 0, "forced fade out ends in one vblank", fps);
  start(0, 1, fps);
  gMusicFadeHack = 2;
  vblank();
  check(gMusicFade > 0 && gMusicFade < FULL && gMusicFadeDir == 1,
        "disabling fade out still allows fade in", fps);
  start(FULL, -1, fps);
  gMusicFadeHack = 1;
  vblank();
  check(gMusicFade > 0 && gMusicFade < FULL && gMusicFadeDir == -1,
        "disabling fade in still allows fade out", fps);
}

void test_resets() {
  // At 144 a step is 426 2/3 in or 213 1/3 out, so a carried fraction shows up within 3 vblanks.
  start(0, 1, 144);
  vblank();
  gMusicFadeDir = -1;
  vblank();
  check(gMusicFade == 426 - 213, "reversing drops the fraction", 144);

  start(0, 1, 144);
  vblank();
  gMusicFade = 0;
  vblank();
  check(gMusicFade == 426, "restarting a fade in drops the fraction", 144);

  start(0, 1, 144);
  gMusicFadeHack = 1;
  vblank();
  start(0, 1, 144);
  vblank();
  check(gMusicFade == 426, "a fade in after a forced end starts clean", 144);

  start(FULL, -1, 144);
  gMusicFadeHack = 2;
  vblank();
  start(FULL, -1, 144);
  vblank();
  vblank();
  check(gMusicFade == FULL - 426, "a fade out after a forced end starts clean", 144);
}

void test_mixed_rates() {
  // Half a second at each rate covers 3/4 of the fade out.
  start(FULL, -1, 60);
  for (float fps : {144.f, 60.f, 300.f}) {
    Gfx::g_global_settings.target_fps = fps;
    for (int i = 0; i < static_cast<int>(fps) / 2; i++) {
      const s32 before = gMusicFade;
      vblank();
      if (fps == 60 && before - gMusicFade != 512) {
        check(false, "60 Hz step is exact after another rate", fps);
      }
    }
  }
  const s32 expected = FULL - 3 * 30 * 512;
  check(std::abs(gMusicFade - expected) <= 2, "mixed 144/60/300 keeps the ramp", 0);

  // Changing rate on every vblank must neither stall nor speed up the fade.
  start(0, 1, 120);
  for (int i = 0; i < 40; i++) {
    Gfx::g_global_settings.target_fps = i & 1 ? 240 : 120;
    vblank();
  }
  check(gMusicFade == 20 * (512 + 256), "alternating 120/240 keeps the ramp", 0);
}

}  // namespace

int main() {
  gSoundEnable = 1;
  test_original_rates();
  for (float fps : {60.f, 75.f, 100.f, 120.f, 144.f, 150.f, 165.f, 240.f, 300.f}) {
    test_duration(fps);
    test_forced(fps);
  }
  test_resets();
  test_mixed_rates();
  printf("%d failed\n", g_failures);
  return g_failures != 0;
}
