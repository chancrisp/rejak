"""Sandstone shelves, sunlit turf, shoreline, pine and autumn canopy meshes."""
from math import atan2, ceil, cos, exp, floor, hypot, pi, sin, sqrt, tau
from random import Random

from masonry import beam, flat_poly, shade, sides
from mesh import (SAND, GRASS, STONE, UP, add, circle, clamp, cross, crossing_faces,
                  dot, mix, mul, norm, normal, pairs, sub, triangle_positions, xyz)

LAKE = 32.
BED_Y = 25.


def line_dist(p, a, b):
    v, d = sub(b, a), sub(p, a)
    u = clamp(dot(d, v) / max(1e-8, dot(v, v)))
    return hypot(*sub(p, mix(a, b, u)))


def winding(polygon):
    return sum(a[0]*b[1]-a[1]*b[0] for a, b in pairs(polygon))


def rounded(points, cut=.18, step=2.3):
    if winding(points)<0:
        points = points[::-1]
    points = [p for a, b in pairs(points) for p in (mix(a, b, cut), mix(a, b, 1-cut))]
    out = []
    for a, b in pairs(points):
        count = max(1, ceil(hypot(*sub(a, b))/step))
        out += [mix(a, b, i/count) for i in range(count)]
    return out


class Shelf:
    """A star-shaped level terrace with shared grass, lip and cliff boundaries.

    The inner pad remains flat. The final metre rounds over, or becomes a
    swimmable beach when beach=True. Playable ledges and landings share their
    actual outer contour with collision all the way to the lake bed.
    """
    def __init__(self, w, name, c, y, outline, *, beach=False, stone=False, cut=.18, seed=1):
        self.w, self.name, self.c, self.y = w, name, c, y
        self.beach, self.stone = beach, stone
        self.rng = Random(seed)
        self.boundary = rounded(outline, cut, 1.85 if beach else 2.12)
        xs,zs = zip(*self.boundary)
        # Carry the same paint down the submerged slope, including the shared
        # saddle. The dry and wet halves meet on the same texels and colours.
        pad = 6.25 if beach else 1.
        self.mapping = (min(xs)-pad,min(zs)-pad,max(max(xs)-min(xs),max(zs)-min(zs))+2*pad)
        self.waterline = []
        self.roads = []
        self.radius = max(hypot(*sub(p, c)) for p in self.boundary)
        self.pad = .828 if beach else .89
        self.edge_y = LAKE+.27 if beach else y-.18
        self.shade = []
        w.shores.append(self)
        for a, b in pairs(self.boundary):
            ca, cb = sub(a, c), sub(b, c)
            if ca[0]*cb[1]-ca[1]*cb[0] <= 0:
                raise ValueError(f"{name} folds at {a} to {b}")

    @property
    def ground_map(self):
        if self.roads or self.beach:
            return "turf-"+self.name
        return "rock" if self.stone else "meadow"

    def ground_uv(self, points):
        if self.roads or self.beach:
            x0,z0,span = self.mapping
            return [((x-x0)/span,(z-z0)/span) for x,y,z in points]
        return [(x*.162+z*.043, x*.043-z*.162) for x,y,z in points]

    def contains(self, p, margin=0.):
        x, z = p
        inside = False
        for a, b in pairs(self.boundary):
            if (a[1]>z) != (b[1]>z) and x < a[0]+(b[0]-a[0])*(z-a[1])/(b[1]-a[1]):
                inside = not inside
        if not inside:
            return False
        return margin <= 0. or self.clearance(p) >= margin

    def clearance(self, p):
        return min(line_dist(p, a, b) for a, b in pairs(self.boundary))

    def road(self, line, width=2.2):
        self.roads += [(a, b, width) for a, b in zip(line, line[1:])]
        self.w.paths.append((self.y, line, width))

    def height(self, pos):
        u, v = sub(pos, self.c)
        for a, b in pairs(self.boundary):
            x, z = sub(a, self.c)
            j, k = sub(b, self.c)
            det = x*k-j*z
            t1, t2 = (k*u-j*v)/det, (x*v-z*u)/det
            if min(t1, t2)>=-1e-6:
                return self.slope(min(1., t1+t2))
        raise ValueError(pos)

    def slope(self, t):
        return self.y+clamp((t-self.pad)/(1-self.pad))*(self.edge_y-self.y)

    def color(self, p, t):
        x, h, z = p
        warmth = .5+.21*sin(x*.42+z*.26)+.17*cos(x*.68-z*.21)+.12*sin(x*1.73+z*.94)
        strength = 1.+.06*sin(x*.23-z*.53)+.08*cos(x*.59+z*.29)
        dist = min((line_dist((x,z), a, b)/size for a, b, size in self.roads), default=5.)
        road = clamp(1.25-dist)
        # Lighter, worn grass along the line of travel. Cool ambient shadows
        # under crowns and at feet are baked into the vertex palette.
        color = mix((83, 108, 142), (152, 150, 116), warmth)
        if self.stone:
            color = mix((106, 105, 115), (154, 148, 132), warmth)
        color = mix(color, (173, 161, 143), .68*road)
        if self.beach:
            color = mix(color, (159, 149, 116), clamp((t-self.pad)/(1-self.pad)))
        occ = 1.
        for sx, sz, rx, rz, c, s, density in self.shade:
            dx, dz = x-sx, z-sz
            if abs(dx)>rx+rz or abs(dz)>rx+rz:
                continue
            r2 = ((dx*c+dz*s)/rx)**2+((dz*c-dx*s)/rz)**2
            occ *= 1-density*max(0, 1-r2)**1.35
        occ = max(.36, occ)
        if self.roads or self.beach:
            occ = .58+.42*occ
        return mul(color, strength*occ)

    def build(self):
        w, rng, c, h = self.w, self.rng, self.c, self.y
        for (x, y, z), (rx, rz), op, a in w.shadows:
            if h-1.6 <= y <= h+2.5 and hypot(x-c[0], z-c[1])<self.radius+rx+rz:
                self.shade.append((x,z,rx,rz,cos(a),sin(a),op))
        steps = max(3, ceil(self.pad*self.radius/1.06))
        row, colors = [], []
        kind = STONE if self.stone else GRASS
        tex = self.ground_map
        mid = xyz(c, h)
        center_color = self.color(mid, 0)
        ring = self.boundary
        for f in [i/steps*self.pad for i in range(1, steps+1)] + [1.]:
            next_row = [xyz(mix(c, v, f), self.slope(f)) for v in ring]
            next_colors = [self.color(p, f) for p in next_row]
            for i in range(len(ring)):
                j = (i+1)%len(ring)
                if not row:
                    p = [mid, next_row[i], next_row[j]]
                    col = (center_color, next_colors[i], next_colors[j])
                else:
                    p = (row[i], row[j], next_row[j], next_row[i])
                    col = (colors[i], colors[j], next_colors[j], next_colors[i])
                w.face(tex, p, self.ground_uv(p), col, aim=UP, surface=kind if f==1 else None)
                if f==self.pad:
                    w.face(None, [mid, next_row[i], next_row[j]], surface=kind, aim=UP)
            row, colors = next_row, next_colors
        if self.beach:
            self.foreshore(row,colors)
        else:
            self.fringe(row)
            self.cliff(row)
        for a, b, width in self.roads:
            self.trail(a, b, width)

    def trail(self, a, b, width):
        """Irregular amber paths. Old stones poke through in short, broken
        runs where a boot would land. Preserve the grass at exposed edges."""
        w, rng = self.w, self.rng
        length = hypot(*sub(b,a))
        d = norm(sub(b,a))
        r = (-d[1],d[0])
        n = max(2,ceil(length/1.18))
        for i in range(1,n):
            t = i/n
            p = mix(a,b,t)
            if rng.random()<.24:
                continue
            # A chipped sandstone surface lies flush with the collision plane.
            for j in range(rng.choice((1,1,2,2,3))):
                offset = (-.18 if j==0 else (.66 if j==1 else -.88))
                center = add(p,mul(r,(offset+rng.uniform(-.13,.12))*width*.84))
                center = add(center,mul(d,rng.uniform(-.11,.11)))
                sizes = (.64,.38,.22)
                ru = sizes[j]*rng.uniform(.74,1.24)
                rv = sizes[j]*rng.uniform(.42,.72)
                if (not self.contains(center,ru+.26) or w.near_deck(center,self.y,1.47*ru) or
                    any(hypot(center[0]-x,center[1]-z)<radius+ru and y-.2<=self.y<=y+h+.25
                        for key,(x,y,z),radius,h in w.reserved)):
                    continue
                poly = []
                skew = rng.uniform(-.35,.35)
                for u,v in ((-1,-.44),(-.78,-.85),(.68,-1.),(1,-.43),
                            (.97,.58),(.69,.88),(-.50,1.),(-.94,.64)):
                    q = add(add(center,mul(r,ru*u*rng.uniform(.86,1.10))),mul(d,(v+u*skew)*rv))
                    poly.append(q)
                if not all(self.contains(q) and self.height(q)>self.y-.015 for q in poly):
                    continue
                value = rng.uniform(.73,1.02)
                tint = self.color(xyz(center,self.y),0)
                # Embed each stone in the path. A narrow bevel catches the
                # afternoon light and seals the edge at grazing angles.
                base = [xyz(v,self.y-.017) for v in poly]
                points = [xyz(mix(center,v,.89),self.y+.06+.012*(i%2)) for i,v in enumerate(poly)]
                flat_poly(w,points,"flagstone",mul(tint,value),scale=3.9)
                for k,(a,b) in enumerate(pairs(base)):
                    j=(k+1)%len(base)
                    out = norm(sub(mix(a,b,.5),xyz(center,self.y-.017)))
                    lit = shade(norm(add(out,UP)),tint,value)
                    w.face("flagstone",(a,b,points[j],points[k]),
                           [(x/4.1,-z/4.1) for x,y,z in (a,b,points[j],points[k])],
                           (mul(lit,.42),mul(lit,.42),lit,lit),aim=out)

    def fringe(self, row):
        """Turf folds over the stone lip. Runners taper away from their roots
        instead of hanging over the cliff in rectangular sheets."""
        w,rng = self.w,self.rng

        def at_masonry(point, radius):
            if w.near_deck(point,self.y,radius):
                return True
            return any(kind=="drum" and y<self.y+.08 and y+h>self.y-3.4
                       and hypot(point[0]-x,point[1]-z)<r+radius
                       for kind,(x,y,z),r,h in w.solids)

        for a,b in pairs(row):
            vx,vz = b[0]-a[0],b[2]-a[2]
            face = norm((vz,0.,-vx))
            tangent = norm((vx,0.,vz))
            h = rng.uniform(.75,1.40)
            lower = add(mul(face,.082),(0,-h,0))
            upper = add(mul(face,.027),(0,.036,0))
            width = hypot(vx,vz)/3.15
            tint = shade(face,(129,148,131))
            if not at_masonry(mix(a,b,.5)[::2],hypot(vx,vz)*.5+.12):
                w.face("rim",(add(a,lower),add(b,lower),add(b,upper),add(a,upper)),
                       ((0,.92),(width,.92),(width,.047),(0,.047)),tint,aim=face)
            if rng.random()>.34:
                continue
            count = rng.randint(2,4)
            for j in range(count):
                root = mix(a,b,(j+.5)/count)
                depth = .006*sin(1.67*root[0]+3.6*root[2])+.024*j
                root = add(root,mul(face,.10+depth))
                thickness = rng.uniform(.21,.45)
                length = rng.uniform(.86,3.05)
                curl = rng.uniform(-.33,.33)
                # Reject the whole runner, including its folded leaves. Keep
                # the random sequence that shapes the rock beneath it intact.
                if at_masonry(root[::2],abs(curl)+thickness*1.3+.38):
                    continue
                old = None
                for t,r in ((0,1.),(.38,.87),(.70,.46),(1.,.045)):
                    p = add(root,(0,.018-length*t,0))
                    stem = add(add(p,mul(tangent,curl*sin(t*4))),mul(face,(.14+depth)*t))
                    new = (sub(stem,mul(tangent,r*thickness)),add(stem,mul(tangent,r*thickness)))
                    if old:
                        # Follow the taper in texture space too. Squeezing the
                        # whole sheet onto the tip turns it into a dark streak.
                        prev_u, next_u = .468*prev_r, .468*r
                        v0,v1 = .97-.915*s,.97-.915*t
                        uv = ((.5-prev_u,v0),(.5+prev_u,v0),(.5+next_u,v1),(.5-next_u,v1))
                        w.face("ivy",(*old,new[1],new[0]),uv,
                               rgb=(tint,tint,mul(tint,.81),mul(tint,.81)),aim=face)
                    old,s,prev_r = new,t,r
                    if .2<t<.9:
                        # Small folded leaves break the long silhouette.
                        for sign in (-1,1):
                            tip = add(add(stem,mul(tangent,thickness*1.29*sign)),add(mul(face,.13),(0,-.31,0)))
                            hinge = mix(stem,tip,.49)
                            leaf = (.0,.112,.0)
                            w.face("meadow",(stem,add(hinge,leaf),tip,sub(hinge,leaf)),
                                   rgb=(tint,mul(tint,1.12),tint,mul(tint,.81)),aim=face)

    def foreshore(self, row, colors):
        """Ease swimmers onto the sand before they switch to the wading gait.

        The two west beaches meet on a submerged saddle. Both sides share
        exactly the same vertices, with no internal wall down the middle.
        """
        w, ring = self.w, self.boundary
        depth_limit = 2.27
        outer = [xyz(add(p,mul(norm(sub(p,self.c)),5.85)),LAKE-depth_limit) for p in ring]
        join = set()
        if self.name in ("garden","falls"):
            saddle = [(-33.5,depth_limit),(-31.4,1.84),(-29.45,1.46),(-27.9,1.14),
                      (-26.42,.96),(-24.9,.88),(-23.23,.91),(-21.56,1.06),
                      (-19.75,1.35),(-17.64,1.89),(-15.38,depth_limit)]
            nearest = sorted(range(len(ring)), key=lambda i: abs(ring[i][0]+24.45))[:len(saddle)]
            for i,(z,depth) in zip(sorted(nearest,key=lambda i:ring[i][1]),saddle):
                outer[i] = (-24.45,LAKE-depth,z)
                join.add(i)
        for i in range(len(row)):
            j = (i+1)%len(row)
            points = (row[i],row[j],outer[j],outer[i])
            if min(normal(*points[:3])[1], normal(row[i],outer[j],outer[i])[1]) < cos(pi/6):
                raise ValueError(f"{self.name} beach folds or slopes over 30 degrees at {ring[i]}")
            w.face(self.ground_map,points,self.ground_uv(points),
                   (colors[i],colors[j],(47,97,138),(47,97,138)),aim=UP,surface=SAND)
            # Use the actual intersection of this slope and the lake. A fixed
            # fraction along the bank would leave foam high on the sandbar.
            surf = []
            crossing = (self.edge_y-LAKE)/(self.edge_y-outer[i][1])
            self.waterline.append(mix(ring[i],outer[i][::2],crossing))
            for k, offset in ((i,-.08),(j,-.08),(j,.66),(i,.66)):
                u = (self.edge_y-LAKE)/(self.edge_y-outer[k][1])
                x,y,z = mix(row[k],outer[k],u+offset/hypot(*sub(ring[k],outer[k][::2])))
                surf.append((x,LAKE+.046,z))
            w.face("foam",surf,[(x/2.3,z/2.3) for x,y,z in surf],rgb=(111,151,143),
                   alpha=(149,149,0,0),aim=UP)
            if i in join and j in join:
                continue
            a,b = outer[i],outer[j]
            face = norm((b[2]-a[2],0,a[0]-b[0]))
            wall = [xyz(p[::2],BED_Y-.5) for p in (a,b)] + [b,a]
            w.face("basalt",wall,rgb=(48,73,94),aim=face,surface=STONE,noedge=True)

    def cliff(self, row):
        w, rng = self.w, self.rng
        ring = self.boundary
        # The offset is radial. Even spurs remain closed at every layer.
        u = [0.]
        for a, b in pairs(ring):
            u.append(u[-1]+hypot(*sub(b,a))/8.8)
        u = [v*round(u[-1])/u[-1] for v in u]
        rings = [(row, .70)]
        for drop, shift, lighting in ((.60,-.08,.71), (1.30,-.19,.88),
                                       ((self.y-LAKE)*.34,-.25,1.1), ((self.y-LAKE)*.52,-.68,.82),
                                       ((self.y-LAKE)*.69,-.42,.99), ((self.y-LAKE)*.84,-.25,.82),
                                       (self.y-LAKE-.48,.04,.73), (self.y-LAKE+.24,.11,.57)):
            if drop < .43 or self.y-drop >= min(p[1] for p in rings[-1][0])-.16:
                continue
            pts = []
            for p in ring:
                r = norm(sub(p, self.c))
                offset = shift + rng.uniform(-.13,.13)*min(3,drop)
                offset += min(1.,drop*.28)*.48*sin(.58*p[0]+.41*p[1])
                drift = .63*sin(.34*p[0]-.23*p[1])+.18*cos(.66*p[0]+.31*p[1])
                lift = drift*clamp((drop-1.1)/1.9)*clamp((self.y-drop-LAKE-.6)/1.8)
                pts.append(xyz(add(p, mul(r, offset)), self.y-drop+lift+rng.uniform(-.10, .10)))
            rings.append((pts, lighting))
        rings.append(([xyz(p, BED_Y-.5) for p in ring], .40))
        # Shade each shared corner once. Independent light per panel made
        # vertical rectangles show up on the cliff, even with seamless UVs.
        def shading(points, strength, roughness):
            result = []
            for i,p in enumerate(points):
                dx,_,dz = sub(points[(i+1)%len(ring)], points[i-1])
                light = rng.uniform(.94,1.05) if roughness else 1.
                color = shade(norm((dz,0.,-dx)), (131,139,153), light)
                wet = clamp((LAKE+3.-p[1])/3.6)
                result.append(mul(mix(color,(75,95,145),wet*.86),strength))
            return result

        top = shading(*rings[0],False)
        for (upper, _), (lower, low) in zip(rings, rings[1:]):
            base = shading(lower,low,True)
            for i in range(len(ring)):
                j = (i+1)%len(ring)
                a, b, c, d = lower[i], lower[j], upper[j], upper[i]
                f = norm((b[2]-a[2], 0, a[0]-b[0]))
                w.face("strata", (a, b, c, d), [(x, -p[1]/5.1) for x, p in zip((u[i],u[i+1],u[i+1],u[i]),(a,b,c,d))],
                       (base[i],base[j],top[j],top[i]),aim=f,surface=STONE)
            top = base
        # Share both edges around the entire shore. Offsetting each face
        # independently left a dark overlap at almost every change of angle.
        wash = []
        h = LAKE+.056
        for i,p in enumerate(ring):
            points = [row[i] for row,_ in rings]
            a,b = next((a,b) for a,b in zip(points,points[1:]) if b[1] <= h < a[1])
            center = mix(a,b,(h-a[1])/(b[1]-a[1]))
            axis = xyz(norm(sub(p,self.c)),0.)
            wash.append((sub(center,mul(axis,.08)),add(center,mul(axis,.49))))
        for (a,d),(b,c) in pairs(wash):
            face = (a,b,c,d)
            w.face("foam",face,[(x/1.8,z/1.8) for x,y,z in face],
                   rgb=(112,139,144),alpha=(144,144,0,0),aim=UP)


def stem(w, p, key, height, width, angle, tint, *, hanging=False, lean=(0, 0)):
    edge = mul((cos(angle), 0, sin(angle)), width*.5)
    top = add(p, (lean[0], -height if hanging else height, lean[1]))
    lo, hi = (.62, 1.05) if not hanging else (1., .68)
    # Stay inside the cutout. With wrapping enabled a single edge texel can
    # otherwise put a sliver of the flower head at the base of the card.
    w.face(key, (sub(p, edge), add(p, edge), add(top, edge), sub(top, edge)),
           ((.026,.96),(.974,.96),(.974,.024),(.026,.024)),
           rgb=(mul(tint, lo), mul(tint, lo), mul(tint, hi), mul(tint, hi)))


def flowers(w, land, p, r, seed, count=9):
    rng = Random(seed)
    placed = 0
    for i in range(count*3):
        a, d = rng.uniform(0, tau), r*sqrt(rng.random())
        point = add(p, mul((cos(a),sin(a)), d))
        if not land.contains(point, .45):
            continue
        at = xyz(point, land.height(point)-.093)
        size = rng.uniform(.43, .98)
        key = rng.choice(["bluebell","trumpet","lily"]) if i%3==0 else rng.choice(["wheat","fern","fern","lily"])
        if key in {"bluebell", "trumpet"}:
            size *= 1.34
        edge = size*.62+.09
        if w.near_deck(point, land.y, edge+.16):
            continue
        if any(hypot(point[0]-x,point[1]-z)<radius+edge and y-size<=land.y<=y+h+.45
               for name,(x,y,z),radius,h in w.reserved):
            continue
        if any(line_dist(point,start,end)<width*.68+edge*.64 for start,end,width in land.roads):
            continue
        tint = mul((127, 147, 148), rng.uniform(.83, 1.11))
        for off in (0, pi/2):
            stem(w, at, key, size, size*rng.uniform(.70, 1.14), a+off, tint,
                 lean=(.08*cos(a),.08*sin(a)))
        placed += 1
        if placed>=count:
            break
    if placed:
        w.shadow(xyz(p, land.height(p)), (r*1.35, r*1.25), .19)


def canopy(w, p, height, drift, pine, yaw):
    """Deflect the follow camera around the leafy mass above a trunk.
    The noentity flag allows movement, attacks and shadow rays underneath.
    """
    x,y,z = p
    profile = ((.25,.23,.4),(.42,.285,.47),(.84,.125,1.),(1.05,.025,1.)) if pine else (
        (.49,.25,.74),(.68,.405,.96),(.88,.365,1.),(1.07,.16,1.))
    previous = None
    for f,r,bend in profile:
        center = add((x,z),mul(drift,bend))
        mid = xyz(center,y+f*height)
        row = [xyz(pt,mid[1]) for pt in circle(center,height*r,8,yaw)]
        for i,(a,b) in enumerate(pairs(row)):
            if previous:
                j = (i+1)%len(row)
                w.face(None,(previous[i],previous[j],b,a),aim=(b[2]-a[2],0,a[0]-b[0]),
                       surface=STONE,noedge=True,camera_only=True)
            if previous is None or f==profile[-1][0]:
                w.face(None,(mid,a,b),aim=UP if previous else (0,-1,0),
                       surface=STONE,noedge=True,camera_only=True)
        previous = row


def tree(w, p, height, key, seed, *, distant=False, root_limit=float("inf")):
    """Hand-placed trees. Give the crown a solid silhouette at shoulder camera
    height as well as from the upper span. Only trunks need blocking volumes."""
    rng = Random(seed)
    x, y, z = p
    yaw = rng.uniform(0, tau)
    pine = key=="spruce"
    r = height*(.044 if pine else .056)
    dx, dz = (height*(.034 if pine else .087)*f(yaw) for f in (cos, sin))
    last = None
    n = 5 if distant else 8
    root = -.25 if distant else -.045
    for h, radius, tilt in ((root,1.4,0),(.095,1.,.04),(.35,.76,.28),(.63,.5,.96),(.92,.15,1.)):
        c = (x+dx*tilt, z+dz*tilt)
        ring = [xyz(v, y+height*h) for v in circle(c, r*radius, n, yaw)]
        if last:
            sides(w, last, ring, "bark" if pine else "cedar", (113, 123, 142),
                  repeat=2, surface=None if distant else STONE, noedge=True, darken=.83)
        last = ring
    if not distant:
        canopy(w,p,height,(dx,dz),pine,yaw)
        w.solid("trunk", p, 1.42*r, height)
        w.shadow(add(p, (height*.14, 0, -height*.115)), (height*.41, height*.26), .64, -.7)
        w.shadow(p, (r*3.4, r*3.4), .57)
        roots = Random(seed*147)
        for j in range(5):
            a = j*tau/5+yaw
            length = min(root_limit,r*roots.uniform(1.8,2.7))
            tip = (x+length*cos(a),y-.12,z+length*sin(a))
            elbow = (x+r*1.39*cos(a),y+.115,z+r*1.39*sin(a))
            root = (x,y+r*1.20,z)
            axis = norm(sub(tip,root))
            beam(w,root,elbow,r*.46,"bark",(97,116,119),n=5,end=r*.31,axis=axis)
            beam(w,elbow,tip,r*.31,"bark",(105,115,127),n=5,end=r*.08,axis=axis)
    if pine:
        layers = 5 if distant else 7
        for j in range(layers):
            u = j/(layers-1)
            size = height*(.271-.215*u)*rng.uniform(.94,1.06)
            h = .395+u*.571
            cy = y + height*h
            cx, cz = x+dx*clamp(.34+1.2*u), z+dz*clamp(.34+1.2*u)
            count = 5 if distant else 7
            for i in range(count):
                a = yaw + i*tau/count + j*2.18
                length = size*rng.uniform(.88,1.18)
                side = mul((-sin(a), 0, cos(a)), length*.68)
                root = (cx, cy+size*.34, cz)
                edge = add(root, (cos(a)*length, -length*rng.uniform(.6,1.03), sin(a)*length))
                dark = mul((76, 100, 116), 1+u*.32)
                pale = mul((133, 161, 145), rng.uniform(.92,1.16))
                if distant:
                    pale = mul((116,131,184),.86+.23*u)
                    dark = (81,91,141)
                w.face("spruce", (sub(edge, side), add(edge, side),
                                  add(root, mul(side, .49)), sub(root, mul(side, .49))),
                       ((0, 1), (1, 1), (1, 0), (0, 0)), (pale, pale, dark, dark), aim=UP)
                if not distant and j<=3 and i%2==0:
                    anchor = mix(root, edge, .35)
                    beam(w, (cx, cy-size*.17, cz), mix(anchor,edge,.54),
                         r*.15, "bark", (92, 102, 97), n=4, end=r*.055)
        for f in (0,pi*.5):
            p0 = (x+dx, y+height*.874, z+dz)
            delta = mul((cos(yaw+f),0,sin(yaw+f)),height*.068)
            w.face("spruce",(add(p0,delta),sub(p0,delta),add(p0,(0,height*.144,0))),
                   ((.04,.84),(.96,.84),(.48,.17)),
                   (107,126,149) if distant else (146,159,128))
    else:
        clusters = 4 if distant else 8
        for j in range(clusters):
            a = yaw+j*2.40
            length = height*rng.uniform(.17, .32)*(1-j/clusters*.65)
            h = .43+.33*j/clusters
            bend = min(.99,.28+.68*(h-.35)/.28)
            start = (x+dx*bend, y+height*h, z+dz*bend)
            crown = (x+dx+cos(a)*length, y+height*(.65+.27*j/clusters), z+dz+sin(a)*length)
            elbow = add(mix(start, crown, .57), (0, -height*.064, 0))
            if not distant:
                beam(w, start, elbow, r*.47, "cedar", (119, 125, 137), n=5, end=r*.25)
                beam(w, elbow, crown, r*.28, "cedar", (125, 129, 132), n=4, end=r*.09)
            size = height*rng.uniform(.174,.235)
            for k in range(3 if distant else 6):
                b = k*2.40+a
                d = (cos(b),0,sin(b))
                s = mul((-sin(b),0,cos(b)), size*.89)
                tip = add(add(crown,mul(d,-size*.28)), (0,size*(.59 if k%2 else .73),0))
                base = add(add(crown,mul(d,size*.68)), (0,-size*.56,0))
                bright = mul((142, 142, 148), rng.uniform(.94,1.10))
                w.face(key, (sub(base, s), add(base, s), add(tip, s), sub(tip, s)),
                       rgb=((77, 71, 92), (86, 84, 102), bright, bright), aim=UP)


def boulder(w, p, size, seed, *, block=True, tint=(122, 135, 160)):
    rng = Random(seed)
    x, h, z = p
    rx, sy, rz = size
    yaw = rng.uniform(0,tau)
    n = 6+seed%3
    bank = h < LAKE
    # The large slabs dip in a single direction. Alternating peaks at the
    # top of a tall rock produce a sharp, crown-shaped silhouette.
    dip = rng.uniform(-.15,.18)
    tilt = rng.uniform(-.14,.16)
    weights = [rng.uniform(.83,1.12) for _ in range(n)]
    last = None
    shoulder = rng.uniform(.51,.87)
    for frac, scale in [(-.5,.91), (.24,1.), (shoulder,.91 if bank else .8),
                        (1.,rng.uniform(.43,.72) if bank else rng.uniform(.28,.57))]:
        level = []
        for i, wt in enumerate(weights):
            a = tau*i/n+yaw
            r = scale*wt
            tilt_y = r*(dip*cos(a)+tilt*sin(a))
            level.append((x+cos(a)*r*rx+.10*frac*rx,
                          h+sy*(frac+tilt_y), z+sin(a)*r*rz))
        if last:
            for i in range(n):
                j = (i+1)%n
                a, b, c, d = last[i], last[j], level[j], level[i]
                out = norm((b[2]-a[2], 0, a[0]-b[0]))
                nrm = normal(a,d,c)
                tint0 = shade(nrm, tint, .66 if frac<.6 else .94)
                tint1 = shade(nrm, tint, .91 if frac<.6 else 1.)
                # Use the dominant axis even on shoulders. Using height alone
                # made the shallow, almost horizontal facets smear vertically.
                if abs(nrm[1])>.62:
                    uv = [(x/3.45,z/3.45) for x,y,z in (a,b,c,d)]
                else:
                    uv = [((x if abs(nrm[2])>abs(nrm[0]) else z)/4.8,-y/3.45)
                          for x,y,z in (a,b,c,d)]
                w.face("shale" if bank else "strata",(a,b,c,d),uv,
                       (tint0,tint0,tint1,tint1), aim=out,
                       surface=STONE if block else None, noedge=True)
        last = level
    flat_poly(w, last, "shale" if bank else "flagstone", mul(tint, .89), scale=3.4,
              surface=STONE if block else None, noedge=True)
    if block:
        w.solid("stone", p, max(rx, rz)*1.2, sy*1.14)
        w.shadow(p, (rx*1.95,rz*1.95), .50)


def horizon(w, rng):
    """Two continuous broken ridges, a saddle behind the dial and a pair of
    tall crags over the broken west span. The far range is cooled by distance."""
    n = 192
    for layer in (1,0):
        ridges = []
        colors = []
        for i in range(n):
            a = tau*i/n+.22*layer
            c,s = cos(a),sin(a)
            window = max(0,cos(a+.84))**14
            roll = .44*sin(4*a+.8)+.24*sin(9*a+3)+.22*sin(16*a)+.10*cos(31*a)
            # Successive narrow ribs and a long tilted tableland. Keep the
            # saddle behind the openwork sun dial free of distant peaks.
            peak = max(0.,cos((6+layer)*a-.75+layer*.38))**7
            peak += .32*max(0.,sin(13*a-.5))**8
            height = 62+21*layer+(22+4*layer)*roll+peak*(25+8*layer)+rng.uniform(-2.7,2.7)
            height = max(48+8*layer, height-25.*window)
            distance = 125+44*layer+4*sin(a*7)+4*roll+rng.uniform(-3.,3.)
            drift = rng.uniform(-.64,.64)
            row,shades = [],[]
            course = ((-16,0.),(-8,.27),(-3,.52),(-2,.65),(4,.76),(7,.95),(11,1.),(43,.75))
            for j, (offset, fraction) in enumerate(course):
                shift = drift*fraction+2.6*sin(5*a+2.1*fraction)
                shift += sin(a*3+.34)*fraction**2*7.1
                r = distance+offset + rng.uniform(-1.6,1.6)+2.8*sin(a*19+.52*j)
                h = 35+fraction*(height-35)
                row.append((c*r-s*shift,h,-26+s*r+c*shift))
                hue = mix((74,106,147),(129,112,134),(.5+.5*cos(4*a+1))*fraction)
                if layer:
                    hue = mix((104,127,159),(154,146,164),fraction)
                    hue = mix(hue,(166,151,154),clamp((h-78.)/28.))
                # Mist at the foot, a mineral band and a brighter upper face.
                brightness = (1.27,1.13,.98,.90,.93,1.03,1.10,1.06)[j]
                shades.append(mul(hue,brightness))
            ridges.append(row)
            colors.append(shades)
        # Wrap by slope distance over the crest. Height alone stretches a
        # whole face of the rock into a single stripe just below the peak.
        lengths = []
        for row in ridges:
            v = [0.]
            for p,q in zip(row,row[1:]):
                v.append(v[-1]-hypot(*sub(q,p))/15.)
            lengths.append(v)
        for i in range(n):
            k = (i+1)%n
            for j in range(len(ridges[0])-1):
                pp = (ridges[i][j],ridges[k][j],ridges[k][j+1],ridges[i][j+1])
                nrm = normal(*pp[:3])
                light = .94+.14*dot(nrm,(-.71,.41,-.58)) if not layer else .99+.048*nrm[0]
                light = round(light*40.)/40.
                cols = [mul(colors[u][v],light) for u,v in ((i,j),(k,j),(k,j+1),(i,j+1))]
                uv = [(u/6,lengths[u%n][v]) for u,v in ((i,j),(i+1,j),(i+1,j+1),(i,j+1))]
                w.face("skyrock",pp,uv,cols,aim=nrm)


def lakeside(w, rng):
    """Continuous bed-to-rim rock formation behind the playable islands."""
    n = 168
    tiers = [[] for _ in range(10)]
    phases = [tau*i/n for i in range(n)]
    first = {key:len(w.visual[key]) for key in ("meadow","spruce","red","gold")}

    def polar(i, radius, y):
        a = phases[i]
        return (cos(a)*radius, y, -26+sin(a)*radius)

    # A wider channel beyond the temple and the entrance prevents a swimmer
    # being wedged between one of those shelves and the far shore.
    for i,a in enumerate(phases):
        window = max(0.,cos(a+.86))**16
        cove = 7.5*cos(3*a+.55) + 4.2*cos(8*a-.5) + 1.8*sin(17*a)
        nose = max(0.,cos(8*a-2.6))**5
        ledge = max(39.5,46.6+6*sin(a*6+.5)+2.3*cos(a*13)+1.3*sin(a*23)+rng.uniform(-.92,1.1))
        ledge += 5*nose
        # Give the temple lift room to swing the view back toward the
        # dial. A narrow notch here put the lens inside the far pines.
        temple_inlet = 86.+13.5*max(0.,cos(a+.55))**40
        shore = min(99.6, max(86.+cove*.82,85.+14.1*window,temple_inlet,
                              83.+9.25*max(0.,cos(a-2.36))**12))
        ripple = sin(a*23+.67)*.44+.75*sin(a*11+.67)
        inner = shore - (2.85*nose+.38*abs(ripple))*(1.-window)
        # The first five courses remain too steep to run up. The recession
        # of the upper courses is irregular and exposes shelves of moss.
        profile = [(inner-.38, BED_Y-.45), (inner-.08,LAKE+.10),
                   (inner+.45+.21*ripple,33.8+.51*ripple),
                   (shore+.74*ripple,34.6+(ledge-37.)*.27+.42*ripple),
                   (shore+.13+ripple, 35.1+(ledge-37.)*.62+.33*ripple),
                   (shore+.72+.42*ripple, ledge-2.05+.44*ripple),
                   (shore+1.25+.71*ripple, ledge),
                   (shore+5.34, ledge+1.86+.98*ripple),
                   (shore+11.7, ledge+4.34+3.03*cos(a*9-.42)),
                   (shore+25.1, ledge+3.72+4.74*cos(a*8))]
        for tier,(radius,y) in zip(tiers,profile):
            tier.append(polar(i,radius,y))

    for j,(low,high) in enumerate(zip(tiers,tiers[1:])):
        for i in range(n):
            k = (i+1)%n
            a,b,c,d = low[i],low[k],high[k],high[i]
            inward = norm((a[2]-b[2], 0., b[0]-a[0]))
            # Keep the wet foot cool and the first rim sunlit. Broad shade
            # bands travel over several facets instead of striping each one.
            light = .9+.09*cos(phases[i]*7)+.055*sin(phases[i]*18+1.)
            lit = shade(inward,(125,156,183))
            light = round(light*12.)/12.
            paint = "shale"
            uv = [(u*3./8,-p[1]/8.25) for u,p in zip((i,i+1,i+1,i),(a,b,c,d))]
            if j==0:
                floor_col, color = (49,90,107),(68,110,143)
                paint = "basalt"
            elif j<6:
                floor_col = mul(lit,light*(.71, .82, .99, .86, 1., .81)[j])
                color = mul(lit,light*(.82,.99,.86,1.,.81,1.23)[j])
                if j==5:
                    paint = "lichen"
                    uv = ((i*.25,.97),((i+1)*.25,.97),((i+1)*.25,.03),(i*.25,.03))
            else:
                tint = mix((74,113,145),(142,151,135),.52+.4*sin(phases[i]*11+1.62))
                color = mul(tint,light)
                floor_col = mul(tint,.78*light)
                paint = "meadow"
                uv = [(x/10,z/10) for x,y,z in (a,b,c,d)]
            w.face(paint,(a,b,c,d),uv,(floor_col,floor_col,color,color),
                   aim=UP if j>=6 else inward,surface=STONE if j<=6 else None,noedge=True)
            if j==0:
                # A narrow trace of spray, tapered at the ends of each cove.
                h = LAKE+.048
                r0 = (d[0],h,d[2])
                r1 = (c[0],h,c[2])
                center = (0.,h,-26.)
                points = (r0,r1,add(r1,mul(norm(sub(center,r1)),.62)),add(r0,mul(norm(sub(center,r0)),.62)))
                w.face("foam",points,[(px/2.7,pz/2.7) for px,_,pz in points],
                       (125,138,140),alpha=(120,120,0,0),aim=UP)

    for i,a in enumerate(phases):
        k = (i+1)%n
        grove = .48*sin(7*a-1.5)+.28*cos(11*a-.8)+.19*sin(a*19)
        horizon_open = cos(a+.84)>.965
        if grove > -.24 or rng.random()<.13:
            for j in range(1+int(grove>.08)+int(grove>.60)):
                # This diagonal is an actual edge between the two hillside
                # triangles. Extend only the trunk into the slope.
                t = rng.uniform(.25,.90)
                p = mix(tiers[6+j][i],tiers[7+j][k],t)
                height = rng.uniform(6.8,13.7)*(1.+.17*sin(9*a))
                if horizon_open:
                    height *= .7
                kind = "spruce"
                if j==0 and cos(8*a+.23)<-.63 and rng.random()<.57:
                    kind = "gold" if sin(21*a)>.22 else "red"
                tree(w,p,height,kind,1000+5*i+j,distant=True)
        # Slanted talus at headlands, diminishing to solitary stones at the
        # ends. Keep the channel wide where the near shore is closest.
        mass = max(0.,.48+.49*cos(a*9-2.6)+.18*cos(a*17+.56))
        if mass>.49 and cos(a+.86)<.94:
            foot = tiers[1][i]
            size = (2.33+2.28*mass)*rng.uniform(.75,1.22)
            height = 1.67+mass**2*rng.uniform(3.8,10.)
            d = hypot(foot[0],foot[2]+26)
            p = polar(i,d+size*.10,30.86)
            boulder(w,p,(size,height,size*1.08),1700+i,tint=(95,119,154))
            if i%4==1:
                boulder(w,polar(i,d-size*.72,30.85),(2.30,2.7,1.91),2000+i,tint=(108,116,147))

    # Uphill branches of the outer forest sometimes enter the slope. Trim
    # both halves of the offending leaf card without thinning the whole tree.
    slope = triangle_positions(w.visual["meadow"][first["meadow"]:])
    for key in ("spruce","red","gold"):
        start = first[key]
        crown = w.visual[key][start:]
        if not crown:
            continue
        assert len(crown)%6 == 0
        trim = {i//2 for i,_ in crossing_faces(triangle_positions(crown),slope)}
        w.visual[key][start:] = [v for i,v in enumerate(crown) if i//6 not in trim]


def basin(w, rng):
    lakeside(w, rng)
    horizon(w,rng)
    # Two drifting sheets share the exact coverage of the water volumes.
    for i in range(-11,11):
        for k in range(-13,8):
            pts = [(x*10,z*10) for x,z in ((i,k),(i+1,k),(i+1,k+1),(i,k+1))]
            w.face("rock",[xyz(p,BED_Y) for p in pts],rgb=(47,96,115),aim=UP,surface=STONE)
            water = []
            for x,z in pts:
                t = .5+.16*cos(.19*x+.05*z)+.19*sin(.18*z)+.11*cos(.14*x)
                # Long spans cast cool pools of shade across the water.
                shadow = max(exp(-line_dist((x,z),a,b)**2/70.) for a,b in
                             (((-27,6),(5,-10)),((-47,-23),(-39,-42)),
                              ((-22,-57),(22,-82))))
                water.append(mul(mix((84,111,139),(143,164,132),t),1-.28*shadow))
            w.face("lake",[xyz(p,LAKE) for p in pts],[(x/11,z/9) for x,z in pts],water,aim=UP)
            w.face("ripple",[xyz(p,LAKE+.023) for p in pts],
                   [((x-.27*z)/9,(z+.27*x)/9) for x,z in pts],
                   (140,153,148),alpha=164,aim=UP)


SUN2 = norm((-.44,.34))
