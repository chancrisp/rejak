#include "trophy_popup.h"

#include <algorithm>
#include <cmath>
#include <fstream>
#include <span>

#include "common/log/log.h"
#include "common/util/FileUtil.h"

#include "game/graphics/opengl_renderer/debug_gui.h"
#include "game/sound/common/ui_sound.h"

#include "third-party/SDL/include/SDL3/SDL.h"
#include "third-party/glad/include/glad/glad.h"
#include "third-party/imgui/imgui.h"
#include "third-party/stb_image/stb_image.h"

namespace rejak {
namespace {

using trophies::Id;
enum class Tier { Bronze, Silver, Gold, Platinum };
constexpr const char* CUPS[] = {"bronze.png", "silver.png", "gold.png", "platinum.png"};

struct TrophyInfo {
  Id id;
  const char* title;
  const char* icon;
  Tier tier;
};

constexpr TrophyInfo TROPHIES[] = {
    {Id::OpenSezMe, "Open Sez Me", "open-sez-me.png", Tier::Bronze},
    {Id::TheOrbist, "The Orbist", "the-orbist.png", Tier::Bronze},
    {Id::Buzzin, "Buzzin'", "buzzin.png", Tier::Bronze},
    {Id::PowerLunch, "Power Lunch", "power-lunch.png", Tier::Bronze},
    {Id::PowerChords, "Power Chords", "power-chords.png", Tier::Silver},
    {Id::MaximumPower, "Maximum Power!", "maximum-power.png", Tier::Gold},
    {Id::Buzzed, "Buzzed", "buzzed.png", Tier::Silver},
    {Id::TotallyBuzzedOut, "Totally Buzzed Out!", "totally-buzzed-out.png", Tier::Gold},
    {Id::TheOrberator, "The Orberator", "the-orberator.png", Tier::Silver},
    {Id::TheSuperOrberator, "The Super Orberator", "the-super-orberator.png", Tier::Gold},
    {Id::YeeHaw, "Yee Haw!", "yee-haw.png", Tier::Bronze},
    {Id::HandOverFish, "Hand Over Fish", "hand-over-fish.png", Tier::Bronze},
    {Id::GimmeeThat, "Gimmee That!", "gimmee-that.png", Tier::Bronze},
    {Id::EggsOverHard, "Eggs Over Hard", "eggs-over-hard.png", Tier::Bronze},
    {Id::PopGoesTheLurker, "Pop Goes the Lurker", "pop-goes-the-lurker.png", Tier::Bronze},
    {Id::TonightsFeaturedEvent, "Tonight's Featured Event", "tonights-featured-event.png",
     Tier::Bronze},
    {Id::Zoom, "Zoom!", "zoom.png", Tier::Bronze},
    {Id::PurplePain, "Purple Pain", "purple-pain.png", Tier::Bronze},
    {Id::IGotTheBlues, "I Got The Blues", "i-got-the-blues.png", Tier::Bronze},
    {Id::TwistAndShout, "Twist and Shout", "twist-and-shout.png", Tier::Bronze},
    {Id::Hungry, "Hungry?", "hungry.png", Tier::Bronze},
    {Id::ZoomZoom, "Zoom Zoom!", "zoom-zoom.png", Tier::Bronze},
    {Id::ItsDarkInHere, "It's Dark in Here", "its-dark-in-here.png", Tier::Bronze},
    {Id::ZoomZoomZoom, "Zoom, Zoom, Zoom!", "zoom-zoom-zoom.png", Tier::Bronze},
    {Id::SetMeFree, "Set Me Free!", "set-me-free.png", Tier::Bronze},
    {Id::NoSetMeFree, "No, Set Me Free!", "no-set-me-free.png", Tier::Bronze},
    {Id::HeySetMeFree, "Hey, Set Me Free!", "hey-set-me-free.png", Tier::Bronze},
    {Id::SetMeFreeAlready, "Set Me Free Already!", "set-me-free-already.png", Tier::Bronze},
    {Id::BlackThumb, "Black Thumb", "black-thumb.png", Tier::Silver},
    {Id::ShinyHappySteeples, "Shiny Happy Steeples", "shiny-happy-steeples.png", Tier::Silver},
    {Id::CatchAsCatchCan, "Catch as Catch Can", "catch-as-catch-can.png", Tier::Silver},
    {Id::GreenThumb, "Green Thumb", "green-thumb.png", Tier::Silver},
    {Id::SpeedyFast, "Speedy Fast", "speedy-fast.png", Tier::Silver},
    {Id::TheLeadZeppelin, "The Lead Zeppelin", "the-lead-zeppelin.png", Tier::Silver},
    {Id::DeKlawwed, "De-Klawwed", "de-klawwed.png", Tier::Silver},
    {Id::Kerblamm, "Kerblamm!", "kerblamm.png", Tier::Silver},
    {Id::ItsColdOutHere, "It's Cold Out Here", "its-cold-out-here.png", Tier::Silver},
    {Id::BattleHardened, "Battle Hardened", "battle-hardened.png", Tier::Gold},
    {Id::TopOfTheHeap, "Top of the Heap", "top-of-the-heap.png", Tier::Platinum},
};

constexpr TrophyInfo JAK2_TROPHIES[] = {
#define JAK2_TROPHY(id, tier, icon, title, condition) {static_cast<Id>(id), title, icon, Tier::tier},
#include "game/external/jak2_trophies.inc"
#undef JAK2_TROPHY
};

constexpr TrophyInfo JAK3_TROPHIES[] = {
#define JAK3_TROPHY(id, tier, icon, title, condition) {static_cast<Id>(id), title, icon, Tier::tier},
#include "game/external/jak3_trophies.inc"
#undef JAK3_TROPHY
};

// Persistent IDs start at one. Reject missing or reordered entries at compile time.
constexpr bool valid_catalog(std::span<const TrophyInfo> entries, size_t count) {
  for (size_t i = 0; i < entries.size(); ++i) {
    if (static_cast<size_t>(entries[i].id) != i + 1 ||
        static_cast<size_t>(entries[i].tier) >= std::size(CUPS)) {
      return false;
    }
  }
  return entries.size() == count;
}
static_assert(valid_catalog(TROPHIES, static_cast<size_t>(Id::Count) - 1));
static_assert(valid_catalog(JAK2_TROPHIES, trophies::JAK2_PLATINUM));
static_assert(valid_catalog(JAK3_TROPHIES, trophies::JAK3_PLATINUM));

std::span<const TrophyInfo> catalog() {
  if (trophies::game() == GameVersion::Jak3) {
    return JAK3_TROPHIES;
  }
  if (trophies::game() == GameVersion::Jak2) {
    return JAK2_TROPHIES;
  }
  return TROPHIES;
}
constexpr double SHOW_SECONDS = 4.0;

std::vector<u8> read_asset(const fs::path& path) {
  std::error_code ec;
  if (!fs::is_regular_file(path, ec)) {
    return {};
  }
  auto size = fs::file_size(path, ec);
  if (ec || !size || size > 2 * 1024 * 1024) {
    return {};
  }
  std::ifstream file(path, std::ios::binary);
  std::vector<u8> data(size);
  if (!file.read(reinterpret_cast<char*>(data.data()), size)) {
    return {};
  }
  return data;
}

unsigned load_icon(const fs::path& path) {
  const auto bytes = read_asset(path);
  int w, h, channels;
  if (bytes.empty() || !stbi_info_from_memory(bytes.data(), bytes.size(), &w, &h, &channels) ||
      w != h || w < 16 || w > 1024) {
    return 0;
  }
  auto* pixels = stbi_load_from_memory(bytes.data(), bytes.size(), &w, &h, nullptr, STBI_rgb_alpha);
  if (!pixels) {
    return 0;
  }
  GLuint texture;
  glGenTextures(1, &texture);
  glBindTexture(GL_TEXTURE_2D, texture);
  glTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, w, h, 0, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
  stbi_image_free(pixels);
  glGenerateMipmap(GL_TEXTURE_2D);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
  return texture;
}

std::vector<s16> load_sound(const fs::path& path) {
  const auto bytes = read_asset(path);
  SDL_AudioSpec spec{};
  Uint8* raw = nullptr;
  Uint32 length = 0;
  if (bytes.empty() ||
      !SDL_LoadWAV_IO(SDL_IOFromConstMem(bytes.data(), bytes.size()), true, &spec, &raw, &length)) {
    return {};
  }
  const SDL_AudioSpec mono{SDL_AUDIO_S16, 1, snd::SAMPLE_RATE};
  Uint8* converted = nullptr;
  int size = 0;
  std::vector<s16> samples;
  if (spec.freq >= 8000 && spec.freq <= 192000 && (spec.channels == 1 || spec.channels == 2) &&
      length <= 3 * spec.freq * SDL_AUDIO_FRAMESIZE(spec) &&
      SDL_ConvertAudioSamples(&spec, raw, length, &mono, &converted, &size) && size > 0) {
    const auto* pcm = reinterpret_cast<const s16*>(converted);
    samples.assign(pcm, pcm + size / sizeof(s16));
    // Custom sounds are often recorded quietly. Raise them to a common peak.
    constexpr int TARGET_PEAK = 24000;
    int peak = 0;
    for (const int sample : samples) {
      peak = std::max(peak, std::abs(sample));
    }
    if (peak > 0 && peak < TARGET_PEAK) {
      const float gain = std::min(static_cast<float>(TARGET_PEAK) / peak, 8.f);
      for (auto& sample : samples) {
        sample = static_cast<s16>(sample * gain);
      }
    }
  }
  SDL_free(raw);
  SDL_free(converted);
  return samples;
}

}  // namespace

TrophyPopup::TrophyPopup() {
  trophies::recover_platinum();
  const auto local = file_util::get_user_settings_dir(trophies::game()).parent_path() / "trophies";
  const auto shared = file_util::get_jak_project_dir() / "game/assets/jak1/trophies";
  const auto bundled = file_util::get_jak_project_dir() / "game/assets" /
                       version_to_game_name(trophies::game()) / "trophies";
  GLint previous;
  glGetIntegerv(GL_TEXTURE_BINDING_2D, &previous);
  const auto icon = [&](const fs::path& folder, const char* name) {
    const auto custom = load_icon(local / name);
    return custom ? custom : load_icon(folder / name);
  };
  static_assert(std::tuple_size_v<decltype(m_cups)> == std::size(CUPS));
  for (size_t i = 0; i < m_cups.size(); ++i) {
    m_cups[i] = icon(shared, CUPS[i]);
  }
  m_icons.resize(catalog().size());
  for (size_t i = 0; i < m_icons.size(); ++i) {
    m_icons[i] = icon(bundled, catalog()[i].icon);
  }
  glBindTexture(GL_TEXTURE_2D, previous);
  m_sound = load_sound(local / "unlock.wav");
  if (m_sound.empty()) {
    m_sound = load_sound(shared / "unlock.wav");
  }
}

TrophyPopup::~TrophyPopup() {
  glDeleteTextures(m_icons.size(), m_icons.data());
  glDeleteTextures(m_cups.size(), m_cups.data());
}

void TrophyPopup::draw() {
  const auto viewport = ImGui::GetIO().DisplaySize;
  if (viewport.x <= 0 || viewport.y <= 0) {
    return;
  }
  const double now = ImGui::GetTime();
  if (!m_current || now - m_started >= SHOW_SECONDS) {
    m_current = trophies::next_notification();
    if (!m_current) {
      return;
    }
    m_started = now;
    snd::play_ui_sound(m_sound);
    lg::info("ReJak trophy earned: {}", catalog()[static_cast<size_t>(*m_current) - 1].title);
  }

  // A foreground draw list adds no input targets and works with the debug menu closed.
  auto* list = ImGui::GetForegroundDrawList();
  const auto index = static_cast<size_t>(*m_current) - 1;
  const auto& trophy = catalog()[index];
  const double elapsed = now - m_started;
  const float opacity =
      std::clamp(std::min((elapsed + 0.02) / 0.14, (SHOW_SECONDS - elapsed) / 0.3), 0.0, 1.0);
  const float scale = std::min(viewport.x / 960.f, viewport.y / 720.f);
  const float height = 72;

  // If the illustration is unavailable, show its own tier cup in the main slot.
  const unsigned cup = m_cups[static_cast<size_t>(trophy.tier)];
  const unsigned art = m_icons[index] ? m_icons[index] : cup;
  const unsigned tier = m_icons[index] ? cup : 0;
  const float art_size = m_icons[index] ? 56 : 48;
  const float art_left = (height - art_size) / 2;
  const float tier_size = 22;
  const float left = art ? art_left + art_size + 12 : 18;
  const float title_left = tier ? left + tier_size + 6 : left;

  constexpr const char* MESSAGE = "You have earned a trophy.";
  auto* font = ImGui::notificationFont();
  const float font_size = std::max(1.f, std::round(19 * scale));
  auto text_width = [&](const char* text) {
    return font->CalcTextSizeA(font_size, FLT_MAX, 0.f, text).x / scale;
  };
  const float width =
      std::max(left + text_width(MESSAGE), title_left + text_width(trophy.title)) + 18;
  const float x = viewport.x - (width + 34) * scale;
  const float y = 32 * scale;
  auto pos = [&](float dx, float dy) {
    return ImVec2(std::round(x + dx * scale), std::round(y + dy * scale));
  };
  auto color = [&](int grey, int alpha) {
    return IM_COL32(grey, grey, grey, static_cast<int>(alpha * opacity));
  };

  list->AddRectFilled(pos(0, 0), pos(width, height), color(29, 230), 8 * scale);
  list->AddRect(pos(0, 0), pos(width, height), color(255, 40), 8 * scale);
  auto image = [&](unsigned texture, float dx, float dy, float size) {
    if (texture) {
      list->AddImage(texture, pos(dx, dy), pos(dx + size, dy + size), {0, 0}, {1, 1},
                     color(255, 255));
    }
  };
  auto line = [&](float dx, float dy, const char* text) {
    list->AddText(font, font_size, pos(dx + 1, dy + 1), color(0, 215), text);
    list->AddText(font, font_size, pos(dx, dy), color(255, 255), text);
  };
  image(art, art_left, art_left, art_size);
  image(tier, left, 37, tier_size);
  line(left, 14, MESSAGE);
  line(title_left, 38, trophy.title);
}

}  // namespace rejak
