#pragma once

#include <span>

#include "sound_types.h"

namespace snd {
// Single producer on the display thread. Mono signed PCM at SAMPLE_RATE.
void play_ui_sound(std::span<const s16> samples);
}  // namespace snd
