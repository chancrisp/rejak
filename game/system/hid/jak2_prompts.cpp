#include "input_prompts.h"

#include "common/util/font/font_utils.h"

namespace input_prompts {
namespace {
using Kind = Label::Kind;
using Button = PadData::ButtonIndex;
// The PAD_* sequences and keyboard alphabet match in the two font banks.
constexpr int JAK2_TITLE_PROMPT = 0x132;
constexpr int JAK3_TITLE_PROMPT = 0x33;

std::string encode(const std::string& text) {
  static const auto* font = get_font_bank(GameTextVersion::JAK2);
  return font->convert_utf8_to_game(text);
}

// Jak II already uses the part of the font sheet that contains the Jak 1 keycaps.
// Use its own button art and render other labels in the tutorial highlight color.
std::string label_text(const Label& label) {
  switch (label.kind) {
    case Kind::CAP:
      if (label.text == "MOUSE2") {
        return "MMB";
      }
      if (label.text == "MOUSE4" || label.text == "MOUSE5") {
        return "M" + label.text.substr(5);
      }
      return encode(label.text);
    case Kind::MOUSE_MOVE: return "MOUSE";
    case Kind::MOUSE_LEFT: return "LMB";
    case Kind::MOUSE_RIGHT: return "RMB";
    case Kind::ARROW_UP: return "UP";
    case Kind::ARROW_DOWN: return "DOWN";
    case Kind::ARROW_LEFT: return "LEFT";
    case Kind::ARROW_RIGHT: return "RIGHT";
    case Kind::FACE_A: return "A";
    case Kind::FACE_B: return "B";
    case Kind::FACE_X: return "X";
    case Kind::FACE_Y: return "Y";
    case Kind::PS_CROSS: return encode("<PAD_X>");
    case Kind::PS_CIRCLE: return encode("<PAD_CIRCLE>");
    case Kind::PS_SQUARE: return encode("<PAD_SQUARE>");
    case Kind::PS_TRIANGLE: return encode("<PAD_TRIANGLE>");
    case Kind::LEFT_STICK: return "LS";
    case Kind::RIGHT_STICK: return "RS";
    default: return {};
  }
}

std::string highlight(const std::string& text) {
  return text.empty() || text.starts_with("~Y") ? text : "~[~5L" + text + "~]";
}

std::string row(const std::vector<Label>& labels) {
  std::string result;
  for (const auto& label : labels) {
    auto text = label_text(label);
    if (!result.empty() && (text.size() > 1 || labels.front().text.size() > 1)) {
      result += "/";
    }
    result += text;
  }
  return highlight(result);
}

std::string button(const Prompts& prompts, u32 index) {
  const auto& label = prompts.buttons.at(index);
  auto text = label_text(label);
  if (prompts.style == Style::PLAYSTATION && label.kind == Kind::CAP &&
      (text == "R1" || text == "L1" || text == "R2" || text == "L2")) {
    return encode("<PAD_" + text + ">");
  }
  const auto other = label_text(prompts.mouse_alternates.at(index));
  if (!other.empty() && !text.empty() && text.size() + other.size() <= 8) {
    text += "/" + other;
  }
  return highlight(text);
}

enum Extra { MOVE = 16, LOOK, HORIZONTAL, VERTICAL, DPAD };
struct Picture {
  std::string bytes;
  u32 index;
};

// Several Jak 3 disc strings use the same button parts as Jak II with a
// different palette. Match the complete picture so nearby color commands,
// controller art and translated text stay intact.
std::vector<Picture> jak3_pictures(const std::vector<Picture>& standard) {
  auto pictures = standard;
  for (const auto& picture : standard) {
    if (picture.index != Button::L1 && picture.index != Button::L2 &&
        picture.index != Button::R1 && picture.index != Button::R2) {
      continue;
    }
    auto bytes = picture.bytes;
    const auto at = bytes.find("~1L");
    if (at != std::string::npos) {
      pictures.push_back({bytes.replace(at, 3, "~43L"), picture.index});
    }
  }
  auto directions = encode("<PAD_DPAD_ANY>");
  bool first = true;
  for (auto pos = directions.find("~22L"); pos != std::string::npos;
       pos = directions.find("~22L", pos + 3)) {
    directions.replace(pos, 4, "~3L");
    if (first) {
      pictures.push_back({directions, Button::DPAD_LEFT});
      first = false;
    }
  }
  pictures.push_back({directions, DPAD});
  return pictures;
}

std::string jak3_shortcut(int text_id, u32 index, const Prompts& prompts) {
  if (prompts.style != Style::KEYBOARD) {
    return {};
  }
  if ((text_id == 0x1209 && index == Button::CROSS) ||
      (text_id == 0x120a && index == Button::CIRCLE)) {
    return highlight("ENTER");
  }
  // Only driving lessons use the forward/back bindings as extra pedals.
  // A jump or a punch elsewhere still shows its normal action button.
  if (prompts.move.size() == 4) {
    const bool gas = text_id == 0x583 && index == Button::CROSS;
    const bool brake = (text_id == 0x468 || text_id == 0x584 || text_id == 0x588) &&
                       index == Button::SQUARE;
    if (gas || brake) {
      return highlight(label_text(prompts.move[gas ? 0 : 2]));
    }
  }
  return {};
}

std::string replacement(u32 index, const Prompts& prompts, bool swap_triggers) {
  if (swap_triggers && (index == Button::R1 || index == Button::R2)) {
    index = index == Button::R1 ? Button::R2 : Button::R1;
  }
  if (index < MOVE) {
    // Keep the original D-pad artwork for a controller with standard mappings.
    if (prompts.style != Style::KEYBOARD &&
        ((index == Button::DPAD_UP && prompts.buttons[index].kind == Kind::ARROW_UP) ||
         (index == Button::DPAD_DOWN && prompts.buttons[index].kind == Kind::ARROW_DOWN) ||
         (index == Button::DPAD_LEFT && prompts.buttons[index].kind == Kind::ARROW_LEFT))) {
      return {};
    }
    return button(prompts, index);
  }
  if (prompts.style != Style::KEYBOARD) {
    return {};
  }
  if (index == DPAD) {
    const auto& keys = prompts.buttons;
    if (keys[Button::DPAD_UP].kind == Kind::ARROW_UP &&
        keys[Button::DPAD_DOWN].kind == Kind::ARROW_DOWN &&
        keys[Button::DPAD_LEFT].kind == Kind::ARROW_LEFT &&
        keys[Button::DPAD_RIGHT].kind == Kind::ARROW_RIGHT) {
      return highlight("ARROWS");
    }
    return row({keys[Button::DPAD_UP], keys[Button::DPAD_LEFT], keys[Button::DPAD_DOWN],
                keys[Button::DPAD_RIGHT]});
  }
  if (index == MOVE) {
    return row(prompts.move);
  }
  if (prompts.move.size() != 4) {
    return {};
  }
  const size_t first = index == HORIZONTAL ? 1 : 0;
  return row({prompts.move[first], prompts.move[first + 2]});
}
}  // namespace

std::string draw_jak2(u32 index, const Prompts& prompts) {
  if (index < MOVE) {
    return button(prompts, index);
  }
  if (index == MOVE || index == LOOK) {
    return row(index == MOVE ? prompts.move : prompts.look);
  }
  const bool keys = prompts.style == Style::KEYBOARD;
  switch (MenuInput(index)) {
    case MenuInput::NAVIGATE: return row(prompts.move);
    case MenuInput::ADJUST: return keys ? replacement(HORIZONTAL, prompts, false) : row(prompts.move);
    case MenuInput::CONFIRM:
    case MenuInput::OPTIONS: return keys ? highlight("ENTER") : button(prompts, Button::CROSS);
    case MenuInput::BACK: return keys ? highlight("ESC") : button(prompts, Button::TRIANGLE);
    case MenuInput::RESUME: return keys ? highlight("ESC") : button(prompts, Button::START);
    default: return {};
  }
}

std::string translate_jak2(const std::string& text,
                           int text_id,
                           const Prompts& prompts,
                           bool swap_triggers,
                           bool jak3) {
  if (text_id == (jak3 ? JAK3_TITLE_PROMPT : JAK2_TITLE_PROMPT)) {
    const auto key = prompts.style == Style::KEYBOARD ? "ENTER" : label_text(prompts.buttons[Button::START]);
    if (key.empty() || key == "START") {
      return text;
    }
    if (text == encode("Press the Start Button") || text == encode("Press Start")) {
      return encode("Press ") + highlight(key);
    }
    auto out = text;
    const auto start = out.find("START");
    if (start != std::string::npos) {
      out.replace(start, 5, highlight(key));
    }
    return out;
  }

  // Match complete encoded pictures in a single pass. Never decode and re-encode the surrounding
  // text, which may contain Korean syllables, font commands, or a player's own translation.
  if (jak3 && prompts.style == Style::KEYBOARD && (text_id == 0x11 || text_id == 0x85)) {
    const auto phrase = encode("Directional Button");
    const auto at = text.find(phrase);
    if (at != std::string::npos) {
      auto out = text;
      return out.replace(at, phrase.size(), replacement(DPAD, prompts, false));
    }
  }
  static const std::vector<Picture> standard = {
      {encode("<PAD_X>"), Button::CROSS},
      {encode("<PAD_CIRCLE>"), Button::CIRCLE},
      {encode("<PAD_SQUARE>"), Button::SQUARE},
      {encode("<PAD_TRIANGLE>"), Button::TRIANGLE},
      {encode("<PAD_L1>"), Button::L1},
      {encode("<PAD_L2>"), Button::L2},
      {encode("<PAD_R1>"), Button::R1},
      {encode("<PAD_R2>"), Button::R2},
      {encode("<PAD_DPAD_UP>"), Button::DPAD_UP},
      {encode("<PAD_DPAD_DOWN>"), Button::DPAD_DOWN},
      {encode("<PAD_DPAD_ANY>"), DPAD},
      {encode("<PAD_ANALOG_ANY>"), MOVE},
      {encode("<PAD_ANALOG_LEFT_RIGHT>"), HORIZONTAL},
      {encode("<PAD_ANALOG_UP_DOWN>"), VERTICAL},
  };
  static const auto third = jak3_pictures(standard);
  const auto& pictures = jak3 ? third : standard;
  std::string result;
  size_t from = 0;
  for (auto at = text.find('~'); at != std::string::npos; at = text.find('~', at + 1)) {
    for (const auto& pic : pictures) {
      if (text.compare(at, pic.bytes.size(), pic.bytes) != 0) {
        continue;
      }
      auto key = jak3 ? jak3_shortcut(text_id, pic.index, prompts) : std::string{};
      if (key.empty()) {
        key = replacement(pic.index, prompts, swap_triggers);
      }
      if (!key.empty()) {
        result.append(text, from, at - from);
        result += key;
        from = at + pic.bytes.size();
      }
      at += pic.bytes.size() - 1;
      break;
    }
  }
  result.append(text, from);
  return result;
}

}  // namespace input_prompts
