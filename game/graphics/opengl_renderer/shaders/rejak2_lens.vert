#version 410 core

layout(location = 0) in vec2 position;
uniform mat4 clip_from_world;
out vec2 uv;
flat out vec2 linear_depth;

void main() {
  uv = .5 + .5 * position;
  gl_Position = vec4(position, 0., 1.);
  // Reversed Z projected onto the camera's forward axis. A plane parallel
  // to the image stays in focus even when the subject is off center.
  mat4 rows = transpose(clip_from_world);
  vec3 axis = rows[3].xyz;
  linear_depth = vec2(rows[2].w / length(axis), dot(axis, rows[2].xyz) / dot(axis, axis));
}
