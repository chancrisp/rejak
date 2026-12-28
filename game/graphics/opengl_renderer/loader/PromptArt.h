#pragma once

#include "common/custom_data/Tfrag3Data.h"

/// Pictures for the button prompts in game/system/hid/input_prompts.h, made from the player's own
/// copy of the game while it runs.
namespace prompt_art {

/// Add the extra characters to the large font sheet. Leaves every other texture alone.
void prepare(tfrag3::Texture& texture);

/// Keep the pause menu's round buttons, so they can be redrawn.
void remember(const tfrag3::Texture& texture, u64 gl_texture);

/// Redraw them when the player changes to another device. Called by the graphics thread.
void update();

}  // namespace prompt_art
