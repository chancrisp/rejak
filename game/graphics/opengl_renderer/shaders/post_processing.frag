#version 410 core

uniform sampler2D tex_T0;
out vec4 color;
in vec2 tex_coord;

uniform vec4 color_mult;
uniform vec4 color_add;
uniform float desaturation;

void main() {
  color = vec4(texture(tex_T0, tex_coord).rgb * color_mult.rgb * color_mult.a, 1.0) + color_add;
  if (desaturation > 0.0) {
    // Mix toward the pixel's luma in display space. Leave the feedback buffer and alpha alone.
    float luma = dot(color.rgb, vec3(0.299, 0.587, 0.114));
    color.rgb = mix(color.rgb, vec3(luma), desaturation);
  }
}
