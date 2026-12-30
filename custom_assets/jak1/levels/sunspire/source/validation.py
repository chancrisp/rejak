"""Author-time checks against the actual triangles exported to OpenGOAL.

The enemy controller is constrained to an open disk. Testing only actor
origins would miss a post on the rim or a lip in a lift's path.
"""
from collections import defaultdict
from itertools import product
from math import ceil, hypot

import numpy as np

from actors import FOOTPRINT
from mesh import circle, crossing_faces, mix, pairs, triangle_positions


def clip(poly, height, above):
    """Clip an ordered polygon against a horizontal plane."""
    output = []
    for a, b in pairs(poly):
        inside = (a[1] >= height) == above
        if inside:
            output.append(a)
        if inside != ((b[1] >= height) == above):
            output.append(mix(a, b, (height-a[1])/(b[1]-a[1])))
    return output


def distance(poly, x, z):
    """Minimum XZ distance to a filled convex polygon or vertical wall."""
    low, high, nearest = 0, 0, float("inf")
    for (ax, _, az), (bx, _, bz) in pairs(poly):
        u, v = bx-ax, bz-az
        dx, dz = x-ax, z-az
        side = u*dz-v*dx
        low, high = min(side, low), max(side, high)
        t = min(1., max(0., (u*dx+v*dz)/max(1.e-15, u*u+v*v)))
        nearest = min(nearest, hypot(dx-t*u, dz-t*v))
    if (low >= 0 and high > 0) or (low < 0 and high <= 0):
        return 0.
    return nearest


class Triangles:
    def __init__(self, groups):
        data = []
        self.names = []
        for key, vertices in groups:
            t = triangle_positions(vertices)
            self.names.extend([key] * len(t))
            data.append(t)
        self.tris = np.vstack(data)
        self.lo = self.tris.min(axis=1).T
        self.hi = self.tris.max(axis=1).T

    def surface_contacts(self, tolerance=.003):
        """Find near-coplanar, same-facing overlaps in exported coordinates.

        Edges and vertices may touch freely. A region with two opaque skins
        can flicker, and overlapping translucent foam darkens at every join.
        """
        tri = self.tris
        edge = np.roll(tri,-1,axis=1)-tri
        normal = np.cross(edge[:,0], edge[:,1])
        area = np.linalg.norm(normal,axis=1)
        if np.any(area < 2.e-7):
            return [f"Degenerate triangle in {self.names[area.argmin()]}"]
        normal /= area[:,None]
        low, high = self.lo.T, self.hi.T
        first = np.floor((low-tolerance)/3.).astype(int).tolist()
        last = np.floor((high+tolerance)/3.).astype(int).tolist()
        bins = defaultdict(list)
        for i,(start,end) in enumerate(zip(first,last)):
            for cell in product(*(range(a,b+1) for a,b in zip(start,end))):
                bins[cell].append(i)

        candidates = set()
        for ids in bins.values():
            if len(ids) < 2:
                continue
            ids = np.asarray(ids)
            i,j = np.triu_indices(len(ids),1)
            n = normal[ids]
            parallel = np.einsum('ij,ij->i',n[i],n[j]) > .99991
            a,b = ids[i[parallel]],ids[j[parallel]]
            close = (np.maximum(low[a],low[b]) <= np.minimum(high[a],high[b])+tolerance).all(1)
            candidates.update(zip(a[close].tolist(),b[close].tolist()))
        if not candidates:
            return []
        a,b = np.asarray(sorted(candidates)).T
        # In both directions, test distance to the plane, then separate on
        # every in-plane edge normal. Ignore sub-millimetre rounding at joins.
        for _ in range(2):
            distance = np.einsum('fij,fj->fi',tri[b]-tri[a,:1],normal[a])
            close = np.abs(distance).max(1) < tolerance
            a,b = b[close],a[close]
            axes = np.cross(normal[a,None,:],edge[a])
            axes /= np.linalg.norm(axes,axis=-1)[:,:,None]
            side = np.einsum('fijk,fik->fij',tri[b,None,:,:]-tri[a,:,None,:],axes)
            inside = (side.max(2) > .00015).all(1)
            a,b = a[inside],b[inside]
        return [f"{self.names[i]} overlaps {self.names[j]} near {tri[i].mean(0).round(3).tolist()}"
                for i,j in zip(a,b)]

    def within(self, x, z, r, bottom, top):
        a, b, c = self.lo
        d, e, f = self.hi
        return np.nonzero((a<x+r) & (d>x-r) & (c<z+r) & (f>z-r) & (b<top) & (e>bottom))[0]

    def clear(self, name, x, z, radius, bottom, top):
        # Exact cylinder/triangle test, including narrow edges and the
        # undersides of overhanging ledges. Check the closest offending face.
        nearest = radius
        problem = None
        for i in self.within(x, z, radius, bottom, top):
            poly = clip(clip(self.tris[i].tolist(), bottom, True), top, False)
            d = distance(poly, x, z)
            if d < nearest:
                nearest = d
                problem = (f"{name} at {x:.2f},{z:.2f} crosses {self.names[i]} "
                           f"by {radius-d:.3f} m at {self.tris[i].mean(axis=0).round(2).tolist()}")
        return problem

    def supported(self, name, x, y, z, radius, tolerance=.06):
        # Evaluate each ring with barycentric coordinates against the actual
        # upward-facing collision triangles within a few cm of the feet.
        ids = self.within(x, z, radius, y-tolerance, y+tolerance)
        p = self.tris[ids]
        a = p[:, 0]
        u, v = p[:, 1]-a, p[:, 2]-a
        area = u[:, 2]*v[:, 0]-u[:, 0]*v[:, 2]
        ok = area > 1.e-8
        area[~ok] = 1.
        samples = [(x,z)]
        for j in range(1, ceil(radius/.74)+1):
            r = min(radius, .74*j)
            samples.extend(circle((x,z), r, max(16, ceil(r*13))))
        dx, dz = np.array(samples).T[:, :, None] - a[:, ::2].T[:, None, :]
        s = (dz*v[:, 0]-dx*v[:, 2])/area
        t = (dx*u[:, 2]-dz*u[:, 0])/area
        h = a[:, 1] + s*u[:, 1] + t*v[:, 1]
        inside = ok & (s >= -1.e-6) & (t >= -1.e-6) & (s+t <= 1.000001)
        covered = (inside & (np.abs(h-y)<tolerance)).any(axis=1)
        if not covered.all():
            px,pz = samples[covered.argmin()]
            return f"{name} lacks ground at {px:.2f},{y:.2f},{pz:.2f}"


def audit(w, actors, *, check_surfaces=False):
    solid = Triangles((k, v) for k,v in w.hulls.items() if not k[3])
    # Foliage and architectural details can protrude beyond a blocking hull.
    # Water, foam and rings of mist have no solid volume.
    art = Triangles((k, v) for k,v in w.visual.items()
                    if k not in {"lake", "ripple", "foam", "spray", "spill", "shade"})
    issues = []
    if check_surfaces:
        issues.extend(solid.surface_contacts())
        issues.extend(Triangles(w.visual.items()).surface_contacts())
        # A vine can miss the entire walkway yet come out of the underside
        # of the arch. Check the folded leaves as well as the cutout cards.
        plants = {"ivy","rim","lily","trumpet","bluebell","spruce","fern","wheat",
                  "gold","red","bark","cedar","meadow"}
        masonry = {"wall","brass","fret","glaze","deck","bronze","pillar","trim",
                   "seam","plate","valve","inlay","canal","teal","script","relief","boss","spill"}
        for greenery,structure in ((plants,masonry), (plants-{"rim","meadow"},{"strata","basalt"}),
                                   ({"spruce","gold","red"},{"meadow","shale","lichen","skyrock"})):
            a = Triangles((k,v) for k,v in w.visual.items() if k in greenery)
            b = Triangles((k,v) for k,v in w.visual.items() if k in structure)
            for i,j in crossing_faces(a.tris,b.tris):
                issues.append(f"{a.names[i]} enters {b.names[j]} near {a.tris[i].mean(0).round(2).tolist()}")
    # Work in deck space, including the flared threshold. Test actual foliage
    # and flagstone triangles so a tall stem or a leaf crossing a corner counts
    # even if its root is outside the bridge.
    cover = Triangles((k, v) for k,v in w.visual.items() if k in {
        "trumpet", "lily", "fern", "wheat", "bluebell", "flagstone", "cedar",
        "bark", "branch", "gold", "red", "spruce", "needle", "ivy", "rim", "strata"})
    for origin, (fx,fz), length, half, y0, y1, crown, apron in w.decks:
        x, y, z = cover.tris.transpose(2,0,1)
        dx, dz = x-origin[0], z-origin[1]
        along, across = fx*dx+fz*dz, fx*dz-fz*dx
        t = np.clip(along/length, 0., 1.)
        height = y-(y0+(y1-y0)*t+4*crown*t*(1-t))
        collides = ((along.max(axis=1)>-apron) & (along.min(axis=1)<length+apron)
                    & (across.max(axis=1)>-half) & (across.min(axis=1)<half)
                    & (height.max(axis=1)>.008) & (height.min(axis=1)<3.32))
        for i in np.flatnonzero(collides):
            issues.append(f"{cover.names[i]} enters deck at {cover.tris[i].mean(axis=0).round(2).tolist()}")
    # Shoreline formations join together to form a single rock face. Keep
    # independent boulders on the islands off tree trunks and temple drums.
    branches = Triangles((k, v) for k,v in w.visual.items() if k in {
        "spruce", "gold", "red", "needle", "bark", "branch", "cedar"})
    for i,(a,(x,y,z),r,h) in enumerate(w.solids):
        if a in ("drum","western ledge") or (a=="stone" and y>32.):
            issues.append(branches.clear(a,x,z,r+.04,max(32.,y),y+h))
        for b,(px,py,pz),s,height in w.solids[i+1:]:
            if a not in ("trunk","stone") and b not in ("trunk","stone"):
                continue
            if a == b == "stone" and max(y,py) < 32.:
                continue
            if py < y+h and y < py+height and hypot(x-px,z-pz) < r+s:
                issues.append(f"{a} at {x},{z} overlaps {b} at {px},{pz}")

    def clear(name, x, z, r, bottom, top):
        for model in (solid, art):
            result = model.clear(name, x, z, r, bottom, top)
            if result:
                issues.append(result)

    for name,(x,y,z),radius,h in w.reserved:
        if name in ("gate","sanctuary"):
            issues.append(branches.clear(name,x,z,radius,y,y+h))

    for a in actors:
        kind, name = a["etype"], a["lump"]["name"]
        x, y, z = a["trans"]
        if kind in FOOTPRINT:
            r = FOOTPRINT[kind]
            footing = y - (.135 if kind == "ventblue" else 0.)
            issues.append(solid.supported(name, x, footing, z, r))
            clear(name, x, z, r, y+.14, y+(2.4 if kind != "ventblue" else 3.1))
        elif kind == "money":
            clear(name, x, z, .43, y-.56, y+.64)
        elif kind in ("fuel-cell", "sunspire-prize"):
            clear(name, x, z, 1.03, y-1.43, y+1.62)
            issues.append(solid.supported(name, x, y-1.67, z, .98))
    for name, (x,y,z),r in w.arenas:
        issues.append(solid.supported(name, x, y, z, r+1.18))
        clear("patrol "+name, x, z, r+1.58, y+.14, y+3.32)
    for (x,y,z),top,r,(dx,dz) in w.platforms:
        # Cover the full shaft at every horizontal position. This also
        # protects the skirt of a descending lift. Only its fitted socket
        # (or a spring's fixed seat) may meet the bottom of the sweep.
        count = max(1, ceil(hypot(dx,dz)/.10))
        margin = hypot(dx,dz)*.5/count
        for i in range(count):
            u = (i+.5)/count
            clear("platform", x+dx*u, z+dz*u, r+margin, y+.06, top+2.6)
    return list(dict.fromkeys(x for x in issues if x))
