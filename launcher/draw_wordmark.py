"""Render the ReJak wordmark from its hand-drawn contours with Pillow."""
from math import hypot
from pathlib import Path
from random import Random

from PIL import Image, ImageDraw, ImageChops, ImageOps

S = 3
SIZE = (820*S, 302*S)
art = Image.new("RGBA", SIZE)
brush = Random(17)


def path(points):
    return [tuple(int(v)*S for v in p.split(",")) for p in points.split()]


def silhouette(contours):
    alpha = Image.new("L", SIZE)
    for index, contour in enumerate(contours):
        ImageDraw.Draw(alpha).polygon(contour, 0 if index else 255)
    return alpha


def back(x, y, depth):
    # Letter sides recede towards one vanishing point, most visible at the tips.
    return (round(x + (420*S-x)*depth*.042), round(y + (350*S-y)*depth*.054))


def carved_face(outline, light, shade, hole="", cuts=()):
    contours = [path(outline)]
    if hole:
        contours.append(path(hole))
    mask = silhouette(contours)
    # Fill the side walls individually, including those inside the R and A.
    pen = ImageDraw.Draw(art)
    for contour in contours:
        for a, b in zip(contour, contour[1:] + contour[:1]):
            ax, ay = a
            bx, by = b
            u, v = bx-ax, by-ay
            sun = (u-v*.6) / hypot(u,v)
            wall = ["#382219", "#513425", "#744930", "#a66742", "#da9563"]
            index = max(0, min(4, round(1.7+sun*1.75+brush.uniform(-.6,.6))))
            pen.polygon([a,b,back(*b,1),back(*a,1)],wall[index])
            pen.polygon([a,b,back(*b,.36),back(*a,.36)],wall[min(4,index+1)])

    # Matte paint and notches. The light is strongest on the left of each stroke.
    ramp = Image.linear_gradient("L").resize((SIZE[0], SIZE[1]*2))
    ramp = ramp.rotate(-12, resample=Image.Resampling.BILINEAR).crop(
        (0, SIZE[1]//2, SIZE[0], SIZE[1]*3//2))
    face = ImageOps.colorize(ramp, light, shade, blackpoint=72, whitepoint=187)
    for line, color in cuts:
        ImageDraw.Draw(face).polygon(path(line), color)
    art.paste(face,mask=mask)

    # A single lit bevel; shaded edges meet the copper side directly.
    rim = ImageChops.subtract(mask, ImageChops.offset(mask, 5*S, 3*S))
    art.paste("#fff1b4", mask=rim)


# Ink cast by all five letters. The silhouette bridges the gaps above the scene.
ImageDraw.Draw(art).polygon(path(
    "32,94 127,54 183,63 207,78 283,90 306,79 389,65 481,40 485,64 465,91 "
    "510,91 556,62 585,89 642,69 641,107 728,37 714,88 666,133 714,188 "
    "792,236 783,244 742,237 692,214 647,181 625,228 580,251 564,222 526,175 483,241 "
    "441,248 436,229 467,140 441,172 398,265 357,287 301,246 267,218 228,254 208,258 181,248 154,250 141,226 "
    "99,187 72,235 47,252 27,258 41,224 68,120"), "#080503")

carved_face(
    "578,94 600,86 615,61 635,55 647,55 644,82 634,108 654,88 667,71 679,68 "
    "701,43 734,25 740,28 732,48 722,54 718,66 688,93 680,95 652,121 682,129 "
    "695,142 712,145 719,155 747,171 758,188 796,212 804,223 786,222 767,214 "
    "746,212 726,200 707,197 677,177 658,174 637,151 622,153 623,177 614,198 615,209 "
    "580,238 574,227 583,206 574,185 582,154 586,123 590,106",
    "#c7481c","#92310e", cuts=[
        ("643,147 658,134 687,138 697,150 714,150 750,176 800,220 748,201 704,187 671,166", "#e87b36"),
        ("695,139 709,149 702,158 681,159 671,164 667,159 694,152","#913610"),
        ("579,168 584,143 593,133 619,127 595,148 591,164","#91360d")])

carved_face(
    "434,229 452,206 457,188 476,154 482,138 493,127 507,92 520,81 542,68 556,53 "
    "563,52 569,74 567,90 578,121 573,136 582,159 580,178 591,194 588,201 573,195 "
    "558,185 546,149 524,158 504,162 497,173 487,201 475,208 465,226 433,247",
    "#fa7d35","#b44912","513,136 530,127 542,128 536,98 529,103", cuts=[
        ("574,130 566,135 555,134 549,143 552,130 566,128 575,121","#a44613"),
        ("491,183 473,201 467,219 451,233 473,225 491,207","#8d3312")])

carved_face(
    "149,115 165,105 201,97 217,86 239,88 271,81 293,86 316,83 312,96 281,109 "
    "269,108 252,117 221,120 216,134 209,146 242,137 256,138 274,133 266,147 248,157 "
    "232,158 204,170 197,192 213,187 228,190 246,182 268,175 277,182 263,192 252,204 "
    "232,214 219,211 184,229 150,236 154,214 165,192 166,174 179,148 181,126 157,127",
    "#ffa448","#bf3d0d", cuts=[
        ("222,115 212,134 213,141 205,150 195,151 201,131","#b54713"),
        ("237,87 251,85 242,94 242,103 236,99","#cd541a")])

carved_face(
    "267,70 274,59 291,53 298,56 311,48 333,45 338,38 367,37 380,28 397,26 404,31 "
    "419,23 446,21 467,15 496,20 512,31 507,39 475,49 451,51 445,73 436,87 437,98 "
    "424,139 420,147 420,160 397,219 386,231 377,248 354,267 335,264 306,244 299,232 "
    "285,225 265,205 250,199 246,186 254,183 279,189 291,187 303,199 313,199 335,215 "
    "347,209 359,188 368,150 376,141 377,124 393,80 394,60 376,59 332,69 320,67 "
    "291,78 280,72",
    "#ff813c","#ffbc55", cuts=[
        ("439,86 430,94 429,110 419,124 421,151 407,184 400,211 360,266 379,225 395,159 413,124 426,84","#f79040"),
        ("404,27 401,38 408,49 394,42 394,31","#d06829"),
        ("300,233 308,222 302,201 317,218 312,239","#d88932")])

carved_face(
    "13,83 31,67 50,65 66,55 89,52 97,46 130,39 158,37 177,41 187,39 211,54 "
    "219,69 216,85 202,97 201,105 172,124 140,133 126,145 151,165 162,180 181,190 "
    "201,214 219,222 224,242 214,244 192,235 184,236 157,216 142,212 123,191 112,189 "
    "92,166 79,200 69,207 64,227 44,238 19,252 24,226 38,198 38,184 47,174 "
    "48,155 58,129 60,108 67,95 48,96 37,89",
    "#ffad46","#ef5127","94,129 120,121 133,114 151,108 169,90 168,80 157,73 "
    "132,74 109,84 103,102", cuts=[
        ("152,37 157,47 147,55 145,68 139,73 139,53 148,46 144,38","#bc4d1d"),
        ("41,186 50,166 65,156 75,156 81,146 78,162 61,166 47,188","#b5330f"),
        ("170,187 160,194 150,194 145,214 142,202 145,188 155,189 161,179","#b43a14")])

# Slight variation along long edges avoids the perfectly straight cuts of a vector logo.
mesh = []
step = 12*S
jitter = {(x,y): (x+brush.uniform(-1.6,1.6)*S, y+brush.uniform(-1.5,1.5)*S)
          for x in range(0,SIZE[0]+step,step) for y in range(0,SIZE[1]+step,step)}
for x in range(0,SIZE[0],step):
    for y in range(0,SIZE[1],step):
        quad = jitter[x,y]+jitter[x,y+step]+jitter[x+step,y+step]+jitter[x+step,y]
        mesh.append(((x,y,x+step,y+step),quad))
art = art.transform(SIZE, Image.Transform.MESH, mesh, Image.Resampling.BILINEAR)
out = Path(__file__).resolve().parent / "Art"
out.mkdir(exist_ok=True)
art.resize((820,302), Image.Resampling.LANCZOS).save(out / "ReJak.png")

