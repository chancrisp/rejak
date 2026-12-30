#version 410 core

in vec2 uv;
flat in mat4 world_from_clip;
out vec4 color;
uniform sampler2D tex_T0; // resolved color, before the HUD
uniform sampler2D tex_T1; // reversed Z
uniform sampler2D tex_T2; // surface depth, then material (-1 for the ocean)
uniform sampler2D tex_T3; // half-size glow and contact shading
uniform sampler2DShadow tex_T4;
uniform mat4 shadow_from_world;
uniform bool shadow_enabled;
uniform mat4 clip_from_world;
uniform vec3 eye;
uniform vec3 haze;
uniform vec3 key;
uniform vec3 sun;
uniform vec3 green_sun;
uniform float hour;
uniform float day;
uniform float seconds;
uniform float interior;
uniform int pass_index;
uniform bool has_surfaces;
uniform bool multi_sampled;
uniform float rain;
uniform int lamp_count;
uniform vec4 lamp_position[16]; // relative center, radius
uniform vec4 lamp_tint[16];     // RGB, distance weight
uniform int traffic_count;
uniform vec4 traffic_front[3];  // eye-relative center, half separation
uniform vec4 traffic_rear[3];
uniform vec4 traffic_axis[3];   // forward direction, weather and visibility
uniform vec3 traffic_right[3];

const vec3 luma = vec3(.2126, .7152, .0722);

float sat(float x) {
  return clamp(x, 0., 1.);
}

float depth_at(vec2 at) {
  return textureLod(tex_T1, at, 0.).r;
}

vec3 unproject(vec2 at, float depth) {
  vec4 p = world_from_clip * vec4(at * 2. - 1., depth * 2. - 1., 1.);
  return p.xyz / max(p.w, 1e-9);
}

vec3 project(vec3 pos) {
  vec4 q = clip_from_world * vec4(pos, 1.);
  return q.xyz / max(q.w, .0001) * .5 + .5;
}

bool inside(vec2 at) {
  return all(greaterThan(at, vec2(0.))) && all(lessThan(at, vec2(1.)));
}

// An MSAA resolve picks a covered sample for depth, but the RG tag contains
// the pixel-center plane. Allow at most half a pixel of slope on each axis.
// The nearer neighbor in depth avoids widening the tolerance at silhouettes.
float resolve_error(vec2 at, float z) {
  if (!multi_sampled) return 0.;
  float dx = min(abs(textureLodOffset(tex_T2, at, 0., ivec2(1, 0)).r - z),
                 abs(textureLodOffset(tex_T2, at, 0., ivec2(-1, 0)).r - z));
  float dy = min(abs(textureLodOffset(tex_T2, at, 0., ivec2(0, 1)).r - z),
                 abs(textureLodOffset(tex_T2, at, 0., ivec2(0, -1)).r - z));
  return min(.5 * (dx + dy), max(.000009, .012 * z));
}

bool is_water(vec2 at, float depth, out float surface) {
  vec2 tag = has_surfaces ? textureLod(tex_T2, at, 0.).rg : vec2(0.);
  surface = tag.x;
  // The near ocean leaves the main depth buffer untouched. Test the
  // separate surface against what was drawn later, including vehicles.
  if (tag.y >= -.96 || surface <= 0.) return false;
  return surface + resolve_error(at, surface) >= depth - 1.8e-7;
}

// Prefer the neighbor on the same surface at silhouettes. This avoids
// extruding the walls, the player or a passing zoomer into the background.
vec3 tangent_at(vec3 p, vec2 offset) {
  vec3 a = unproject(uv + offset, depth_at(uv + offset)) - p;
  vec3 b = p - unproject(uv - offset, depth_at(uv - offset));
  return dot(a,a) < dot(b,b) ? a : b;
}

vec3 surface_normal(vec3 p, vec2 pixel) {
  vec3 dx = tangent_at(p, vec2(pixel.x, 0.));
  vec3 dy = tangent_at(p, vec2(0., pixel.y));
  vec3 area = cross(dx, dy);
  vec3 n = area * inversesqrt(max(dot(area, area), 1e-18));
  return dot(n, p) > 0. ? -n : n;
}

// Soft visibility from the solid buildings and props in the active districts.
// The compare sampler filters four depth tests per tap. Taper the last few
// meters of the coverage so there is no moving square around the player.
float sun_visibility(vec3 p, vec3 normal) {
  if (!shadow_enabled) return 1.;
  vec3 shadow = (shadow_from_world * vec4(p + normal * .038, 1.)).xyz * .5 + .5;
  vec2 extent = abs(shadow.xy - .5);
  float weight = 1. - smoothstep(.38, .49, max(extent.x, extent.y));
  if (weight <= 0. || shadow.z <= 0. || shadow.z >= 1.) return 1.;
  float nl = abs(dot(normal, key));
  shadow.z -= .00015 + .00048 * (1. - nl);
  float visibility = 0.;
  float radius = mix(1.65, 1.13, day) / float(textureSize(tex_T4, 0).x);
  for (int j = -1; j <= 1; ++j) {
    for (int i = -1; i <= 1; ++i) {
      vec2 d = mat2(.866, .5, -.5, .866) * vec2(i, j) * radius;
      visibility += textureLod(tex_T4, shadow + vec3(d, 0.), 0.);
    }
  }
  return mix(1., visibility / 9., weight);
}

float ambient_shadow(vec3 p, vec3 normal, float range, vec2 pixel) {
  // A fixed spiral is stable under camera movement. Its footprint scales
  // with depth, so a bolt casts much less shade than a walkway or arch.
  const vec2 spiral[] = vec2[](
    vec2(.102, .028), vec2(-.147, .105), vec2(.046, -.274), vec2(.195, .276),
    vec2(-.412, -.064), vec2(.408, -.275), vec2(-.101, .567), vec2(-.353, -.567),
    vec2(.728, .225), vec2(-.771, .349), vec2(.37, -.826), vec2(.365, .925));
  float radius = min(.201, 1.05 / max(range, .5));
  vec2 scale = radius * vec2(pixel.x / pixel.y, 1.);
  float sum = 0.;
  for (int i = 0; i < 12; ++i) {
    vec2 at = uv + spiral[i] * scale;
    float z = depth_at(at);
    vec3 v = unproject(at, z) - p;
    float d2 = dot(v, v);
    float cosine = max(0., (dot(v, normal) - .007 - .0004 * range) * inversesqrt(.0001 + d2) - .08);
    sum += cosine * max(0., 1. - d2 * .31);
  }
  return 1. - min(.53, sum * .157) * (1. - smoothstep(38., 84., range));
}

float contact(vec3 p, vec3 normal, float range) {
  if (dot(normal, key) <= 0. || range > 40.) return 1.;
  float shade = 0.;
  for (int i = 1; i <= 6; ++i) {
    float t = .037 * float(i * i);
    vec3 probe = p + normal * (.025 + .001 * range) + key * t;
    vec3 at = project(probe);
    float z = depth_at(at.xy);
    if (z > at.z && inside(at.xy)) {
      vec3 other = unproject(at.xy, z);
      float gap = length(other - probe);
      shade = max(shade, smoothstep(.016, .066, gap) * (1. - smoothstep(.19, .62, gap))
                         * (1. - .48 * t));
    }
  }
  return 1. - .29 * shade * (1. - smoothstep(22., 40., range));
}

vec3 light_fixtures(vec3 p, vec3 normal, vec3 view, float range, vec3 base) {
  vec3 radiance = vec3(0.);
  for (int i = 0; i < lamp_count; ++i) {
    vec4 lamp = lamp_position[i];
    vec3 delta = lamp.xyz - p;
    float r2 = lamp.w * lamp.w;
    float d2 = dot(delta, delta);
    vec3 tint = lamp_tint[i].rgb * lamp_tint[i].a * (1.52 - .63 * day + .46 * interior);
    if (d2 < r2) {
      vec3 L = delta * inversesqrt(.0001 + d2);
      float energy = 1. - d2 / r2;
      float wrap = sat((dot(L, normal) + .32) / 1.32);
      float shine = pow(sat(dot(reflect(-L, normal), -view)), 19.);
      float falloff = energy * energy / (1. + .114 * d2);
      radiance += tint * falloff * ((.21 + .82 * wrap) * (.09 + .89 * base) + .23 * shine);
    }

    // Integrate only the portion of the light volume in front of the
    // shaded point. A wall between the camera and the lamp blocks its halo.
    float along = dot(lamp.xyz, view);
    if (along > .2 && along < range + .27) {
      vec3 v = lamp.xyz - along * view;
      float offset = dot(v,v) / r2;
      float glow = .16 * exp2(-offset * 156.) + .034 * exp2(-offset * 17.);
      radiance += tint * glow * sat(1. + (range - along) * 3.7);
    }
  }
  return radiance;
}

vec3 light_traffic(vec3 p, vec3 normal, vec3 view, float range, vec3 base) {
  if (traffic_count == 0 || range > 72.) return vec3(0.);
  vec3 light = vec3(0.);
  for (int i = 0; i < traffic_count; ++i) {
    vec4 axis = traffic_axis[i];
    bool tail = dot(p - traffic_front[i].xyz, axis.xyz) < 0.;
    vec4 pair = tail ? traffic_rear[i] : traffic_front[i];
    vec3 dir = tail ? -axis.xyz : axis.xyz;
    float along = dot(p - pair.xyz, dir);
    float reach = tail ? 5.5 : 16.;
    if (along <= 0. || along >= reach || axis.w < .001) continue;

    // Use the nearer lens of the pair. Its width is zero on a bike. Follow
    // the vehicle's bank and pitch, dipping the beam towards the road.
    vec3 side = traffic_right[i];
    float offset = dot(p - pair.xyz, side);
    vec3 lamp = pair.xyz + side * (offset < 0. ? -pair.w : pair.w);
    vec3 ray = p - lamp;
    vec3 cross_section = ray - dir * along;
    cross_section.y += along * (tail ? .38 : .29);
    float width = tail ? 1.15 + .72 * along : .77 + .39 * along;
    float cone = dot(cross_section, cross_section) / (width * width);
    if (cone >= 1.) continue;
    float d2 = dot(ray, ray);
    vec3 L = -ray * inversesqrt(.0001 + d2);
    float diffuse = dot(normal, L);
    if (diffuse <= 0.) continue;

    // Check only pixels in a beam. A depth hit between the emitter and
    // receiver can block it. Ignore the chassis behind the lamp itself.
    float visible = 1.;
    for (int j = 0; j < 3; ++j) {
      vec3 probe = lamp + ray * (.23 + .265 * float(j));
      vec3 at = project(probe);
      if (!inside(at.xy) || at.z <= 0.) continue;
      float depth = depth_at(at.xy);
      if (depth > at.z) {
        vec3 blocker = unproject(at.xy, depth);
        float t = dot(blocker - lamp, dir);
        if (t > .04 && t < along) {
          visible *= 1. - smoothstep(.12, .54, length(blocker - probe));
        }
      }
    }
    float falloff = (1. - smoothstep(.19, 1., cone)) *
                    (1. - smoothstep(.31 * reach, reach, along)) / (1. + .019 * d2);
    float wet = rain * smoothstep(.54, .93, normal.y);
    float gloss = pow(sat(dot(reflect(view, normal), L)), mix(14., 38., wet));
    vec3 tint = tail ? vec3(.74, .055, .019) : vec3(1., .84, .56);
    vec3 bounce = (.073 + base * .82) * (.17 + .83 * diffuse);
    light += tint * (bounce + (.064 + .52 * wet) * gloss) *
             (visible * axis.w * falloff * smoothstep(0., .75, along));
  }
  return light;
}

// Perspective-spaced steps keep small docks close to the player and the
// skyline on the far side of Haven's 400-meter basin in the same reflection.
vec4 reflection_ray(vec3 p, vec3 dir, float range) {
  vec3 origin = p + vec3(0., .055, 0.);
  float previous = .01;
  float stride = clamp(.008 * range, .037, 3.);
  float t = previous;
  for (int i = 0; i < 29; ++i) {
    t += stride;
    stride *= 1.29;
    vec3 at = project(origin + dir * t);
    if (at.z < 0. || !inside(at.xy) || t > 1000.) break;
    float z = depth_at(at.xy);
    if (z > at.z && z > 0.) {
      float lo = previous, hi = t;
      for (int j = 0; j < 6; ++j) {
        float mid = (lo + hi) * .5;
        vec3 q = project(origin + dir * mid);
        if (depth_at(q.xy) > q.z) hi = mid;
        else lo = mid;
      }
      vec3 sample_pos = origin + dir * hi;
      vec2 hit = project(sample_pos).xy;
      float hit_z = depth_at(hit);
      vec3 surface = unproject(hit, hit_z);
      float gap = length(sample_pos - surface);
      float mask;
      float thickness = 1. + .065 * hi + .009 * range;
      if (surface.y > p.y - .08 && gap < thickness && !is_water(hit, hit_z, mask)) {
        vec2 border = min(hit, 1. - hit);
        float visibility = smoothstep(0., .055, min(border.x, border.y)) *
                           (1. - smoothstep(.54 * thickness, thickness, gap));
        vec2 blur = vec2(.88, 1.38) * (1. + .003 * hi) / vec2(textureSize(tex_T0, 0));
        vec3 c = textureLod(tex_T0, hit, 0.).rgb * .36;
        c += textureLod(tex_T0, hit + blur, 0.).rgb * .16;
        c += textureLod(tex_T0, hit - blur, 0.).rgb * .16;
        c += textureLod(tex_T0, hit + vec2(-blur.x, blur.y), 0.).rgb * .16;
        c += textureLod(tex_T0, hit + vec2(blur.x, -blur.y), 0.).rgb * .16;
        return vec4(c, visibility);
      }
    }
    previous = t;
  }
  return vec4(0.);
}

vec3 lagoon(vec3 base, vec3 p, float range) {
  vec3 view = p / range;
  vec2 q = p.xz + eye.xz;
  // Filter the shorter waves before they become subpixel. A slight
  // vertical compression keeps far-water reflections legible at low angles.
  float t = seconds;
  vec4 phase = vec4(dot(q, vec2(.087, .142)), dot(q, vec2(.26, -.093)),
                    dot(q, vec2(-1.06, .78)), dot(q, vec2(3.29, 1.15)));
  vec4 wave = sin(phase + vec4(.54, -.73, 1.49, -2.1) * t);
  wave.zw *= 1. - smoothstep(vec2(38., 14.), vec2(162., 65.), vec2(range));
  vec2 ripple = vec2(dot(wave, vec4(.54, .39, -.4, .29)),
                     dot(wave, vec4(-.49, .36, .39, .26)));
  float amplitude = mix(.023, .0041, smoothstep(8., 175., range)) * (1. + .72 * rain);
  vec3 normal = normalize(vec3(ripple.x * amplitude, 1., ripple.y * amplitude));
  vec3 ray = reflect(view, normal);
  float fresnel = pow(1. - sat(dot(-view, normal)), 3.);
  vec4 reflection = reflection_ray(p, ray, range);
  vec3 sky = mix(vec3(.09, .16, .23), vec3(.31, .44, .53), day);
  sky = mix(sky, haze, .38);
  sky = mix(sky, vec3(.43, .49, .73), smoothstep(.02, .7, ray.y) * .42 * day);
  vec3 deep = base * vec3(.54, .91, 1.16) + vec3(.006, .036, .047);
  vec3 reflected = mix(sky * .74, reflection.rgb * vec3(.92, 1., 1.04), reflection.a);
  vec3 water = mix(deep, reflected, (.28 + .56 * fresnel) * (.73 + .27 * reflection.a));
  float crest = smoothstep(.63, 1.42, ripple.x + .48 * ripple.y);
  water += vec3(.047, .07, .086) * crest * (1. - .66 * smoothstep(22., 155., range));
  water += vec3(1., .73, .36) * pow(sat(dot(ray, sun)), 80.) * (.34 + .23 * wave.z) * day;
  water += vec3(.12, .67, .44) * pow(sat(dot(ray, green_sun)), 69.) * .29;
  return water;
}

// Painted paving catches more water in its joints, metal keeps a diffuse
// polish when dry. Both use the actual depth of the tagged surface. This
// prevents highlights from sliding over legs, props and passing vehicles.
float hash21(vec2 p) {
  vec3 c = fract(vec3(p.xyx) * vec3(.1031, .1137, .1379));
  c += dot(c, c.yzx + 19.19);
  return fract((c.x + c.y) * c.z);
}

float stone_noise(vec2 at) {
  vec2 i = floor(at), f = fract(at);
  f = f * f * (3. - 2. * f);
  return mix(mix(hash21(i), hash21(i + vec2(1., 0.)), f.x),
             mix(hash21(i + vec2(0., 1.)), hash21(i + 1.), f.x), f.y);
}

vec2 drop_normal(vec2 q, float time) {
  vec2 cell = floor(q);
  float seed = hash21(cell);
  float t = fract(time + seed * 19.8);
  vec2 center = vec2(seed, hash21(cell + 27.)) * .46 + .27;
  vec2 v = fract(q) - center;
  float d = length(v);
  float delta = d - t * .27;
  float wave = sin(delta * 92.) * exp(-abs(delta) * 34.);
  return (v / max(d, .01)) * wave * (1. - t) * smoothstep(.24, .74, seed);
}

vec3 sheen(vec3 base, vec3 p, vec3 n, float range, float z, float lit, vec2 pixel) {
  if (!has_surfaces || range > 78. || n.y < .68) return base;
  vec2 tag = textureLod(tex_T2, uv, 0.).rg;
  // Same IDs as TFragmentMaterials.h. The G-buffer resolves partial
  // coverage on MSAA edges, where neither material should be mirrored.
  if (tag.y < .97 || tag.y > 4.03 || abs(tag.y - round(tag.y)) > .04) return base;
  if (abs(tag.x - z) > .000002 + resolve_error(uv, tag.x)) return base;
  bool metal = tag.y < 1.5;
  bool stone = tag.y >= 1.5 && tag.y < 2.5;
  bool timber = tag.y > 3.5;
  if (rain < .015 && interior < .5 && !metal) return base;
  vec2 q = p.xz + eye.xz;
  float patchiness = stone_noise(q * .23 + 13.) * .72 + stone_noise(q * 1.03) * .28;
  float wet = smoothstep(.33, .73, patchiness + rain * .21);
  float damp = mix(rain, .26, interior) * (.17 + .83 * wet);
  float reflectivity = metal ? .19 + damp * .52 : damp * (stone ? .34 : timber ? .41 : .71);
  float coverage = smoothstep(.68, .95, n.y) * (1. - smoothstep(34., 78., range));
  if (reflectivity * coverage < .022) return base;
  vec2 bump;
  bump.x = dot(textureLod(tex_T0, uv + vec2(pixel.x * 2., 0.), 0.).rgb - base, luma);
  bump.y = dot(textureLod(tex_T0, uv + vec2(0., pixel.y * 2.), 0.).rgb - base, luma);
  bump = clamp(bump, -.065, .065);
  if (rain > .12 && range < 31.) {
    vec2 drop = drop_normal(q * .93, seconds * 1.07) + drop_normal(q * .67 + 1., seconds * 1.33);
    bump += .049 * drop * rain * (1. - smoothstep(15., 31., range));
  }
  vec3 rough = normalize(n + vec3(bump.x, 0., bump.y) * (metal ? .21 : .32));
  vec3 view = p / range;
  vec3 ray = reflect(view, rough);
  float grazing = pow(1. - sat(dot(-view, rough)), 2.);
  vec4 hit = reflection_ray(p, ray, range);
  vec3 lift = mix(vec3(.072, .12, .16), vec3(.34, .405, .53), day);
  lift = mix(lift, vec3(.078, .175, .192), interior);
  vec3 reflected = mix(lift * (.58 + .42 * lit), hit.rgb, hit.a);
  float sheen_amount = reflectivity * coverage * (.22 + .68 * grazing);
  float glint = pow(sat(dot(ray, key)), mix(61., 135., wet)) * lit;
  vec3 specular = mix(vec3(.26, .64, .82), vec3(1., .79, .53), day);
  vec3 dark = base * (1. - damp * coverage * .24);
  vec3 c = mix(dark, reflected, sheen_amount);
  c += specular * glint * coverage * reflectivity * .6;
  return c + .32 * sheen_amount * hit.a * max(vec3(0.), reflected - dark);
}

vec3 glow_pyramid() {
  vec2 pixel = 2. / vec2(textureSize(tex_T0, 0));
  vec3 glow = vec3(0.);
  for (int i = 0; i < 3; ++i) {
    float level = float(1 + 2 * i);
    vec2 offset = pixel * exp2(level) * .47;
    vec3 ring = textureLod(tex_T3, uv + offset, level).rgb;
    ring += textureLod(tex_T3, uv - offset, level).rgb;
    ring += textureLod(tex_T3, uv + vec2(-offset.x, offset.y), level).rgb;
    ring += textureLod(tex_T3, uv + vec2(offset.x, -offset.y), level).rgb;
    glow += ring * (.049 - .007 * float(i));
  }
  return glow;
}

// The sky renderer supplies cloud shapes, color and orbital positions.
// Keep the matching horizon color on glass, rooftops and distant haze.
vec3 daylight_color() {
  float sunset = 1. - smoothstep(.04, .59, sun.y);
  vec3 warm = mix(vec3(1., .91, .74), vec3(1., .54, .21), sunset);
  return mix(vec3(.33, .66, .87), warm, day);
}

vec3 atmosphere(vec3 view, float range) {
  float low = pow(1. - sat(view.y), 5.);
  float horizon = 1. - smoothstep(.03, .51, abs(sun.y));
  vec3 warm = mix(vec3(1., .83, .52), vec3(1., .46, .17), horizon);
  float solar = sat(dot(view, sun));
  float emerald = sat(dot(view, green_sun));
  vec3 sky = warm * day * (.17 * pow(solar, 8.) + .45 * pow(solar, 92.));
  sky += vec3(.1, .92, .61) * smoothstep(-.1, .15, green_sun.y) *
         (.12 * pow(emerald, 13.) + .18 * pow(emerald, 80.));
  sky += vec3(.11, .054, .034) * horizon * low * mix(.36, .86, day);
  return sky * (1. - exp(-range * .014)) * (1. - interior);
}

// Dappled shafts from the same shadowed roofs, cables and watchtowers that
// shade the street. Sample along the eye ray up to the visible surface.
vec3 air_light(vec3 view, float range) {
  if (!shadow_enabled || interior > .5 || range < 2.) return vec3(0.);
  float spread = min(range, 39.);
  vec3 start = shadow_from_world[3].xyz * .5 + .5;
  vec3 ray = mat3(shadow_from_world) * view * .5 * spread;
  float exposure = 0.;
  for (int i = 0; i < 8; ++i) {
    float t = (float(i) + .5) * .125;
    exposure += textureLod(tex_T4, start + ray * t, 0.);
  }
  float toward = pow(sat(dot(key, view)), 5.);
  return daylight_color() * (exposure * .125) * (spread / 39.) *
         (.013 + .027 * day + .076 * toward);
}

// A shallow toe keeps unlit steel and cobbles legible. The warm shoulder
// retains the original yellow signage without clipping whole light pools.
vec3 finish(vec3 rgb, vec3 glow) {
  float lum = dot(rgb, luma);
  float low = (1. - smoothstep(.08, .58, lum)) * smoothstep(.0, .145, lum);
  vec3 c = mix(vec3(lum), rgb, 1.112);
  c += low * mix(vec3(-.008, .008, .029), vec3(-.008, .021, .03), interior);
  c *= 1.032 + .096 * smoothstep(.14, .64, lum);
  c += glow * (1. - .63 * sat(lum));
  vec3 bright = max(c - .76, 0.);
  c = min(c, .76) + bright / (1. + 3.12 * bright);
  return clamp(c, 0., 1.);
}

void main() {
  vec3 base = textureLod(tex_T0, uv, 0.).rgb;
  vec2 pixel = 1. / vec2(textureSize(tex_T0, 0));
  float depth = depth_at(uv);
  float surface;
  bool water = is_water(uv, depth, surface);
  vec3 p = unproject(uv, water ? surface : depth);
  float range = max(.01, length(p));
  bool world = (water || depth > .0000001) && range < 900.;
  if (pass_index == 0) {
    float peak = max(max(base.r, base.g), base.b);
    float mask = smoothstep(.52, 1., peak) * (.54 + .46 * dot(base, luma));
    vec3 glow = base * mask;
    float ao = 1.;
    if (world && !water && range < 84.) {
      ao = ambient_shadow(p, surface_normal(p, pixel), range, pixel);
    }
    color = vec4(glow, ao);
    return;
  }

  vec3 result = base;
  vec3 view = p / range;
  if (world && water) {
    result = lagoon(base, p, range);
  } else if (world) {
    vec3 normal = surface_normal(p, pixel);
    float ao = textureLod(tex_T3, uv, 0.).a;
    float shade = contact(p, normal, range);
    float lit = sun_visibility(p, normal);
    float bounce = .5 + .5 * normal.y;
    vec3 sky = mix(vec3(.28, .43, .69), vec3(.13, .45, .57), interior);
    vec3 direct = mix(daylight_color(), vec3(.56, .77, .62), interior);
    float lum = dot(base, luma);
    float gain = 1. - smoothstep(.38, .83, lum);
    float local = 1. - smoothstep(36., 110., range);
    float nl = sat(dot(normal, key));
    // Keep a fraction of the painted fill in deep shadow and use the real
    // sun only on surfaces visible from the light's point of view.
    float key_power = mix(.24, .58, day) * (1. - .52 * interior) * (1. - .60 * rain);
    vec3 indirect = sky * (.038 + .125 * bounce);
    vec3 sunlit = direct * key_power * (.18 + .82 * nl) * lit * shade;
    float blocked = (1. - lit) * (.12 + .09 * day) * (1. - .68 * interior);
    result = sheen(base, p, normal, range, depth, lit, pixel);
    result *= 1. - blocked * gain;
    result += (indirect + sunlit) * (base + .044) * local * gain;
    result += light_fixtures(p, normal, view, range, base);
    result += light_traffic(p, normal, view, range, base);
    result *= mix(1., ao * shade, .85 * gain);
    vec3 air = mix(vec3(.32, .43, .61), haze, .39);
    air *= mix(.54, 1., day);
    air = mix(air, vec3(.11, .271, .32), interior);
    float mist = (1. - exp(-range * mix(.004, .013, interior))) * mix(.235, .36, interior);
    result = mix(result, air, mist * (.62 + .38 * gain));
  } else {
    // The sky has no main depth. Sky geometry uses the distant clip plane.
    float morning = 1. - smoothstep(6.1, 10., hour);
    float high = smoothstep(.015, .56, view.y);
    result *= mix(vec3(1.), vec3(.78, .9, 1.06), high);
    result += mix(vec3(.064, .022, .008), vec3(.063, .012, .027), morning)
              * day * (1. - high) * (1. - interior);
  }
  result += (atmosphere(view, range) + air_light(view, range)) * (1. - .71 * rain);
  color = vec4(finish(result, glow_pyramid()), 1.);
}
