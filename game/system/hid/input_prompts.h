#pragma once

#include <array>
#include <functional>
#include <memory>
#include <string>
#include <vector>

#include "common/common_types.h"

#include "game/system/hid/input_bindings.h"

/// Button prompts that name what the player is really holding: a key, a mouse button, or a button
/// on their controller. Jak 1 only draws PlayStation buttons, so its text and pictures are
/// rewritten for everything else.
namespace input_prompts {

enum class Style { KEYBOARD, XBOX, PLAYSTATION, NINTENDO };

/// Something to press.
struct Label {
  enum class Kind {
    NONE,
    CAP,  // `text` on a key, or on a controller's shoulder button
    ARROW_UP,
    ARROW_DOWN,
    ARROW_LEFT,
    ARROW_RIGHT,
    MOUSE_LEFT,
    MOUSE_RIGHT,
    MOUSE_MOVE,
    FACE_A,
    FACE_B,
    FACE_X,
    FACE_Y,
    PS_CROSS,
    PS_CIRCLE,
    PS_SQUARE,
    PS_TRIANGLE,
    LEFT_STICK,
    RIGHT_STICK,
  };
  Kind kind = Kind::NONE;
  std::string text = {};  // UTF-8, upper case

  bool operator==(const Label&) const = default;
};

struct Prompts {
  Style style = Style::PLAYSTATION;
  /// By PadData::ButtonIndex.
  std::array<Label, 16> buttons;
  std::vector<Label> move;
  std::vector<Label> look;
  // Secondary bindings displayed alongside the keyboard in Jak II and Jak 3 tutorials.
  std::array<Label, 16> mouse_alternates{};

  bool operator==(const Prompts&) const = default;
};

struct Device {
  Style style = Style::PLAYSTATION;
  SDL_GamepadType type = SDL_GAMEPAD_TYPE_UNKNOWN;
  /// What a controller's face button has printed on it. Nintendo's A is where Xbox has B.
  std::function<SDL_GamepadButtonLabel(SDL_GamepadButton)> face;
  bool mouse_buttons = false;
  bool mouse_look = false;
  bool include_mouse_alternates = false;
};

Prompts read_bindings(const Device& device,
                      const InputBindingGroups* controller,
                      const InputBindingGroups& keyboard,
                      const InputBindingGroups& mouse);

/// The latest prompts, from any thread. Never null.
std::shared_ptr<const Prompts> current();
void publish(Prompts prompts);

/// Advance width of a character of the game's large font.
using CharWidth = std::function<float(int)>;
float char_width(int c);

/// Which text this is, for the few that name a button in words.
constexpr int TEXT_MOVE_DPAD = 0x113;
constexpr int TEXT_WARP_GATE = 0x169;
constexpr int TEXT_PRESS_START = 0x16e;

/// Text in the game's encoding with its buttons replaced.
std::string translate(const std::string& text,
                      int text_id,
                      const Prompts& prompts,
                      const CharWidth& width = char_width);

std::string translate_jak2(const std::string& text,
                           int text_id,
                           const Prompts& prompts,
                           bool swap_triggers,
                           bool jak3 = false);
std::string draw_jak2(u32 index, const Prompts& prompts);

/// One label, or a row of them, in the game's encoding.
std::string draw(const Label& label, const CharWidth& width = char_width);
std::string draw(const std::vector<Label>& labels, const CharWidth& width = char_width);

// Extra pc-prompt-label! indices shared with menu-input in progress-pc.gc. Menu shortcuts can
// differ from gameplay buttons even when both use the same key (e.g. Enter).
enum class MenuInput : u32 { NAVIGATE = 18, ADJUST, CONFIRM, BACK, OPTIONS, RESUME };
std::string draw_menu_input(MenuInput input, const Prompts& prompts);

/// The font sheet has room for the extra pictures used by draw().
constexpr int FONT_WIDTH = 256;
constexpr int FONT_HEIGHT = 512;
void add_font_glyphs(std::vector<u32>& pixels);

/// A pause menu button. `plain` is the game's own round button without a symbol, and the picture is
/// drawn at `scale` times its size.
std::vector<u32> draw_menu_button(const Label& label,
                                  const std::vector<u32>& plain,
                                  int size,
                                  int scale,
                                  const std::vector<u32>& font,
                                  const CharWidth& width = char_width);

}  // namespace input_prompts
