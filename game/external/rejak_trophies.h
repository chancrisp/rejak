#pragma once

/*!
 * @file rejak_trophies.h
 * Local Jak 1 trophies. Each trophy unlocks once per edition (user config directory), regardless of
 * save slot. Nothing is read or created on disk until a trophy is earned.
 */

#include <optional>

namespace rejak::trophies {

// These values are stored on disk. Never renumber or reuse them.
enum class Id : int {
  OpenSezMe = 1,
  TheOrbist = 2,
  Buzzin = 3,
  PowerLunch = 4,
  PowerChords = 5,
  MaximumPower = 6,
  Buzzed = 7,
  TotallyBuzzedOut = 8,
  TheOrberator = 9,
  TheSuperOrberator = 10,
  Count
};

/*!
 * Record a trophy. Unknown ids and trophies this edition already has are ignored. The first call
 * for an id does a small amount of file I/O; later calls do not, unless saving failed. Never
 * throws.
 */
void earn(int id) noexcept;

/*!
 * Take one new unlock, or nullopt. Never locks or touches the disk, so it is safe to call every
 * frame. Unlocks waiting at the same time are returned in id order.
 */
std::optional<Id> next_notification() noexcept;

}  // namespace rejak::trophies
