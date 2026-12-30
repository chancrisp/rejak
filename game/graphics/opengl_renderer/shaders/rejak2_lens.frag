#version 410 core

in vec2 uv;
flat in vec2 linear_depth;
uniform sampler2D tex_T0;  // shaded scene
uniform sampler2D tex_T1;  // original scene depth
uniform sampler2D tex_T3;  // prefiltered radiance and signed circle of confusion
uniform float focus;
uniform int pass_index;
out vec4 color;

float defocus(vec2 at) {
  float z = textureLod(tex_T1, at, 0.).r;
  float inverse_depth = max(0., (2. * z - 1. - linear_depth.y) / linear_depth.x);
  float ratio = 1. - abs(focus) * inverse_depth;
  // Give the player some depth around the focal plane. The stronger
  // aperture brings detail in the face and upper body into sharper relief.
  float band = focus > 0. ? max(.095, .50 / focus) : max(.042, .165 / -focus);
  float sigma = max(0., abs(ratio) - band);
  return sign(ratio) * smoothstep(0., .83, sigma);
}

void main() {
  vec3 base = textureLod(tex_T0, uv, 0.).rgb;
  float coc = defocus(uv);
  if (pass_index == 0) {
    color = vec4(base * base, coc);
    return;
  }

  vec2 size = vec2(textureSize(tex_T0, 0));
  float radius = size.y * (focus > 0. ? .011 : .024) * abs(coc);
  if (radius < .45) {
    color = vec4(base, 1.);
    return;
  }
  // A golden-angle disk gathers a stable aperture without frame history.
  // Reject samples across the focus plane to keep sharp silhouettes intact.
  float lod = max(0., log2(radius * .097));
  vec3 sum = base * base;
  float total = 1.;
  vec2 direction = vec2(0., 1.);
  const mat2 turn = mat2(-.73736888, .67549029, -.67549029, -.73736888);
  for (int i = 0; i < 32; ++i) {
    float r = sqrt((float(i) + .5) / 32.);
    vec2 at = uv + direction * radius * r / size;
    vec4 s = textureLod(tex_T3, at, lod);
    float w = 1. - smoothstep(.10, .51, abs(coc - s.a));
    float peak = max(s.r, max(s.g, s.b));
    w *= 1. + 1.1 * smoothstep(.43, .93, peak);
    sum += s.rgb * w;
    total += w;
    direction = turn * direction;
  }
  vec3 result = sqrt(sum / total);
  color = vec4(mix(base, result, smoothstep(.45, 2.25, radius)), 1.);
}
