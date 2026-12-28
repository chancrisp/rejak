#include "PromptArt.h"

#include <algorithm>
#include <array>
#include <memory>
#include <vector>

#include "game/runtime.h"
#include "game/system/hid/input_prompts.h"

#include "third-party/glad/include/glad/glad.h"

namespace prompt_art {
namespace {

struct Button {
  const char* texture;
  PadData::ButtonIndex button;
  GLuint gl_texture = 0;
  std::vector<u32> pixels = {};
};

std::array<Button, 4> g_buttons = {{
    {"headhud-button-01", PadData::CROSS},
    {"headhud-button-02", PadData::SQUARE},
    {"headhud-button-03", PadData::TRIANGLE},
    {"headhud-button-04", PadData::CIRCLE},
}};
std::vector<u32> g_font;
int g_size = 0;
std::shared_ptr<const input_prompts::Prompts> g_drawn;

/// What all four buttons share: each symbol is brighter than the dark middle it sits on.
std::vector<u32> plain_button() {
  auto out = g_buttons[0].pixels;
  const auto brightness = [](u32 p) { return (p & 255) + (p >> 8 & 255) + (p >> 16 & 255); };
  for (size_t i = 0; i < out.size(); i++) {
    for (const auto& button : g_buttons) {
      if (brightness(button.pixels[i]) < brightness(out[i])) {
        out[i] = button.pixels[i];
      }
    }
  }
  return out;
}

}  // namespace

void prepare(tfrag3::Texture& texture) {
  if (g_game_version == GameVersion::Jak1 && texture.debug_tpage_name == "gamefontnew" &&
      texture.debug_name == "ascii.24lo" && texture.w == input_prompts::FONT_WIDTH &&
      texture.h == input_prompts::FONT_HEIGHT) {
    input_prompts::add_font_glyphs(texture.data);
    g_font = texture.data;
  }
}

void remember(const tfrag3::Texture& texture, u64 gl_texture) {
  if (g_game_version != GameVersion::Jak1 || texture.w != texture.h ||
      texture.data.size() != size_t(texture.w) * texture.h) {
    return;
  }
  for (auto& button : g_buttons) {
    if (texture.debug_name == button.texture) {
      button.gl_texture = GLuint(gl_texture);
      button.pixels = texture.data;
      g_size = texture.w;
      g_drawn = nullptr;
    }
  }
}

void update() {
  const auto prompts = input_prompts::current();
  if (g_drawn == prompts || g_font.empty() ||
      std::any_of(g_buttons.begin(), g_buttons.end(), [](const auto& button) {
        return button.pixels.size() != size_t(g_size) * g_size || button.pixels.empty();
      })) {
    return;
  }
  const auto plain = plain_button();
  for (const auto& button : g_buttons) {
    using Kind = input_prompts::Label::Kind;
    const auto& label = prompts->buttons[button.button];
    if (g_drawn && g_drawn->buttons[button.button] == label) {
      continue;
    }
    // PlayStation controllers get the game's own pictures.
    const Button* original = nullptr;
    for (const auto& [kind, index] : {std::pair(Kind::PS_CROSS, 0), std::pair(Kind::PS_SQUARE, 1),
                                      std::pair(Kind::PS_TRIANGLE, 2), std::pair(Kind::PS_CIRCLE, 3)}) {
      if (label.kind == kind) {
        original = &g_buttons[index];
      }
    }
    constexpr int SCALE = 4;
    const auto pixels = original ? original->pixels
                                 : input_prompts::draw_menu_button(label, plain, g_size, SCALE,
                                                                   g_font);
    const int size = original ? g_size : g_size * SCALE;
    glActiveTexture(GL_TEXTURE0);
    glBindTexture(GL_TEXTURE_2D, button.gl_texture);
    glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, size, size, 0, GL_RGBA, GL_UNSIGNED_INT_8_8_8_8_REV,
                 pixels.data());
    glGenerateMipmap(GL_TEXTURE_2D);
  }
  g_drawn = prompts;
}

}  // namespace prompt_art
