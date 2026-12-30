#include "seed_world.h"

#include <algorithm>
#include <cmath>

namespace rejak::journey {
namespace {
constexpr float tau = 6.28318530718f;
constexpr float unit = 4096.f;

Point scaled(Point p, float scale) {
  return {p.x * scale, p.y * scale, p.z * scale};
}

Point offset(Point p, float dx, float dy, float dz) {
  return {p.x + dx, p.y + dy, p.z + dz};
}

Point shift(Point p, Point v, float distance) {
  return offset(p, distance * v.x, distance * v.y, distance * v.z);
}

Point cross(Point a, Point b) {
  return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x};
}

Point unit_vector(Point v) {
  return scaled(v, 1.f / std::sqrt(v.x * v.x + v.y * v.y + v.z * v.z));
}

Point towards(Point p, Point q) {
  return unit_vector({q.x - p.x, q.y - p.y, q.z - p.z});
}

Point lerp(Point p, Point q, float u) {
  return {(1 - u) * p.x + u * q.x, (1 - u) * p.y + u * q.y, (1 - u) * p.z + u * q.z};
}

Point around(Point p, float radius, float angle, float dy = 0) {
  return offset(p, radius * std::cos(angle), dy, radius * std::sin(angle));
}

// A colour of 0x808080 passes the texture through at full brightness.
u32 shaded(u32 rgb, float strength) {
  const auto channel = [&](unsigned bit) {
    return static_cast<u32>(std::clamp(((rgb >> bit) & 255) * strength, 0.f, 255.f)) << bit;
  };
  return channel(16) | channel(8) | channel(0);
}

struct Metal {
  const char* deck;
  const char* band;
  const char* trim;
  const char* core;
  unsigned material;
};

constexpr Metal village = {"vil-plankwood", "precursor-tube-script-01", "precursor-metal-edge-01",
                           "precursor-metal-plain-01dk", 6};
constexpr Metal tree = {"ruins-wood2", "ruins-wood", "ruins-wood2-side", "ruins-wood1", 6};
constexpr Metal sap = {"ruins-tower-walk-plain", "ruins-metal-green-main", "ruins-butress-metal-01",
                       "ruins-wood", 8};
constexpr Metal temple = {"temple_sandstone_star01", "temple_sandstone_taper01",
                          "temple_sandstone_trim01", "temple_sandstone_base01", 23};

class Builder {
 public:
  Builder(World& world, int chapter) : m_world(world), m_first(chapter == 1) {}

  void layer(Layer which) { m_layer = which; }

  // Keep contiguous collision ranges for broad-phase checks. A cache query
  // near the hut should never walk all the triangles over the cliff.
  void close_section(size_t first) {
    if (first >= m_world.solid.size()) {
      return;
    }
    Point lo = m_world.solid[first].min, hi = m_world.solid[first].max;
    for (size_t i = first + 1; i < m_world.solid.size(); ++i) {
      const auto& v = m_world.solid[i];
      lo = {std::min(lo.x, v.min.x), std::min(lo.y, v.min.y), std::min(lo.z, v.min.z)};
      hi = {std::max(hi.x, v.max.x), std::max(hi.y, v.max.y), std::max(hi.z, v.max.z)};
    }
    m_world.sections.push_back({lo, hi, first, m_world.solid.size(), m_layer});
  }

  void anchor(Point center, float radius) { m_world.perches.push_back({center, radius}); }

  void column(Point base, Point top, float lower, float upper, unsigned material = 16) {
    const auto begin = m_world.solid.size();
    constexpr int sides = 8;
    for (int i = 0; i < sides; ++i) {
      float a = tau * i / sides, b = tau * (i + 1) / sides;
      Point p = around(top, upper, a), q = around(top, upper, b);
      Point r = around(base, lower, b), s = around(base, lower, a);
      face(p, q, r, true, material);
      face(p, r, s, true, material);
      face(top, q, p, false, material);
    }
    close_section(begin);
  }

  void face(Point a, Point b, Point c, bool wall, unsigned material = 16) {
    // Positions have a single authoritative source. Keep the visual and
    // physical bevels in register, even when the platform has a tapered base.
    a = scaled(a, unit);
    b = scaled(b, unit);
    c = scaled(c, unit);
    u32 pat = (material << (m_first ? 6 : 10)) | (wall ? (1u << (m_first ? 3 : 7)) : 0);
    Point lo{std::min({a.x, b.x, c.x}), std::min({a.y, b.y, c.y}), std::min({a.z, b.z, c.z})};
    Point hi{std::max({a.x, b.x, c.x}), std::max({a.y, b.y, c.y}), std::max({a.z, b.z, c.z})};
    m_world.solid.push_back({{a, b, c}, lo, hi, pat});
  }

  void triangle(const char* texture, Vertex a, Vertex b, Vertex c) {
    auto& vertices = batch(texture).vertices;
    vertices.insert(vertices.end(), {a, b, c});
  }

  void panel(const char* texture,
             Point a,
             Point b,
             Point c,
             Point d,
             float s0,
             float s1,
             u32 top,
             u32 bottom) {
    Vertex va{a, s0, 0, top}, vb{b, s1, 0, top}, vc{c, s1, 1, bottom}, vd{d, s0, 1, bottom};
    triangle(texture, va, vb, vc);
    triangle(texture, va, vc, vd);
  }

  void ring(Point center,
            float radius,
            float next_radius,
            float height,
            float drop,
            int sides,
            const char* tex,
            float wraps,
            u32 top,
            u32 bottom) {
    for (int i = 0; i < sides; ++i) {
      float u = float(i) / sides, v = float(i + 1) / sides;
      float sun = .84f + .16f * std::cos((u + v) * tau * .5f + 1.f);
      panel(tex, around(center, radius, tau * u, height), around(center, radius, tau * v, height),
            around(center, next_radius, tau * v, drop), around(center, next_radius, tau * u, drop),
            u * wraps, v * wraps, shaded(top, sun), shaded(bottom, sun));
    }
  }

  void disc(Point center,
            float radius,
            int sides,
            const char* tex,
            u32 inner,
            u32 outer,
            bool down = false) {
    auto edge = [&](int index) {
      float angle = tau * index / sides;
      auto p = around(center, radius, angle);
      return Vertex{p, .5f + .5f * std::cos(angle), .5f + .5f * std::sin(angle), outer};
    };
    for (int i = 0; i < sides; ++i) {
      triangle(tex, {center, .5f, .5f, inner}, edge(i + (down ? 0 : 1)), edge(i + (down ? 1 : 0)));
    }
  }

  // Capped, tapered timbers and cords, including the braces below walkable decks.
  void pole(Point a,
            Point b,
            float r0,
            float r1,
            const char* tex,
            u32 tint,
            int n = 7,
            float repeat = 1.f,
            unsigned material = 0,
            float wraps = 1.f) {
    const auto first = m_world.solid.size();
    const auto axis = towards(a, b);
    const Point x =
        unit_vector(cross(axis, std::abs(axis.y) < .9f ? Point{0, 1, 0} : Point{1, 0, 0}));
    const auto z = cross(axis, x);
    auto vertex = [&](Point center, float radius, int i, float t) {
      float angle = tau * i / n;
      Point dir = shift(scaled(x, std::cos(angle)), z, std::sin(angle));
      auto bright = .74f + .22f * dir.y - .10f * dir.z;
      return Vertex{shift(center, dir, radius), wraps * i / n, t, shaded(tint, bright)};
    };
    auto contact = [&](Point p, Point q, Point r) {
      const auto normal = cross(towards(p, q), towards(p, r));
      face(p, q, r, unit_vector(normal).y < .65f, material);
    };
    for (int i = 0; i < n; ++i) {
      auto p = vertex(a, r0, i, 0), q = vertex(a, r0, i + 1, 0);
      auto h = vertex(b, r1, i, repeat), k = vertex(b, r1, i + 1, repeat);
      triangle(tex, p, q, k);
      triangle(tex, p, k, h);
      triangle(tex, {a, .5f, .5f, tint}, q, p);
      triangle(tex, {b, .5f, .5f, tint}, h, k);
      if (material) {
        contact(p.position, q.position, k.position);
        contact(p.position, k.position, h.position);
        contact(a, q.position, p.position);
        contact(b, h.position, k.position);
      }
    }
    close_section(first);
  }

  // A row of individually textured planks has one continuous top for running.
  // Only the sides and the end of the span can interrupt a jump.
  void span(Point a,
            Point b,
            float width,
            float depth,
            const char* surface,
            const char* edge,
            u32 tint,
            int boards,
            unsigned material = 6) {
    auto begin = m_world.solid.size();
    auto dir = towards(a, b);
    auto side = unit_vector({-dir.z, 0, dir.x});
    auto corner = [&](float u, float w, float y) {
      return offset(shift(lerp(a, b, u), side, w), 0, y, 0);
    };
    const float h = width * .5f;
    for (int i = 0; i < boards; ++i) {
      float lo = float(i) / boards, hi = float(i + 1) / boards;
      float rim = (i % 3 == 0 ? .045f : 0.f);
      u32 c = shaded(tint, .91f + .045f * (i * 7 % 4));
      panel(surface, corner(lo, -h - rim, 0), corner(lo, h + rim, 0), corner(hi, h + rim, 0),
            corner(hi, -h - rim, 0), 0, 1, c, shaded(c, .93f));
      for (int sign : {-1, 1}) {
        Point p = corner(lo, sign * (h + rim), 0), q = corner(hi, sign * (h + rim), 0);
        if (sign > 0)
          std::swap(p, q);
        panel(edge, p, q, offset(q, 0, -depth, 0), offset(p, 0, -depth, 0), 0, 1, c,
              shaded(c, .6f));
      }
    }
    std::array<Point, 4> top = {corner(0, -h, 0), corner(0, h, 0), corner(1, h, 0),
                                corner(1, -h, 0)};
    face(top[0], top[1], top[2], false, material);
    face(top[0], top[2], top[3], false, material);
    for (int i = 0; i < 4; ++i) {
      Point p = top[i], q = top[(i + 1) % 4], r = offset(p, 0, -depth, 0),
            s = offset(q, 0, -depth, 0);
      face(q, p, r, true, material);
      face(q, r, s, true, material);
      if ((i & 1) == 0)
        panel(edge, q, p, r, s, 0, 2, tint, shaded(tint, .65f));
    }
    panel(edge, corner(0, h, -depth), corner(0, -h, -depth), corner(1, -h, -depth),
          corner(1, h, -depth), 0, 2, shaded(tint, .57f), shaded(tint, .57f));
    close_section(begin);
  }

  // One solid block with tiled faces. The same eight corners define the
  // visible stonework, its four walls, floor and underside.
  void block(Point center,
             Point forward,
             float length,
             float width,
             float depth,
             const char* top,
             const char* wall,
             u32 tint,
             unsigned material = 23) {
    const auto begin = m_world.solid.size();
    const Point right{-forward.z, 0, forward.x};
    auto edge = [&](float u, float v) {
      return shift(shift(center, forward, length * u), right, width * v);
    };
    const std::array<Point, 4> corners = {edge(-.5f, -.5f), edge(-.5f, .5f), edge(.5f, .5f),
                                          edge(.5f, -.5f)};
    auto quad = [&](const char* tex, Point p, Point q, Point r, Point s, float w, float h, u32 a,
                    u32 b, bool vertical) {
      float u = std::max(1.f, std::round(w / 4.f));
      float v = std::max(1.f, std::round(h / 4.f));
      Vertex va{p, 0, 0, a}, vb{q, u, 0, a}, vc{r, u, v, b}, vd{s, 0, v, b};
      triangle(tex, va, vb, vc);
      triangle(tex, va, vc, vd);
      if (material) {
        face(p, q, r, vertical, material);
        face(p, r, s, vertical, material);
      }
    };
    quad(top, corners[0], corners[1], corners[2], corners[3], width, length, tint,
         shaded(tint, .95f), false);
    auto bottom = [&](int i) { return offset(corners[i], 0, -depth, 0); };
    for (int i = 0; i < 4; ++i) {
      int j = (i + 1) % 4;
      auto c = shaded(tint, i % 2 ? .81f : .96f);
      quad(wall, corners[j], corners[i], bottom(i), bottom(j), i % 2 ? length : width, depth, c,
           shaded(c, .51f), true);
    }
    quad(wall, bottom(1), bottom(0), bottom(3), bottom(2), width, length, shaded(tint, .51f),
         shaded(tint, .38f), true);
    close_section(begin);
  }

  void inset(Point center, Point right, float radius, const char* texture, u32 light, int teeth) {
    auto mark = [&](float angle, float r) {
      return offset(shift(center, right, std::cos(angle) * radius * r), 0,
                    radius * r * std::sin(angle), 0);
    };
    for (int i = 0; i < teeth; ++i) {
      const float a = tau * i / teeth, b = tau * (i + 1) / teeth;
      auto aa = mark(a, .7f), bb = mark(b, .7f), tip = mark((a + b) * .5f, 1.f);
      triangle(texture, {center, .5f, .5f, shaded(light, .74f)}, {aa, 0, 0, light},
               {bb, 1, 0, light});
      triangle(texture, {aa, 0, 0, light}, {tip, .5f, 1, shaded(light, .83f)}, {bb, 1, 0, light});
    }
  }

  // A faceted droplet with a raised lip. Use the same silhouette at the
  // planting bed, on the key's stand, and on each matching temple seal.
  void droplet(Point center, Point right, Point up, float radius, const char* glass, u32 tint) {
    const auto normal = cross(right, up);
    constexpr float shape[][2] = {{0, 1},         {-.18f, .58f},  {-.43f, .22f},  {-.59f, -.07f},
                                  {-.62f, -.33f}, {-.54f, -.56f}, {-.34f, -.76f}, {0, -.86f},
                                  {.34f, -.76f},  {.54f, -.56f},  {.62f, -.33f},  {.59f, -.07f},
                                  {.43f, .22f},   {.18f, .58f}};
    constexpr int n = sizeof(shape) / sizeof(shape[0]);
    const auto point = [&](int i, float scale, float depth, u32 color) {
      const float x = shape[i][0], y = shape[i][1];
      auto pos = shift(shift(center, right, radius * x * scale), up, radius * y * scale);
      return Vertex{shift(pos, normal, depth), .5f + .5f * x, .5f - .5f * y, color};
    };
    const auto core = shift(shift(center, up, -.24f * radius), normal, .037f);
    for (int i = 0; i < n; ++i) {
      const int j = (i + 1) % n;
      auto rim = point(i, 1.f, 0, 0xb7eeff), end = point(j, 1.f, 0, 0xb7eeff);
      const auto hue = shaded(tint, .66f + .18f * (1.f - shape[i][0]));
      auto a = point(i, .85f, .016f, hue), b = point(j, .85f, .016f, hue);
      triangle(glass, rim, end, b);
      triangle(glass, rim, b, a);
      triangle(glass, {core, .5f, .62f, i == 4 || i == 5 ? 0xa5eeffu : tint}, a, b);
    }
  }

  void landing(Point center, float radius, const Metal& metal, u32 hue = 0x978768) {
    const auto begin = m_world.solid.size();
    anchor(center, radius * .88f);
    constexpr int sides = 12;
    disc(center, radius * .86f, sides, metal.deck, 0x958672, 0x706148);
    ring(center, radius * .86f, radius, 0, 0, sides, metal.trim, 4, hue, 0xa58d66);
    ring(center, radius, radius, 0, -.14f, sides, metal.trim, 4, 0xa58d66, 0x736041);
    ring(center, radius, radius * .94f, -.14f, -.54f, sides, metal.band, 3, hue, shaded(hue, .68f));
    ring(center, radius * .94f, radius * .92f, -.54f, -.68f, sides, metal.trim, 4, hue, 0x5d4a3e);
    ring(center, radius * .92f, radius * .55f, -.68f, -.96f, sides, metal.core, 3, 0x634b37,
         0x47362e);
    disc(offset(center, 0, -.96f, 0), radius * .55f, sides, metal.core, 0x503d34, 0x3c2c26, true);
    for (int i = 0; i < sides; ++i) {
      const float a = tau * i / sides, b = tau * (i + 1) / sides;
      auto p = around(center, radius, a), q = around(center, radius, b);
      auto lo = around(center, radius * .92f, a, -.68f),
           hi = around(center, radius * .92f, b, -.68f);
      face(center, q, p, false, metal.material);
      face(p, q, hi, true);
      face(p, hi, lo, true);
      face(offset(center, 0, -.96f, 0), lo, hi, true);
    }
    close_section(begin);
  }

  Point bezel(Point at, float radius, const char* metal) {
    const auto p = offset(at, 0, .025f, 0);
    ring(p, radius * .88f, radius, .018f, 0, 24, metal, 4, 0xb59356, 0x75522e);
    disc(offset(p, 0, .018f, 0), radius * .88f, 24, metal, 0x755538, 0x644831);
    return p;
  }

  void rain_seal(Point at,
                 Point ahead,
                 float radius,
                 const char* metal,
                 const char* light,
                 u32 color) {
    const auto p = bezel(at, radius, metal);
    ring(p, radius * .745f, radius * .805f, .036f, .036f, 32, light, 3, color, color);
    droplet(offset(p, 0, .043f, 0), {-ahead.z, 0, ahead.x}, ahead, radius * .68f, light, color);
  }

  void medallion(Point at,
                 float radius,
                 const char* metal,
                 const char* light,
                 u32 color,
                 int petals = 8) {
    const auto p = bezel(at, radius, metal);
    ring(p, radius * .55f, radius * .64f, .036f, .036f, 24, light, 3, color, color);
    for (int i = 0; i < petals; ++i) {
      float a = tau * i / petals;
      auto k = offset(p, 0, .042f, 0);
      triangle(light, {around(k, radius * .83f, a), .5f, .12f, color},
               {around(k, radius * .38f, a - .215f), 0, .92f, color},
               {around(k, radius * .38f, a + .215f), 1, .92f, color});
    }
    disc(offset(p, 0, .044f, 0), radius * .32f, 12, light, color, shaded(color, .86f));
  }

  void village_bridge(Point a, Point b, float width, int boards) {
    constexpr auto wood = "vil-hut-wood-01", rope = "vil-rope-01";
    span(a, b, width, .27f, "vil-plankwood-onwalls", "vil-wood-thick-top", 0x968669, boards);
    auto dir = towards(a, b);
    Point side = unit_vector({-dir.z, 0, dir.x});
    for (int sign : {-1, 1}) {
      auto p = shift(a, side, sign * (width * .5f - .19f));
      auto q = shift(b, side, sign * (width * .5f - .19f));
      pole(offset(p, 0, -.3f, 0), offset(q, 0, -.3f, 0), .16f, .15f, wood, 0x8d7659, 7, 3);
      if (width >= 2.9f) {
        auto lo = shift(p, side, sign * .33f), hi = shift(q, side, sign * .33f);
        Point prev{};
        for (int i = 0; i <= 10; ++i) {
          float u = .045f + .091f * i;
          auto here = lerp(lo, hi, u);
          if (i % 5 == 0) {
            pole(offset(here, 0, -.7f, 0), offset(here, 0, .88f, 0), .14f, .13f, wood, 0xa68964);
            pole(offset(here, 0, .50f, 0), offset(here, 0, .74f, 0), .163f, .163f, rope, 0xa19176);
          }
          auto now = offset(here, 0, .64f - .21f * std::sin(tau * (i % 5) * .1f), 0);
          if (i)
            pole(prev, now, .047f, .047f, rope, 0xb8a165, 5, 1);
          prev = now;
        }
      }
    }
  }

  // Two sides of a folded blade. Shape the silhouette with geometry, so the
  // leaves can share an opaque terrain draw without rectangular alpha fringes.
  void frond(Point p,
             float angle,
             float length,
             float width,
             float lift,
             float tip,
             const char* tex,
             u32 tint) {
    const Point axis{std::cos(angle), 0, std::sin(angle)};
    const Point normal{-axis.z, 0, axis.x};
    auto blade = [&](float u, int side) {
      const float w = std::pow(std::max(.001f, std::sin(u * tau * .5f)), .73f) * width;
      const float y =
          4.f * lift * u * (1.f - u) + tip * u + (side == 0 ? w * .31f : side * w * .08f);
      auto q = shift(shift(p, axis, u * length), normal, w * side + .12f * std::sin(u * tau));
      const float brightness = (.49f + .48f * u) * (side == 0 ? 1.2f : (side < 0 ? .72f : 1.f));
      return Vertex{offset(q, 0, y, 0), .5f + .5f * side, u, shaded(tint, brightness)};
    };
    for (int i = 0; i < 6; ++i) {
      float u = i / 6.f, v = (i + 1) / 6.f;
      for (int j = -1; j < 1; ++j) {
        Vertex a = blade(u, j), b = blade(u, j + 1), c = blade(v, j + 1), d = blade(v, j);
        triangle(tex, a, b, c);
        triangle(tex, a, c, d);
        triangle(tex, d, c, a);
        triangle(tex, c, b, a);
      }
    }
  }

  void leaves(Point p,
              float r,
              u32 color,
              int count,
              const char* texture = "vil1-jng-leafyground") {
    for (int i = 0; i < count; ++i) {
      float angle = tau * i / count + .28f;
      auto foot = around(p, r * .78f, angle, -.56f);
      frond(foot, angle, (i % 2 ? 1.54f : 2.07f), i % 2 ? .4f : .53f, .72f, -1.34f - .91f * (i % 3),
            texture, color);
    }
  }

  void lamp_base(Point p, float r, const Metal& metal, const char* gem, u32 tint) {
    ring(p, r * .55f, r * .32f, -.96f, -1.25f, 12, metal.trim, 3, 0xa88555, 0x785739);
    ring(p, r * .32f, r * .29f, -1.25f, -1.55f, 12, gem, 3, tint, shaded(tint, .7f));
    ring(p, r * .29f, r * .06f, -1.55f, -2.28f, 12, metal.core, 3, 0x785739, 0x57402c);
    disc(offset(p, 0, -2.28f, 0), r * .06f, 12, gem, tint, tint, true);
  }

  void village_bed(Point p, int bed, Point ahead) {
    const auto color = bed == 0 ? 0xffbd4b : 0x65edff;
    const auto gem = bed == 0 ? "precursor-metal-plain-01" : "bluelight";
    landing(p, 3.14f, village, bed == 0 ? 0xd99b50 : 0x61baca);
    lamp_base(p, 3.14f, village, gem, color);
    leaves(p, 3.14f, bed == 0 ? 0xc39852 : 0x63a6cf, 13);
    auto dirt = offset(p, 0, .022f, 0);
    disc(dirt, 2.08f, 24, "vil-rice-soil", 0x997450, 0x69482b);
    ring(p, 2.05f, 2.27f, .03f, .03f, 24, gem, 6, color, shaded(color, .85f));
    if (bed == 0)
      medallion(dirt, 1.08f, village.trim, gem, color, 10);
    else
      rain_seal(dirt, ahead, 1.08f, village.trim, gem, color);
    const Point side{-ahead.z, 0, ahead.x};
    for (int i = -2; i <= 2; ++i) {
      const float theta = i * .49f;
      auto foot = shift(shift(p, ahead, 3.15f * std::cos(theta)), side, 3.15f * std::sin(theta));
      const float ht = bed == 0 ? 3.7f - .85f * std::abs(i) : 1.6f + 1.01f * std::abs(i);
      auto crown = offset(foot, 0, ht, 0);
      auto base = offset(foot, 0, -.47f, 0);
      pole(base, crown, .33f, .185f, village.band, 0xb69670, 8, 2);
      column(base, offset(crown, 0, .46f, 0), .33f, .22f);
      pole(offset(foot, 0, -.36f, 0), offset(foot, 0, .28f, 0), .39f, .35f, village.trim, 0x967c55);
      pole(offset(crown, 0, -.45f, 0), crown, .27f, .27f, village.trim, 0xad844d);
      pole(crown, offset(crown, 0, .48f, 0), .24f, .045f, gem, color);
    }
    m_world.beds[bed] = p;
    layer(bed == 0 ? Layer::SunSprout : Layer::RainSprout);
    // Leave the center clear for the planter. From the approach the sprout
    // grows beside the player, out of the third-person camera's blind spot.
    auto start = shift(shift(p, ahead, 1.19f), side, bed == 0 ? 1.29f : -1.29f);
    auto shoot =
        offset(shift(start, side, bed == 0 ? .16f : -.16f), ahead.x * .11f, 1.76f, ahead.z * .11f);
    pole(offset(start, 0, -.12f, 0), shoot, .154f, .072f, "vil-hut-wood-01", 0x83c956, 7);
    for (int i = 0; i < 6; ++i) {
      float angle = tau * i / 6.f + .61f;
      frond(lerp(start, shoot, .40f + .094f * i), angle, .92f + .14f * (i % 2), .26f, .32f, .16f,
            "vil1-jng-leafyground", bed == 0 ? 0xd3bf56 : 0x68bac7);
    }
    pole(shoot, offset(shoot, 0, .23f, 0), .11f, .32f, gem, color);
    pole(offset(shoot, 0, .23f, 0), offset(shoot, 0, .62f, 0), .32f, .028f, gem, color);
    layer(Layer::Still);
  }

 private:
  Batch& batch(const char* texture) {
    for (auto& b : m_world.batches) {
      if (b.layer == m_layer && b.texture == texture) {
        return b;
      }
    }
    if (std::find(m_world.layers.begin(), m_world.layers.end(), m_layer) == m_world.layers.end()) {
      m_world.layers.push_back(m_layer);
    }
    m_world.batches.push_back({texture, {}, m_layer});
    return m_world.batches.back();
  }

  World& m_world;
  Layer m_layer = Layer::Still;
  bool m_first;
};

// The gap north of the broken bridge is open from the canal up to the sky.
// Leave the bridge machinery and the tower's moving parts undisturbed.
void grow_tree(World& world, Builder& build, Path branch) {
  world.level = "ruins";
  const bool sun = branch == Path::Sun;
  constexpr auto bark = "ruins-wood";
  constexpr auto leaf = "ruins-tower-walk-plain";
  constexpr auto glass = "ruins-lamp-bulb";
  const u32 sap_color = sun ? 0xffc640 : 0x56eaff;
  const u32 foliage = sun ? 0x68c749 : 0x47c2af;
  auto point = [](float x, float y, float z) { return Point{1022.2f + x, y, -289.5f + z}; };
  struct Limb {
    float x, y, z, radius;
    int light = 0;
  };
  const Limb roots[] = {{-5.05f, 24.98f, 31.59f, 2.12f},
                        {0.42f, 25.86f, 28.42f, 1.93f},
                        {2.96f, 26.71f, 22.65f, 2.52f, 1},
                        {0.36f, 26.88f, 16.79f, 1.94f},
                        {1.53f, 28.04f, 10.61f, 2.32f}};
  const Limb high_branches[] = {
      {-4.76f, 29.17f, 9.86f, 2.23f},      {-9.46f, 30.34f, 5.32f, 1.97f},
      {-10.72f, 31.16f, -0.99f, 2.62f, 2}, {-9.24f, 32.1f, -7.12f, 2.08f},
      {-4.18f, 33.26f, -10.34f, 2.35f},    {2.2f, 34.38f, -11.22f, 1.96f},
      {8.43f, 35.23f, -9.9f, 2.2f},        {11.33f, 36.28f, -3.98f, 1.99f},
      {11.f, 37.12f, 2.45f, 2.65f, 3},     {7.48f, 38.01f, 7.69f, 2.14f},
      {1.5f, 38.99f, 10.34f, 2.03f},       {-3.32f, 40.18f, 6.94f, 2.19f}};
  const Limb rain_walk[] = {{7.21f, 28.91f, 9.01f, 2.03f},    {10.8f, 30.08f, 3.89f, 2.21f},
                            {9.56f, 29.78f, -2.22f, 1.89f},   {9.28f, 30.91f, -8.5f, 2.17f},
                            {4.33f, 32.23f, -12.42f, 1.95f},  {-1.6f, 32.48f, -14.48f, 2.63f, 2},
                            {-10.6f, 33.23f, -13.61f, 2.1f},  {-14.02f, 34.31f, -8.71f, 1.91f},
                            {-10.31f, 35.4f, -3.63f, 2.16f},  {-8.11f, 36.6f, 2.02f, 2.02f},
                            {-11.f, 37.21f, 7.69f, 2.64f, 3}, {-6.f, 38.54f, 11.43f, 2.12f},
                            {-0.2f, 39.16f, 8.89f, 2.32f},    {3.98f, 40.33f, 4.4f, 1.96f}};

  // Buttress roots, a crooked trunk and a forked crown. The stronger limbs
  // have the same tapered contact surfaces as their visible bark.
  auto limb = [&](Point p, Point q, float r, float s, int sides = 9) {
    build.pole(p, q, r, s, bark, 0xcaaa80, sides, 2, 6, r > 2.f ? 4.f : 2.f);
  };
  const Point foot = point(-1.3f, 7.f, 1.f);
  const Point waist = point(.8f, 21.f, -.36f);
  const Point knot = point(-.86f, 32.5f, .93f);
  const Point altar = point(-0.63f, 41.01f, 1.56f);
  limb(point(-1.f, -9.f, 1.f), offset(foot, 0, 1.f, 0), 6.9f, 5.6f, 14);
  limb(offset(foot, 0, -1.f, 0), offset(waist, 0, 1.4f, 0), 5.8f, 3.9f, 14);
  limb(offset(waist, 0, -1.f, 0), offset(knot, 0, .65f, 0), 4.2f, 3.18f, 14);
  limb(offset(knot, 0, -1.f, 0), offset(altar, 0, -.76f, 0), 3.39f, 2.32f, 14);
  for (int j = 0; j < 8; ++j) {
    const float a = tau * j / 8.f;
    Point root = around(foot, 7.8f, a, -4.6f);
    limb(around(waist, 2.1f, a + .29f, -3.2f), root, 1.72f, 2.07f, 7);
    limb(offset(root, 0, 1.f, 0), around(foot, 14.f, a + .26f, -15.f), 2.13f, .69f, 7);
  }
  auto crown = [&](Point p, float size, int ring) {
    for (int i = 0; i < 11; ++i) {
      const float a = tau * i / 11.f + ring * .53f;
      build.frond(p, a, size * (.78f + .11f * (i % 4)), .21f * size, size * .32f,
                  -(.47f + .16f * (i % 3)) * size, leaf,
                  i % 3 == 0 ? (sun ? 0xe8bf42 : 0x55a891) : foliage);
      if ((i + ring) % 2 == 0)
        build.frond(p, a + .17f, size * .69f, .156f * size, size * .26f, .14f * size, leaf,
                    sun ? 0xa7d45d : 0x73d389);
    }
    build.pole(offset(p, 0, -.43f, 0), offset(p, 0, .67f, 0), .72f, .22f, tree.core, 0xffb462);
  };
  const Point split = point(.11f, 44.1f, -4.53f);
  limb(offset(knot, 0, 2, 0), split, 2.45f, 1.54f);
  for (int i : {-1, 1}) {
    const auto elbow = point(4.87f * i, 45.24f + i, -5.7f);
    const auto top = point(8.75f * i, 51.83f + i, -7.16f);
    limb(offset(split, 0, -.61f, 0), elbow, 1.33f, .87f);
    limb(offset(elbow, 0, -.5f, 0), top, .94f, .54f);
    crown(top, 5.8f + i * .36f, 2 + i);
    auto low = point(11.93f * i, 47.18f + i, -10.06f);
    limb(elbow, low, .74f, .41f, 7);
    crown(low, 3.65f, 4 + i);
  }
  const Point head = point(sun ? -1.41f : 1.82f, 52.75f, -5.57f);
  limb(offset(split, 0, -.59f, 0), head, 1.47f, .77f);
  crown(head, 8.76f, 7);

  // A root that has grown through the stone at the end of the old bridge.
  auto at = [&](Limb l) { return point(l.x, l.y, l.z); };
  Point tip = point(2.f, 20.87f, 21.55f);
  limb(offset(waist, 0, -7.f, 0), point(-.58f, 17.26f, 12.42f), 2.34f, 1.72f);
  limb(point(-.77f, 17.f, 11.45f), tip, 1.78f, 1.35f);
  limb(offset(tip, 0, -.35f, -.67f), offset(at(roots[0]), 0, -1.25f, 0), 1.32f, .78f);
  const Point root_bases[] = {offset(at(roots[0]), 0, -1.84f, 0), point(-1.47f, 22.25f, 26.24f),
                              tip, point(.13f, 18.5f, 15.45f), point(.13f, 15.81f, 8.12f)};
  for (size_t i = 0; i < std::size(roots); ++i)
    limb(root_bases[i], offset(at(roots[i]), 0, -.64f, 0), .98f, 1.07f, 8);
  auto ledge = [&](Limb l, int i) {
    const auto p = at(l);
    build.landing(p, l.radius, l.light ? sap : tree, l.light ? sap_color : 0xbd9a68);
    if (l.light) {
      world.lights[l.light - 1] = p;
      build.medallion(p, 1.52f, sap.trim, "grunt-gem-01", 0x89fa86, 6);
      build.lamp_base(p, l.radius, sap, glass, sap_color);
    } else {
      // The grain on an exposed cut makes the safe part of the edge legible.
      for (int j = 1; j < 4; ++j) {
        float r = l.radius * (.07f + .19f * j);
        build.ring(p, r, r + .04f, .019f, .019f, 18, tree.deck, 3, 0x755234, 0x64482a);
      }
      build.ring(p, l.radius * .84f, l.radius * .96f, .02f, .02f, 12, leaf, 4,
                 shaded(foliage, 1.12f), shaded(foliage, .59f));
    }
    if (!i)
      return;
    build.leaves(p, l.radius, i % 3 == 2 ? sap_color : foliage, l.light ? 11 : 6, leaf);
    for (int j = 0; j < 3; ++j) {
      float a = tau * j / 3.f + .67f * i;
      const Point stem = around(p, .84f * l.radius, a, -.3f);
      const Point end = around(p, 1.1f * l.radius, a + .1f, -1.88f - .45f * ((i + j) % 4));
      build.pole(stem, end, .118f, .056f, tree.core, 0x8cae59, 5);
      build.pole(end, offset(end, 0, -.36f, 0), .055f, .22f, glass, sap_color, 5);
      build.pole(offset(end, 0, -.36f, 0), offset(end, 0, -.86f, 0), .22f, .013f, glass, sap_color,
                 5);
    }
  };
  int index = 0;
  for (auto l : roots)
    ledge(l, index++);
  auto branch_step = [&](Limb l) {
    const Point p = at(l);
    const Point joint = point(l.x * .61f, l.y - 2.83f, l.z * .61f);
    auto attach = point(.21f, l.y - 5.55f, .55f);
    limb(attach, joint, 1.1f, .79f, 8);
    limb(lerp(attach, joint, .87f), offset(p, 0, -.67f, 0), .84f, .68f, 8);
    ledge(l, index++);
  };
  if (sun) {
    for (auto l : high_branches)
      branch_step(l);
  } else {
    for (auto l : rain_walk)
      branch_step(l);
    // One long, slightly uphill run along the far side above the canal.
    auto a = at(rain_walk[5]), b = at(rain_walk[6]);
    auto p = lerp(a, b, .215f), q = lerp(a, b, .807f);
    p.y = a.y - .023f;
    q.y = b.y - .023f;
    build.span(p, q, 2.14f, .49f, tree.deck, bark, 0xc0a66f, 10);
    build.anchor(lerp(p, q, .5f), .96f);
  }

  build.landing(altar, 3.12f, sap, sap_color);
  build.leaves(altar, 3.12f, foliage, 14, leaf);
  if (sun)
    build.medallion(altar, 1.96f, sap.trim, glass, sap_color, 10);
  else
    build.rain_seal(altar, {0, 0, -1}, 1.96f, sap.trim, glass, sap_color);
  for (int i = 0; i < 3; ++i) {
    const float a = tau * (i + .5f) / 3;
    const auto p = around(altar, 2.52f, a);
    build.medallion(p, .39f, tree.band, glass, sap_color, 4);
  }
  world.beds[sun ? 0 : 1] = altar;

  // A suspended ring with two teeth. Taking it removes just this piece of
  // scenery, leaving the engraved seat in the tree for the return trip.
  build.layer(Layer::Key);
  const auto center = offset(altar, 0, 2.01f, 0);
  auto tip_at = [&](float angle) {
    return offset(center, .54f * std::cos(angle), .54f * std::sin(angle), 0);
  };
  for (int i = 0; i < 12; ++i) {
    build.pole(tip_at(i * tau / 12.f), tip_at((i + 1) * tau / 12.f), .139f, .139f, sap.trim,
               i % 3 == 0 ? 0xffb447 : 0xffdb76, 7);
  }
  auto post = offset(center, 0, -1.41f, 0);
  build.pole(post, offset(center, 0, -.49f, 0), .125f, .14f, sap.trim, 0xffd565);
  for (float d : {0.f, .33f})
    build.pole(offset(post, 0, d, 0), offset(post, .38f - d * .33f, d, 0), .13f, .12f, sap.trim,
               0xffd364);
  build.pole(offset(center, 0, -.32f, 0), center, .02f, .29f, glass, sap_color);
  build.pole(center, offset(center, 0, .32f, 0), .29f, .02f, glass, sap_color);
  build.layer(Layer::Still);
}

// A self-contained lower gallery below the plateau. The camera looks along
// the nave using the original entrance bearing. The nearest ravine geometry
// starts 72 metres down this axis, just beyond the far wall.
// A continuous strip follows the parabolic path of a jet, with one set of
// scrolling UVs from the nozzle to the splash instead of capped segments.
void spring(Builder& build, Point basin, int row) {
  constexpr auto water = "temple-waterfall";
  const Point bowl = offset(basin, 0, .542f, 0);
  build.disc(bowl, 1.54f, 16, water, 0x70baff, 0x426fa1);
  build.ring(bowl, .35f, .59f, .08f, .015f, 12, water, 2, 0xafdfff, 0x76b8ff);
  constexpr int steps = 10, sides = 5;
  for (int i = 0; i < 5; ++i) {
    const float a = tau * i / 5.f + .21f * row;
    const float lift = 7.3f + 1.31f * row + .61f * std::cos(2 * a);
    const float reach = 1.16f + .15f * std::sin(2 * a);
    const Point radial{std::cos(a), 0, std::sin(a)};
    const Point side{-radial.z, 0, radial.x};
    auto vertex = [&](int k, int j) {
      const float u = float(k) / steps;
      const Point p = around(bowl, reach * u, a, lift * u * (1.f - u) - .025f);
      const auto axis = unit_vector(offset(scaled(radial, reach), 0, lift * (1.f - 2.f * u), 0));
      const float angle = tau * j / sides;
      const float width = .092f * (1.25f - u * .59f);
      auto normal = shift(scaled(side, std::cos(angle)), cross(axis, side), std::sin(angle));
      auto color = shaded(0x6eafff, .87f + .13f * std::cos(angle - .55f));
      return Vertex{shift(p, normal, width), float(j) / sides, u * 3, color};
    };
    for (int k = 0; k < steps; ++k) {
      for (int j = 0; j < sides; ++j) {
        auto p = vertex(k, j), q = vertex(k, j + 1);
        auto r = vertex(k + 1, j + 1), s = vertex(k + 1, j);
        build.triangle(water, p, q, r);
        build.triangle(water, p, r, s);
      }
    }
    auto splash = around(bowl, reach, a);
    build.ring(splash, .082f, .23f, .075f, .02f, 8, water, 1, 0xd0faff, 0x80aeef);
    build.ring(splash, .25f, .32f, .016f, .012f, 10, water, 2, 0x86bcff, 0x5b99e2);
  }
}

void build_chamber(World& world, Builder& build, Path branch) {
  world.level = "templex";
  const bool sun = branch == Path::Sun;
  constexpr auto stone = "temple_sandstone_ground02", fluted = "temple_sandstone_pill07";
  constexpr auto relief = "temple_sandstone_taper01", slab = "temple_sandstone_plat01";
  constexpr auto gleam = "temple_sandstone_steptop01", water = "temple-waterfall";
  constexpr auto trim = "temple_sandstone_trim01", worn = "temple_sandstone_out_01";
  constexpr auto wall = "temple_sandstone_base01", tile = "temple_sandstone_scale_01";
  constexpr u32 brass = 0xd4964c, azure = 0x448cff;
  const u32 hue = sun ? 0xffce61 : azure;
  const auto crystal = sun ? gleam : water;
  const auto forward = unit_vector({.7518f, 0, -.6594f});
  const Point right{-forward.z, 0, forward.x};
  auto at = [&](float distance, float y, float across = 0.f) {
    return shift(shift({4198.65f, y, 4135.24f}, forward, distance), right, across);
  };
  auto seal = [&](Point pos, float radius, bool gold) {
    if (gold)
      build.medallion(pos, radius, trim, gleam, 0xffc14a, 10);
    else
      build.rain_seal(pos, forward, radius, trim, water, azure);
  };
  auto emblem = [&](Point pos, Point across, float radius) {
    if (sun) {
      build.inset(pos, across, radius, gleam, hue, 10);
    } else {
      build.droplet(pos, across, {0, 1, 0}, radius, water, azure);
    }
  };
  auto block = [&](float d, float y, float s, float length, float width, float depth,
                   const char* top, const char* side, u32 color, unsigned material = 23) {
    build.block(at(d, y, s), forward, length, width, depth, top, side, color, material);
  };

  // Thick walls and vaulted ribs close the space from every normal camera
  // angle. The painted water lies below the automatic fall recovery height.
  block(26, 59, 0, 86, 43, 2, water, worn, 0x5d9db2);
  block(26, 99, 0, 86, 43, 2, worn, tile, 0x886b5b);
  block(-17.67f, 98, 0, 1.5f, 46, 40, stone, wall, 0x72584b);
  block(69.67f, 98, 0, 1.5f, 46, 40, stone, wall, 0x7b6152);
  auto column = [&](float d, float s, float base, float top, float r) {
    Point a = at(d, base, s), b = at(d, top, s);
    build.column(a, b, r, r * .8f, 23);
    build.ring(a, r * .8f, r, top - base, 0, 12, fluted, 3, 0xb39865, 0x625043);
    for (float y : {base + 1.14f, top - 1.6f}) {
      auto q = at(d, y, s);
      build.ring(q, r * 1.19f, r * 1.33f, .92f, -.26f, 12, relief, 3, brass, 0x735237);
      build.ring(q, r * 1.33f, r * .89f, -.26f, -.62f, 12, trim, 3, 0x98794f, 0x574030);
      build.ring(q, r * .87f, r * 1.19f, 1.32f, .92f, 12, trim, 3, 0x7a553d, 0xb28952);
    }
  };
  for (int sign : {-1, 1}) {
    block(26, 98, sign * 22.22f, 86, 1.56f, 40, stone, worn, 0x746458);
    for (float y : {64.f, 82.5f, 94.3f}) {
      block(26, y, sign * 20.71f, 86, 1.76f, 1.41f, trim, relief, 0xb79258);
      block(26, y - .3f, sign * 19.82f, 86, .12f, .19f, crystal, crystal, hue, 0);
    }
    for (int i = 0; i < 9; ++i) {
      float d = -12.f + 9.82f * i;
      column(d, sign * 18.9f, 58.75f, 96.96f, 1.36f);
      block(d, 96.89f, sign * 15.89f, 3.06f, 10.72f, 4.85f, slab, relief, 0x896648);
      block(d, 92.09f, sign * 17.3f, 2.84f, 6.7f, 3.12f, wall, trim, 0x816549);
      build.pole(at(d, 88.83f, sign * 18.9f), at(d, 96.1f, sign * 10.93f), 1.12f, .72f, relief,
                 0xb88c5e, 8, 4);
      if (i < 8) {
        // Inset panels break up the long walls and catch the light from the seals.
        block(d + 4.91f, 81.83f, sign * 21.13f, 5.54f, .74f, 15.87f, worn,
              i % 3 == 1 ? water : tile, i % 3 == 1 ? 0x528da4 : 0x6b625b);
        for (int corner : {-1, 1}) {
          block(d + 4.91f + corner * 2.99f, 81.91f, sign * 20.54f, .56f, .97f, 17.97f, trim, wall,
                0x95673f);
        }
        if (i % 3 != 1) {
          auto panel = at(d + 4.91f, 76.4f, sign * 20.72f);
          auto across = scaled(forward, -static_cast<float>(sign));
          build.inset(panel, across, 2.38f, trim, 0xbf8b49, 8);
          build.inset(shift(panel, right, -.04f * sign), across, 2.03f, tile, 0x593927, 8);
          emblem(shift(panel, right, -.08f * sign), across, 1.43f);
        }
      }
    }
  }
  for (int i = 0; i < 9; ++i) {
    float d = -12.f + 9.82f * i;
    block(d, 97.46f, 0, 2.41f, 32.32f, 1.72f, wall, relief, 0x83664a);
    block(d, 95.79f, 0, 1.82f, 1.82f, 2.84f, trim, tile, 0x987044);
    build.pole(at(d, 93.21f), at(d, 92.16f), 1.01f, .15f, crystal, hue, 8);
  }

  // The player sees the split, three paired seals and the closed door from
  // the first landing. Each crosswalk makes a wrong choice recoverable.
  auto dais = [&](float d, float y, float across, float length, float width) {
    block(d, y, across, length, width, 1.19f, stone, relief, 0xa99577);
    block(d, y - 1.15f, across, length + .32f, width + .32f, .39f, trim, trim, brass);
    block(d, y - 1.52f, across, length - .42f, width - .42f, y - 59.84f, worn, wall, 0x826443);
    for (int sign : {-1, 1}) {
      block(d, y + .021f, across + sign * (width * .5f - .26f), length - .07f, .38f, .05f, trim,
            trim, brass, 0);
    }
  };
  dais(-4.4f, 72.29f, 0, 19.22f, 12.16f);
  build.anchor(at(0, 72.29f), 3.82f);
  build.anchor(at(3.92f, 72.29f), 1.15f);
  seal(at(1.76f, 72.29f), 2.07f, sun);
  auto stone_step = [&](float d, float y, float s, float r) {
    auto p = at(d, y, s);
    build.landing(p, r, temple, 0xbfa064);
    build.ring(p, r * .53f, r * .32f, -.96f, -2.06f, 12, fluted, 4, 0x8c6747, 0x554130);
    build.pole(offset(p, 0, -2.f, 0), offset(p, 0, -3.27f, 0), r * .32f, .11f, trim, 0x906f4a, 8);
    build.ring(p, r * .75f, r * .81f, .024f, .024f, 24, gleam, 5, 0xe1c07b, 0xd2b07e);
  };
  for (int sign : {-1, 1}) {
    stone_step(9.03f, 73.12f, sign * 2.71f, 2.24f);
    stone_step(31.41f, 73.86f, sign * 3.65f, 2.04f);
  }
  stone_step(35.98f, 74.41f, 0, 2.42f);
  dais(20.24f, 73.28f, 0, 3.42f, 17.24f);
  for (float cross : {-6.21f, -3.f, 0.f, 3.f, 6.21f})
    build.anchor(at(20.24f, 73.28f, cross), 1.62f);
  for (int j = -2; j <= 2; ++j) {
    float s = 3.12f * j;
    if (j == 0)
      seal(at(20.24f, 73.28f, s), .72f, sun);
    else
      build.medallion(at(20.24f, 73.28f, s), .56f, trim, gleam, brass, 4);
  }
  const Layer lit_layers[] = {Layer::FirstSeal, Layer::SecondSeal, Layer::ThirdSeal};
  for (int index = 0; index < 3; ++index) {
    float d = index == 0 ? 14.82f : index == 1 ? 25.81f : 41.18f;
    float y = index == 0 ? 73.89f : index == 1 ? 74.44f : 75.09f;
    for (int sign : {-1, 1}) {
      bool gold = index == 1 ? sign > 0 : sign < 0;
      const u32 color = gold ? 0xffbb3b : azure;
      const auto jewel = gold ? gleam : water;
      const float s = sign * (index == 2 ? 4.82f : 6.18f);
      const auto p = at(d, y, s);
      const float radius = index == 2 ? 2.72f : 2.55f;
      build.landing(p, radius, temple, color);
      build.lamp_base(p, radius, temple, jewel, color);
      seal(p, 1.94f, gold);
      const auto post = at(d, y, s + sign * 2.86f);
      build.pole(offset(post, 0, -2.31f, 0), offset(post, 0, 2.03f, 0), .59f, .32f, fluted, brass,
                 8, 2, 23);
      build.pole(offset(post, 0, 1.76f, 0), offset(post, 0, 2.16f, 0), .55f, .69f, trim, 0xcf9156,
                 8);
      build.pole(offset(post, 0, 2.16f, 0), offset(post, 0, 2.93f, 0), .62f, .09f, jewel, color, 8);
      if (gold == sun) {
        world.lights[index] = p;
        build.layer(lit_layers[index]);
        build.ring(p, radius * .79f, radius * .96f, .065f, .065f, 24, crystal, 6, hue, hue);
        build.ring(p, radius + .018f, radius + .018f, .02f, -.22f, 12, crystal, 6, hue, hue);
        build.layer(Layer::Still);
      } else {
        world.alternate[index] = p;
      }
    }
  }
  // The three sunken sockets light as the route is solved. Gate trim and
  // collision share the lifting layer, including the underside of the slab.
  dais(46.81f, 74.52f, 0, 6.41f, 18.16f);
  for (float cross : {-5.11f, 0.f, 5.11f})
    build.anchor(at(46.21f, 74.52f, cross), 2.21f);
  block(52.1f, 74.51f, 0, 4.42f, 9.27f, 4.15f, stone, wall, 0xa89578);
  build.anchor(at(52.17f, 74.51f), 1.73f);
  for (int sign : {-1, 1}) {
    block(49.76f, 97.18f, sign * 12.99f, 2.11f, 17.48f, 38.67f, worn, wall, 0x956f4e);
    block(48.61f, 93.18f, sign * 10.78f, .82f, 7.39f, 22.64f, trim, fluted, 0xc19964);
    column(47.61f, sign * 5.94f, 74.31f, 92.38f, 1.18f);
    column(47.11f, sign * 14.88f, 58.89f, 93.36f, 1.51f);
    for (float j : {75.2f, 86.73f, 92.88f}) {
      block(48.05f, j, sign * 10.86f, 1.03f, 7.98f, 1.26f, trim, relief, brass);
    }
    build.inset(at(48.16f, 81.15f, sign * 10.8f), right, 3.51f, trim, brass, 12);
    build.inset(at(48.12f, 81.15f, sign * 10.8f), right, 3.06f, tile, 0x533b27, 12);
    emblem(at(48.08f, 81.15f, sign * 10.8f), right, 2.34f);
    block(48.38f, 84.59f, sign * 4.46f, 1.82f, .53f, 10.35f, trim, relief, 0xc39b60);
  }
  block(49.68f, 97.23f, 0, 3.28f, 11.99f, 13.02f, worn, fluted, 0x9b7550);
  block(48.09f, 87.89f, 0, 1.21f, 15.23f, 3.71f, trim, relief, brass);
  block(48.29f, 85.07f, 0, 1.86f, 13.16f, .99f, trim, trim, 0xc09a64);
  for (int i = 0; i < 3; ++i) {
    const float s = (i - 1) * 3.48f;
    build.inset(at(47.45f, 86.14f, s), right, 1.49f, slab, 0x654933, 8);
    build.layer(lit_layers[i]);
    emblem(at(47.39f, 86.14f, s), right, 1.25f);
    build.layer(Layer::Still);
  }
  build.layer(Layer::Gate);
  block(49.58f, 84.31f, 0, 1.1f, 8.52f, 9.84f, stone, tile, 0x755845);
  for (int i = -2; i <= 2; ++i) {
    block(48.96f, 84.15f, i * 1.62f, .2f, 1.47f, 9.46f, trim, i % 2 == 0 ? fluted : slab,
          i == 0 ? 0xc49653 : 0x997245, 0);
  }
  for (float y : {75.12f, 83.59f})
    block(48.81f, y, 0, .22f, 8.47f, .55f, trim, relief, brass, 0);
  build.inset(at(48.81f, 79.59f), right, 3.66f, trim, 0xf2b15b, 12);
  build.inset(at(48.77f, 79.59f), right, 2.88f, wall, 0x654731, 12);
  emblem(at(48.73f, 79.59f), right, 1.91f);
  build.layer(Layer::Still);

  // An open walk to the keyhole after the last jump. The chamber behind the
  // door grows a flowering grove or fills its basins when the key is turned.
  dais(61.73f, 74.51f, 0, 15.18f, 26.87f);
  build.anchor(at(55.92f, 74.51f), 1.53f);
  const Point heart = at(61.97f, 75.19f);
  build.landing(heart, 3.76f, temple, hue);
  seal(heart, 2.47f, sun);
  build.span(at(56.13f, 74.48f), at(58.92f, 75.16f), 3.96f, .61f, slab, relief, 0xbd9d71, 6, 23);
  world.beds[sun ? 0 : 1] = heart;
  block(68.48f, 94.84f, 0, 2.35f, 23.76f, 21.16f, worn, wall, 0x987246);
  block(67.22f, 92.07f, 0, .66f, 12.51f, 18.79f, trim, tile, 0x66523e);
  build.inset(at(66.84f, 82.21f), right, 5.33f, trim, 0xd19250, 16);
  build.inset(at(66.77f, 82.21f), right, 4.38f, fluted, 0x4c483e, 16);
  emblem(at(66.71f, 82.21f), right, 2.79f);
  for (int sign : {-1, 1}) {
    column(65.83f, sign * 7.34f, 74.36f, 93.46f, 1.16f);
    column(55.16f, sign * 11.19f, 74.41f, 94.17f, 1.42f);
    for (int j = 0; j < 3; ++j) {
      const Point basin = at(57.1f + j * 3.83f, 74.52f, sign * (j == 1 ? 8.26f : 5.81f));
      build.ring(basin, 1.79f, 1.87f, .52f, -.15f, 16, relief, 3, 0xa8773c, 0x67533e);
      build.ring(basin, 1.52f, 1.79f, .52f, .52f, 16, trim, 3, 0xc39665, brass);
      build.disc(offset(basin, 0, .48f, 0), 1.53f, 16, worn, 0x42352f, 0x715237);
      build.column(offset(basin, 0, -.15f, 0), offset(basin, 0, .5f, 0), 1.87f, 1.79f, 23);
      build.layer(Layer::Garden);
      if (sun) {
        Point shoot = offset(basin, 0, 2.29f + j * .28f, 0);
        build.pole(basin, shoot, .27f, .12f, "temple_bark01", 0x91c65b, 7);
        for (int i = 0; i < 10; ++i) {
          const float a = tau * i / 10.f + .19f * j;
          build.frond(lerp(basin, shoot, .34f), a, 1.96f, .43f, .7f, i % 2 ? -.15f : .69f, slab,
                      i % 2 ? 0x6ecd52 : 0x95db58);
          build.frond(shoot, a, 1.52f, .51f, .33f, i % 2 ? .65f : .34f, gleam,
                      i % 2 ? 0xff8b22 : 0xffc84b);
        }
        build.pole(shoot, offset(shoot, 0, .89f, 0), .56f, .16f, gleam, 0xffda62, 8);
      } else {
        spring(build, basin, j);
      }
      build.layer(Layer::Still);
    }
  }
}
}  // namespace

World make_world(int chapter, Path branch) {
  World scene;
  Builder build(scene, chapter);
  if (chapter == 1) {
    scene.level = "village1";
    // The hut's continue point looks down this line. Start on timber posts
    // in the grass, cross the village cliff, then step out above the lagoon.
    const Point forward = unit_vector({.4f, 0, -.9165f});
    const Point side{-forward.z, 0, forward.x};
    auto at = [&](float d, float h, float across = 0.f) {
      return shift(shift({-155.97f, h, 187.99f}, forward, d), side, across);
    };
    constexpr auto gem = "vil1-precursor-bluelight";
    constexpr u32 leaf = 0x73ed95;
    auto perch = [&](Point p, float r) {
      build.landing(p, r, village);
      build.lamp_base(p, r, village, gem, 0x6ecbdf);
    };
    auto bloom = [&](int i, Point p) {
      scene.lights[i] = p;
      build.leaves(p, i == 0 ? 2.45f : i == 1 ? 2.35f : 3.20f, 0x98a579, i == 2 ? 9 : 7);
      build.medallion(p, 1.3f, village.trim, "precursor-metal-plain-01", leaf, 6);
    };
    build.landing(at(7.2f, 34.57f), 1.95f, village);
    build.medallion(at(7.2f, 34.57f), .8f, village.trim, gem, 0x98bede, 4);
    auto head = at(13.5f, 35.75f);
    build.landing(head, 2.45f, village);
    bloom(0, head);
    for (float d : {13.f, 18.f, 22.6f}) {
      for (float sign : {-1.f, 1.f}) {
        auto p = at(d, 35.5f, sign * 1.06f);
        build.column(offset(p, 0, -4.8f, 0), p, .33f, .25f, 6);
        build.pole(offset(p, 0, -4.8f, 0), p, .33f, .25f, "vil-hut-wood-01", 0x99765a, 7, 2);
        build.pole(offset(p, 0, -1.4f, 0), offset(p, 0, -1.05f, 0), .34f, .34f, "vil-rope-01",
                   0x98855a);
      }
    }
    build.village_bridge(at(15.2f, 35.72f), at(23.45f, 35.72f), 3.25f, 13);
    build.anchor(at(21.3f, 35.72f), 1.34f);

    perch(at(28.2f, 36.48f), 2.f);
    perch(at(34.f, 37.29f, -1.4f), 1.78f);
    auto lookout = at(39.7f, 38.56f, -2.8f);
    perch(lookout, 2.35f);
    bloom(1, lookout);
    perch(at(46.f, 38.18f, .6f), 1.94f);
    perch(at(52.15f, 37.3f, 1.8f), 2.08f);
    build.village_bridge(at(53.83f, 37.27f, 1.8f), at(61.88f, 37.27f, 1.8f), 2.16f, 10);
    build.anchor(at(57.85f, 37.27f, 1.8f), .97f);
    auto fork = at(64.5f, 37.3f, 1.8f);
    perch(fork, 3.2f);
    bloom(2, fork);
    build.village_bed(at(70.3f, 38.43f, -3.2f), 0, forward);
    build.village_bed(at(70.3f, 38.43f, 6.8f), 1, forward);
  } else if (chapter == 2 && branch != Path::Undecided) {
    grow_tree(scene, build, branch);
  } else if (chapter == 3 && branch != Path::Undecided) {
    build_chamber(scene, build, branch);
  }
  return scene;
}

}  // namespace rejak::journey
