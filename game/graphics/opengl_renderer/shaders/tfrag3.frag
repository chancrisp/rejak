#version 410 core

layout(location = 0) out vec4 color;
#ifdef REJAK_JAK2_REIMAGINED
layout(location = 1) out vec2 surface_info;
#endif

in vec4 fragment_color;
in vec3 tex_coord;
in float fogginess;
uniform sampler2D tex_T0;

uniform float alpha_min;
uniform float alpha_max;
uniform vec4 fog_color;

uniform int gfx_hack_no_tex;

#ifdef REJAK_REIMAGINED
// Opt-in surface detail for magnified, opaque, painted textures. Everything here is measured in
// texels, so it fades out by itself with distance and on textures that are already high-res.

const vec3 LUMA = vec3(0.299, 0.587, 0.114);

vec3 lattice(vec2 cell, vec2 period) {
  // Wraps with the texture, so repeated and restarted UVs stay continuous. Division may round to
  // the wrong tile at an exact multiple, so go one tile up and finish with an unsigned modulo.
  vec2 local = cell - period * floor(cell / period);
  uvec2 c = uvec2(local + period) % uvec2(period);
  uint h = (c.x * 0x9E3779B1u) ^ (c.y * 0x85EBCA77u);
  h ^= h >> 15;
  h *= 0x2C1B3C6Du;
  h ^= h >> 12;
  h *= 0x297A2D39u;
  h ^= h >> 15;
  return vec3(uvec3(h, h >> 10, h >> 20) & 1023u) / 511.5 - 1.0;
}

vec3 value_noise(vec2 p, vec2 period) {
  vec2 cell = floor(p);
  vec2 f = p - cell;
  f = f * f * (3.0 - 2.0 * f);
  return mix(mix(lattice(cell, period), lattice(cell + vec2(1.0, 0.0), period), f.x),
             mix(lattice(cell + vec2(0.0, 1.0), period), lattice(cell + 1.0, period), f.x), f.y);
}

// Catmull-Rom in 5 bilinear taps. The sampler's own wrap mode handles taps outside the texture.
// Clamping to the tap range would pop at texel centers.
// Alpha is not filtered color: it is the taps' average alpha, by how much each one contributes.
vec4 reconstruct(vec2 st, vec2 size) {
  vec2 p1 = floor(st - 0.5) + 0.5;
  vec2 f = st - p1;
  vec2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
  vec2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
  vec2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
  vec2 w3 = f * f * (-0.5 + 0.5 * f);
  vec2 w12 = w1 + w2;
  vec2 p0 = p1 - 1.0;
  vec2 p3 = p1 + 2.0;
  vec2 p12 = p1 + w2 / w12;

  vec4 c = textureLod(tex_T0, p12 / size, 0.0) * (w12.x * w12.y);
  // w0 and w3 are never positive, so neither are these four.
  vec4 weights = vec4(w0.x * w12.y, w3.x * w12.y, w12.x * w0.y, w12.x * w3.y);
  vec4 outer = textureLod(tex_T0, vec2(p0.x, p12.y) / size, 0.0) * weights.x +
               textureLod(tex_T0, vec2(p3.x, p12.y) / size, 0.0) * weights.y +
               textureLod(tex_T0, vec2(p12.x, p0.y) / size, 0.0) * weights.z +
               textureLod(tex_T0, vec2(p12.x, p3.y) / size, 0.0) * weights.w;
  float wc = w12.x * w12.y;
  float wo = dot(weights, vec4(1.0));
  return vec4(clamp((c.rgb + outer.rgb) / (wc + wo), 0.0, 1.0), (c.a - outer.a) / (wc - wo));
}

vec3 surface_detail(vec4 T0, vec2 uv) {
  vec2 size = vec2(textureSize(tex_T0, 0));
  vec2 st = uv * size;
  vec2 dx = dFdx(st);
  vec2 dy = dFdy(st);

  // palette swatches and other tiny textures have no painted detail to work from.
  if (min(size.x, size.y) < 16.0) {
    return T0.rgb;
  }

  float footprint = sqrt(max(dot(dx, dx), dot(dy, dy)));  // texels per pixel, worst axis
  float amount = 1.0 - smoothstep(0.35, 1.0, footprint);
  // opaque vertex alpha is 128/255, times 4 in the vertex shader. Leave blended surfaces alone.
  amount *= smoothstep(1.8, 1.95, fragment_color.a);
  if (amount <= 0.0) {
    return T0.rgb;
  }

  // opaque texture alpha is 128/255. Leave cutout edges, water and alpha-masked metal alone.
  vec4 local_mean = textureLod(tex_T0, uv, 2.0);
  amount *= smoothstep(0.47, 0.498, min(T0.a, local_mean.a));
  if (amount <= 0.0) {
    return T0.rgb;
  }

  // two octaves, each gone before a noise cell gets down to 2 pixels.
  vec3 coarse = vec3(0.0);
  vec3 fine = vec3(0.0);
  if (footprint < 0.25) {
    coarse = value_noise(st * 2.0, size * 2.0) * (1.0 - smoothstep(0.125, 0.25, footprint));
  }
  if (footprint < 0.1) {
    fine = value_noise(st * 5.0, size * 5.0) * (1.0 - smoothstep(0.05, 0.1, footprint));
  }

  // roughen the painted edges: colors only ever come from the original texture.
  vec4 paint = reconstruct(st + coarse.xy * 0.42 + fine.xy * 0.16, size);
  // transparent texels have arbitrary color, so back off as soon as they contribute.
  amount *= smoothstep(0.47, 0.498, paint.a);

  // brightness-only contrast against the surrounding brush strokes, plus a little grain that
  // stays out of the highlights.
  float luma = dot(paint.rgb, LUMA);
  float contrast = (luma - dot(local_mean.rgb, LUMA)) / max(luma, 0.08);
  float grain = (0.06 * coarse.z + 0.05 * fine.z) * (1.0 - smoothstep(0.6, 1.0, luma));
  float gain = clamp(1.0 + clamp(0.45 * contrast, -0.2, 0.2) + grain, 0.8, 1.2);
  return mix(T0.rgb, paint.rgb * gain, amount);
}
#endif

#ifdef REJAK_JAK2_REIMAGINED
in vec3 relative_meters;
uniform vec4 cam_trans;
uniform int jak2_material;

// Jak2Materials resolves the level's texture names once on load.
const int METAL = 1, STONE = 2, PAVING = 3, WOOD = 4, PLASTER = 5, LAMP = 6;
const vec3 LUMA = vec3(0.299, 0.587, 0.114);

// Four corners of a world-space lattice. No frame, screen or camera terms in the hash.
float patina(vec2 p) {
  uvec2 cell = uvec2(ivec2(floor(p)));
  uvec4 x = cell.x + uvec4(0, 1, 0, 1);
  uvec4 y = cell.y + uvec4(0, 0, 1, 1);
  uvec4 h = (x * 0x9e3779b1u) ^ (y * 0x85ebca77u);
  h ^= h >> 16;
  h *= 0x7feb352du;
  h ^= h >> 15;
  vec4 a = vec4(h & 0xffffu) * (2.0 / 65535.0) - 1.0;
  vec2 f = fract(p);
  f *= f * (3.0 - 2.0 * f);
  return mix(mix(a.x, a.y, f.x), mix(a.z, a.w, f.x), f.y);
}

vec3 unit_or_zero(vec3 p) {
  return p * inversesqrt(max(dot(p, p), 1e-20));
}

vec3 shade_jak2_surface(vec4 paint, vec3 lit) {
  if (jak2_material == 0) {
    return lit;
  }
  if (jak2_material == LAMP) {
    // Preserve the hue of the light source, its dark housing and its authored on/off state.
    float core = max(paint.r, max(paint.g, paint.b));
    return lit * (1.0 + 0.44 * smoothstep(0.53, 0.96, core));
  }

  vec2 uv = tex_coord.xy;
  vec2 size = vec2(textureSize(tex_T0, 0));
  vec2 dx = dFdx(uv), dy = dFdy(uv);
  vec2 sx = dx * size, sy = dy * size;
  vec3 px = dFdx(relative_meters), py = dFdy(relative_meters);
  float footprint = max(length(sx), length(sy));
  float meters_per_px = max(length(px), length(py));
  float amount = (1.0 - smoothstep(0.55, 1.85, footprint)) *
                 (1.0 - smoothstep(0.05, 0.16, meters_per_px));
  if (amount <= 0.0 || min(size.x, size.y) < 16.0) {
    return lit;
  }

  // Recover a bevel from the painted seams, rivets and chips. Explicit gradients keep
  // the mip choice consistent at the edge of the near-detail region and on steep slopes.
  vec2 du = vec2(1.0 / size.x, 0.0), dv = vec2(0.0, 1.0 / size.y);
  vec4 l = textureGrad(tex_T0, uv - du, dx, dy);
  vec4 r = textureGrad(tex_T0, uv + du, dx, dy);
  vec4 b = textureGrad(tex_T0, uv - dv, dx, dy);
  vec4 t = textureGrad(tex_T0, uv + dv, dx, dy);
  float opaque = min(paint.a, min(min(l.a, r.a), min(t.a, b.a)));
  amount *= smoothstep(0.46, 0.498, opaque);
  vec3 mean = 0.25 * (l.rgb + r.rgb + t.rgb + b.rgb);
  float ref = max(dot(mean, LUMA), 0.14);
  float edge = clamp(dot(paint.rgb - mean, LUMA) / ref, -0.38, 0.38);
  vec2 slope = vec2(dot(r.rgb - l.rgb, LUMA), dot(t.rgb - b.rgb, LUMA)) / ref;
  slope = clamp(slope, vec2(-0.65), vec2(0.65));

  // The static props and terrain share this pass. Rebuild the texture axes per face
  // so relief follows rotated and mirrored bricks, boards, paving and steel plates.
  vec3 view = unit_or_zero(-relative_meters);
  vec3 n = unit_or_zero(cross(px, py));
  n = faceforward(n, -view, n);
  float orient = sign(sx.x * sy.y - sx.y * sy.x);
  vec3 u = unit_or_zero(px * sy.y - py * sx.y) * orient;
  vec3 v = unit_or_zero(py * sx.x - px * sy.x) * orient;
  float depth = jak2_material == PLASTER ? 0.24 : (jak2_material == METAL ? 0.38 : 0.54);
  vec3 relief = unit_or_zero(n - (slope.x * u + slope.y * v) * depth);
  vec3 key = normalize(vec3(-0.48, 0.81, -0.36));
  float bevel = dot(relief - n, key);
  float gain = 1.0 + 0.78 * edge + 0.85 * bevel;

  // Separate the scale of weathering in the world from the repeating painted UVs.
  vec3 world = relative_meters + cam_trans.xyz * (1.0 / 4096.0);
  vec2 plane = world.xz + world.y * vec2(0.53, -0.82);
  float wear = patina(plane * 1.35);
  float fine = 1.0 - smoothstep(0.16, 0.5, footprint);
  float chips = patina(plane * 23.0) * (1.0 - smoothstep(0.012, 0.036, meters_per_px));
  vec3 tint = vec3(1.0);
  vec3 reflection = vec3(0.0);
  if (jak2_material == METAL || jak2_material == PAVING) {
    // Metallic fittings have a broad moving glint. On worn stone only the polished,
    // upward-facing crests catch a reflection. Both follow the baked time-of-day colors.
    vec3 reflected = reflect(-view, relief);
    float rim = 1.0 - clamp(dot(view, relief), 0.0, 1.0);
    float sky = smoothstep(-0.17, 0.68, reflected.y);
    float glint = pow(max(dot(reflected, key), 0.0), 12.0);
    float facet = 0.27 * sky + 0.54 * rim * rim + 1.10 * glint;
    float polish;
    if (jak2_material == METAL) {
      float brush = patina(uv * size * vec2(0.125, 1.4)) * fine;
      gain += 0.085 * brush + 0.048 * chips;
      polish = 0.28 + 0.075 * wear + 0.055 * brush;
      tint += vec3(0.052, 0.009, -0.047) * wear;
    } else {
      gain += 0.105 * wear + 0.13 * chips;
      polish = 0.16 * smoothstep(0.2, 0.8, n.y) * smoothstep(-0.55, 0.7, wear + edge);
    }
    vec3 light = mix(fragment_color.rgb, vec3(dot(fragment_color.rgb, LUMA)), 0.42);
    reflection = vec3(0.78, 0.91, 1.0) * light * facet * polish * smoothstep(0.06, 0.38, ref);
  } else if (jak2_material == WOOD) {
    float grain = patina(uv * size * vec2(0.11, 1.55)) * fine;
    gain += 0.145 * grain + 0.08 * wear;
    tint += vec3(0.05, 0.009, -0.045) * grain;
  } else {
    // Broad warm trowel marks on plaster, tighter mottling on rough stone.
    float pits = jak2_material == STONE ? 0.17 : 0.11;
    gain += 0.093 * wear + pits * chips;
    tint += vec3(0.046, 0.018, -0.042) * wear;
  }
  return mix(lit, lit * tint * clamp(gain, 0.50, 1.55) + reflection, amount);
}
#endif

void main() {
#ifdef REJAK_JAK2_REIMAGINED
  surface_info = vec2(gl_FragCoord.z, float(jak2_material));
#endif
  if (gfx_hack_no_tex == 0) {
    //vec4 T0 = texture(tex_T0, tex_coord);
    vec4 T0 = texture(tex_T0, tex_coord.xy);
#ifdef REJAK_REIMAGINED
    T0.rgb = surface_detail(T0, tex_coord.xy);
#endif
    color = fragment_color * T0;
#ifdef REJAK_JAK2_REIMAGINED
    color.rgb = shade_jak2_surface(T0, color.rgb);
#endif
  } else {
    color = fragment_color/2;
  }

  if (color.a < alpha_min || color.a > alpha_max) {
    discard;
  }

  color.rgb = mix(color.rgb, fog_color.rgb, clamp(fogginess * fog_color.a, 0, 1));
}
