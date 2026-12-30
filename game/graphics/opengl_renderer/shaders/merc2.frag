#version 410 core

out vec4 color;
in vec4 vtx_color;
in vec2 vtx_st;
in float fog;
#ifdef REJAK_JAK2_REIMAGINED
in vec3 facing_normal;
in vec3 view_vector;
#endif

uniform sampler2D tex_T0;

uniform vec4 fog_color;
uniform int ignore_alpha;
uniform vec4 light_dir0_fade;
uniform vec4 light_dir1_fade_en;

uniform int decal_enable;

uniform int gfx_hack_no_tex;

void main() {
  if (gfx_hack_no_tex == 0) {
    vec4 T0 = texture(tex_T0, vtx_st);
    // all merc is tcc=rgba and modulate
    if (decal_enable == 0) {
      color = vtx_color * T0 * 2;
    } else {
      color = T0;
    }
    color.a *= 2;
  } else {
    color.rgb = vtx_color.rgb;

    if (decal_enable == 0) {
      color.a = vtx_color.a * 2;
    } else {
      color.a = 1;
    }
  }

  if (light_dir1_fade_en.w > 0) {
    color.a = light_dir0_fade.w;
  } else if (light_dir1_fade_en.w < 0) {
    color.a *= light_dir0_fade.w;
  }


  if (ignore_alpha == 0 && color.w < 0.128) {
    discard;
  }

#ifdef REJAK_JAK2_REIMAGINED
  if (decal_enable == 0 && gfx_hack_no_tex == 0 && light_dir1_fade_en.w == 0.) {
    // Give skinned models a soft sky-facing edge. Preserve the authored
    // light rig, overlays, face decals and mission fade effects.
    vec3 n = facing_normal * inversesqrt(max(dot(facing_normal, facing_normal), .0001));
    vec3 v = view_vector * inversesqrt(max(dot(view_vector, view_vector), .0001));
    float edge = 1. - clamp(abs(dot(n, v)), 0., 1.);
    float sky = smoothstep(-.7, .8, n.y);
    vec3 cloth = sqrt(clamp(color.rgb, 0., 1.));
    vec3 tint = mix(vec3(.38, .52, .76), vec3(1., .84, .54), sky);
    color.rgb += (.016 + .038 * sky) * cloth +
                 edge * edge * tint * (.028 + .18 * cloth);
  }
#endif

  color.xyz = mix(color.xyz, fog_color.rgb, clamp(fog_color.a * fog, 0, 1));
}
