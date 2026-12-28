#include "controller_listener.h"

#include <cstdio>
#include <set>
#include <string>
#include <thread>
#include <unordered_map>
#include <utility>

#include "common/util/FileUtil.h"

#include "SDL3/SDL.h"

namespace {

const char* family(SDL_JoystickID id) {
  switch (SDL_GetGamepadTypeForID(id)) {
    case SDL_GAMEPAD_TYPE_PS3:
    case SDL_GAMEPAD_TYPE_PS4:
    case SDL_GAMEPAD_TYPE_PS5:
      return "playstation";
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR:
      return "nintendo";
    case SDL_GAMEPAD_TYPE_XBOX360:
    case SDL_GAMEPAD_TYPE_XBOXONE:
      return "xbox";
    default:
      return "other";
  }
}

void say(const std::string& line) {
  std::fputs((line + "\n").c_str(), stdout);
  std::fflush(stdout);
}

}  // namespace

int listen_to_controllers() {
  // The launcher has the focus, not this process.
  SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
#ifdef _WIN32
  SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS3_SIXAXIS_DRIVER, "1");
#endif
  if (!SDL_Init(SDL_INIT_GAMEPAD)) {
    return 1;
  }
  const auto mappings =
      (file_util::get_jak_project_dir() / "game" / "assets" / "sdl_controller_db.txt").string();
  if (file_util::file_exists(mappings)) {
    SDL_AddGamepadMappingsFromFile(mappings.c_str());
  }

  // The pipe also closes if the launcher crashes, so this never outlives it.
  std::thread([] {
    while (std::getchar() != EOF) {
    }
    SDL_Event quit{};
    quit.type = SDL_EVENT_QUIT;
    SDL_PushEvent(&quit);
  }).detach();

  std::unordered_map<SDL_JoystickID, SDL_Gamepad*> pads;
  std::set<std::pair<SDL_JoystickID, int>> held_triggers;
  SDL_Event event;
  while (SDL_WaitEvent(&event) && event.type != SDL_EVENT_QUIT) {
    switch (event.type) {
      case SDL_EVENT_GAMEPAD_ADDED: {
        const auto id = event.gdevice.which;
        if (pads.contains(id)) {
          break;
        }
        if (auto* pad = SDL_OpenGamepad(id)) {
          pads[id] = pad;
          char guid[33];
          SDL_GUIDToString(SDL_GetGamepadGUIDForID(id), guid, sizeof(guid));
          say("pad " + std::to_string(id) + " " + family(id) + " " + guid);
        }
        break;
      }
      case SDL_EVENT_GAMEPAD_REMOVED: {
        const auto pad = pads.find(event.gdevice.which);
        if (pad != pads.end()) {
          say("gone " + std::to_string(pad->first));
          SDL_CloseGamepad(pad->second);
          pads.erase(pad);
        }
        break;
      }
      case SDL_EVENT_GAMEPAD_BUTTON_DOWN:
        say("button " + std::to_string(event.gbutton.which) + " " +
            std::to_string(event.gbutton.button));
        break;
      case SDL_EVENT_GAMEPAD_AXIS_MOTION: {
        if (event.gaxis.axis != SDL_GAMEPAD_AXIS_LEFT_TRIGGER &&
            event.gaxis.axis != SDL_GAMEPAD_AXIS_RIGHT_TRIGGER) {
          break;
        }
        // One line for each pull, however slowly the trigger moves.
        const std::pair trigger(event.gaxis.which, (int)event.gaxis.axis);
        if (event.gaxis.value > 16000) {
          if (held_triggers.insert(trigger).second) {
            say("trigger " + std::to_string(event.gaxis.which) + " " +
                std::to_string(event.gaxis.axis));
          }
        } else if (event.gaxis.value < 8000) {
          held_triggers.erase(trigger);
        }
        break;
      }
    }
  }
  for (const auto& [id, pad] : pads) {
    SDL_CloseGamepad(pad);
  }
  SDL_Quit();
  return 0;
}
