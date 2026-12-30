// Focused Jak 3 checks against SDL's dummy display. The extracted text is optional.
#include <cmath>
#include <cstdio>
#include <fstream>
#include <set>

#include "common/util/FileUtil.h"
#include "common/util/font/font_utils.h"
#include "game/graphics/gfx.h"
#include "game/runtime.h"
#include "game/system/hid/input_manager.h"
#include "game/system/hid/input_prompts.h"

// Check whole pictures, including disc-specific palette commands. Only encode the
// button here so unrelated localized text never has to round-trip through UTF-8.
static bool check_disc_prompts(const char* path, const input_prompts::Prompts& keys) {
  std::ifstream input(path);
  std::set<std::string> pictures;
  std::string line;
  size_t count = 0;
  while (std::getline(input, line)) {
    for (size_t at = 0; (at = line.find("<PAD_", at)) != std::string::npos;) {
      size_t end = line.find('>', at);
      if (line.compare(at, 10, "<PAD_PART_") == 0) {
        const auto start = line.rfind("~Y", at);
        const auto width = line.find("~Z~+", at);
        if (start == std::string::npos || width == std::string::npos) {
          return false;
        }
        at = start;
        end = line.find('H', width);
      }
      if (end == std::string::npos || end < at) {
        return false;
      }
      pictures.insert(line.substr(at, end - at + 1));
      at = end + 1;
      ++count;
    }
  }
  printf("Read %zu button pictures in %zu forms.\n", count, pictures.size());
  for (const auto& picture : pictures) {
    auto encoded = get_font_bank(GameTextVersion::JAK3)->convert_utf8_to_game(picture);
    const auto result = input_prompts::translate_jak2(encoded, 0, keys, false, true);
    if (result == encoded || !result.starts_with("~[~5L") || !result.ends_with("~]")) {
      printf("Untranslated button: %.50s\n", picture.c_str());
      return false;
    }
  }
  return input.eof() && count > 0;
}

int main(int argc, char** argv) {
  if ((argc != 2 && argc != 3) || fs::exists(argv[1])) {
    printf("Usage: rejak-jak3-input-test <new scratch directory> [game_text.txt]\n");
    return 2;
  }
  fs::create_directories(argv[1]);
  file_util::override_user_config_dir(argv[1], true);
  file_util::setup_project_path(fs::current_path(), true);
  g_game_version = GameVersion::Jak3;

  for (const char* hint : {SDL_HINT_JOYSTICK_HIDAPI, SDL_HINT_JOYSTICK_HIDAPI_PS3,
                           SDL_HINT_JOYSTICK_HIDAPI_PS3_SIXAXIS_DRIVER, SDL_HINT_JOYSTICK_RAWINPUT,
                           SDL_HINT_JOYSTICK_WGI, SDL_HINT_JOYSTICK_GAMEINPUT,
                           SDL_HINT_JOYSTICK_DIRECTINPUT, SDL_HINT_XINPUT_ENABLED}) {
    SDL_SetHintWithPriority(hint, "0", SDL_HINT_OVERRIDE);
  }
  SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy", SDL_HINT_OVERRIDE);
  if (!SDL_Init(SDL_INIT_VIDEO | SDL_INIT_GAMEPAD)) {
    printf("SDL failed: %s\n", SDL_GetError());
    return 2;
  }
  int visible = 0;
  SDL_free(SDL_GetJoysticks(&visible));
  auto* window = SDL_CreateWindow("Jak 3 input check", 800, 480, SDL_WINDOW_HIDDEN);
  if (!window || visible != 0) {
    printf("No isolated input window available.\n");
    SDL_Quit();
    return 2;
  }

  int failures = 0;
  const auto check = [&](bool ok, const char* message) {
    printf("%s %s\n", ok ? "pass" : "FAIL", message);
    failures += !ok;
  };
  {
    PadData pad;
    pad.analog_data[PadData::LEFT_Y] = 0;
    check(pad.keyboard_move_y == 0, "Controller tilt alone does not operate a pedal.");
    pad.clear();
    pad.set_keyboard_axis(PadData::LEFT_X, true, true);
    pad.set_keyboard_axis(PadData::LEFT_Y, true, true);
    check(pad.keyboard_move_y < 0 && pad.analog_left().first == 0, "Steering and gas work together.");
    pad.set_keyboard_axis(PadData::LEFT_Y, false, true);
    check(pad.keyboard_move_y == 0, "Opposing keyboard pedals cancel.");
    pad.set_keyboard_axis(PadData::LEFT_Y, true, false);
    check(pad.keyboard_move_y > 0, "Releasing gas restores a held brake.");
    pad.clear();
    check(pad.keyboard_move_y == 0 && !pad.analogs_being_simulated(),
          "Clearing input also releases pedals.");
  }
  {
    InputManager input(window);
    input.enable_keyboard(true);
    input.enqueue_update_mouse_options(true, true, false);
    input.process_ee_events();
    input.set_camera_sens(15.f, 10.f);
    input.finish_polling();

    SDL_Event motion{};
    motion.type = SDL_EVENT_MOUSE_MOTION;
    motion.motion.xrel = 100;
    motion.motion.yrel = -40;
    for (int i = 0; i < 5; i++) {
      input.process_sdl_event(motion);
    }
    const auto [yaw, pitch] = input.take_mouse_look();
    check(std::abs(yaw - 35) < .001f && std::abs(pitch + 14) < .001f,
          "Five mouse events are accumulated at the Jak 1 sensitivity.");
    check(input.take_mouse_look() == std::pair{0.f, 0.f}, "Mouse motion is consumed once.");
    auto pad = input.read_pad(0);
    check(pad && pad->analog_right() == std::pair<u8, u8>{127, 127},
          "Direct camera input leaves both right-stick axes neutral.");

    Gfx::g_global_settings.lbox_w = 640;
    Gfx::g_global_settings.lbox_h = 480;
    float cursor[4] = {-1, -1, 0, 0};
    const auto read = [&](bool active) {
      cursor[0] = cursor[1] = -1;
      cursor[2] = cursor[3] = 0;
      input.read_menu_pointer(active, cursor);
    };
    read(true);
    input.finish_polling();
    SDL_Event click{};
    click.type = SDL_EVENT_MOUSE_BUTTON_DOWN;
    click.button.button = SDL_BUTTON_LEFT;
    click.button.x = 400;
    click.button.y = 240;
    input.process_sdl_event(motion);
    input.process_sdl_event(click);
    read(true);
    check(cursor[0] == 256 && cursor[1] == 208 && cursor[2] == 1,
          "Center click uses the Jak 3 viewport, excluding letterbox bars.");
    check(input.take_mouse_look() == std::pair{0.f, 0.f}, "Menu motion cannot rotate the camera.");
    read(true);
    check(cursor[0] == -1 && cursor[2] == 0, "A click cannot repeat on the next menu.");
    click.button.x = 10;
    input.process_sdl_event(click);
    read(true);
    check(cursor[0] == -1 && cursor[2] == 0, "Clicks outside the image are ignored.");
    click.button.x = 400;
    click.button.button = SDL_BUTTON_RIGHT;
    SDL_Event wheel{};
    wheel.type = SDL_EVENT_MOUSE_WHEEL;
    wheel.wheel.y = -1;
    input.process_sdl_event(wheel);
    input.process_sdl_event(click);
    read(true);
    check(cursor[2] == -1 && cursor[3] == -1, "Right-click and wheel both reach the menu.");
    read(false);
    input.finish_polling();
    input.process_sdl_event(motion);
    check(std::abs(input.take_mouse_look().first - 7) < .001f, "Camera control resumes after closing the menu.");
  }
  {
    using namespace input_prompts;
    Device device;
    device.style = Style::KEYBOARD;
    device.mouse_buttons = device.include_mouse_alternates = true;
    auto keys = read_bindings(device, &DEFAULT_CONTROLLER_BINDS, DEFAULT_KEYBOARD_BINDS, JAK2_MOUSE_BINDS);
    if (argc == 3) {
      check(check_disc_prompts(argv[2], keys), "Every extracted button picture maps to a PC label.");
    }
    const auto text = [](const std::string& value) {
      return get_font_bank(GameTextVersion::JAK3)->convert_utf8_to_game(value);
    };
    const auto start = text("Press Start");
    check(translate_jak2(start, 0x33, keys, false, true) == text("Press ") + "~[~5LENTER~]" &&
              translate_jak2(start, 0x132, keys, false, true) == start,
          "The Jak 3 title prompt has its own text ID.");
    check(translate_jak2(text("<PAD_X><PAD_R1><PAD_L2>"), 0, keys, false, true) ==
              "~[~5LSPACE~]~[~5LO/LMB~]~[~5L1/M5~]",
          "Jak 3 glyphs show current jump, fire and transformation bindings.");
    check(draw_jak2(u32(MenuInput::CONFIRM), keys) == "~[~5LENTER~]" &&
              draw_jak2(u32(MenuInput::BACK), keys) == "~[~5LESC~]",
          "Menu prompts use Enter and Esc.");
    const auto gas = text("<PAD_X>");
    const auto brake = text("<PAD_SQUARE>");
    check(translate_jak2(gas, 0x583, keys, false, true) == "~[~5LW~]" &&
              translate_jak2(brake, 0x584, keys, false, true) == "~[~5LS~]" &&
              translate_jak2(brake, 0x468, keys, false, true) == "~[~5LS~]" &&
              translate_jak2(brake, 0x588, keys, false, true) == "~[~5LS~]",
          "Vehicle training shows gas and brake keys, including reverse.");
    check(translate_jak2(gas, 0x1209, keys, false, true) == "~[~5LENTER~]" &&
              translate_jak2(text("<PAD_CIRCLE>"), 0x120a, keys, false, true) == "~[~5LENTER~]",
          "Both regional confirmation prompts use Enter.");
    if (keys.move.size() == 4) {
      keys.move[0].text = "T";
      check(translate_jak2(gas, 0x583, keys, false, true) == "~[~5LT~]" &&
                translate_jak2(gas, 0, keys, false, true) == "~[~5LSPACE~]",
            "Rebinding forward changes the gas prompt and leaves jump alone.");
    }
    auto shoulder = text("<PAD_R1>");
    const auto color = shoulder.find("~1L");
    if (color != std::string::npos) {
      shoulder.replace(color, 3, "~43L");
    }
    check(color != std::string::npos &&
              translate_jak2(shoulder, 0, keys, false, true) == "~[~5LO/LMB~]" &&
              translate_jak2(shoulder, 0, keys, true, true) == "~[~5LP/M4~]",
          "Jak 3 alternate shoulder art follows the trigger swap.");
    auto arrows = text("<PAD_DPAD_ANY>");
    const auto left = arrows.find("~22L");
    if (left != std::string::npos) {
      arrows.replace(left, 4, "~3L");
    }
    check(left != std::string::npos &&
              translate_jak2(arrows, 0x58c, keys, false, true) == "~[~5LLEFT~]",
          "The Vulcan Fury prompt highlights only the left direction.");
    check(translate_jak2(text("Directional Button"), 0x85, keys, false, true) ==
              "~[~5LARROWS~]",
          "Level selection names the arrow keys.");
    Prompts controller;
    controller.buttons[PadData::CROSS].kind = Label::Kind::PS_CROSS;
    check(translate_jak2(gas, 0x583, controller, false, true) == gas,
          "A PlayStation controller retains its original accelerator prompt.");
  }
  SDL_DestroyWindow(window);
  SDL_Quit();
  return failures != 0;
}
