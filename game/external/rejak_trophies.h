#pragma once

/*!
 * @file rejak_trophies.h
 * Local campaign trophies. Each trophy unlocks once per game and profile, regardless of
 * save slot. Only trophy markers are used, never game saves.
 */

#include <optional>

#include "common/versions/versions.h"

namespace rejak::trophies {

// Set once, before launching either the game or display threads. An in-process
// reboot stays in the same title and keeps the current notification queue.
void select_game(GameVersion version);
GameVersion game();

// Each game has an independent on-disk ID space with its last ID reserved for Platinum.
constexpr int JAK3_PLATINUM = 47;
constexpr int JAK2_PLATINUM = 41;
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
  YeeHaw = 11,
  HandOverFish = 12,
  GimmeeThat = 13,
  EggsOverHard = 14,
  PopGoesTheLurker = 15,
  TonightsFeaturedEvent = 16,
  Zoom = 17,
  PurplePain = 18,
  IGotTheBlues = 19,
  TwistAndShout = 20,
  Hungry = 21,
  ZoomZoom = 22,
  ItsDarkInHere = 23,
  ZoomZoomZoom = 24,
  SetMeFree = 25,
  NoSetMeFree = 26,
  HeySetMeFree = 27,
  SetMeFreeAlready = 28,
  BlackThumb = 29,
  ShinyHappySteeples = 30,
  CatchAsCatchCan = 31,
  GreenThumb = 32,
  SpeedyFast = 33,
  TheLeadZeppelin = 34,
  DeKlawwed = 35,
  Kerblamm = 36,
  ItsColdOutHere = 37,
  BattleHardened = 38,
  TopOfTheHeap = 39,
  Count
};

/*!
 * Record a gameplay trophy. Platinum is automatic and cannot be earned by ID. The first call
 * for an id does a small amount of file I/O; later calls do not, unless saving failed. Never
 * throws.
 */
void earn(int id) noexcept;

// On startup, finish an interrupted Platinum unlock from all prerequisite markers.
void recover_platinum() noexcept;

/*!
 * Take one new unlock, or nullopt. Never locks or touches the disk, so it is safe to call every
 * frame. Unlocks waiting at the same time are returned in id order.
 */
std::optional<Id> next_notification() noexcept;

}  // namespace rejak::trophies
