#version 410 core

layout(location = 0) in vec3 position;
uniform mat4 clip_from_anchor;
uniform vec3 anchor;

void main() {
  // Unpacked TFRAG and static TIE vertices are in world-space game units.
  vec3 local = position * (1.0 / 4096.0) - anchor;
  gl_Position = clip_from_anchor * vec4(local, 1.0);
}
