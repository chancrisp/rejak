#include "jak2_trials.h"

#include <algorithm>
#include <bit>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <mutex>

#include "common/log/log.h"

namespace rejak::trials {
const Course* course_for(std::string_view checkpoint) {
  // Measured against the floor collision. Both return to the start, so a
  // regular Travel visit and a timed visit can share the same spawn.
  static const Gate catwalk[] = {
      {{474.f, 8.246f, 82.f}, 3.f},       {{474.20f, 8.246f, 94.25f}, 2.7f},
      {{475.18f, 8.262f, 104.82f}, 2.7f}, {{469.01f, 8.262f, 104.82f}, 2.7f},
      {{469.01f, 8.262f, 98.45f}, 2.7f},  {{474.45f, 8.262f, 98.45f}, 2.7f},
      {{474.f, 8.248f, 84.5f}, 3.f},      {{474.f, 8.418f, 67.27f}, 3.2f},
  };
  static const Gate slums[] = {
      {{1053.5f, 8.f, 204.5f}, 4.5f},     {{1045.f, 8.143f, 181.5f}, 5.f},
      {{1036.f, 8.146f, 163.5f}, 5.5f},   {{1031.f, 8.146f, 141.5f}, 5.f},
      {{986.f, 8.146f, 140.5f}, 5.f},     {{980.f, 8.145f, 157.5f}, 5.5f},
      {{982.5f, 8.145f, 181.f}, 5.f},     {{1008.f, 8.145f, 182.5f}, 5.f},
      {{1046.5f, 8.143f, 183.75f}, 4.5f}, {{1051.25f, 7.907f, 199.5f}, 4.5f},
      {{1062.23f, 8.146f, 221.91f}, 6.f},
  };
  static const Course prison{1, {474.22198f, 8.41790f, 67.267f}, catwalk, {1100, 1600, 2300}};
  static const Course city{2, {1062.23267f, 8.14556f, 221.911f}, slums, {1900, 2800, 4200}};
  if (checkpoint == "prison-start") {
    return &prison;
  }
  if (checkpoint == "ctysluma-start") {
    return &city;
  }
  return nullptr;
}

namespace {
constexpr u32 kFlashTicks = 168;  // GOAL clocks advance by 300 units per second.
constexpr u32 kTimeLimit = 300 * 60 * 60;
constexpr u32 kSampleInterval = 10;
constexpr u32 kSplitDisplayTicks = 420;
constexpr u32 kMaxSamples = kTimeLimit / kSampleInterval + 2;
constexpr u32 kRecordMagic = 0x31544a52;  // RJT1, shared with the launcher
static_assert(std::endian::native == std::endian::little);

float horizontal_distance2(const Vector3f& v) {
  return v.x() * v.x() + v.z() * v.z();
}

int centis(u32 ticks) {
  return int((ticks + 2) / 3);
}

// Test the segment between two pad polls, so a boost, dropped frame or a
// jump can pass all the way through a narrow gate without losing credit.
bool crossed(const Vector3f& from, const Vector3f& to, const RenderGate& gate) {
  const auto delta = to - from;
  auto along = gate.direction;
  Vector3f side{along.z(), 0.f, -along.x()};
  const auto p = from - gate.center;
  const float a = along.dot(p);
  const float b = along.dot(delta);
  const float d = side.dot(p);
  const float e = side.dot(delta);
  const float depth = std::clamp(gate.radius * .44f, 1.f, 2.2f);
  const float reach = gate.radius + .44f;
  const float k = reach * reach / (depth * depth);
  const float t = std::clamp(-(k * a * b + d * e) / std::max(.00001f, k * b * b + e * e), 0.f, 1.f);
  const float x = d + e * t;
  const float z = a + b * t;
  const float y = p.y() + delta.y() * t;
  return x * x + k * z * z <= reach * reach && y > -gate.radius - 1.7f && y < gate.radius + 2.2f;
}

Run session;
fs::path record_path;
std::mutex frame_lock;
Markers frame;

void publish() {
  std::lock_guard guard(frame_lock);
  frame = session.markers();
}

void load_best() {
  std::error_code ec;
  const auto bytes = fs::file_size(record_path, ec);
  if (ec || bytes % sizeof(u32) || bytes < 5 * sizeof(u32) ||
      bytes > (5 + session.value(1) + 4 * kMaxSamples) * sizeof(u32)) {
    return;
  }
  std::vector<u32> words(bytes / sizeof(u32));
  if (auto* input = file_util::open_file(record_path, "rb")) {
    const bool full = std::fread(words.data(), sizeof(u32), words.size(), input) == words.size();
    std::fclose(input);
    if (full) {
      session.restore(words);
    }
  }
}

bool save_best() {
  // Only a completed, faster result reaches this point. Construct a fresh
  // sibling file first so a partial write cannot replace the previous run.
  const auto words = session.record();
  if (words.empty()) {
    return false;
  }
  std::error_code ec;
  fs::create_directories(record_path.parent_path(), ec);
  if (ec) {
    return false;
  }
  auto tmp = record_path;
  tmp += "." + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()) + ".tmp";
  auto* output = file_util::open_file(tmp, "wbx");
  if (!output) {
    return false;
  }
  const auto count = std::fwrite(words.data(), sizeof(u32), words.size(), output);
  if (std::fclose(output) == 0 && count == words.size()) {
    fs::rename(tmp, record_path, ec);
    if (!ec) {
      return true;
    }
  }
  fs::remove(tmp, ec);
  return false;
}
}  // namespace

void Run::start(const Course* course) {
  m_course = course && !course->gates.empty() ? course : nullptr;
  m_best = 0;
  m_fastest.clear();
  m_fastest_splits.clear();
  restart();
}

void Run::restart() {
  m_phase = m_course ? Ready : Off;
  m_elapsed = m_ticks = m_flash = 0;
  m_passed = 0;
  m_seen = m_paused = m_new_best = false;
  m_path.clear();
  m_splits.clear();
  if (m_course) {
    m_previous = m_course->start;
  }
}

RenderGate Run::gate(int index) const {
  if (!m_course || index < 0 || index >= int(m_course->gates.size())) {
    return {};
  }
  const Gate& g = m_course->gates[index];
  const auto& prev = index ? m_course->gates[index - 1].floor : m_course->start;
  auto dir = g.floor - prev;
  dir.y() = 0.f;
  const float len = std::sqrt(dir.dot(dir));
  dir = len > .0001f ? dir * (1.f / len) : Vector3f{0, 0, 1};
  return {g.floor + Vector3f{0, .81f * g.radius, 0}, dir, g.radius,
          index + 1 == int(m_course->gates.size())};
}

Phase Run::tick(const Vector3f& pos, u32 ticks, int flags) {
  if (!m_course) {
    return Off;
  }
  const auto dt = ticks - m_ticks;
  m_ticks = ticks;
  const bool resuming = m_paused;
  m_paused = flags & Paused;
  if (m_paused) {
    return m_phase;
  }
  if (m_flash) {
    m_flash -= std::min(dt, m_flash);
  }
  if (m_phase != Ready && m_phase != Running) {
    return m_phase;
  }
  if (flags & Respawn) {
    m_seen = false;
    if (m_phase == Running) {
      m_phase = Respawned;
    }
    return m_phase;
  }
  if (flags & Pilot) {
    m_phase = Vehicle;
    return m_phase;
  }
  if (!(pos.squared_length() < 1e12f)) {
    return m_phase;
  }
  if (!m_seen && m_phase == Ready && (pos - m_course->start).squared_length() > 144.f) {
    return Ready;
  }
  if (!m_seen || resuming) {
    m_previous = pos;
    m_seen = true;
    return m_phase;
  }

  if (m_phase == Ready) {
    // Movement starts the clock. Looking around or mounting a board doesn't.
    if (horizontal_distance2(pos - m_course->start) < 1.1f) {
      m_previous = pos;
      return m_phase;
    }
    m_phase = Running;
    m_path.push_back({0, m_previous});
  }
  if ((pos - m_previous).squared_length() > 45.f * 45.f || dt > 3000) {
    m_phase = Respawned;
    return m_phase;
  }
  m_elapsed = std::min(kTimeLimit, m_elapsed + dt);
  if (m_elapsed >= m_path.back().tick + kSampleInterval) {
    m_path.push_back({m_elapsed, pos});
  }
  if (crossed(m_previous, pos, gate(m_passed))) {
    ++m_passed;
    m_splits.push_back(m_elapsed);
    m_flash = kFlashTicks;
    if (m_passed == int(m_course->gates.size())) {
      m_phase = Finished;
      m_new_best = !m_best || m_elapsed < m_best;
      if (m_new_best) {
        m_best = m_elapsed;
        if (m_path.back().tick < m_elapsed) {
          m_path.push_back({m_elapsed, pos});
        }
        m_fastest.swap(m_path);
        m_fastest_splits.swap(m_splits);
      }
    }
  }
  m_previous = pos;
  return m_phase;
}

int Run::value(int index) const {
  if (!m_course) {
    return 0;
  }
  switch (index) {
    case 0:
      return m_passed;
    case 1:
      return int(m_course->gates.size());
    case 2:
      return centis(m_elapsed);
    case 3:
      return centis(m_best);
    case 4:
      return m_course->id;
    case 5:
      return m_passed < int(m_course->gates.size())
                 ? int(std::round(std::sqrt(
                       horizontal_distance2(m_previous - m_course->gates[m_passed].floor))))
                 : 0;
    case 6:
      if (m_phase != Finished) {
        return 0;
      }
      for (int i = 0; i < 3; ++i) {
        if (centis(m_elapsed) <= m_course->medal_cs[i]) {
          return i + 1;
        }
      }
      return 4;
    case 7:
      return m_new_best;
    case 8:
      return m_course->medal_cs[0];
    case 9:
      // The difference uses the displayed centiseconds for each split, so
      // the HUD agrees with the finish times down to the last digit.
      return m_phase == Running && !m_splits.empty() && !m_fastest_splits.empty()
                 ? centis(m_splits.back()) - centis(m_fastest_splits[m_passed - 1])
                 : 0;
    case 10:
      return m_phase == Running && !m_splits.empty() && !m_fastest_splits.empty() &&
             m_elapsed - m_splits.back() < kSplitDisplayTicks;
    default:
      return 0;
  }
}

void Run::playback(Markers& out) const {
  if (m_phase != Running || m_fastest.size() < 2 || m_elapsed >= m_best + 90) {
    return;
  }
  // Interpolate in game time. Changing FPS, pausing or dropping a frame
  // neither alters the recorded speed nor advances a paused attempt.
  const u32 now = std::min(m_elapsed, m_best);
  auto upper = std::lower_bound(m_fastest.begin() + 1, m_fastest.end(), now,
                                [](const Sample& p, u32 t) { return p.tick < t; });
  u32 cursor = now;
  for (auto& p : out.ghost) {
    while (upper > m_fastest.begin() + 1 && (upper - 1)->tick >= cursor) {
      --upper;
    }
    const auto& a = *(upper - 1);
    const float t = float(cursor - a.tick) / float(upper->tick - a.tick);
    p = a.position + (upper->position - a.position) * t;
    cursor -= std::min(cursor, 12u);
  }
  out.ghost_opacity = std::min(1.f, float(m_best + 90 - m_elapsed) / 90.f);
}

Markers Run::markers() const {
  Markers out;
  if (!m_seen || m_paused || (m_phase != Ready && m_phase != Running && m_phase != Finished)) {
    return out;
  }
  if (m_phase != Finished) {
    out.current = gate(m_passed);
    out.next = gate(m_passed + 1);
    playback(out);
  }
  if (m_flash) {
    out.passed = gate(m_passed - 1);
    out.pulse = float(m_flash) / kFlashTicks;
  }
  out.course = m_course->id;
  return out;
}

// Fixed-width little-endian words, independent of any C++ struct padding.
// Five header words, one split per gate and then [tick, x, y, z] samples.
std::vector<u32> Run::record() const {
  if (!m_course || !m_best || m_fastest.size() < 2) {
    return {};
  }
  std::vector<u32> words{kRecordMagic, u32(m_course->id), m_best, u32(m_fastest_splits.size()),
                         u32(m_fastest.size())};
  words.reserve(5 + m_fastest_splits.size() + 4 * m_fastest.size());
  words.insert(words.end(), m_fastest_splits.begin(), m_fastest_splits.end());
  for (const auto& sample : m_fastest) {
    words.push_back(sample.tick);
    for (int i = 0; i < 3; ++i) {
      words.push_back(std::bit_cast<u32>(sample.position[i]));
    }
  }
  return words;
}

bool Run::restore(std::span<const u32> words) {
  if (m_phase != Ready || !m_course || words.size() < 5 || words[0] != kRecordMagic ||
      words[1] != u32(m_course->id) || !words[2] || words[2] > kTimeLimit ||
      words[3] != m_course->gates.size() || words[4] < 2 || words[4] > kMaxSamples ||
      words.size() != 5 + words[3] + 4 * words[4]) {
    return false;
  }
  const auto splits = words.subspan(5, words[3]);
  if (splits.back() != words[2] || !std::is_sorted(splits.begin(), splits.end())) {
    return false;
  }
  // Validate the whole path before publishing even the time. Playback
  // interpolates between adjacent samples, so their ticks must increase.
  std::vector<Sample> path;
  path.reserve(words[4]);
  for (size_t i = 5 + words[3]; i < words.size(); i += 4) {
    const Vector3f p{std::bit_cast<float>(words[i + 1]), std::bit_cast<float>(words[i + 2]),
                     std::bit_cast<float>(words[i + 3])};
    if (!(p.squared_length() < 1e12f) ||
        (path.empty() ? words[i] != 0 : words[i] <= path.back().tick)) {
      return false;
    }
    path.push_back({words[i], p});
  }
  if (path.back().tick != words[2] ||
      (path.front().position - m_course->start).squared_length() > 144.f) {
    return false;
  }
  m_best = words[2];
  m_fastest_splits.assign(splits.begin(), splits.end());
  m_fastest.swap(path);
  return true;
}

bool launch(std::string_view checkpoint, const fs::path& debug_profile) {
  session.start(course_for(checkpoint));
  record_path.clear();
  if (session.enabled() && !debug_profile.empty()) {
    // main has already checked the exact, isolated debug profile. The two
    // recognized course IDs are the only values used to form a filename.
    record_path =
        debug_profile / "OpenGOAL" / "jak2" / "trials" / (std::string(checkpoint) + ".rjt");
    load_best();
  }
  publish();
  return session.enabled();
}

bool enabled() {
  return session.enabled();
}

int tick(const Vector3f& pos, u32 ticks, int flags) {
  const bool was_best = session.value(7);
  auto phase = session.tick(pos, ticks, flags);
  if (phase == Finished && !was_best && session.value(7) && !record_path.empty() && !save_best()) {
    lg::warn("Could not save the Jak II time trial. The best run is available until exit.");
  }
  publish();
  return phase;
}

int value(int index) {
  return session.value(index);
}

void action(int restart) {
  if (restart == 1) {
    session.restart();
  } else {
    session.start(nullptr);
    record_path.clear();
  }
  publish();
}

Markers snapshot() {
  std::lock_guard guard(frame_lock);
  return frame;
}
}  // namespace rejak::trials
