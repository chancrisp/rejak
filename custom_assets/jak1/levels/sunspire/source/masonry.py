"""Architectural profiles shared by the crossing, the watercourse and the observatory."""
from math import atan2, ceil, cos, hypot, pi, sin, sqrt, tau

from mesh import (COPPER, DOWN, STONE, UP, WOOD, add, circle, clamp, cross,
                  dot, mix, mul, norm, normal, pairs, sub, xyz)

SUN = norm((-.44, .83, .34))
BRASS = (161, 147, 121)
JADE = (127, 148, 152)
TILE = (133, 144, 148)
LIGHT = (85, 213, 214)


def shade(n, paint, strength=1):
    """Diffuse skylight with a little warm bounce from the sandstone."""
    d = max(0., dot(n, SUN))
    h = max(-.5, n[1])
    return tuple(v * strength * (a + h*b + d*c) for v, a, b, c in zip(
        paint, (.59, .64, .73), (.14, .12, .11), (.44, .35, .24)))


def flat_poly(w, pts, mat, color, *, scale=4, surface=None, up=True, noedge=False):
    m = tuple(sum(row)/len(pts) for row in zip(*pts))
    for a, b in pairs(pts):
        tri = (m, a, b)
        w.face(mat, tri, [(x/scale, -z/scale) for x, y, z in tri], color,
               aim=UP if up else DOWN, surface=surface, noedge=noedge)


def sides(w, p, q, mat, color=BRASS, *, surface=None, noedge=False, nocamera=False,
          repeat=1, darken=1, reverse=False):
    """Closed profile extrusion. Lower and upper outlines wind clockwise in plan."""
    count = len(p)
    for i in range(count):
        j = (i+1) % count
        a, b, c, d = p[i], p[j], q[j], q[i]
        direction = (b[2]-a[2], 0, a[0]-b[0])
        n = normal(a, d, c)
        if reverse:
            direction, n = mul(direction, -1), mul(n, -1)
        lit = color if mat in ("teal","glaze") else shade(n, color)
        u, v = repeat*i/count, repeat*(i+1)/count
        scale = 3.4 if mat in ("pillar","wall","seam","trim","bronze") else 5.5
        # The plain metal plates tile vertically. A narrow bevel should
        # sample a strip of it, while engraved bands need their full border.
        tiles = hypot(*sub(d,a))/scale if mat in ("seam","bronze") else max(1, round(abs(d[1]-a[1])/scale))
        w.face(mat, (a, b, c, d), ((u, tiles), (v, tiles), (v, 0), (u, 0)),
               (mul(lit, darken), mul(lit, darken), lit, lit), aim=direction,
               surface=surface, noedge=noedge, nocamera=nocamera)


def drum(w, center, rings, *, n=12, rot=pi/12, cap="plate", cap_color=TILE, bottom=False,
         surface=None, noedge=False, reserve=False, contour=()):
    """A lathed drum. Each row is (height, radius, material above previous row, tint)."""
    last = None
    for y, r, *band in rings:
        row = [xyz(p, y) for p in circle(center, r, n, rot)]
        if last:
            mat = band[0]
            if mat=="trim" and y-prev_y<.22:
                mat = "brass"
            tint = band[1] if len(band)>1 else BRASS
            sides(w, last, row, "glaze" if mat=="teal" else mat, tint, repeat=max(1, round(tau*r/3.4)),
                  darken=.84 if y-prev_y > 1.4 else .98)
        elif bottom:
            flat_poly(w, row, "bronze", (67, 75, 94), up=False)
        last = row
        prev_y = y
    if cap:
        flat_poly(w, last, cap, cap_color)
    if surface is not None:
        y0, r0 = rings[0][:2]
        hull = [xyz(p, y0) for p in circle(center, r0, n, rot)]
        prev = hull
        for k in (*contour, -1):
            cy,cr = rings[k][:2]
            pts = [xyz(p,cy) for p in circle(center,cr,n,rot)]
            sides(w, prev, pts, None, surface=surface, noedge=(noedge or k!=-1))
            prev = pts
        flat_poly(w, last, None, cap_color, surface=surface, noedge=noedge)
        if bottom:
            flat_poly(w, hull, None, cap_color, surface=surface, up=False, noedge=True)
    if reserve:
        w.solid("drum", xyz(center, rings[0][0]), max(r[1] for r in rings), y-rings[0][0])


def band(w, center, y, inside, outside, paint, tint, n=24, angle=0, repeats=8):
    a = circle(center, inside, n, angle)
    b = circle(center, outside, n, angle)
    for i in range(n):
        j = (i+1)%n
        u, v = repeats*i/n, repeats*(i+1)/n
        w.face("glaze" if paint=="teal" else paint, [xyz(p, y) for p in (a[i], a[j], b[j], b[i])],
               ((u, 1), (v, 1), (v, 0), (u, 0)), tint, aim=UP)


def medallion(w, c, y, radius, n, tint):
    ring = circle(c,radius,n)
    for a,b in pairs(ring):
        pts = [c,a,b]
        w.face("boss",[xyz(p,y) for p in pts],
               [add((.5,.5),mul(sub(p,c),.497/radius)) for p in pts],tint,aim=UP)


def compass(w, c, y, r, *, dial=False):
    # Surface details are inset from the walking edge and stepped in height to
    # stay well above TFRAG's depth precision threshold at grazing angles.
    band(w, c, y+.026, r*.84, r*.97, "fret", (141,146,144), n=48, repeats=8)
    band(w, c, y+.029, r*.795, r*.828, "teal", JADE)
    band(w, c, y+.029, r*.35, r*.45, "brass", (112,120,135), repeats=6)
    medallion(w,c,y+.028,r*.33,24,(143,148,143))
    if dial:
        band(w, c, y+.028, r*.48, r*.76, "relief", (177, 160, 132), repeats=6)
    count = 8 if dial else 4
    for i in range(count):
        a = tau*i/count
        d, side = (cos(a), sin(a)), (-sin(a), cos(a))
        quad = [xyz(add(add(c, mul(d, r*f)), mul(side, r*s)), y+.045)
                for f, s in ((.40, 0), (.51, .085), (.73, 0), (.51, -.085))]
        w.face("glaze", quad, rgb=(165, 163, 135), aim=UP)


def beam(w, a, b, radius, mat, tint, *, n=6, end=None, closed=False, tile=3.2,
         axis=None, surface=None):
    # A bent timber or root can reuse the previous section's cross section.
    direction = norm(sub(b, a)) if axis is None else axis
    x = norm(cross(direction, (1, 0, 0) if abs(direction[1]) > .93 else UP))
    z = cross(x, direction)
    ring = [add(mul(x, cos(i*tau/n)), mul(z, sin(i*tau/n))) for i in range(n)]
    low = [add(a, mul(v, radius)) for v in ring]
    high = [add(b, mul(v, end if end is not None else radius)) for v in ring]
    if mat in ("bark", "cedar"):
        # One horizontal wrap. Match the vertical pitch to the average
        # circumference so thin limbs don't smear a trunk-sized bark tile.
        tile = max(.23, pi*(radius+(end if end is not None else radius)))
    h = sqrt(dot(sub(a, b), sub(a, b)))/tile
    for i in range(n):
        j = (i+1)%n
        out = norm(add(ring[i], ring[j]))
        uv = ((i/n, h), ((i+1)/n, h), ((i+1)/n, 0), (i/n, 0))
        if mat=="glaze":
            uv = [(v,u) for u,v in uv]
        w.face(mat, (low[i], low[j], high[j], high[i]), uv,
               tint if mat == "teal" else shade(out, tint), aim=out, surface=surface, noedge=True)
        if closed:
            w.face(mat, (a, low[i], low[j]), rgb=mul(tint, .75), aim=mul(direction, -1),
                   surface=surface, noedge=True)
            w.face(mat, (b, high[i], high[j]), rgb=tint, aim=direction, surface=surface, noedge=True)


def ring(w, center, x, y, radius, width, depth, paint="pillar", n=40, start=0, arc=tau):
    axis = norm(cross(x, y))
    y = norm(cross(axis, x))
    rows = []
    for i in range(n+1):
        a = start+arc*i/n
        out = add(mul(x, cos(a)), mul(y, sin(a)))
        mid = add(center, mul(out, radius))
        p = [add(add(mid, mul(out, u*width)), mul(axis, v*depth))
             for u, v in ((-.5, -.5), (.5, -.5), (.5, .5), (-.5, .5))]
        if i:
            last = rows[-1]
            for k, normal_dir in enumerate((mul(axis, -1), out, axis, mul(out, -1))):
                j = (k+1)%4
                tex = "glaze" if k==3 else paint
                col = JADE if k==3 else shade(normal_dir, BRASS)
                # Continuous courses around a rim. In particular the gold
                # segments on the inside of a ring should have a constant pitch.
                repeats = max(1,round(arc*radius/(4.35 if k==3 else 3.12)))
                s,t = repeats*(i-1)/n,repeats*i/n
                w.face(tex, (last[k], last[j], p[j], p[k]), ((s,1),(s,0),(t,0),(t,1)),
                       rgb=col, aim=normal_dir)
        rows.append(p)
    if arc < tau:
        for row, a, direction in ((rows[0], start, -1), (rows[-1], start+arc, 1)):
            w.face("teal", row, rgb=JADE, aim=mul(add(mul(x, -sin(a)), mul(y, cos(a))), direction))


def bollard(w, c, y, scale=1, tall=False):
    r = .46*scale
    h = (2.85 if tall else 1.18)*scale
    drum(w, c, [(y-.11, r*1.17), (y+h*.16, r*1.1, "brass"), (y+h*.23, r*.83, "trim"),
                (y+h*.71, r*.71, "pillar"), (y+h*.81, r*.83, "teal", JADE),
                (y+h*.9, r*.87, "brass"), (y+h, r*.54, "bronze")],
         n=8, surface=COPPER, noedge=True, reserve=True, contour=(1,2,3,4,5))
    medallion(w,c,y+h+.017,r*.48,12,BRASS)
    w.shadow(xyz(c, y), (r*2, r*1.8), .45)


def gateway(w, c, y):
    drum(w, c, [(y-.12, 3.65), (y+.08, 3.45, "seam"), (y+.21, 3.09, "pillar")],
         n=20, surface=COPPER, cap="plate")
    compass(w, c, y+.21, 3.12, dial=True)
    axis = norm((.74, 0, .67))
    # Keep the disc in front of the arch. A camera following the player
    # across its centre can now see the full departure, clear of the lintel.
    rear = add(c,mul((-.67,.74),2.14))
    center = xyz(rear, y+1.38)
    ring(w, center, axis, UP, 3.12, .54, .66, paint="brass", n=28, start=-.24, arc=pi+.48)
    for sign in (-1, 1):
        p = add(rear, mul((axis[0], axis[2]), sign*3.09))
        bollard(w, p, y, 1.55, False)
    # The visible arch also stops high jumps through the lintel.
    for i in range(14):
        a, b = pi*i/14, pi*(i+1)/14
        perpendicular = norm(cross(axis, UP))
        def pt(angle, r, d):
            return add(add(center, mul(axis, cos(angle)*r)), add(mul(UP, sin(angle)*r), mul(perpendicular, d)))
        for d in (-.33, .33):
            w.face(None, [pt(a, 2.85, d), pt(b, 2.85, d), pt(b, 3.39, d), pt(a, 3.39, d)],
                   aim=mul(perpendicular, d), surface=COPPER, noedge=True)
        for r in (2.85, 3.39):
            out = add(mul(axis, cos(a)), mul(UP, sin(a)))
            w.face(None, [pt(a, r, -.33), pt(b, r, -.33), pt(b, r, .33), pt(a, r, .33)],
                   aim=mul(out, r-3.12), surface=COPPER, noedge=True)


def span(w, a, b, y0, y1, *, timber=False, arch=True, rail=True, crown=0., supports=(), chute=False):
    """A single continuous crossing. The two stringers use the same sections
    as the deck, including their end caps and the arch intrados below it."""
    length = hypot(*sub(b, a))
    f = norm(sub(b, a))
    side = (-f[1], f[0])
    run = xyz(f, 0)
    across = xyz(side, 0)
    half = 2.85 if timber else (2.72 if chute else 3.65)
    depth = .70 if timber else 1.45
    num = max(4, 2*ceil(length/(4.45 if timber else 5)))
    arch_height = min(5.5, length*.31) if arch else 0.
    apron = .84 if timber else 0.
    w.decks.append((a, f, length, half, y0, y1, crown, apron))

    def lip(t):
        if not rail:
            return .13
        distance = min(t, 1-t)*length
        # A lowered rail nose and recessed first post leave room to peel
        # away diagonally to the spring. Keep a full-height curb over water.
        if timber:
            return .075+.605*min(1.,distance/3.72)
        return .234+.286*min(1.,distance*.6)

    def at(t, lateral=0, dy=0):
        h = y0 + (y1-y0)*t + 4*crown*t*(1-t)
        return xyz(add(mix(a, b, t), mul(side, lateral)), h+dy)

    def floor(t):
        return -depth - arch_height*(2*t-1)**4

    for i in range(num):
        t, u = i/num, (i+1)/num
        c0, c1 = floor(t), floor(u)
        x0, x1 = t*length, u*length

        def top(l, r, h, paint, tint, stretch=3.7, kind=None):
            p = [at(t, l, h), at(t, r, h), at(u, r, h), at(u, l, h)]
            uv = ((0,x0/stretch),(1,x0/stretch),(1,x1/stretch),(0,x1/stretch))
            if paint in ("fret","brass","glaze"):
                uv = [(j,k) for k,j in uv]
            w.face(paint, p, uv, tint, aim=UP, surface=kind)

        if timber:
            # Dark margins beneath the rails, lit in the centre. The three
            # strips share a continuous plank UV and a single collision plane.
            for l,r in ((-half,-1.49),(-1.49,1.49),(1.49,half)):
                corners = ((t,l),(t,r),(u,r),(u,l))
                colors = [mul((158,151,137),(.52 if abs(s)==half else 1.)*
                              (.91+.09*sin(3*pi*f)**2)) for f,s in corners]
                w.face("deck",[at(f,s) for f,s in corners],
                       [(.5+.5*s/half,7*f) for f,s in corners],colors,aim=UP)
            top(-half,half,0,None,TILE,kind=WOOD)
            for s in (-1, 1):
                top(s*1.96, s*2.31, .023, "brass", (137, 145, 144),2.53)
                top(s*1.79, s*1.91, .032, "glaze", (116, 140, 126),4.15)
        else:
            top(-half, half, 0, "plate", TILE, 3.25, COPPER)
            top(-.90, .90, .035, "canal", (116, 145, 131), 4.2)
            top(-.79, .79, .061, "ripple", (134, 140, 133), 2.7)
            for s in (-1, 1):
                top(s*.90, s*1.24, .046, "brass", (144, 150, 137),2.26)
                top(s*(half-.90), s*(half-.49), .02, "fret", BRASS,2.66)
        # A shaped outer face, not an untextured extruded side.
        for sign in (-1, 1):
            direction = mul(across, sign)
            h0, h1 = lip(t), lip(u)

            def fascia(x, lo, hi, paint, tint, *, inner=False, scale=3.5):
                left, right = sign*x, sign*x
                pp = (at(t, left, lo[0]), at(u, right, lo[1]),
                      at(u, right, hi[1]), at(t, left, hi[0]))
                color = tint if paint == "teal" else shade(direction, tint)
                uv = ((x0/scale,1),(x1/scale,1),(x1/scale,0),(x0/scale,0))
                if paint=="wall":
                    uv = [(along/scale,-p[1]/3.55) for along,p in zip((x0,x1,x1,x0),pp)]
                w.face(paint, pp, uv,
                       color, aim=mul(direction, -1 if inner else 1),
                       surface=COPPER if paint is None else None, noedge=inner)

            inside = half-.43
            fascia(half, (c0, c1), (-.45, -.45), "wall", (121, 126, 139), scale=5.6)
            fascia(half, (-.45, -.45), (0, 0), "brass", BRASS, scale=2.17)
            fascia(half, (0, 0), (h0, h1), "fret", (151, 147, 132))
            fascia(half, (c0, c1), (h0, h1), None, TILE)
            fascia(inside, (0, 0), (h0, h1), "brass", (122, 130, 139), inner=True)
            fascia(inside, (0, 0), (h0, h1), None, TILE, inner=True)
            w.face("brass", [at(t, sign*inside, h0), at(t, sign*half, h0),
                             at(u, sign*half, h1), at(u, sign*inside, h1)],
                   [(x0/2.87,0),(x0/2.87,1),(x1/2.87,1),(x1/2.87,0)],BRASS,
                   aim=UP, surface=COPPER, noedge=True)
            if not timber:
                # Raised casting tracing the arch only on the two visible sides.
                fascia(half+.034, (c0+.04, c1+.04), (c0+.43, c1+.43), "brass", BRASS)
        w.face("bronze", (at(t, -half, c0), at(t, half, c0), at(u, half, c1), at(u, -half, c1)),
               ((0, x0/3), (2, x0/3), (2, x1/3), (0, x1/3)), (72, 78, 98),
               surface=COPPER, aim=DOWN, noedge=True)
    for t, sign in ((0, -1), (1, 1)):
        toward = mul(run, sign)
        w.face("wall", (at(t, -half, floor(t)), at(t, half, floor(t)), at(t, half), at(t, -half)),
               ((0,2),(2,2),(2,0),(0,0)),
               rgb=shade(toward, TILE), aim=toward, surface=COPPER)
        if timber:
            # The ends bridge the nine-centimetre rise from dirt to wood.
            landing = [add(at(t,s),mul(toward,k)) for s,k in
                       ((-half,0),(half,0),(half,apron),(-half,apron))]
            landing[2:] = [add(p,(0,-.105,0)) for p in landing[2:]]
            w.face("fret",landing,((0,0),(1,0),(1,1),(0,1)),(153,153,134),
                   aim=UP,surface=WOOD,noedge=True)
            for j,k in ((0,3),(1,2)):
                w.face("bronze",[landing[j],landing[k],add(landing[j],(0,-.105,0))],
                       [(0,0),(1,1),(0,1)],BRASS,aim=mul(across,j*2-1))
        else:
            # Recessed grate where the visible canal enters the casting.
            def grate(start,stop,h,mat,tint,r):
                left,right = t-sign*start/length, t-sign*stop/length
                w.face(mat,[at(i,j,h) for i,j in ((left,-r),(left,r),(right,r),(right,-r))],
                       [(0,0),(1,0),(1,1),(0,1)],tint,aim=UP)
            grate(.018,.97,.074,"bronze",(52,57,63),.95)
            for k in range(5):
                grate(.208+k*.126,.284+k*.126,.093,"brass",(132,138,136),.91)
            for along in (0.,.824):
                grate(along,along+.161,.108,"brass",BRASS,1.23)
        for s in (-1, 1):
            h = lip(t)
            outer, inner = s*half, s*(half-.43)
            w.face("trim", [at(t, outer), at(t, inner), at(t, inner, h), at(t, outer, h)],
                   rgb=BRASS, surface=COPPER, aim=toward, noedge=True)
    if timber:
        for t in (4/49,17/49,32/49,45/49):
            lo,hi = t-.156/length,t+.156/length
            w.face("fret",[at(a,b,.048) for a,b in ((lo,-2.39),(lo,2.39),(hi,2.39),(hi,-2.39))],
                   [(0,0),(2,0),(2,1),(0,1)],(127,135,135),aim=UP)
            for sign in (-1, 1):
                x, y, z = at(t, sign*(half-.10))
                tall = t < .1 or t > .9
                bollard(w, (x, z), y-.04, 1.12 if tall else .77, tall=tall)
    for t in supports:
        x, y, z = at(t)
        pier(w, (x, z), y, 2.5 if not timber else 1.62)
    return at


def pier(w, p, y, scale):
    pedestal(w,p,y,scale,lip=False)


def wake(w, p, radius, *, n=24, height=32.069):
    """A broken, tapering line of foam at a solid water contact."""
    for i in range(n):
        a,b = i*tau/n,(i+1)*tau/n
        radii = [radius+.28+.075*sin(9*t+p[1])+.065*cos(13*t) for t in (a,b)]
        v = [xyz(add(p,mul((cos(t),sin(t)),r)),height)
             for r,t in ((radius-.12,a),(radius-.12,b),(radii[1],b),(radii[0],a))]
        w.face("foam",v,[(x/1.7,z/1.7) for x,y,z in v],(115,159,166),alpha=(158,158,0,0),aim=UP)


def pedestal(w, p, y, radius, base=24.9, *, spokes=0, surface=COPPER, lip=True):
    """Tapered columns with dark stone feet, a load-bearing shaft, and an
    outward sweep up to the bronze sill. Use the same profiles for collision."""
    r = radius
    tall = y>48
    n = 24 if r>5 else 16
    rot = pi/n
    if tall:
        # Narrower near the water to open a clear route to the grotto.
        width = .64 if r>=5 else .74
        a = r*width
        rows = [(base,a+.42), (31.8,a+.42,"basalt",(76,95,126)),
                (32.43,a+.49,"basalt",(110,139,142)),
                (32.87,a+.50,"seam",(115,131,143)),(33.46,a+.30,"wall",TILE),
                (33.69,a+.34,"glaze",JADE),(34.04,a+.33,"seam"),(34.54,a,"trim"),
                (36.28,a-.20,"basalt",(153,144,136)),(y-7.54,a-.26,"wall",(139,139,145)),
                (y-6.84,a+.02,"pillar",TILE),(y-6.43,a+.12,"seam"),
                (y-5.92,a+.12,"glaze",JADE),(y-5.42,a+.24,"trim"),
                (y-4.92,a+.18,"pillar"),(y-3.24,.46*a+.48*r,"basalt",(133,121,136)),
                (y-2.06,.92*r,"wall",TILE),(y-1.67,.955*r,"seam"),
                (y-1.35,.945*r,"brass"),(y-.92,.94*r,"pillar"),
                (y-.71,.97*r,"glaze",JADE),(y-.34,r,"seam"),(y,r,"fret")]
        contour = (2,6,8,9,11,14,16,19,21)
        wake(w,p,a+.43,height=32.091)
    else:
        dy = max(.08,y-33.97)
        rows = [(base,.805*r),(31.79,.805*r,"basalt",(84,103,121)),
                (32.16,.811*r,"bronze"), (32.43,.825*r,"seam"),
                (32.52+dy*.72,.76*r,"wall",TILE), (y-1.13,.86*r,"pillar"),
                (y-.85,.95*r,"trim"),(y-.69,.96*r,"glaze",JADE),
                (y-.31,r,"brass"), (y,r,"fret")]
        contour = (3,4,5,6,8)
        wake(w,p,.815*r)
    drum(w,p,rows,n=n,rot=rot,cap="plate",cap_color=(141,143,132),
         surface=surface,contour=contour,reserve=True)
    if tall:
        # Shallow fluting above the wet zone, laid out on the actual facets.
        # Small staffs and diamonds belong to the face, never project into
        # the path at the foot of a column.
        for i in range(0,n,3 if n==24 else 4):
            d = (cos(i*tau/n),sin(i*tau/n))
            tangent = (-d[1],d[0])
            def relief(x,h,depth=.026):
                height = 36.28+(y-43.82)*h
                dist = (a-.20-.06*h)*cos(pi/n)+depth
                return xyz(add(add(p,mul(d,dist)),mul(tangent,x)),height)
            width = a*sin(pi/n)*.82
            length = y-43.82
            courses = max(1,round(.97*length/(.46*width*5.33)))
            for s in (1,-1):
                w.face("brass",[relief(u*width*s,v) for u,v in
                       ((.53,.01),(.99,.01),(.99,.98),(.53,.98))],
                       ((0,0),(0,1),(courses,1),(courses,0)),shade(xyz(d,0),BRASS),aim=xyz(d,0))
            # Map the long grain up the diamond, with continuous UVs across
            # the diagonal. The glaze was previously pinched at both ends.
            runs = .58*length/(.96*width*4.)
            w.face("glaze",[relief(u*width,v,.049) for u,v in
                   ((0,.07),(.48,.32),(0,.65),(-.48,.32))],
                   [(0,.5),(runs*25/58,1),(runs,.5),(runs*25/58,0)],rgb=JADE,aim=xyz(d,0))
            w.face("fret",[relief(u*width,v,.06) for u,v in
                   ((-.28,.69),(.28,.69),(.28,.96),(-.28,.96))],
                   ((0,0),(0,1),(1,1),(1,0)),shade(xyz(d,0),BRASS),aim=xyz(d,0))
    if lip:
        compass(w,p,y,r,dial=r>5)
    for i in range(spokes):
        a = tau*i/spokes
        bollard(w,add(p,mul((cos(a),sin(a)),r-.58)),y,.87)


def observatory(w, c, y):
    """Three climbable courses around an open court. Break the colonnade on
    the approach and at the western exit so the camera can follow the climb."""
    for i, (r,h) in enumerate(((9.0,1.32),(7.22,2.72),(5.55,4.24))):
        base = y-.32 if i==0 else y+(1.3 if i==1 else 2.7)
        drum(w, c, [(base, r), (y+h-.53, r, "wall", (126,135,145)),
                    (y+h-.40, r, "teal", (116, 143, 149)),
                    (y+h-.18, r+.04, "seam"), (y+h, r-.05, "brass")],
             n=32, cap_color=(153,149,133), surface=COPPER)
        band(w, c, y+h+.024, r-.73, r-.18, "fret", (141,146,144), n=48, repeats=18-i*3)
    compass(w, c, y+4.24, 4.89, dial=True)
    for i in (0, 1, 2, 6, 7, 8, 9):
        a = tau*i/10
        p = add(c, (cos(a)*9.96, sin(a)*9.96))
        drum(w, p, [(y-.31, 1.11), (y+.49, 1.2, "brass"), (y+1.59, 1.01, "wall"),
                    (y+1.84, .89, "teal", JADE), (y+2.15, .87, "trim"),
                    (y+6.12,.70,"pillar",TILE), (y+6.37,.79,"brass"),
                    (y+6.60,.79,"teal",JADE),(y+6.94,.68,"trim"),
                    (y+11.84,.62,"pillar",TILE),(y+13.83,.79,"wall",TILE),
                    (y+14.37,.92,"seam"),(y+14.58,1.05,"teal",JADE),
                    (y+15.12,1.22,"pillar",TILE),(y+15.64,1.31,"trim")],
             n=12, surface=COPPER, reserve=True, noedge=True,contour=(1,4,6,9,10,13))
        w.shadow(xyz(p,y), (2.55, 5.25), .48, .78)
    # The roof clears a full double jump AND the eye of the follow camera
    # on the westward exit. The spokes end in a solid bearing above the cell.
    cen = xyz(c,y+16.08)
    ring(w, cen, (1,0,0), (0,0,1), 9.96, 2.63, 1.23, "wall", 60)
    ring(w, add(cen,(0,.80,0)), (1,0,0), (0,0,1), 9.96, 1.95, .46, "seam", 60)
    ring(w, add(cen,(0,-.72,0)), (1,0,0), (0,0,1), 9.96, 2.1, .24, "trim", 60)
    for i in range(8):
        a = tau*i/8+pi/8
        d = (cos(a),0,sin(a))
        def spoke(r,h=0):
            return add(cen,(r*d[0],h,r*d[2]))
        beam(w,spoke(1.32),spoke(9.16),.27,"wall",TILE,n=8,end=.48)
        beam(w,spoke(1.41,-.19),spoke(8.81,-.4),.11,"glaze",JADE,n=6)
        beam(w,spoke(6.46),spoke(6.82),.48,"trim",BRASS,n=8,closed=True)
    h = cen[1]
    drum(w,c,[(h-1.60,.54),(h-1.19,.91,"teal",JADE),(h-.67,1.74,"seam"),
              (h-.51,1.87,"glaze",JADE),(h+.55,1.87,"pillar"),
              (h+.76,1.74,"seam"),(h+1.14,1.23,"wall",TILE)],n=16,bottom=True)
    # The eclipsed sun sits high enough to read as the destination from the
    # other bank. The open structure leaves sky in the middle of the shot.
    axis = norm((.69, 0, .73))
    pivot = add(cen, (0, 8.64, 0))
    ring(w, pivot, axis, UP, 7.37, 1.08, 1.03, "pillar", 48)
    ring(w, pivot, axis, UP, 6.67, .22, .51, "trim", 48)
    # The twelve teeth and the three longer solar rays can be read from
    # the landing across the lake. Leave the aperture around the spindle open.
    for i in range(12):
        a = tau*i/12
        d = add(mul(axis,cos(a)),mul(UP,sin(a)))
        def point(r):
            return add(pivot,mul(d,r))
        beam(w,point(6.42),point(8.06),.51,"trim",BRASS,n=8,end=.73,closed=True)
        if i!=9:
            beam(w,point(8.),point(8.44),.59,"glaze",JADE,n=8,end=.48,closed=True)
            beam(w,point(8.40),point(10.76 if i%3==0 else 9.38),
                 .49,"seam",BRASS,n=6,end=.064,closed=True)
    ring(w, pivot, norm((.91,.4,-.08)), norm((-.27,.78,.57)), 5.81, .73, .78, "seam", 40)
    beam(w, add(pivot,(0,-6.66,0)), add(pivot,(0,6.66,0)), .32, "trim", BRASS, n=8)
    o = pivot[1]
    drum(w, c, [(o-3.72,.23), (o-2.18,1.11,"pillar"), (o-.36,2.22,"teal",JADE),
                (o+.12,2.31,"seam"), (o+2.,1.13,"teal",JADE), (o+3.61,.26,"pillar")],
         n=8, bottom=True)


def cascade(w, center, y, heading, width, reach, drop_to=32.):
    """An inlet grille, a curved lip, separate curtains of falling water
    and turbulent foam. UV distance runs continuously around the lip."""
    d = norm(heading)
    side = (-d[1], d[0])
    def where(depth, offset, h):
        return xyz(add(add(center,mul(side,offset)),mul(d,depth)),h)

    # The last slab is below the rim. A short sluice connects it to the
    # walking surface. Copper plates seal the edges beside the water.
    for i in range(3):
        u,v = i/3,(i+1)/3
        for j in range(4):
            a,b = j*.5-1,j*.5-.5
            corners = ((u,a),(u,b),(v,b),(v,a))
            pts = [where((f-1)*2.67,s*width*(.39+.11*f),y+.148*(1-f**3)) for f,s in corners]
            w.face("canal",pts,[(s,f*.81) for f,s in corners],(118,149,138),aim=UP)
    for i in range(9):
        across = (i-4)*width*.091
        w.face("valve",[where(f,s*width*.04+across,y+.175) for f,s in
                        ((-2.76,-1),(-2.76,1),(-2.28,1),(-2.28,-1))],
               rgb=BRASS,aim=UP)

    def point(t, s, extra=0):
        # The outside streams flare and separate. The inner water falls in
        # deep grooves, with highlights crossing the grooves at another speed.
        # Scale with channel width so neighbouring streams never fold back
        # across one another, even at the bottom of the narrow western fall.
        shift = min(1.,.12*width)*(.14*sin(s*10.4+t*2.1)+.065*sin(s*32+t*4.6))
        rake = 1.+.103*sin(11.3*s+width)+.056*sin(19.*s)+.09*s
        across = s*width*(.50+.089*t) + shift*t
        travel = reach*t*(2-t)*rake + extra
        h = y-(y-drop_to+.24)*t*t - .11*t*cos(s*10)
        return where(travel,across,h)

    def coords(t, s, height, scale):
        return ((s+1.)*width*.23,(y-height+1.83*t)*scale)

    tracks = 22
    for i in range(12):
        t,u = i/12,(i+1)/12
        for j in range(tracks):
            a,b = 2*j/tracks-1,2*(j+1)/tracks-1
            corners = [(u,a),(u,b),(t,b),(t,a)]
            pp = [point(*c) for c in corners]
            direction = xyz(d,.22)
            tex = [coords(f,s,p[1],.13) for (f,s),p in zip(corners,pp)]
            vals = [clamp(.36+.23*cos(s*17+width)+.11*sin(s*39.+f*3)+abs(s)**6+.65*f**4)
                    for f,s in corners]
            colors = [mix((64,105,127),(193,163,151),v) for v in vals]
            w.face("spill",pp,tex,colors,aim=direction)
            if j%5 in (0,2,3) or j==tracks-1:
                facing = [point(f,s,.035+.14*f+f*.1*cos(s*17.2+width)) for f,s in corners]
                w.face("spray",facing,[coords(f,s,p[1],.215) for (f,s),p in zip(corners,pp)],
                       (134,155,162),alpha=[119+105*r for r in vals],aim=direction)
    for j in range(19):
        s = (j-9)/9.1
        drift = (.35+.24*sin(j*7.5))
        # Sample a narrow slice of the lace along each thread. Squeezing
        # half the tile into a few centimetres blurred the spray at distance.
        stripe = (j*.613)%1.
        for i in range(8):
            corners = [(t/8,a) for a,t in ((-1,i+1),(1,i+1),(1,i),(-1,i))]
            pp = [point(f,s*(1+.15*f)+a*(.013+.012*f),drift*f+.055) for f,a in corners]
            w.face("spray",pp,[(stripe+a*.033,(f*f*3.4+.37*j)) for f,a in corners],
                   (165,161,152),alpha=216,aim=xyz(d,.23))

    landing = add(center,mul(d,reach))
    for i in range(3):
        n = 36
        prev = None
        for index,size in enumerate((.09,.36,.65,1.)):
            rim = []
            for j in range(n):
                a = tau*j/n
                r = size*(1+i*.22)*(1+.038*sin(7*a)+.073*sin(11*a+i))
                p = add(add(landing,mul(side,r*cos(a)*width*.89)),mul(d,r*sin(a)*2.15))
                wave = (.52+.19*i+.19*cos(8*a+i))*(1-size)
                rim.append(xyz(p,drop_to+.053+.057*i+wave))
            if prev:
                for j in range(n):
                    k = (j+1)%n
                    pp = (prev[j],prev[k],rim[k],rim[j])
                    alpha = (220,220,241,241) if index==1 else ((241,241,172,172) if index==2 else (172,172,0,0))
                    scale = 2.2+.72*i
                    w.face("foam",pp,[(x/scale,z/scale) for x,h,z in pp],(125,153,159),alpha=alpha,aim=UP)
            prev = rim
    return xyz(landing,drop_to+.22)
