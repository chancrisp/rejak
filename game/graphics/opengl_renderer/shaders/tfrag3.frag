#version 410 core

out vec4 color;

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


void main() {
  if (gfx_hack_no_tex == 0) {
    //vec4 T0 = texture(tex_T0, tex_coord);
    vec4 T0 = texture(tex_T0, tex_coord.xy);
#ifdef REJAK_REIMAGINED
    T0.rgb = surface_detail(T0, tex_coord.xy);
#endif
    color = fragment_color * T0;
  } else {
    color = fragment_color/2;
  }

  if (color.a < alpha_min || color.a > alpha_max) {
    discard;
  }

  color.rgb = mix(color.rgb, fog_color.rgb, clamp(fogginess * fog_color.a, 0, 1));
}
