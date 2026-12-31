#version 410 core

uniform sampler2D tex_T0;
out vec4 color;
in vec2 tex_coord;

uniform vec4 color_mult;
uniform vec4 color_add;
uniform float desaturation;

uniform int ps2_look;      // 0 = off, 1 = PS2, 2 = PS2 on a TV
uniform vec2 signal_size;  // pixels and lines in the PS2's video output
uniform vec2 screen_size;  // pixels it covers here

const float PI = 3.14159265;

vec3 signal(vec2 pixel) {
  vec2 edge = 0.5 / vec2(textureSize(tex_T0, 0));
  return texture(tex_T0, clamp(pixel / signal_size, edge, 1.0 - edge)).rgb;
}

// Even, solid pixels at any window size. Only the edges between them are blended.
vec3 ps2_picture() {
  vec2 pixel = tex_coord * signal_size - 0.5;
  vec2 base = floor(pixel);
  vec2 blend = clamp((pixel - base - 0.5) / min(signal_size / screen_size, 1.0) + 0.5, 0.0, 1.0);
  base += 0.5;
  return mix(mix(signal(base), signal(base + vec2(1, 0)), blend.x),
             mix(signal(base + vec2(0, 1)), signal(base + vec2(1, 1)), blend.x), blend.y);
}

// The signal reaching the TV for one line. A cable carried far less color detail than brightness.
vec3 tv_signal(float x, float line) {
  float texel = signal_size.x / float(textureSize(tex_T0, 0).x);
  float center = floor(x / texel);
  vec3 sum = vec3(0), weight = vec3(0);
  for (int i = -4; i <= 4; i++) {
    float at = (center + float(i) + 0.5) * texel;
    vec3 rgb = signal(vec2(at, line + 0.5));
    float luma = dot(rgb, vec3(0.299, 0.587, 0.114));
    vec3 w = exp(-(at - x) * (at - x) / vec3(0.72, 3.92, 3.92));
    sum += w * vec3(luma, rgb.r - luma, rgb.b - luma);
    weight += w;
  }
  vec3 ycc = sum / weight;
  vec3 rgb = vec3(ycc.x + ycc.y, 0, ycc.x + ycc.z);
  rgb.g = (ycc.x - 0.299 * rgb.r - 0.114 * rgb.b) / 0.587;
  return clamp(rgb, 0.0, 1.0);
}

// Draws each line as a beam of light. Everything is added up as light, not as display values.
vec3 tv_picture() {
  const vec3 GAMMA = vec3(2.2);
  vec2 pixel = tex_coord * signal_size;
  float line = floor(pixel.y - 0.5);

  // Bright beams are wider and close the gaps between lines. Widen them all when the window has
  // too few pixels to show the gaps evenly.
  float density = signal_size.y / screen_size.y;
  float thin = mix(0.28, 0.5, smoothstep(0.34, 0.5, density));
  float wide = max(thin, 0.42);
  vec3 light = vec3(0);
  for (int i = -1; i <= 2; i++) {
    vec3 beam = pow(tv_signal(pixel.x, line + float(i)), GAMMA);
    vec3 size = mix(vec3(thin), vec3(wide), sqrt(beam));
    vec3 spread = size * size + density * density / 12.0;
    float away = line + float(i) + 0.5 - pixel.y;
    light += beam * exp(-away * away / (2.0 * spread)) / sqrt(2.0 * PI * spread);
  }

  // Fine red, green and blue stripes, which full brightness washes out.
  float stripe = max(3.0, round(screen_size.y / 480.0));
  vec3 mask = cos(2.0 * PI * (floor(gl_FragCoord.x) - vec3(0, 1, 2) * stripe / 3.0) / stripe);
  light *= 1.0 + 0.22 * mask * (1.0 - clamp(light, 0.0, 1.0));

  // A little light scatters in the glass.
  vec3 glow = vec3(0);
  for (int i = 0; i < 16; i++) {
    float angle = float(i) * 2.39996;
    float radius = 14.0 * sqrt((float(i) + 0.5) / 16.0);
    glow += pow(signal(pixel + radius * vec2(cos(angle), sin(angle))), GAMMA);
  }
  light = mix(light, glow / 16.0, 0.01);
  return pow(clamp(light, 0.0, 1.0), 1.0 / GAMMA);
}

void main() {
  vec3 source = ps2_look == 0   ? texture(tex_T0, tex_coord).rgb
                : ps2_look == 1 ? ps2_picture()
                                : tv_picture();
  color = vec4(source * color_mult.rgb * color_mult.a, 1.0) + color_add;
  if (desaturation > 0.0) {
    // Mix toward the pixel's luma in display space. Leave the feedback buffer and alpha alone.
    float luma = dot(color.rgb, vec3(0.299, 0.587, 0.114));
    color.rgb = mix(color.rgb, vec3(luma), desaturation);
  }
}
