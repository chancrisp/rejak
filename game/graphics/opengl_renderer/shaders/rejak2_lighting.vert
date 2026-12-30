#version 410 core

layout(location = 0) in vec2 position;
uniform mat4 clip_from_world;

out vec2 uv;
flat out mat4 world_from_clip;

void main() {
  uv = position * .5 + .5;
  gl_Position = vec4(position, 0., 1.);
  world_from_clip = inverse(clip_from_world);
}
