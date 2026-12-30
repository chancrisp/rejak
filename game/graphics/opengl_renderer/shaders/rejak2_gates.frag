#version 410 core

uniform sampler2D tex_T1;
uniform float pulse;
uniform float seconds;
uniform int course;

in vec2 local;
flat in int kind;
flat in float finish;
flat in int beyond;
in float strength;
out vec4 color;

const vec3 dark = vec3(.082, .034, .009);
const vec3 brass = vec3(.74, .36, .056);
const vec3 bright = vec3(1., .95, .62);
const vec3 teal = vec3(.19, .89, .78);

float stripe(float distance, float width, float aa) {
  return 1. - smoothstep(width - aa, width + aa, abs(distance));
}

void main() {
  if (kind != 5) {
    float depth = texelFetch(tex_T1, ivec2(gl_FragCoord.xy), 0).r;
    if (depth > gl_FragCoord.z + .000002) discard;
  }
  if (kind >= 6) {
    // A pale blue spark follows the actual recorded run. Taper both strands
    // to the center of the same ribbon, so crossing paths remain readable.
    const vec3 ice = vec3(.75, 1., 1.);
    const vec3 blue = vec3(.08, .62, 1.);
    if (kind == 6) {
      float r = length(local);
      float core = 1. - smoothstep(.21, .31, r);
      float halo = exp(-4.4 * r);
      float spokes = abs(local.x * local.y);
      float spark = (1. - smoothstep(.001, .018, spokes)) * (1. - smoothstep(.22, .94, r));
      float arc = stripe(r - .45, .036, max(.01, fwidth(r)));
      arc *= smoothstep(.23, .36, abs(sin(2. * atan(local.y, local.x) - seconds * 4.)));
      color = vec4(mix(blue, ice, min(1., core + .49 * spark + .78 * arc)),
                   strength * min(.97, core + 1.64 * halo + .5 * spark + .82 * arc));
    } else {
      float twist = .47 * sin(10. * local.y - seconds * 7.);
      float d = abs(abs(local.x) - abs(twist));
      float strands = 1. - smoothstep(.04, .26, d);
      float glow = 1. - smoothstep(.02, 1., abs(local.x));
      color = vec4(mix(blue, ice, .64 * strands), strength * (.26 * glow + .50 * strands));
    }
    return;
  }
  vec3 hue = course == 1 ? vec3(1., .59, .043) : vec3(1., .715, .059);
  if (finish > .5) hue = vec3(.48, 1., .46);
  if (kind == 5) {
    float x = abs(local.x);
    float y = local.y + 1.06 * x;
    float shape = max(max(y - .73, -.035 - y), x - .75);
    float aa = max(.001, fwidth(shape));
    float outer = 1. - smoothstep(.065, .065 + aa, shape);
    float inner = 1. - smoothstep(-.082, -.082 + aa, shape);
    vec3 paint = mix(dark, mix(hue, bright, smoothstep(-.1, .65, y)), inner);
    color = vec4(paint, outer * .98);
    return;
  }
  float r = length(local);
  float angle = atan(local.y, local.x);
  float aa = max(.0012, fwidth(r) * .69);
  float sector = abs(fract(angle * 1.9098593 + .5) - .5);
  float shine = .5 + .5 * sin(3. * angle - 2.4 * seconds);
  if (kind == 2) {
    float burst = stripe(r - .89, .023, aa) + .52 * stripe(r - .76, .012, aa);
    float spark = pow(max(0., cos(31. * angle + 1.7)), 15.) * stripe(r - .9, .16, aa);
    color = vec4(mix(teal, bright, pulse), pulse * min(1., burst + spark));
  } else if (kind >= 3) {
    // Inlaid landing circle and running chevrons aligned to the route.
    float arc = stripe(r - .91, .053, aa) * smoothstep(.04, .12, sector);
    float inset = stripe(r - .78, .012, aa);
    float lane = 1. - smoothstep(.21, .23, abs(local.x));
    float chev = stripe(abs(local.x) + local.y - .22, .054, aa) * lane;
    float alpha = .19 * (1. - smoothstep(.02, .93, r)) + arc * .72 + .53 * inset + .76 * chev;
    color = vec4(kind == 3 ? hue : teal, min(1., alpha) * (kind == 3 ? .86 : .38));
  } else if (kind == 1) {
    float rim = stripe(r - .962, .024, aa) * smoothstep(.052, .105, sector);
    float glow = exp(-abs(r - .96) * 27.) * .24;
    color = vec4(finish > .5 ? hue : teal, .57 * rim + glow);
  } else {
    // A faceted metal collar, twelve enamel inserts and a continuous inner
    // rail leave the center clear, even while looking through multiple gates.
    float outline = stripe(r - .984, .061, aa);
    float segment = smoothstep(.035, .066, sector);
    float metal = stripe(r - .984, .05, aa) * segment;
    float facet = .42 + .42 * max(0., sin(angle + .7)) + .16 * shine;
    vec3 paint = mix(dark, mix(brass, bright, facet * .77), metal);
    float enamel = stripe(r - .987, .031, aa) * segment;
    paint = mix(paint, mix(hue, bright, .37 * shine), enamel);
    float rail = stripe(r - .904, .012, aa);
    float glow = .34 * exp(-abs(r - .935) * 13.);
    if (finish > .5 && r > .947) {
      float check = mod(floor(angle * 5.09296) + step(.992, r), 2.);
      paint = mix(paint, mix(dark, bright, check), enamel);
    }
    paint = mix(hue, paint, outline);
    paint = mix(paint, bright, rail);
    color = vec4(paint, min(1., .97 * outline + rail + glow));
  }
  if (color.a < .004) discard;
}
