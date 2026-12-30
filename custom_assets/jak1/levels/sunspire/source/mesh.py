"""Sunspire's small mesh writer. Coordinates are game metres, Y up, north is -Z.

Render and collision faces come from the same profiles. The native level builder
reads surface flags from nodes and the eight lighting samples from attributes.
Keep the painted material library in the GLB so rebuilding needs no other game
data, editor project, texture directory or absolute paths.
"""
from __future__ import annotations

import io
import json
import struct
import tempfile
from collections import defaultdict
from itertools import product
from math import cos, sin, sqrt, tau
from pathlib import Path

import numpy as np
from PIL import Image
import paints as tiles

ROOT = Path(__file__).resolve().parents[1]
TOD = ("SUNRISE", "MORNING", "NOON", "AFTERNOON", "SUNSET", "TWILIGHT", "EVENING", "GREENSUN")
# Cool the shade independently of the direct afternoon sunlight.
SKY = np.array([
    [1.04, .87, .83], [1, .99, .96], [1, 1, 1], [1.03, .95, .88],
    [1.08, .79, .69], [.73, .68, .85], [.52, .58, .82], [.79, .94, .82],
], dtype=np.float32)
UP = (0, 1, 0)
DOWN = (0, -1, 0)
# Material 3 is the engine's synthetic swim surface. It suppresses land
# contact, even when used on a solid bank or the bottom of the lake.
STONE, SAND, WOOD, GRASS, COPPER, DIRT = 0, 5, 6, 7, 8, 15
# The keys are stable between exports, including when two materials share an image.
PAINTS = {
    "valve": "cit-precursor-ecovalve-top",
    "teal": "cmn-precursor-eco-valve-inside",
    "trim": "cmn-precursor-plainstripe",
    "crag": "MAT_SANDSTONE_ROCKWALL_MATCH",
    "moss": "ogr-vil2grass__sandstone_rock",
    "cedar": "org-pinetree-big-bark",
    "bark": "org-pinetree-big-bark__pine_spruce",
    "branch": "vil1-bonzai-trunk",
    "cliff": "vil2-rockwall__sandstone_rock",
    "turf": "MAT_HIGHLAND_GRASS",
    "script": "MAT_PREC_CIRCUIT",
    "seam": "MAT_PREC_EDGE",
    "plate": "MAT_PREC_FLOOR",
    "inlay": "MAT_PREC_GLOW_ND",
    "bronze": "MAT_PREC_METAL",
    "pillar": "MAT_PREC_PILLAR",
    "relief": "MAT_PREC_STONE",
    "wall": "MAT_PREC_WALL",
    "rock": "MAT_STONE_FLOOR",
    "pool": "w-cv_water_png",
    "lily": "ogr-grassclump-02",
    "trumpet": "ogr-plant-flat-01",
    "bluebell": "ogr-plant-flat-02",
    "rim": "ogr-vil2grassfringe__sandstone_rock",
    "spruce": "org-pineleaf-bigall-01__pine_spruce",
    "needle": "v2-pine__pine_spruce",
    "gold": "vil2-bonzailarge-02__amber_leaf",
    "red": "vil2-bonzailarge-02__crimson_leaf",
    "fern": "vil2-grassclump-01__highland_grass",
    "ivy": "vil2-wallgrass-02__highland_grass",
    "wheat": "vil2-wheatgrass",
    "fringe": "MAT_HIGHLAND_HANG",
    "board": "MAT_TIMBER_DECK",
    "waterfall": "MAT_WATERFALL",
}
MASK = {"lily", "trumpet", "bluebell", "rim", "spruce", "needle", "gold",
        "red", "fern", "ivy", "wheat", "fringe", "inlay", "script", "relief"}
BLEND = {"foam": "foam", "spray": "lace", "ripple": "glints", "shade": "basalt"}
GLOW = {"teal", "glaze", "inlay", "script"}
UNIT_UV = ((0, 1), (1, 1), (1, 0), (0, 0))


def add(a, b):
    return tuple(x+y for x, y in zip(a, b))


def sub(a, b):
    return tuple(x-y for x, y in zip(a, b))


def mul(a, s):
    return tuple(x*s for x in a)


def mix(a, b, u):
    return tuple(x+(y-x)*u for x, y in zip(a, b))


def dot(a, b):
    return sum(x*y for x, y in zip(a, b))


def norm(a):
    length = sqrt(dot(a, a))
    if length < 1e-8:
        raise ValueError(f"Zero-length direction {a}")
    return mul(a, 1/length)


def cross(a, b):
    return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])


def normal(a, b, c):
    return norm(cross(sub(b, a), sub(c, a)))


def clamp(n):
    return min(1., max(0., n))


def xyz(p, h):
    return (p[0], h, p[1])


def circle(c, r, n, rot=0):
    return [(c[0]+r*cos(rot+tau*i/n), c[1]+r*sin(rot+tau*i/n)) for i in range(n)]


def pairs(points):
    return zip(points, points[1:] + points[:1])


def triangle_positions(vertices):
    """Use the precision of the exported positions for spatial tests."""
    return np.asarray(vertices,np.float32).reshape(-1,3,len(vertices[0]))[:,:,:3].astype(float)


def write_asset(path, contents):
    """Keep unchanged inputs cold and never truncate the source palette in place."""
    if path.is_file() and path.stat().st_size == len(contents) and path.read_bytes() == contents:
        return
    with tempfile.NamedTemporaryFile(dir=path.parent, prefix=path.name+".", delete=False) as tmp:
        tmp.write(contents)
    Path(tmp.name).replace(path)


def crossing_faces(first, second):
    """Indices of pairs of triangles that cut through each other in 3D.

    A stationary edge or a tangent contact is fine. Coplanar overlaps are
    checked separately at export. Test both directions for narrow blades.
    """
    def cells(tris):
        low = np.floor(tris.min(1)/3.).astype(int).tolist()
        high = np.floor(tris.max(1)/3.).astype(int).tolist()
        for a,b in zip(low,high):
            yield product(*(range(u,v+1) for u,v in zip(a,b)))

    grid = defaultdict(list)
    for j,keys in enumerate(cells(second)):
        for key in keys:
            grid[key].append(j)
    candidates = [(i,j) for i,keys in enumerate(cells(first))
                  for j in {j for key in keys for j in grid.get(key,())}]
    if not candidates:
        return []
    i,j = np.array(candidates).T
    lo = np.maximum(first.min(1)[i],second.min(1)[j])
    hi = np.minimum(first.max(1)[i],second.max(1)[j])
    overlap = (lo<=hi).all(1)
    i,j = i[overlap],j[overlap]

    def cuts(a,b):
        n = np.cross(b[:,1]-b[:,0],b[:,2]-b[:,0])
        n /= np.maximum(np.linalg.norm(n,axis=1)[:,None],1.e-8)
        delta = a-b[:,:1]
        d = np.einsum('ijk,ik->ij',delta,n)
        e = np.roll(d,-1,axis=1)
        ok = (d*e<0) & (np.minimum(abs(d),abs(e))>.00012)
        t = d/np.where(ok,d-e,1.)
        hit = a+(np.roll(a,-1,axis=1)-a)*t[:,:,None]
        for k in range(3):
            inward = np.cross(n,b[:,(k+1)%3]-b[:,k])
            ok &= np.einsum('ijk,ik->ij',hit-b[:,k:k+1],inward)>-1.e-8
        return np.any(ok,axis=1)

    through = cuts(first[i],second[j]) | cuts(second[j],first[i])
    return sorted(zip(i[through].tolist(),j[through].tolist()))


def library(source):
    raw = source.read_bytes()
    size = struct.unpack_from("<I", raw, 12)[0]
    gl = json.loads(raw[20:20+size])
    paints = {}
    for img in gl["images"]:
        view = gl["bufferViews"][img["bufferView"]]
        start = 28 + size + view.get("byteOffset", 0)
        png = raw[start:start+view["byteLength"]]
        if not gl.get("extras", {}).get("fullRangeAlpha"):
            # The first prototype used the PS2 0..128 range. The importer will
            # already halve both texture alpha and the time-of-day palette.
            im = Image.open(io.BytesIO(png)).convert("RGBA")
            if img["name"] in {PAINTS[key] for key in MASK}:
                alpha = im.getchannel("A")
                peak = max(1, alpha.getextrema()[1])
                im.putalpha(alpha.point(lambda x: min(255, round(255*x/peak))))
            elif img["name"] != PAINTS["waterfall"]:
                im.putalpha(255)
            buf = io.BytesIO()
            im.save(buf, "PNG")
            png = buf.getvalue()
        paints[img["name"]] = png
    missing = set(PAINTS.values()) - set(paints)
    if missing:
        raise ValueError(f"Missing Sunspire paints: {missing}")
    return paints


def check_mapping(key, vertices, texture):
    """Check texel density after rounding the UVs to the game's grid."""
    with Image.open(io.BytesIO(texture)) as image:
        size = image.size
    corners = vertices[:, :5].reshape(-1, 3, 5).astype(float)
    edges = corners[:, 1:] - corners[:, :1]
    metres = edges[:, :, :3].transpose(0, 2, 1)
    pixels = (edges[:, :, 3:]*size).transpose(0, 2, 1)
    # The singular values give the largest and smallest on-surface scale
    # independent of how the triangle is oriented in the valley.
    major, minor = np.linalg.svd(pixels @ np.linalg.pinv(metres), compute_uv=False).T
    distorted = (major > 18*minor) | (major*minor < 3**2)
    if distorted.any():
        i = np.flatnonzero(distorted)[0]
        p = corners[i, :, :3].mean(axis=0).round(2).tolist()
        raise ValueError(f"{key} at {p} maps to {minor[i]:.1f}–{major[i]:.1f} pixels/metre")


class World:
    def __init__(self):
        self.visual = defaultdict(list)
        self.hulls = defaultdict(list)
        self.solids = []
        self.reserved = []
        self.plantings = []
        self.shadows = []
        self.paths = []
        self.shores = []
        self.arenas = []
        self.platforms = []
        self.decks = []

    def near_deck(self, point, height, radius):
        """Keep plants and inset stones off the approaches, including the ramp."""
        for origin, axis, length, half, y0, y1, crown, apron in self.decks:
            delta = sub(point, origin)
            along = dot(delta, axis)
            if not -apron-radius <= along <= length+apron+radius:
                continue
            if abs(delta[0]*axis[1]-delta[1]*axis[0]) > half+radius:
                continue
            t = clamp(along/length)
            if abs(height - (y0+(y1-y0)*t+4*crown*t*(1-t))) < 1.68:
                return True
        return False

    def face(self, mat, pts, uv=None, rgb=(128, 128, 128), *, aim=None, surface=None,
             noedge=False, nocamera=False, camera_only=False, alpha=255):
        """An outward-facing triangle or quad. Set mat=None for collision only."""
        n = normal(*pts[:3])
        flip = aim is not None and dot(n, aim) < 0
        if mat:
            if uv is None:
                uv = UNIT_UV
            if isinstance(rgb[0], (float, int, np.number)):
                rgb = (rgb,) * len(pts)
            a = (alpha,) * len(pts) if isinstance(alpha, (float, int)) else alpha
            vertices = [(*p, *st, *color, opacity) for p, st, color, opacity in zip(pts, uv, rgb, a)]
            assert len(vertices) == len(pts) and len(pts) in (3, 4)
        for ids in ((0, 1, 2), (0, 2, 3))[:len(pts)-2]:
            if flip:
                ids = ids[::-1]
            if mat:
                self.visual[mat].extend(vertices[i] for i in ids)
            if surface is not None:
                tri = [pts[i] for i in ids]
                fn = normal(*tri)
                self.hulls[(surface, noedge, nocamera, camera_only)].extend((*p, *fn) for p in tri)

    def shadow(self, p, radii, opacity, angle=0):
        self.shadows.append((p, radii, opacity, angle))

    def solid(self, name, p, r, h):
        self.solids.append((name, p, r, h))

    def save(self, out, source, *, check_surfaces=False):
        doc = {"asset": {"version": "2.0", "generator": "Sunspire Aqueduct"},
               "scene": 0, "scenes": [{"nodes": []}], "extras": {"fullRangeAlpha": True},
               "nodes": [], "materials": [], "meshes": [], "images": [], "textures": [],
               "samplers": [{"magFilter": 9729, "minFilter": 9987, "wrapS": 10497, "wrapT": 10497}],
               "accessors": [], "bufferViews": []}
        data = bytearray()

        def push(key, info):
            i = len(doc[key])
            doc[key].append(info)
            return i

        def chunk(b):
            i = push("bufferViews", dict(buffer=0, byteOffset=len(data), byteLength=len(b)))
            data.extend(b)
            data.extend(b"\0" * (-len(data) % 4))
            return i

        def attr(array, position=False):
            array = np.ascontiguousarray(array)
            count = 1 if array.ndim == 1 else array.shape[1]
            assert np.isfinite(array).all()
            info = dict(count=len(array), bufferView=chunk(array.tobytes()),
                        type=f"VEC{count}" if count > 1 else "SCALAR",
                        componentType={"f": 5126, "B": 5121, "H": 5123, "I": 5125}[array.dtype.char])
            if array.dtype == np.uint8:
                info["normalized"] = True
            if position:
                info["min"] = array.min(axis=0).tolist()
                info["max"] = array.max(axis=0).tolist()
            return push("accessors", info)

        def node(name, attributes, indices, props, material=None):
            idx = np.uint16 if indices.max() < 65535 else np.uint32
            prim = dict(mode=4, attributes=attributes, indices=attr(indices.astype(idx)))
            if material is not None:
                prim["material"] = material
            g = push("meshes", dict(name=name, primitives=[prim]))
            doc["scenes"][0]["nodes"].append(push("nodes", dict(name=name, mesh=g, extras=props)))

        names = {**PAINTS, **tiles.NAMES}
        for land in self.shores:
            if land.roads or land.beach:
                names[land.ground_map] = "ssp-"+land.ground_map
        paints = {**library(source), **tiles.generate(self.shores)}
        for name in names.values():
            index = push("images", dict(name=name, bufferView=chunk(paints[name]), mimeType="image/png"))
            push("textures", dict(source=index, sampler=0))

        vertex_count = 0
        for key, group in sorted(self.visual.items()):
            tex = list(names).index(BLEND.get(key, key))
            material = dict(name=key, doubleSided=True, pbrMetallicRoughness={
                "baseColorTexture": {"index": tex}, "metallicFactor": 0., "roughnessFactor": 1.})
            if key in MASK:
                material.update(alphaMode="MASK", alphaCutoff=.29)
            elif key in BLEND:
                material["alphaMode"] = "BLEND"
            a = np.asarray(group, dtype=np.float32)
            # TFRAG uses signed fixed-point texture coordinates. Shift one
            # whole tile group at a time, never wrap vertices separately.
            uv = a[:, 3:5].reshape(-1, 3, 2)
            large = np.max(np.abs(uv), axis=(1, 2)) > 30
            uv[large] -= np.floor(uv[large].mean(axis=1, keepdims=True))
            assert np.max(np.abs(uv)) < 32, key
            a[:, 3:5] = np.round(a[:, 3:5] * 1024) / 1024
            if check_surfaces:
                check_mapping(key, a, paints[names[BLEND.get(key, key)]])
            # Quantize the daylight sample to within one RGB step before
            # deriving the other seven moods. Keep alpha exact at cutouts.
            # This fits the native 8192-entry palette without merging moods.
            a[:, 5:8] = np.clip((a[:, 5:8]*.5).round()*2, 0, 255)
            a[:, 8] = np.clip(a[:, 8].round(), 0, 255)
            vertices, indices = np.unique(a, axis=0, return_inverse=True)
            vertex_count += len(vertices)
            attributes = {"POSITION": attr(vertices[:, :3], True), "TEXCOORD_0": attr(vertices[:, 3:5])}
            light = vertices[:, 5:].copy()
            for j, time in enumerate(TOD):
                if key not in GLOW:
                    light[:, :3] = vertices[:, 5:8] * SKY[j]
                attributes["_"+time] = attr(np.clip(light.round(), 0, 255).astype(np.uint8))
            attributes["COLOR_0"] = attributes["_NOON"]
            node(key, attributes, indices.ravel(), dict(set_collision=1, ignore=1),
                 push("materials", material))
        for (kind, noedge, nocamera, camera_only), group in sorted(self.hulls.items()):
            assert not (camera_only and nocamera)
            vertices, idx = np.unique(np.asarray(group, np.float32), axis=0, return_inverse=True)
            props = dict(set_invisible=1, set_collision=1, ignore=0, collide_material=kind,
                         collide_event=0, noedge=int(noedge), nocamera=int(nocamera),
                         nolineofsight=0, noentity=int(camera_only))
            node(f"collision-{kind}-{int(noedge)}-{int(nocamera)}-{int(camera_only)}",
                 {"POSITION": attr(vertices[:, :3], True), "NORMAL": attr(vertices[:, 3:])},
                 idx.ravel(), props)
        doc["buffers"] = [{"byteLength": len(data)}]
        header = json.dumps(doc, separators=(",", ":")).encode()
        header += b" " * (-len(header) % 4)
        glb = (struct.pack("<4sIII4s", b"glTF", 2, 28+len(header)+len(data), len(header), b"JSON")
               + header + struct.pack("<I4s", len(data), b"BIN\0") + data)
        write_asset(out, glb)
        print(f"{sum(map(len, self.visual.values()))//3:,} triangles, {vertex_count:,} render vertices,"
              f" {sum(map(len, self.hulls.values()))//3:,} collision triangles, {len(glb):,} bytes")
