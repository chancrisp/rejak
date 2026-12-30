#include "input_prompts.h"

#include <algorithm>
#include <cmath>
#include <mutex>
#include <optional>
#include <tuple>

#include "common/util/font/font_utils.h"

#include "fmt/format.h"

namespace input_prompts {
namespace {

// Characters added to the font sheet. The game draws "\x01" followed by one of these with the
// entry at code + 239 of its large font table (see font.gc). 32 is left out: it would end a word.
enum Glyph : char {
  CAP_TOP_LEFT = 17,
  CAP_TOP,
  CAP_TOP_RIGHT,
  CAP_BOTTOM_LEFT,
  CAP_BOTTOM,
  CAP_BOTTOM_RIGHT,
  MOUSE_LEFT,
  MOUSE_RIGHT,
  MOUSE_MOVE,
  SMALL_A,
  SMALL_B,
  SMALL_X,
  SMALL_Y,
  LEFT_STICK,
  RIGHT_STICK,
  ARROW_UP = 33,
  ARROW_DOWN,
  ARROW_LEFT,
  ARROW_RIGHT,
};

// The two free rows of the sheet, ten cells each, in the order above.
constexpr int CELL_WIDTH = 24;
constexpr int CELL_HEIGHT = 32;
constexpr int FIRST_ROW = 13;

int glyph_cell(Glyph glyph) {
  return glyph - CAP_TOP_LEFT - (glyph > 32 ? 1 : 0);
}

// Colours added to the end of the game's list (see text.gc).
constexpr int COLOR_BAKED = 35;
constexpr int COLOR_KEY_TEXT = 36;
constexpr int COLOR_A = 37;
constexpr int COLOR_B = 38;
constexpr int COLOR_X = 39;
constexpr int COLOR_Y = 40;

const std::string PS_BUTTON_START = "~Y~22L<~Z~Y~";
const std::string PS_BUTTON_END = "~Z~Y~1L>~Z~Y~23L[~Z~+26H";

struct PsButton {
  Label::Kind kind;
  PadData::ButtonIndex button;
  const char* symbol;
};
constexpr PsButton PS_BUTTONS[] = {
    {Label::Kind::PS_CROSS, PadData::CROSS, "27L*"},
    {Label::Kind::PS_CIRCLE, PadData::CIRCLE, "25L@"},
    {Label::Kind::PS_SQUARE, PadData::SQUARE, "24L#"},
    {Label::Kind::PS_TRIANGLE, PadData::TRIANGLE, "26L;"},
};

std::string to_game_text(const std::string& utf8) {
  static const auto* font = get_font_bank(GameTextVersion::JAK1_V2);
  return font->convert_utf8_to_game(utf8);
}

/* -- naming ------------------------------------------------------------------------------------ */

std::string key_name(u32 key) {
  switch (key) {
    case SDLK_RETURN:
      return "ENTER";
    case SDLK_ESCAPE:
      return "ESC";
    case SDLK_LSHIFT:
      return "SHIFT";
    case SDLK_LCTRL:
      return "CTRL";
    case SDLK_LALT:
      return "ALT";
    case SDLK_LGUI:
      return "WIN";
    case SDLK_RSHIFT:
      return "RSHIFT";
    case SDLK_RCTRL:
      return "RCTRL";
    case SDLK_RALT:
      return "RALT";
    case SDLK_CAPSLOCK:
      return "CAPS";
    case SDLK_DELETE:
      return "DEL";
    case SDLK_INSERT:
      return "INS";
    case SDLK_PAGEUP:
      return "PGUP";
    case SDLK_PAGEDOWN:
      return "PGDN";
    // The font has few of these marks, and they would be hard to read anyway.
    case SDLK_COMMA:
      return "COMMA";
    case SDLK_PERIOD:
      return "PERIOD";
    case SDLK_APOSTROPHE:
      return "QUOTE";
    case SDLK_SEMICOLON:
      return "SEMICOLON";
    case SDLK_SLASH:
      return "SLASH";
    case SDLK_BACKSLASH:
      return "BACKSLASH";
    case SDLK_LEFTBRACKET:
      return "LBRACKET";
    case SDLK_RIGHTBRACKET:
      return "RBRACKET";
    case SDLK_GRAVE:
      return "GRAVE";
    case SDLK_MINUS:
      return "MINUS";
    case SDLK_EQUALS:
      return "EQUALS";
    default:
      break;
  }
  std::string name = SDL_GetKeyName(key);
  const auto ascii = [](const std::string& text) {
    return !text.empty() &&
           std::all_of(text.begin(), text.end(), [](char c) { return c >= ' ' && c < 127; });
  };
  if (!ascii(name) && (name.empty() || to_game_text(name) == name)) {
    // The font can't write it, so name the key by its place on the keyboard.
    name = SDL_GetScancodeName(SDL_GetScancodeFromKey(key, nullptr));
  }
  if (name.starts_with("Keypad ")) {
    name = "NUM" + name.substr(7);
  }
  std::string out;
  for (const char c : name) {
    if (c >= 'a' && c <= 'z') {
      out += char(c - 'a' + 'A');
    } else if (c < 0 || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == ' ') {
      out += c;
    }
  }
  return out.empty() ? "?" : out;
}

std::string with_modifiers(const InputModifiers& modifiers, const std::string& name) {
  std::string out;
  out += modifiers.need_ctrl ? "CTRL+" : "";
  out += modifiers.need_alt ? "ALT+" : "";
  out += modifiers.need_shift ? "SHIFT+" : "";
  out += modifiers.need_meta ? "WIN+" : "";
  return out + name;
}

Label key_label(u32 key, const InputModifiers& modifiers) {
  if (modifiers == InputModifiers()) {
    switch (key) {
      case SDLK_UP:
        return {Label::Kind::ARROW_UP};
      case SDLK_DOWN:
        return {Label::Kind::ARROW_DOWN};
      case SDLK_LEFT:
        return {Label::Kind::ARROW_LEFT};
      case SDLK_RIGHT:
        return {Label::Kind::ARROW_RIGHT};
      default:
        break;
    }
  }
  return {Label::Kind::CAP, with_modifiers(modifiers, key_name(key))};
}

Label mouse_label(u32 button, const InputModifiers& modifiers) {
  if (modifiers == InputModifiers()) {
    if (button == SDL_BUTTON_LEFT) {
      return {Label::Kind::MOUSE_LEFT};
    }
    if (button == SDL_BUTTON_RIGHT) {
      return {Label::Kind::MOUSE_RIGHT};
    }
  }
  return {Label::Kind::CAP, with_modifiers(modifiers, fmt::format("MOUSE{}", button))};
}

Label pad_button_label(SDL_GamepadButton button, const Device& device) {
  const bool playstation = device.style == Style::PLAYSTATION;
  const bool nintendo = device.style == Style::NINTENDO;
  const auto cap = [](const char* text) { return Label{Label::Kind::CAP, text}; };
  switch (device.face ? device.face(button) : SDL_GAMEPAD_BUTTON_LABEL_UNKNOWN) {
    case SDL_GAMEPAD_BUTTON_LABEL_A:
      return {Label::Kind::FACE_A};
    case SDL_GAMEPAD_BUTTON_LABEL_B:
      return {Label::Kind::FACE_B};
    case SDL_GAMEPAD_BUTTON_LABEL_X:
      return {Label::Kind::FACE_X};
    case SDL_GAMEPAD_BUTTON_LABEL_Y:
      return {Label::Kind::FACE_Y};
    case SDL_GAMEPAD_BUTTON_LABEL_CROSS:
      return {Label::Kind::PS_CROSS};
    case SDL_GAMEPAD_BUTTON_LABEL_CIRCLE:
      return {Label::Kind::PS_CIRCLE};
    case SDL_GAMEPAD_BUTTON_LABEL_SQUARE:
      return {Label::Kind::PS_SQUARE};
    case SDL_GAMEPAD_BUTTON_LABEL_TRIANGLE:
      return {Label::Kind::PS_TRIANGLE};
    default:
      break;
  }
  switch (button) {
    case SDL_GAMEPAD_BUTTON_SOUTH:
      return {playstation ? Label::Kind::PS_CROSS
              : nintendo  ? Label::Kind::FACE_B
                          : Label::Kind::FACE_A};
    case SDL_GAMEPAD_BUTTON_EAST:
      return {playstation ? Label::Kind::PS_CIRCLE
              : nintendo  ? Label::Kind::FACE_A
                          : Label::Kind::FACE_B};
    case SDL_GAMEPAD_BUTTON_WEST:
      return {playstation ? Label::Kind::PS_SQUARE
              : nintendo  ? Label::Kind::FACE_Y
                          : Label::Kind::FACE_X};
    case SDL_GAMEPAD_BUTTON_NORTH:
      return {playstation ? Label::Kind::PS_TRIANGLE
              : nintendo  ? Label::Kind::FACE_X
                          : Label::Kind::FACE_Y};
    case SDL_GAMEPAD_BUTTON_LEFT_SHOULDER:
      return cap(playstation ? "L1" : nintendo ? "L" : "LB");
    case SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER:
      return cap(playstation ? "R1" : nintendo ? "R" : "RB");
    case SDL_GAMEPAD_BUTTON_LEFT_STICK:
      return cap(playstation ? "L3" : "LS");
    case SDL_GAMEPAD_BUTTON_RIGHT_STICK:
      return cap(playstation ? "R3" : "RS");
    case SDL_GAMEPAD_BUTTON_START:
      if (device.type == SDL_GAMEPAD_TYPE_PS4 || device.type == SDL_GAMEPAD_TYPE_PS5) {
        return cap("OPTIONS");
      }
      if (device.type == SDL_GAMEPAD_TYPE_XBOXONE) {
        return cap("MENU");
      }
      return cap(nintendo ? "PLUS" : "START");
    case SDL_GAMEPAD_BUTTON_BACK:
      return cap(nintendo ? "MINUS" : playstation ? "SELECT" : "BACK");
    case SDL_GAMEPAD_BUTTON_DPAD_UP:
      return {Label::Kind::ARROW_UP};
    case SDL_GAMEPAD_BUTTON_DPAD_DOWN:
      return {Label::Kind::ARROW_DOWN};
    case SDL_GAMEPAD_BUTTON_DPAD_LEFT:
      return {Label::Kind::ARROW_LEFT};
    case SDL_GAMEPAD_BUTTON_DPAD_RIGHT:
      return {Label::Kind::ARROW_RIGHT};
    case SDL_GAMEPAD_BUTTON_LEFT_PADDLE1:
    case SDL_GAMEPAD_BUTTON_LEFT_PADDLE2:
    case SDL_GAMEPAD_BUTTON_RIGHT_PADDLE1:
    case SDL_GAMEPAD_BUTTON_RIGHT_PADDLE2:
      return cap("PADDLE");
    case SDL_GAMEPAD_BUTTON_TOUCHPAD:
      return cap("TOUCHPAD");
    default:
      return {Label::Kind::CAP, fmt::format("BUTTON{}", int(button))};
  }
}

Label pad_axis_label(int axis, const Device& device) {
  const bool left = axis == SDL_GAMEPAD_AXIS_LEFT_TRIGGER;
  if (!left && axis != SDL_GAMEPAD_AXIS_RIGHT_TRIGGER) {
    return {Label::Kind::CAP, fmt::format("AXIS{}", axis)};
  }
  switch (device.style) {
    case Style::PLAYSTATION:
      return {Label::Kind::CAP, left ? "L2" : "R2"};
    case Style::NINTENDO:
      return {Label::Kind::CAP, left ? "ZL" : "ZR"};
    default:
      return {Label::Kind::CAP, left ? "LT" : "RT"};
  }
}

struct Binding {
  u32 code;
  InputModifiers modifiers;
};

/// The binding to show when there are several: the plainest one, and always the same one.
std::optional<Binding> find_binding(
    const std::unordered_map<u32, std::vector<InputBinding>>& bindings,
    int pad_index,
    std::optional<bool> minimum = {}) {
  const auto order = [](const Binding& binding) {
    const auto& m = binding.modifiers;
    return std::tuple(m.need_shift + m.need_ctrl + m.need_alt + m.need_meta, binding.code);
  };
  std::optional<Binding> best;
  for (const auto& [code, list] : bindings) {
    for (const auto& bind : list) {
      const Binding found{code, bind.modifiers};
      if (bind.pad_data_index == pad_index && (!minimum || bind.minimum_in_range == *minimum) &&
          (!best || order(found) < order(*best))) {
        best = found;
      }
    }
  }
  return best;
}

}  // namespace

Prompts read_bindings(const Device& device,
                      const InputBindingGroups* controller,
                      const InputBindingGroups& keyboard,
                      const InputBindingGroups& mouse) {
  Prompts out;
  out.style = device.style;
  if (device.style != Style::KEYBOARD) {
    for (int i = 0; i < int(out.buttons.size()); i++) {
      if (!controller) {
        break;
      }
      if (const auto button = find_binding(controller->buttons, i)) {
        out.buttons[i] = pad_button_label(SDL_GamepadButton(button->code), device);
      } else if (const auto axis = find_binding(controller->button_axii, i)) {
        out.buttons[i] = pad_axis_label(int(axis->code), device);
      }
    }
    out.move = {{Label::Kind::LEFT_STICK}};
    out.look = {{Label::Kind::RIGHT_STICK}};
    return out;
  }

  for (int i = 0; i < int(out.buttons.size()); i++) {
    if (const auto key = find_binding(keyboard.buttons, i)) {
      out.buttons[i] = key_label(key->code, key->modifiers);
      if (device.mouse_buttons && device.include_mouse_alternates) {
        if (const auto second = find_binding(mouse.buttons, i)) {
          out.mouse_alternates[i] = mouse_label(second->code, second->modifiers);
        }
      }
    } else if (const auto button =
                   device.mouse_buttons ? find_binding(mouse.buttons, i) : std::nullopt) {
      out.buttons[i] = mouse_label(button->code, button->modifiers);
    }
  }
  const auto add = [&](std::vector<Label>& list, int axis, bool minimum) {
    if (const auto key = find_binding(keyboard.analog_axii, axis, minimum)) {
      list.push_back(key_label(key->code, key->modifiers));
    }
  };
  add(out.move, PadData::LEFT_Y, true);
  add(out.move, PadData::LEFT_X, true);
  add(out.move, PadData::LEFT_Y, false);
  add(out.move, PadData::LEFT_X, false);
  if (device.mouse_look) {
    out.look = {{Label::Kind::MOUSE_MOVE}};
  } else {
    add(out.look, PadData::RIGHT_X, true);
    add(out.look, PadData::RIGHT_X, false);
  }
  return out;
}

/* -- sharing between threads ------------------------------------------------------------------- */

namespace {
std::mutex g_mutex;
std::shared_ptr<const Prompts> g_current;
}  // namespace

std::shared_ptr<const Prompts> current() {
  const std::lock_guard lock(g_mutex);
  if (!g_current) {
    Device pad;
    g_current = std::make_shared<const Prompts>(
        read_bindings(pad, &DEFAULT_CONTROLLER_BINDS, DEFAULT_KEYBOARD_BINDS, DEFAULT_MOUSE_BINDS));
  }
  return g_current;
}

void publish(Prompts prompts) {
  const std::lock_guard lock(g_mutex);
  if (!g_current || *g_current != prompts) {
    g_current = std::make_shared<const Prompts>(std::move(prompts));
  }
}

/* -- text -------------------------------------------------------------------------------------- */

float char_width(int c) {
  // The start of the game's *font24-table*, from character 16 to 95.
  // clang-format off
  static constexpr float WIDTHS[] = {
      12, 12, 19.5, 15, 12, 12, 12, 9, 19, 12, 24, 24, 24, 20, 24, 20,
      15, 8, 10, 22.5, 24, 20, 24, 24, 10, 9, 22.5, 16, 7, 16, 9, 15,
      22, 10, 16, 15, 19, 19, 18, 17, 17, 16, 8, 22.5, 9, 20, 9, 18,
      22.5, 19, 19, 19, 21, 19, 18, 20, 20, 11, 16, 21, 17, 23, 18, 21,
      19, 22, 20, 20, 20, 22, 23, 23, 23, 23, 20, 24, 24, 24, 24, 24,
  };
  // clang-format on
  return c >= 16 && c < 96 ? WIDTHS[c - 16] : CELL_WIDTH;
}

namespace {

/// How far the game moves along after drawing this text.
float text_width(const std::string& text, const CharWidth& width) {
  float x = 0;
  float saved = 0;
  for (size_t i = 0; i < text.size(); i++) {
    const u8 c = text[i];
    if (c != '~' || i + 1 >= text.size()) {
      x += width(c);
      continue;
    }
    i++;
    if (text[i] == 'Y') {
      saved = x;
      continue;
    }
    if (text[i] == 'Z') {
      x = saved;
      continue;
    }
    float sign = 0;
    if (text[i] == '+' || text[i] == '-') {
      sign = text[i] == '+' ? 1 : -1;
      i++;
    }
    int number = 0;
    while (i < text.size() && text[i] >= '0' && text[i] <= '9') {
      number = number * 10 + text[i++] - '0';
    }
    if (i < text.size() && text[i] == 'H') {
      x = sign == 0 ? number : x + sign * number;
    }
  }
  return x;
}

std::string at(int x, int y, int color, const std::string& text) {
  std::string out = "~Y";
  if (x) {
    out += fmt::format("~+{}H", x);
  }
  if (y) {
    out += fmt::format("~{}{}V", y < 0 ? '-' : '+', std::abs(y));
  }
  return out + fmt::format("~{}L{}~Z", color, text);
}

std::string glyph(Glyph g) {
  return {'\x01', char(g)};
}

// One cell of the sheet is 24 wide and 16 high here. A cap is a little taller than a line of text.
constexpr int CAP_UP = 2;
constexpr int CAP_DOWN = 4;
constexpr int CAP_MARGIN = 7;
constexpr int CAP_MIN_WIDTH = 32;

std::string cap(int width) {
  std::string out;
  for (const auto& [y, left, middle, right] :
       {std::tuple(-CAP_UP, CAP_TOP_LEFT, CAP_TOP, CAP_TOP_RIGHT),
        std::tuple(CAP_DOWN, CAP_BOTTOM_LEFT, CAP_BOTTOM, CAP_BOTTOM_RIGHT)}) {
    out += at(0, y, COLOR_BAKED, glyph(left));
    for (int x = CELL_WIDTH - 1; x < width - CELL_WIDTH; x += CELL_WIDTH - 1) {
      out += at(x, y, COLOR_BAKED, glyph(middle));
    }
    out += at(width - CELL_WIDTH, y, COLOR_BAKED, glyph(right));
  }
  return out;
}

std::string advance(int width) {
  return fmt::format("~+{}H", width);
}

std::string disc(int color, const std::string& symbol) {
  return "~Y~22L<~Z" + at(0, 0, color, symbol) + "~Y~1L>~Z~Y~23L[~Z" + advance(26);
}

}  // namespace

std::string draw(const Label& label, const CharWidth& width) {
  const auto arrow = [](Glyph g) {
    return cap(CAP_MIN_WIDTH) + at((CAP_MIN_WIDTH - CELL_WIDTH) / 2, 0, COLOR_BAKED, glyph(g)) +
           advance(CAP_MIN_WIDTH + 2);
  };
  switch (label.kind) {
    case Label::Kind::NONE:
      return "-";
    case Label::Kind::CAP: {
      const auto text = to_game_text(label.text);
      const float text_size = text_width(text, width);
      const int size = std::max(CAP_MIN_WIDTH, int(std::ceil(text_size)) + CAP_MARGIN * 2);
      return cap(size) + at(int(std::lround((size - text_size) / 2)), 0, COLOR_KEY_TEXT, text) +
             advance(size + 2);
    }
    case Label::Kind::ARROW_UP:
      return arrow(ARROW_UP);
    case Label::Kind::ARROW_DOWN:
      return arrow(ARROW_DOWN);
    case Label::Kind::ARROW_LEFT:
      return arrow(ARROW_LEFT);
    case Label::Kind::ARROW_RIGHT:
      return arrow(ARROW_RIGHT);
    case Label::Kind::MOUSE_LEFT:
      return at(0, 0, COLOR_BAKED, glyph(MOUSE_LEFT)) + advance(26);
    case Label::Kind::MOUSE_RIGHT:
      return at(0, 0, COLOR_BAKED, glyph(MOUSE_RIGHT)) + advance(26);
    case Label::Kind::MOUSE_MOVE:
      return at(0, 0, COLOR_BAKED, glyph(MOUSE_MOVE)) + advance(26);
    case Label::Kind::FACE_A:
      return disc(COLOR_A, glyph(SMALL_A));
    case Label::Kind::FACE_B:
      return disc(COLOR_B, glyph(SMALL_B));
    case Label::Kind::FACE_X:
      return disc(COLOR_X, glyph(SMALL_X));
    case Label::Kind::FACE_Y:
      return disc(COLOR_Y, glyph(SMALL_Y));
    case Label::Kind::LEFT_STICK:
      return disc(COLOR_BAKED, glyph(LEFT_STICK));
    case Label::Kind::RIGHT_STICK:
      return disc(COLOR_BAKED, glyph(RIGHT_STICK));
    default:
      for (const auto& button : PS_BUTTONS) {
        if (button.kind == label.kind) {
          return PS_BUTTON_START + button.symbol + PS_BUTTON_END;
        }
      }
      return "-";
  }
}

std::string draw(const std::vector<Label>& labels, const CharWidth& width) {
  std::string out;
  for (const auto& label : labels) {
    out += draw(label, width);
  }
  return out;
}

std::string draw_menu_input(MenuInput input, const Prompts& prompts) {
  const bool keys = prompts.style == Style::KEYBOARD;
  const auto& buttons = prompts.buttons;
  const auto button = [&](PadData::ButtonIndex primary, PadData::ButtonIndex alternate) {
    return draw(buttons[primary].kind == Label::Kind::NONE ? buttons[alternate] : buttons[primary]);
  };
  switch (input) {
    case MenuInput::NAVIGATE:
    case MenuInput::ADJUST: {
      if (!keys) {
        return draw(prompts.move);
      }
      // read_bindings orders movement up, left, down, right. If an axis has been unbound
      // the list is compacted, so show the D-pad bindings instead of guessing positions.
      const bool horizontal = input == MenuInput::ADJUST;
      if (prompts.move.size() == 4) {
        const int first = horizontal ? 1 : 0;
        const auto pair = draw(prompts.move[first]) + draw(prompts.move[first + 2]);
        // The size of *menu-prompt-key* in progress-pc.gc.
        constexpr size_t MENU_KEY_CAPACITY = 440;
        if (pair.size() < MENU_KEY_CAPACITY) {
          return pair;
        }
      }
      return horizontal ? draw(buttons[PadData::DPAD_LEFT]) + draw(buttons[PadData::DPAD_RIGHT])
                        : draw(buttons[PadData::DPAD_UP]) + draw(buttons[PadData::DPAD_DOWN]);
    }
    case MenuInput::CONFIRM:
      return keys ? draw(Label{Label::Kind::CAP, "ENTER"})
                  : button(PadData::CROSS, PadData::CIRCLE);
    case MenuInput::BACK:
      return keys ? draw(Label{Label::Kind::CAP, "ESC"})
                  : button(PadData::SQUARE, PadData::TRIANGLE);
    case MenuInput::OPTIONS:
      return keys ? draw(Label{Label::Kind::CAP, "ENTER"}) : draw(buttons[PadData::CIRCLE]);
    case MenuInput::RESUME:
      return keys ? draw(Label{Label::Kind::CAP, "ESC"}) : draw(buttons[PadData::START]);
  }
  return {};
}

std::string translate(const std::string& text,
                      int text_id,
                      const Prompts& prompts,
                      const CharWidth& width) {
  std::string out = text;
  const auto replace = [&](const std::string& from, const std::string& to) {
    for (size_t at = 0; (at = out.find(from, at)) != std::string::npos; at += to.size()) {
      out.replace(at, from.size(), to);
    }
  };

  if (text_id == TEXT_PRESS_START) {
    const auto start = prompts.style == Style::KEYBOARD ? Label{Label::Kind::CAP, "ENTER"}
                                                        : prompts.buttons[PadData::START];
    replace("START", draw(start, width));
    return out;
  }
  if (prompts.style == Style::KEYBOARD) {
    if (text_id == TEXT_MOVE_DPAD || text_id == TEXT_WARP_GATE) {
      std::vector<Label> keys;
      for (const auto button :
           {PadData::DPAD_LEFT, PadData::DPAD_RIGHT, PadData::DPAD_UP, PadData::DPAD_DOWN}) {
        if (text_id == TEXT_MOVE_DPAD || button == PadData::DPAD_LEFT ||
            button == PadData::DPAD_RIGHT) {
          keys.push_back(prompts.buttons[button]);
        }
      }
      const auto drawn = draw(keys, width);
      // What each language on the disc calls it.
      for (const auto* words : {"DIRECTIONAL BUTTONS", "TOUCHES DIRECTIONNELLES", "RICHTUNGSTASTEN",
                                "BOTONES DE DIRECCI\u00d3N", "TASTI DIREZIONALI",
                                "BOT\u00d3NS DE DIRECCI\u00d3N", "D-PAD"}) {
        const auto before = out;
        replace(to_game_text(words), drawn);
        if (out != before) {
          break;
        }
      }
    }
  }

  // Every button is found first, as one button's picture may stand for another's action.
  std::string result;
  size_t done = 0;
  while (true) {
    const size_t start = out.find(PS_BUTTON_START, done);
    if (start == std::string::npos) {
      break;
    }
    const size_t symbol = start + PS_BUTTON_START.size();
    const PsButton* found = nullptr;
    for (const auto& button : PS_BUTTONS) {
      if (out.compare(symbol, 4, button.symbol) == 0 &&
          out.compare(symbol + 4, PS_BUTTON_END.size(), PS_BUTTON_END) == 0) {
        found = &button;
      }
    }
    if (!found) {
      result.append(out, done, symbol - done);
      done = symbol;
      continue;
    }
    result.append(out, done, start - done);
    result += draw(prompts.buttons[found->button], width);
    done = symbol + 4 + PS_BUTTON_END.size();
  }
  return result + out.substr(done);
}

/* -- pictures ---------------------------------------------------------------------------------- */

namespace {

struct Color {
  float r = 0, g = 0, b = 0, a = 0;  // 0 to 1, not premultiplied
};

Color over(const Color& top, const Color& bottom) {
  const float a = top.a + bottom.a * (1 - top.a);
  if (a <= 0) {
    return {};
  }
  const auto mix = [&](float t, float b) { return (t * top.a + b * bottom.a * (1 - top.a)) / a; };
  return {mix(top.r, bottom.r), mix(top.g, bottom.g), mix(top.b, bottom.b), a};
}

Color rgb(u32 hex, float a = 1) {
  return {float(hex >> 16 & 255) / 255, float(hex >> 8 & 255) / 255, float(hex & 255) / 255, a};
}

Color blend(const Color& from, const Color& to, float amount) {
  const float t = std::clamp(amount, 0.f, 1.f);
  return {from.r + (to.r - from.r) * t, from.g + (to.g - from.g) * t, from.b + (to.b - from.b) * t,
          from.a + (to.a - from.a) * t};
}

constexpr u32 OUTLINE = 0x2a1a0e;
constexpr u32 FACE_TOP = 0xf6ecd2;
constexpr u32 FACE_BOTTOM = 0xdcc9a0;
constexpr u32 SIDE = 0x94764a;
constexpr u32 LIT = 0xe0701c;

/// Distance to the edge of a rounded box, negative inside.
float box(float x, float y, float left, float top, float right, float bottom, float radius) {
  const float dx = std::max(left + radius - x, x - (right - radius));
  const float dy = std::max(top + radius - y, y - (bottom - radius));
  return std::hypot(std::max(dx, 0.f), std::max(dy, 0.f)) + std::min(std::max(dx, dy), 0.f) -
         radius;
}

/// A key seen from slightly above. `unit` is the size of one pixel of the font sheet.
Color cap_at(float x, float y, float width, float height, float unit) {
  if (box(x, y, 0, 0, width, height, 6 * unit) > 0) {
    return {};
  }
  if (box(x, y, 1.5f * unit, 1.5f * unit, width - 1.5f * unit, height - 1.5f * unit, 4.5f * unit) >
      0) {
    return rgb(OUTLINE);
  }
  if (box(x, y, 1.5f * unit, 1.5f * unit, width - 1.5f * unit, height - 6 * unit, 4.5f * unit) >
      0) {
    return rgb(SIDE);
  }
  return blend(rgb(FACE_TOP), rgb(FACE_BOTTOM), y / height);
}

Color mouse_at(float x, float y, float width, float height, float unit, int lit) {
  const float radius = width * 0.48f;
  if (box(x, y, 0, 0, width, height, radius) > 0) {
    return {};
  }
  const float line = 1.4f * unit;
  const float split = height * 0.42f;
  if (box(x, y, line, line, width - line, height - line, radius - line) > 0 ||
      std::abs(y - split) < line / 2 || (y < split && std::abs(x - width / 2) < line / 2)) {
    return rgb(OUTLINE);
  }
  if (y < split && ((lit < 0 && x < width / 2) || (lit > 0 && x > width / 2))) {
    return rgb(LIT);
  }
  return blend(rgb(FACE_TOP), rgb(FACE_BOTTOM), y / height);
}

/// An arrow head pointing right with its tip at `size`, centred on y = 0.
bool in_triangle(float x, float y, float size) {
  return x >= 0 && x <= size && std::abs(y) <= (size - x) * 1.1f;
}

/// An arrow with a stem in a square from -1 to 1.
bool in_arrow(float x, float y, int direction) {
  float along = 0, across = 0;
  switch (direction) {
    case 0:
      along = -y, across = x;
      break;
    case 1:
      along = y, across = x;
      break;
    case 2:
      along = -x, across = y;
      break;
    default:
      along = x, across = y;
  }
  return (along >= 0 && along <= 1 && std::abs(across) <= 1 - along) ||
         (along >= -1 && along < 0 && std::abs(across) <= 0.34f);
}

using Paint = std::function<Color(float, float)>;

u32 pack(const Color& color) {
  const auto byte = [](float v, float scale) {
    return u32(std::lround(std::clamp(v, 0.f, 1.f) * scale));
  };
  // As on the PS2, an alpha of 128 is solid.
  return byte(color.r, 255) | byte(color.g, 255) << 8 | byte(color.b, 255) << 16 |
         byte(color.a, 128) << 24;
}

/// Average 16 samples in each pixel.
Color smooth(const Paint& paint, float x, float y) {
  Color sum;
  for (int i = 0; i < 16; i++) {
    const auto c = paint(x + (i % 4 + 0.5f) / 4, y + (i / 4 + 0.5f) / 4);
    sum.r += c.r * c.a;
    sum.g += c.g * c.a;
    sum.b += c.b * c.a;
    sum.a += c.a;
  }
  return sum.a <= 0 ? Color{} : Color{sum.r / sum.a, sum.g / sum.a, sum.b / sum.a, sum.a / 16};
}

/// How solid the font sheet is at a point inside the cell of a character.
float font_at(const std::vector<u32>& font, int c, float x, float y) {
  if (c < 16 || c > 127 || x < 0 || y < 0 || x > CELL_WIDTH - 1 || y > CELL_HEIGHT - 1) {
    return 0;
  }
  const float px = (c - 16) % 10 * CELL_WIDTH + 1 + x - 0.5f;
  const float py = (c - 16) / 10 * CELL_HEIGHT + 1 + y - 0.5f;
  const int x0 = int(std::floor(px)), y0 = int(std::floor(py));
  const auto sample = [&](int sx, int sy) {
    sx = std::clamp(sx, 0, FONT_WIDTH - 1);
    sy = std::clamp(sy, 0, FONT_HEIGHT - 1);
    return float(font[size_t(sy) * FONT_WIDTH + sx] >> 24) / 128;
  };
  const float fx = px - x0, fy = py - y0;
  return std::min(1.f, (sample(x0, y0) * (1 - fx) + sample(x0 + 1, y0) * fx) * (1 - fy) +
                           (sample(x0, y0 + 1) * (1 - fx) + sample(x0 + 1, y0 + 1) * fx) * fy);
}

// Capital letters fill rows 3 to 26 of their cell.
constexpr float LETTER_MIDDLE = 14.f;
constexpr float LETTER_HEIGHT = 23.f;

/// How solid a line of text is, with its middle at 0, 0 and letters `height` high.
float text_at(const std::string& text,
              const std::vector<u32>& font,
              const CharWidth& width,
              float x,
              float y,
              float height) {
  const float scale = LETTER_HEIGHT / height;
  // The sheet's 23 columns are drawn 24 wide.
  const float squeeze = float(CELL_WIDTH - 1) / CELL_WIDTH;
  float pen = -text_width(text, width) / 2;
  float out = 0;
  float saved = pen, down = 0;
  for (size_t i = 0; i < text.size(); i++) {
    const u8 c = text[i];
    if (c == '~' && i + 1 < text.size()) {
      // Accents: "~Y~-22H~-5V\x12~Z".
      i++;
      if (text[i] == 'Y') {
        saved = pen;
      } else if (text[i] == 'Z') {
        pen = saved;
        down = 0;
      } else {
        const float sign = text[i] == '-' ? -1.f : 1.f;
        int number = 0;
        for (i++; i < text.size() && text[i] >= '0' && text[i] <= '9'; i++) {
          number = number * 10 + text[i] - '0';
        }
        if (i < text.size() && text[i] == 'H') {
          pen += sign * number;
        } else if (i < text.size() && text[i] == 'V') {
          down += sign * number * 2;
        }
      }
      continue;
    }
    out = std::max(out,
                   font_at(font, c, (x * scale - pen) * squeeze, y * scale + LETTER_MIDDLE - down));
    pen += width(c);
  }
  return out;
}

}  // namespace

void add_font_glyphs(std::vector<u32>& pixels) {
  if (pixels.size() != size_t(FONT_WIDTH) * FONT_HEIGHT) {
    return;
  }
  const auto original = pixels;
  // The game draws columns 1 to 24 and rows 1 to 32 of a cell.
  const auto add = [&](Glyph g, const Paint& paint, bool to_edges = false) {
    const int cell = glyph_cell(g);
    const int left = cell % 10 * CELL_WIDTH;
    const int top = (FIRST_ROW + cell / 10) * CELL_HEIGHT;
    for (int y = to_edges ? 0 : 1; y < CELL_HEIGHT; y++) {
      for (int x = to_edges ? 0 : 1; x < CELL_WIDTH; x++) {
        pixels[size_t(top + y) * FONT_WIDTH + left + x] =
            pack(smooth(paint, float(x) - 1, float(y) - 1));
      }
    }
  };

  // The six pieces of a cap. Drawn at -CAP_UP and CAP_DOWN lines, its halves meet in the middle.
  constexpr float overlap = CELL_HEIGHT - (CAP_UP + CAP_DOWN) * 2;
  constexpr float cap_width = (CELL_WIDTH - 1) * 3;
  constexpr float cap_height = (CELL_HEIGHT - 1) * 2 - overlap;
  for (int i = 0; i < 6; i++) {
    const float x = float(i % 3) * (CELL_WIDTH - 1);
    const float y = i < 3 ? 0 : (CAP_UP + CAP_DOWN) * 2;
    // Pieces run on past their cell so no gap shows between them.
    add(
        Glyph(CAP_TOP_LEFT + i),
        [=](float px, float py) { return cap_at(px + x, py + y, cap_width, cap_height, 1); }, true);
  }

  constexpr float middle_x = (CELL_WIDTH - 1) / 2.f;
  constexpr float body_width = 19, body_height = 28;
  add(MOUSE_LEFT, [](float x, float y) {
    return mouse_at(x - (middle_x - body_width / 2), y, body_width, body_height, 1, -1);
  });
  add(MOUSE_RIGHT, [](float x, float y) {
    return mouse_at(x - (middle_x - body_width / 2), y, body_width, body_height, 1, 1);
  });
  add(MOUSE_MOVE, [](float x, float y) {
    const float side = std::abs(x - middle_x) - 8.2f;
    if (in_triangle(side, y - 14, 3.3f)) {
      return rgb(FACE_TOP);
    }
    if (side > -0.4f && in_triangle(side, y - 14, 4.4f)) {
      return rgb(OUTLINE);
    }
    return mouse_at(x - (middle_x - 7.5f), y - 1.5f, 15, 25, 1, 0);
  });

  // The game's round button is 22 wide and 29 high in the sheet, with its middle at 11, 14.
  const auto letter = [&](char c, float height) {
    return [&original, c, height](float x, float y) {
      const CharWidth centred = [](int) { return 20.f; };
      return rgb(0xffffff,
                 text_at(std::string(1, c), original, centred, x - 10.6f, y - 14, height));
    };
  };
  add(SMALL_A, letter('A', 17));
  add(SMALL_B, letter('B', 17));
  add(SMALL_X, letter('X', 17));
  add(SMALL_Y, letter('Y', 17));
  for (const auto& [g, c] : {std::pair(LEFT_STICK, 'L'), std::pair(RIGHT_STICK, 'R')}) {
    add(g, [paint = letter(c, 13)](float x, float y) {
      const float from_middle = std::hypot((x - 10.8f) / 9.f, (y - 14) / 12.f);
      const Color ring = rgb(FACE_BOTTOM, from_middle > 0.84f && from_middle < 1 ? 1.f : 0.f);
      auto text = paint(x, y);
      const auto cream = rgb(FACE_TOP, text.a);
      return over(cream, ring);
    });
  }
  for (int direction = 0; direction < 4; direction++) {
    add(Glyph(ARROW_UP + direction), [=](float x, float y) {
      return rgb(OUTLINE, in_arrow((x - middle_x) / 8.5f, (y - 14) / 9.5f, direction) ? 1.f : 0.f);
    });
  }
}

std::vector<u32> draw_menu_button(const Label& label,
                                  const std::vector<u32>& plain,
                                  int size,
                                  int scale,
                                  const std::vector<u32>& font,
                                  const CharWidth& width) {
  const auto background = [&](float x, float y) {
    const float px = x / scale - 0.5f, py = y / scale - 0.5f;
    const int x0 = int(std::floor(px)), y0 = int(std::floor(py));
    const float fx = px - x0, fy = py - y0;
    Color sum;
    for (int i = 0; i < 4; i++) {
      const int sx = std::clamp(x0 + i % 2, 0, size - 1), sy = std::clamp(y0 + i / 2, 0, size - 1);
      const u32 p = plain[size_t(sy) * size + sx];
      const float a = (i % 2 ? fx : 1 - fx) * (i / 2 ? fy : 1 - fy) * float(p >> 24) / 128;
      sum.r += float(p & 255) / 255 * a;
      sum.g += float(p >> 8 & 255) / 255 * a;
      sum.b += float(p >> 16 & 255) / 255 * a;
      sum.a += a;
    }
    return sum.a <= 0 ? Color{} : Color{sum.r / sum.a, sum.g / sum.a, sum.b / sum.a, sum.a};
  };

  const float middle = size / 2.f;
  const auto text = label.kind == Label::Kind::CAP ? to_game_text(label.text) : std::string();
  // Long key names get a cap as wide as the button, and smaller letters.
  const float text_size = text_width(text, width);
  const float letters =
      text.empty() ? 0 : std::min(20.f, (size - 11.f) / text_size * LETTER_HEIGHT);
  const float cap_height = std::max(24.f, letters + 14);
  const float cap_width =
      std::clamp(text_size * letters / LETTER_HEIGHT + 10, cap_height, float(size));
  const auto letter = [&](char c, u32 color, float x, float y) {
    const CharWidth centred = [](int) { return 20.f; };
    return rgb(color, text_at(std::string(1, c), font, centred, x, y, 25));
  };

  const Paint symbol = [&](float px, float py) -> Color {
    const float x = px / scale - middle, y = py / scale - middle;
    switch (label.kind) {
      case Label::Kind::CAP: {
        const auto key = cap_at(x + cap_width / 2, y + cap_height / 2, cap_width, cap_height, 1);
        // The face sits above the side of the key.
        return over(rgb(OUTLINE, text_at(text, font, width, x, y + 2.25f, letters)), key);
      }
      case Label::Kind::ARROW_UP:
      case Label::Kind::ARROW_DOWN:
      case Label::Kind::ARROW_LEFT:
      case Label::Kind::ARROW_RIGHT: {
        const int direction = int(label.kind) - int(Label::Kind::ARROW_UP);
        const bool arrow = in_arrow(x / 9, (y + 2.25f) / 9, direction);
        return over(rgb(OUTLINE, arrow ? 1.f : 0.f), cap_at(x + 17, y + 17, 34, 34, 1));
      }
      case Label::Kind::MOUSE_LEFT:
      case Label::Kind::MOUSE_RIGHT:
        return mouse_at(x + 12, y + 18, 24, 36, 1.2f,
                        label.kind == Label::Kind::MOUSE_LEFT ? -1 : 1);
      case Label::Kind::FACE_A:
        return letter('A', 0x5fd35a, x, y);
      case Label::Kind::FACE_B:
        return letter('B', 0xf0564a, x, y);
      case Label::Kind::FACE_X:
        return letter('X', 0x5aa8f5, x, y);
      case Label::Kind::FACE_Y:
        return letter('Y', 0xf5d04a, x, y);
      default:
        return {};
    }
  };

  const int out_size = size * scale;
  std::vector<u32> out(size_t(out_size) * out_size);
  for (int y = 0; y < out_size; y++) {
    for (int x = 0; x < out_size; x++) {
      out[size_t(y) * out_size + x] =
          pack(over(smooth(symbol, float(x), float(y)), background(x + 0.5f, y + 0.5f)));
    }
  }
  return out;
}

}  // namespace input_prompts
