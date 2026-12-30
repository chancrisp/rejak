#pragma once

#include <array>
#include <optional>
#include <vector>

#include "common/common_types.h"

#include "game/external/rejak_trophies.h"

namespace rejak {

// Owned by the main display. All GL resources live on that context.
class TrophyPopup {
 public:
  TrophyPopup();
  ~TrophyPopup();
  TrophyPopup(const TrophyPopup&) = delete;
  TrophyPopup& operator=(const TrophyPopup&) = delete;
  void draw();

 private:
  std::vector<unsigned> m_icons;
  std::array<unsigned, 4> m_cups{};
  std::vector<s16> m_sound;
  std::optional<trophies::Id> m_current;
  double m_started = 0;
};
}  // namespace rejak
