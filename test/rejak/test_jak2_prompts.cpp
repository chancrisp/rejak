// Decode the disc's actual inline picture commands without booting a game or accessing a profile.
#include <cstdio>
#include <string>

#include "common/util/font/font_utils.h"

#include "game/system/hid/input_prompts.h"

int main() {
  using namespace input_prompts;
  using Kind = Label::Kind;
  int failures = 0;
  const auto check = [&](bool ok, const char* what) {
    printf("%s  %s\n", ok ? "pass" : "FAIL", what);
    failures += !ok;
  };
  const auto text = [](const std::string& utf8) {
    return get_font_bank(GameTextVersion::JAK2)->convert_utf8_to_game(utf8);
  };
  const auto layout = [](Style style) {
    Device device;
    device.style = style;
    device.mouse_buttons = true;
    device.include_mouse_alternates = true;
    return read_bindings(device, &DEFAULT_CONTROLLER_BINDS, DEFAULT_KEYBOARD_BINDS, JAK2_MOUSE_BINDS);
  };
  const auto key = [](const std::string& name) { return "~[~5L" + name + "~]"; };
  auto keys = layout(Style::KEYBOARD);
  auto ps = layout(Style::PLAYSTATION);
  const auto buttons = text("<PAD_X><PAD_TRIANGLE><PAD_SQUARE><PAD_CIRCLE>");
  const auto triggers = text("<PAD_L1><PAD_L2><PAD_R1><PAD_R2>");
  check(translate_jak2(buttons + triggers, 0, ps, false) == buttons + triggers,
        "Keep the original PlayStation glyphs.");
  check(translate_jak2(buttons, 0, keys, false) ==
            key("SPACE") + key("R") + key("F/MMB") + key("E/RMB"),
        "Show action keys and mouse alternatives.");
  check(translate_jak2(triggers, 0, keys, true) ==
            key("Q") + key("1/M5") + key("P/M4") + key("O/LMB"),
        "Swap both triggers once, including mouse bindings.");
  check(translate_jak2(text("<PAD_ANALOG_ANY><PAD_ANALOG_UP_DOWN><PAD_ANALOG_LEFT_RIGHT>"),
                       0, keys, false) == key("WASD") + key("WS") + key("AD"),
        "Show board trick axes in movement order.");
  check(translate_jak2(buttons, 0, layout(Style::XBOX), false) ==
            key("A") + key("Y") + key("X") + key("B"),
        "Use Xbox face labels.");
  check(translate_jak2(buttons, 0, layout(Style::NINTENDO), false) ==
            key("B") + key("X") + key("Y") + key("A"),
        "Use Nintendo face labels.");
  std::swap(ps.buttons[PadData::CROSS], ps.buttons[PadData::CIRCLE]);
  check(translate_jak2(text("<PAD_X><PAD_CIRCLE>"), 0, ps, false) == text("<PAD_CIRCLE><PAD_X>"),
        "A remapped symbol is never translated a second time.");
  const auto phrase = text("Appuyer sur ") + text("<PAD_X>") + text(" ~%~6L+");
  keys.buttons[PadData::CROSS] = {Kind::CAP, "SHIFT+V"};
  check(translate_jak2(phrase, 0, keys, false) == text("Appuyer sur ") + key("SHIFT+V") + text(" ~%~6L+"),
        "Preserve non-button language bytes, line breaks and colors.");
  keys.buttons[PadData::CROSS] = {};
  check(translate_jak2(phrase, 0, keys, false) == phrase, "Retain a glyph when no usable binding exists.");
  return failures != 0;
}
