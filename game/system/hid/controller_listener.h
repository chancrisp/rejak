#pragma once

/*!
 * Prints gamepad connections and presses to stdout until stdin closes. The ReJak launcher uses this
 * to assign buttons, because SDL knows many more controllers than Windows does on its own.
 *
 *   pad <id> <xbox|playstation|nintendo|other> <guid>
 *   gone <id>
 *   button <id> <SDL_GamepadButton>
 *   trigger <id> <SDL_GamepadAxis>
 */
int listen_to_controllers();
