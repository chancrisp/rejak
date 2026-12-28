/*!
 * @file test_gamepad_input.cpp
 * Standalone test for how gamepad events reach the game. Has its own main().
 *
 * Usage: rejak-gamepad-test <new scratch directory>
 *
 * Runs the real SDL queue, InputManager and scePadRead against SDL virtual gamepads. Every physical
 * controller backend is switched off, so no real controller is opened. Settings are written to the
 * scratch directory, which must not exist yet and is left behind.
 */

#include <atomic>
#include <cstdio>
#include <thread>

#include "common/util/FileUtil.h"
#include "common/util/json_util.h"

#include "game/graphics/display.h"
#include "game/kernel/common/kernel_types.h"
#include "game/runtime.h"
#include "game/sce/libpad.h"
#include "game/system/hid/input_prompts.h"

namespace {

int g_failures = 0;

void check(bool ok, const char* what) {
  printf("%s  %s\n", ok ? "pass" : "FAIL", what);
  g_failures += !ok;
}

class TestDisplay : public GfxDisplay {
 public:
  explicit TestDisplay(SDL_Window* window)
      : m_display_manager(std::make_shared<DisplayManager>(window)),
        m_input_manager(std::make_shared<InputManager>(window)) {}
  std::shared_ptr<DisplayManager> get_display_manager() const override { return m_display_manager; }
  std::shared_ptr<InputManager> get_input_manager() const override { return m_input_manager; }
  void render() override {}
  void init_splash() override {}
  void draw_splash(int, int) override {}

 private:
  std::shared_ptr<DisplayManager> m_display_manager;
  std::shared_ptr<InputManager> m_input_manager;
};

struct VirtualPad {
  SDL_JoystickID id = 0;
  SDL_Joystick* joystick = nullptr;
  Uint16 low = 0;
  Uint16 high = 0;

  static bool SDLCALL rumble(void* userdata, Uint16 low, Uint16 high) {
    auto& pad = *static_cast<VirtualPad*>(userdata);
    pad.low = low;
    pad.high = high;
    return true;
  }

  explicit VirtualPad(const char* name = "Player pad", Uint16 vendor = 0, Uint16 product = 0) {
    SDL_VirtualJoystickDesc desc;
    SDL_INIT_INTERFACE(&desc);
    desc.type = SDL_JOYSTICK_TYPE_GAMEPAD;
    desc.name = name;
    desc.vendor_id = vendor;
    desc.product_id = product;
    desc.userdata = this;
    desc.Rumble = rumble;
    desc.naxes = SDL_GAMEPAD_AXIS_COUNT;
    desc.nbuttons = SDL_GAMEPAD_BUTTON_COUNT;
    id = SDL_AttachVirtualJoystick(&desc);
    joystick = SDL_OpenJoystick(id);
    // Triggers rest at the bottom of their range
    axis(SDL_GAMEPAD_AXIS_LEFT_TRIGGER, SDL_JOYSTICK_AXIS_MIN);
    axis(SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, SDL_JOYSTICK_AXIS_MIN);
  }
  // SDL queues one event for each state it samples, so sample after every change
  void button(SDL_GamepadButton which, bool down) {
    SDL_SetJoystickVirtualButton(joystick, which, down);
    SDL_UpdateJoysticks();
  }
  void axis(SDL_GamepadAxis which, Sint16 value) {
    SDL_SetJoystickVirtualAxis(joystick, which, value);
    SDL_UpdateJoysticks();
  }
  void tap(SDL_GamepadButton which) {
    button(which, true);
    button(which, false);
  }
  void unplug() {
    // Drop our own reference first, the way a physical controller has none
    SDL_CloseJoystick(joystick);
    SDL_DetachVirtualJoystick(id);
  }
};

InputManager& input() {
  return *Display::g_displays.front()->get_input_manager();
}

// Same order as GLDisplay::render
void pump() {
  input().poll_keyboard_data();
  input().poll_mouse_data();
  input().finish_polling();
  SDL_Event event;
  while (SDL_PollEvent(&event)) {
    input().process_sdl_event(event);
  }
  input().process_ee_events();
}

struct Read {
  u16 held;     // button0-abs 0
  u16 pressed;  // button0-rel 0
  u8 cross_pressure;
  bool operator==(const Read& o) const {
    return held == o.held && pressed == o.pressed && cross_pressure == o.cross_pressure;
  }
};

// Same edge detection as service-cpads in pad.gc
Read game_read(int port = 0) {
  static u16 previous[2] = {};
  CPadInfo pad = {};
  ee::scePadRead(port, 0, (u8*)&pad);
  const Read out = {pad.button0, (u16)(pad.button0 & ~previous[port]),
                    pad.abutton[PadData::CROSS_PRESSURE]};
  previous[port] = pad.button0;
  return out;
}

constexpr u16 bit(PadData::ButtonIndex button) {
  return 1 << button;
}
constexpr u16 X = bit(PadData::CROSS);
constexpr Read NONE = {0, 0, 0};
constexpr Read X_PRESSED = {X, X, 255};
constexpr Read X_HELD = {X, 0, 255};

void test_holds(VirtualPad& pad) {
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, true);
  pump();
  check(game_read() == X_PRESSED, "a press is seen by the next read");
  pump();
  check(game_read() == X_HELD, "a hold does not press again");
  check(game_read() == X_HELD, "a second read without a pump still sees the hold");
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, false);
  pump();
  check(game_read() == NONE, "a release is seen by the next read");
}

void test_sticks(VirtualPad& pad) {
  pad.axis(SDL_GAMEPAD_AXIS_LEFTX, SDL_JOYSTICK_AXIS_MIN);
  pad.axis(SDL_GAMEPAD_AXIS_RIGHTY, SDL_JOYSTICK_AXIS_MAX);
  pump();
  CPadInfo data = {};
  ee::scePadRead(0, 0, reinterpret_cast<u8*>(&data));
  check(data.leftx == 0 && data.righty == 255, "both sticks preserve their full travel");
  pad.axis(SDL_GAMEPAD_AXIS_LEFTX, 0);
  pad.axis(SDL_GAMEPAD_AXIS_RIGHTY, 0);
  pump();
  ee::scePadRead(0, 0, reinterpret_cast<u8*>(&data));
  check(data.leftx == 128 && data.righty == 128, "both sticks return to center");
}

void test_taps(VirtualPad& pad) {
  pad.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  pump();
  check(game_read() == X_PRESSED, "a tap inside one event batch is pressed for one read");
  check(game_read() == NONE, "that tap is released on the following read");
  pump();
  check(game_read() == NONE, "that tap does not repeat");

  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, true);
  pump();
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, false);
  pump();
  check(game_read() == X_PRESSED && game_read() == NONE,
        "a tap across two pumps but no read is pressed for one read");

  pad.tap(SDL_GAMEPAD_BUTTON_START);
  pad.tap(SDL_GAMEPAD_BUTTON_DPAD_DOWN);
  pump();
  const u16 both = bit(PadData::START) | bit(PadData::DPAD_DOWN);
  check(game_read().pressed == both && game_read() == NONE, "two buttons tapped in one batch");

  pad.axis(SDL_GAMEPAD_AXIS_LEFT_TRIGGER, SDL_JOYSTICK_AXIS_MAX);
  pad.axis(SDL_GAMEPAD_AXIS_LEFT_TRIGGER, SDL_JOYSTICK_AXIS_MIN);
  pump();
  CPadInfo trigger = {};
  ee::scePadRead(0, 0, reinterpret_cast<u8*>(&trigger));
  check(trigger.button0 == bit(PadData::L2) && trigger.abutton[PadData::L2_PRESSURE] == 255 &&
            game_read() == NONE,
        "a trigger tapped in one batch carries pressure for one read");
}

void test_concurrent_reads(VirtualPad& pad) {
  // Exercise the game thread while the SDL thread changes both state and device lists.
  std::atomic<bool> done = false;
  std::atomic<int> reads = 0;
  bool consistent = true;
  std::thread reader([&] {
    const u8 stop[] = {0, 0};
    while (!done) {
      CPadInfo data = {};
      ee::scePadRead(0, 0, reinterpret_cast<u8*>(&data));
      if (data.abutton[PadData::CROSS_PRESSURE] != ((data.button0 & X) ? 255 : 0) ||
          input().get_num_controllers() < 1 || !input().controller_has_rumble(0)) {
        consistent = false;
      }
      if ((++reads % 128) == 0) {
        ee::scePadSetActDirect(0, 0, stop);
      }
      std::this_thread::yield();
    }
  });
  while (reads == 0) {
    std::this_thread::yield();
  }
  for (int i = 0; i < 2; ++i) {
    VirtualPad second("Second pad");
    pump();
    for (int j = 0; j < 100; ++j) {
      pad.button(SDL_GAMEPAD_BUTTON_SOUTH, j % 2 == 0);
      pump();
    }
    second.unplug();
    pump();
  }
  done = true;
  reader.join();
  pump();
  game_read();
  check(consistent && reads > 1, "concurrent game reads see matching buttons and pressure");
}

void test_stale(VirtualPad& pad) {
  pad.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  pump();
  SDL_Delay(150);
  check(game_read() == NONE, "a finished tap the game was too stalled to read is dropped");

  pad.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  SDL_Delay(150);
  pump();
  check(game_read() == NONE, "a tap already stale in the SDL queue is dropped");

  pad.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  pump();
  input().set_controller_for_port(0, 0);
  check(game_read() == NONE, "clearing inputs drops an unread tap");

  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, true);
  pump();
  game_read();
  input().set_controller_for_port(0, 0);
  check(game_read() == NONE, "clearing inputs also clears button pressure");
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, false);
  pump();
  game_read();
}

void test_focus(VirtualPad& pad) {
  // The window never has keyboard focus here
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, true);
  pump();
  game_read();
  input().enqueue_ignore_background_controller_events(true);
  pump();
  check(game_read() == X_HELD, "losing focus while holding keeps the hold");
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, false);
  pump();
  check(game_read() == NONE, "a release without focus is seen");
  pad.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  pump();
  check(game_read() == NONE, "a tap without focus is ignored");
  input().enqueue_ignore_background_controller_events(false);
  pump();
}

void test_hotplug(VirtualPad& pad) {
  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, true);
  pump();
  game_read();
  VirtualPad second("Second pad");
  // Our own handle would keep the pad open through the rebuild, which the game does not have
  SDL_CloseJoystick(pad.joystick);
  // Release after SDL last sampled the pad and before the device list is rebuilt
  SDL_Event event;
  while (SDL_PollEvent(&event)) {
    if (event.type == SDL_EVENT_GAMEPAD_ADDED) {
      SDL_SetJoystickVirtualButton(SDL_GetJoystickFromID(pad.id), SDL_GAMEPAD_BUTTON_SOUTH, false);
    }
    input().process_sdl_event(event);
  }
  pad.joystick = SDL_OpenJoystick(pad.id);
  pump();
  check(game_read() == NONE, "a release while another controller connects is seen");
  second.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  pump();
  check(game_read() == NONE && game_read(1) == X_PRESSED && game_read(1) == NONE,
        "an unread tap stays on its assigned port");

  pad.button(SDL_GAMEPAD_BUTTON_SOUTH, true);
  pump();
  game_read();
  second.tap(SDL_GAMEPAD_BUTTON_SOUTH);
  pump();
  second.unplug();
  pump();
  check(game_read(1) == NONE, "unplugging drops an unread tap on that port");
  check(game_read() == X_HELD, "another controller disconnecting keeps the hold");
  pad.unplug();
  pump();
  check(game_read() == NONE, "disconnecting while holding releases the button");
}

void test_rumble(VirtualPad& pad) {
  const u8 start[] = {1, 127};
  const u8 stop[] = {0, 0};
  check(ee::scePadSetActDirect(0, 0, start) == 1, "rumble supported on port zero");
  pump();
  check(pad.low == 127 * 257 && pad.high == 65535, "analog and binary motors reach SDL");
  check(ee::scePadSetActDirect(0, 0, stop) == 1, "stop accepted");
  pump();
  check(!pad.low && !pad.high, "both motors stop");
}

// The game must see one press for every tap at any frame rate and tap length
void test_rates(VirtualPad& pad) {
  for (const int fps : {60, 120}) {
    int presses = 0;
    constexpr int TAPS = 200;
    for (int i = 0; i < TAPS; i++) {
      // 1kHz samples, a 1 to 12ms tap at a varying point in the frame, 100ms apart
      const int down = 20 + i % 17;
      const int up = down + 1 + i % 12;
      int frame = 0;
      for (int ms = 0; ms < 100; ms++) {
        if (ms == down || ms == up) {
          pad.button(SDL_GAMEPAD_BUTTON_SOUTH, ms == down);
        }
        if (ms * fps / 1000 != frame) {
          frame = ms * fps / 1000;
          pump();
          presses += game_read().pressed == X;
        }
      }
    }
    printf("      %d of %d short taps seen at %d fps\n", presses, TAPS, fps);
    check(presses == TAPS, "every short tap is one press");
  }
}

// The launcher saves one layout for every controller, including ones it hasn't seen yet.
void test_saved_layout() {
  const auto path = file_util::get_user_settings_dir(g_game_version) / "input-settings.json";
  auto settings = parse_commented_json(file_util::read_text_file(path), "input-settings.json");
  auto& layout = settings["controller_default_binds"];
  for (auto& entry : layout["buttons"]) {
    auto& button = entry[0];
    auto& targets = entry[1];
    if (button == SDL_GAMEPAD_BUTTON_SOUTH) {
      targets[0]["pad_data_index"] = PadData::CIRCLE;
    } else if (button == SDL_GAMEPAD_BUTTON_EAST) {
      targets[0]["pad_data_index"] = PadData::CROSS;
    }
  }
  file_util::write_text_file(path, settings.dump(2));

  VirtualPad pad("Pad from the shop");
  SDL_Window* window = SDL_CreateWindow("rejak-gamepad-test", 64, 64, SDL_WINDOW_HIDDEN);
  Display::g_displays.push_back(std::make_shared<TestDisplay>(window));
  pump();
  game_read();
  pad.tap(SDL_GAMEPAD_BUTTON_EAST);
  pump();
  check(game_read() == X_PRESSED, "a new controller starts with the saved layout");
  Display::g_displays.clear();
  SDL_DestroyWindow(window);

  settings = parse_commented_json(file_util::read_text_file(path), "input-settings.json");
  int swapped = 0;
  for (const auto& entry : settings["controller_default_binds"]["buttons"]) {
    swapped +=
        entry[0] == SDL_GAMEPAD_BUTTON_EAST && entry[1][0]["pad_data_index"] == PadData::CROSS;
  }
  check(swapped == 1, "the game keeps the saved layout when it writes its settings");
  pad.unplug();
}

}  // namespace

using Kind = input_prompts::Label::Kind;
using input_prompts::Label;
using input_prompts::MenuInput;
using input_prompts::Style;

void press_key(SDL_Keycode key) {
  SDL_Event event = {};
  event.type = SDL_EVENT_KEY_DOWN;
  event.key.key = key;
  event.key.down = true;
  SDL_PushEvent(&event);
}

void move_mouse(float x, float y) {
  SDL_Event event = {};
  event.type = SDL_EVENT_MOUSE_MOTION;
  event.motion.xrel = x;
  event.motion.yrel = y;
  SDL_PushEvent(&event);
}

bool near_to(float a, float b) {
  return std::abs(a - b) < 0.001f;
}

void test_mouse_look() {
  input().enqueue_update_mouse_options(true, true, false);
  input().set_camera_sens(15, 10);
  pump();
  input().take_mouse_look();
  for (int i = 0; i < 5; i++) {
    move_mouse(100, -40);
  }
  pump();
  const auto look = input().take_mouse_look();
  check(near_to(look.first, 35) && near_to(look.second, -14),
        "all mouse movement turns the camera");
  const auto after = input().take_mouse_look();
  check(after.first == 0 && after.second == 0, "movement is used once");
  CPadInfo pad = {};
  ee::scePadRead(0, 0, (u8*)&pad);
  check(pad.rightx == 127 && pad.righty == 127, "the mouse leaves the right stick alone");
  input().set_camera_sens(-30, -10);
  move_mouse(100, 100);
  pump();
  const auto turned = input().take_mouse_look();
  check(near_to(turned.first, 14) && near_to(turned.second, -7),
        "right always looks right, and up and down can be swapped");
  input().set_camera_sens(15, 10);
}

/// Follow the player from one device to another, as each kind of controller.
void test_prompts() {
  const struct {
    const char* name;
    Uint16 vendor, product;
    Style style;
    Label jump, spin, crouch;
  } pads[] = {
      {"Xbox pad", 0x045e, 0x02ea, Style::XBOX, {Kind::FACE_A}, {Kind::FACE_B}, {Kind::CAP, "LB"}},
      {"PlayStation pad",
       0x054c,
       0x0ce6,
       Style::PLAYSTATION,
       {Kind::PS_CROSS},
       {Kind::PS_CIRCLE},
       {Kind::CAP, "L1"}},
      {"Switch pad",
       0x057e,
       0x2009,
       Style::NINTENDO,
       {Kind::FACE_B},
       {Kind::FACE_A},
       {Kind::CAP, "L"}},
      {"Pad without a brand",
       0x1234,
       0x5678,
       Style::XBOX,
       {Kind::FACE_A},
       {Kind::FACE_B},
       {Kind::CAP, "LB"}},
  };
  const Label space = {Kind::CAP, "SPACE"};
  const auto shows = [](Style style, const Label& jump) {
    const auto now = input_prompts::current();
    return now->style == style && now->buttons[PadData::CROSS] == jump;
  };
  for (const auto& expected : pads) {
    printf("      %s\n", expected.name);
    SDL_setenv_unsafe("REJAK_INPUT", expected.style == Style::XBOX ? "keyboard" : "controller", 1);
    VirtualPad pad(expected.name, expected.vendor, expected.product);
    SDL_Window* window = SDL_CreateWindow("rejak-gamepad-test", 64, 64, SDL_WINDOW_HIDDEN);
    Display::g_displays.push_back(std::make_shared<TestDisplay>(window));
    check(expected.style == Style::XBOX ? shows(Style::KEYBOARD, space)
                                        : shows(expected.style, expected.jump),
          "the first prompts match what started the game");
    input().enable_keyboard(true);
    input().enqueue_update_mouse_options(true, true, false);
    pump();

    press_key(SDLK_W);
    pump(), pump();
    check(shows(Style::KEYBOARD, space), "a key shows keys");
    pad.tap(SDL_GAMEPAD_BUTTON_DPAD_UP);
    pump(), pump();
    const auto now = input_prompts::current();
    check(shows(expected.style, expected.jump) && now->buttons[PadData::CIRCLE] == expected.spin &&
              now->buttons[PadData::L1] == expected.crouch &&
              now->move == std::vector<Label>{{Kind::LEFT_STICK}},
          "a button shows this controller's buttons");
    check(draw_menu_input(MenuInput::CONFIRM, *now) == input_prompts::draw(expected.jump) &&
              draw_menu_input(MenuInput::OPTIONS, *now) == input_prompts::draw(expected.spin) &&
              draw_menu_input(MenuInput::BACK, *now) ==
                  input_prompts::draw(now->buttons[PadData::SQUARE]) &&
              draw_menu_input(MenuInput::NAVIGATE, *now) == input_prompts::draw(now->move),
          "menu controls switch to this controller too");
    move_mouse(3, 2);
    pump(), pump();
    check(shows(expected.style, expected.jump), "a nudge of the mouse changes nothing");
    move_mouse(200, 0);
    pump(), pump();
    check(shows(Style::KEYBOARD, space) &&
              input_prompts::current()->look == std::vector<Label>{{Kind::MOUSE_MOVE}},
          "moving the mouse shows keys");
    pad.axis(SDL_GAMEPAD_AXIS_LEFTX, 6000);
    pump(), pump();
    check(shows(Style::KEYBOARD, space), "a worn stick changes nothing");
    pad.axis(SDL_GAMEPAD_AXIS_LEFTX, 30000);
    pump(), pump();
    check(shows(expected.style, expected.jump), "moving a stick shows this controller's buttons");
    pad.unplug();
    pump(), pump();
    check(shows(Style::KEYBOARD, space), "unplugging the controller shows keys");
    Display::g_displays.clear();
    SDL_DestroyWindow(window);
  }
}

void test_prompt_text() {
  const std::string circle = "~Y~22L<~Z~Y~25L@~Z~Y~1L>~Z~Y~23L[~Z~+26H";
  const std::string text = "PRESS " + circle + " TO TALK.";
  const auto prompts = [](Style style, const InputBindingGroups& keys = DEFAULT_KEYBOARD_BINDS) {
    input_prompts::Device device;
    device.style = style;
    device.mouse_buttons = true;
    return input_prompts::read_bindings(device, &DEFAULT_CONTROLLER_BINDS, keys,
                                        DEFAULT_MOUSE_BINDS);
  };
  const auto show = [&](const std::string& in, int id, const input_prompts::Prompts& now) {
    return input_prompts::translate(in, id, now);
  };
  const auto keys = prompts(Style::KEYBOARD);
  const auto pad = prompts(Style::PLAYSTATION);
  check(show(text, 0, pad) == text, "PlayStation prompts are the game's own");
  const auto e = input_prompts::draw(Label{Kind::CAP, "E"});
  check(show(text, 0, keys) == "PRESS " + e + " TO TALK.", "a button becomes its key");
  check(show("PRESS START", input_prompts::TEXT_PRESS_START, keys) ==
            "PRESS " + input_prompts::draw(Label{Kind::CAP, "ENTER"}),
        "START becomes its key");
  check(show("PRESS START", 1, keys) == "PRESS START" &&
            show("PRESS START", input_prompts::TEXT_PRESS_START, pad) ==
                "PRESS " + input_prompts::draw(pad.buttons[PadData::START]),
        "the title names the controller button without changing unrelated text");
  const auto cap = [](const char* key) { return input_prompts::draw(Label{Kind::CAP, key}); };
  check(draw_menu_input(MenuInput::NAVIGATE, keys) == cap("W") + cap("S") &&
            draw_menu_input(MenuInput::ADJUST, keys) == cap("A") + cap("D") &&
            draw_menu_input(MenuInput::CONFIRM, keys) == cap("ENTER") &&
            draw_menu_input(MenuInput::BACK, keys) == cap("ESC") &&
            draw_menu_input(MenuInput::RESUME, keys) == cap("ESC") &&
            draw_menu_input(MenuInput::OPTIONS, keys) == cap("ENTER"),
        "menu prompts distinguish navigation, adjustment, and fixed keyboard shortcuts");
  auto remapped = prompts(Style::XBOX);
  std::swap(remapped.buttons[PadData::SQUARE], remapped.buttons[PadData::CROSS]);
  check(draw_menu_input(MenuInput::CONFIRM, remapped) == input_prompts::draw(Label{Kind::FACE_X}) &&
            draw_menu_input(MenuInput::BACK, remapped) == input_prompts::draw(Label{Kind::FACE_A}),
        "the menu follows the player's controller remapping");
  const auto arrows =
      input_prompts::draw(std::vector<Label>{{Kind::ARROW_LEFT}, {Kind::ARROW_RIGHT}});
  check(show("USA BOTONES DE DIRECCIO~Y~-22H~-4V\x12~ZN PARA SELECCIONAR NIVEL",
             input_prompts::TEXT_WARP_GATE, keys) == "USA " + arrows + " PARA SELECCIONAR NIVEL",
        "the arrow keys are named in other languages");

  // Without a key, a mouse button will do.
  auto custom = DEFAULT_KEYBOARD_BINDS;
  custom.buttons.erase(SDLK_E);
  custom.buttons[SDLK_LEFTBRACKET] = {InputBinding(PadData::CROSS)};
  custom.buttons.erase(SDLK_SPACE);
  const auto changed = prompts(Style::KEYBOARD, custom);
  check(changed.buttons[PadData::CIRCLE] == Label{Kind::MOUSE_LEFT} &&
            changed.buttons[PadData::CROSS] == Label{Kind::CAP, "LBRACKET"},
        "prompts follow changed controls");

  bool fits = true;
  for (const auto& label : keys.buttons) {
    // A line break or a space inside a button would split it.
    const auto drawn = input_prompts::draw(label);
    fits = fits && drawn.size() < 400 && drawn.find_first_of(" \n\r\x03") == std::string::npos;
  }
  check(fits, "buttons stay in one piece");

  std::vector<u32> sheet(input_prompts::FONT_WIDTH * input_prompts::FONT_HEIGHT, 0x80123456);
  input_prompts::add_font_glyphs(sheet);
  const auto rows_kept =
      std::all_of(sheet.begin(), sheet.begin() + 13 * 32 * input_prompts::FONT_WIDTH,
                  [](u32 pixel) { return pixel == 0x80123456; });
  check(rows_kept, "the game's own letters are left alone");
}

int main(int argc, char** argv) {
  setvbuf(stdout, nullptr, _IONBF, 0);
  if (argc != 2 || fs::exists(argv[1])) {
    printf("usage: rejak-gamepad-test <new scratch directory>\n");
    return 2;
  }
  fs::create_directories(argv[1]);
  file_util::override_user_config_dir(argv[1], true);
  file_util::setup_project_path(fs::current_path(), true);
  g_game_version = GameVersion::Jak1;

  for (const char* hint : {SDL_HINT_JOYSTICK_HIDAPI, SDL_HINT_JOYSTICK_HIDAPI_PS3,
                           SDL_HINT_JOYSTICK_HIDAPI_PS3_SIXAXIS_DRIVER, SDL_HINT_JOYSTICK_RAWINPUT,
                           SDL_HINT_JOYSTICK_WGI, SDL_HINT_JOYSTICK_GAMEINPUT,
                           SDL_HINT_JOYSTICK_DIRECTINPUT, SDL_HINT_XINPUT_ENABLED}) {
    SDL_SetHintWithPriority(hint, "0", SDL_HINT_OVERRIDE);
  }
  SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy", SDL_HINT_OVERRIDE);
  if (!SDL_Init(SDL_INIT_VIDEO | SDL_INIT_GAMEPAD)) {
    printf("SDL_Init: %s\n", SDL_GetError());
    return 2;
  }
  int physical = 0;
  SDL_free(SDL_GetJoysticks(&physical));
  if (physical != 0) {
    printf("A physical controller is still visible, refusing to run\n");
    return 2;
  }

  // A joystick outside the gamepad API must not offset the gamepad's port.
  SDL_VirtualJoystickDesc aux;
  SDL_INIT_INTERFACE(&aux);
  aux.type = SDL_JOYSTICK_TYPE_FLIGHT_STICK;
  aux.naxes = 2;
  aux.nbuttons = 3;
  const auto flight = SDL_AttachVirtualJoystick(&aux);
  check(flight && !SDL_IsGamepad(flight), "non-gamepad joystick attached first");
  VirtualPad pad;
  SDL_Window* window = SDL_CreateWindow("rejak-gamepad-test", 64, 64, SDL_WINDOW_HIDDEN);
  Display::g_displays.push_back(std::make_shared<TestDisplay>(window));
  check(Display::GetMainDisplay() && input().get_num_controllers() == 1, "virtual gamepad opened");
  pump();
  game_read();

  test_holds(pad);
  test_sticks(pad);
  test_rumble(pad);
  test_taps(pad);
  test_stale(pad);
  test_focus(pad);
  test_rates(pad);
  test_concurrent_reads(pad);
  test_hotplug(pad);
  test_mouse_look();
  SDL_DetachVirtualJoystick(flight);

  Display::g_displays.clear();
  SDL_DestroyWindow(window);
  test_prompts();
  test_prompt_text();
  test_saved_layout();
  SDL_Quit();
  printf("%d failed\n", g_failures);
  return g_failures != 0;
}
