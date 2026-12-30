#version 410 core

layout(location = 0) in vec2 position;
uniform mat4 clip_from_world;
uniform vec4 gates[3];       // camera-relative center in meters, radius
uniform vec4 normals[3];     // direction of travel, finish flag
uniform vec4 trace[13];      // previous best in game time, newest sample first
uniform vec2 viewport;
uniform float pulse;
uniform float seconds;

out vec2 local;
flat out int kind;
flat out float finish;
flat out int beyond;
out float strength;

vec3 ribbon_side(int i, vec3 right) {
  vec3 axis = trace[min(12, i + 1)].xyz - trace[max(0, i - 1)].xyz;
  vec3 side = cross(axis, trace[i].xyz);
  return dot(side, side) > .00001 ? normalize(side) : right;
}

void main() {
  kind = gl_InstanceID;
  local = position;
  beyond = 0;
  finish = 0.;
  strength = 0.;
  if (kind >= 6) {
    mat3 view = transpose(mat3(clip_from_world));
    vec3 right = normalize(view[0]);
    vec3 up = normalize(view[1]);
    vec3 pos;
    if (kind == 6) {
      strength = trace[0].w;
      pos = trace[0].xyz + .69 * (position.x * right + position.y * up);
    } else {
      int j = kind - 7 + int(position.y > 0.);
      strength = trace[j].w;
      local.y = float(j) / 12.;
      pos = trace[j].xyz + .24 * strength * position.x * ribbon_side(j, right);
    }
    strength *= smoothstep(.75, 2., length(pos));
    gl_Position = clip_from_world * vec4(pos, 1.);
    return;
  }
  int index = kind == 5 ? 0 : (kind >= 3 ? kind - 3 : kind);
  vec4 gate = gates[index];
  vec3 forward = normals[index].xyz;
  vec3 right = vec3(forward.z, 0., -forward.x);
  finish = normals[index].w;
  if (gate.w <= .01) {
    gl_Position = vec4(-2., -2., 0., 1.);
    return;
  }
  if (kind < 3) {
    // Two world-space arches and the short-lived pulse at the last gate.
    local *= 1.28;
    float size = kind == 2 ? (1. + .55 * (1. - pulse)) : 1.;
    vec3 p = gate.xyz + size * gate.w * (local.x * right + vec3(0., local.y, 0.));
    gl_Position = clip_from_world * vec4(p, 1.);
  } else if (kind < 5) {
    local *= 1.22;
    vec3 foot = gate.xyz - vec3(0., .81 * gate.w - .07, 0.);
    vec3 p = foot + gate.w * (local.x * right + .64 * local.y * forward);
    gl_Position = clip_from_world * vec4(p, 1.);
  } else {
    // Project a single navigation pointer in pixels, including behind the
    // camera. Keep it away from the clock and minimap when it reaches an edge.
    vec3 pin = gate.xyz + vec3(0., gate.w * 1.26, 0.);
    vec4 clip = clip_from_world * vec4(pin, 1.);
    vec2 center = clip.xy / max(abs(clip.w), .0001);
    vec2 dir = vec2(0., -1.);
    if (clip.w <= 0. || abs(center.x) > .87 || abs(center.y) > .77) {
      beyond = 1;
      vec2 bearing = center * viewport;
      if (clip.w < 0.) bearing.y = min(bearing.y, -viewport.y * .25);
      if (dot(bearing, bearing) < .01) bearing.y = -1.;
      dir = normalize(bearing);
      center = vec2(.76, .57) * dir;
    }
    center += dir * (.008 * sin(seconds * 4.));
    vec2 offset = mat2(dir.y, -dir.x, dir.x, dir.y) * local;
    offset *= max(12., viewport.y * (beyond == 1 ? .031 : .021));
    gl_Position = vec4(center + 2. * offset / viewport, 0., 1.);
  }
}
