"""Bake private, local map plates and pickup records from an extracted game.

Run with Python, NumPy and Pillow after the native Release build and extraction.
Nothing is fetched or bundled. The game remains the authority for campaign totals.
"""
from __future__ import annotations
import argparse
import json
import os
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[2]
WORK = ROOT / 'out/atlas-build'
ART = ROOT / 'out/launcher/Atlas'
NATIVE = ROOT / 'out/build/Release'
MESH = WORK / 'atlas-mesh.exe'
SOURCE = Path(__file__).with_name('atlas-mesh.cpp')
# Keep adjacent rooms together when they share a single progress counter.
AREAS = {
    1: [
        ('Geyser Rock', 'training'),
        ('Sandover Village', 'village1'),
        ('Sentinel Beach', 'beach'),
        ('Forbidden Jungle', 'jungle jungleb'),
        ('Misty Island', 'misty'),
        ('Fire Canyon', 'firecanyon'),
        ('Rock Village', 'village2'),
        ('Lost Precursor City', 'sunken sunkenb'),
        ('Boggy Swamp', 'swamp'),
        ('Precursor Basin', 'rolling'),
        ('Mountain Pass', 'ogre'),
        ('Volcanic Crater', 'village3'),
        ('Snowy Mountain', 'snow'),
        ('Spider Cave', 'maincave robocave darkcave'),
        ('Lava Tube', 'lavatube'),
        ("Gol and Maia's Citadel", 'citadel')],
    2: [
        ('Fortress', 'prison forexita forexitb'), ('Dead Town', 'ruins'),
        ('Pumping Station', 'atoll'), ('Sewers', 'sewer'), ('Strip Mine', 'strip'),
        ('Drill Platform', 'drillmid'), ('Mountain Temple', 'mountain'),
        ('Haven Forest', 'forest'), ('Palace', 'palcab palroof palshaft'),
        ('Dig Site', 'dig3a'), ("Mar's Tomb", 'tomba tombb'),
        ('Construction Site', 'consite'), ('Underport', 'under'),
        ('Weapons Factory', 'castle'), ('Metal Head Nest', 'nest')],
    3: [
        ('Spargus East', 'wascitya'), ('Spargus West', 'wascityb'),
        ('Arena', 'wasstada'), ('Palace', 'waspala'), ('Monk Temple', 'templex templeb templed'),
        ('Sewers', 'sewb sewd sewh sewm sewo'), ('Haven Ruins', 'ctygenb'),
        ('Slums', 'ctysluma'), ('New Haven South', 'ctyslumb'),
        ('New Haven North', 'ctyslumc'), ('Port', 'ctyport'),
        ('Industrial South', 'ctyinda'), ('Industrial North', 'ctyindb'),
        ('Stadium Ruins', 'stadium'), ('Metal Head Cave', 'nsta')]
}

def power_cells(recipe=False):
    """The native pause menu defines the order, task id and English objective."""
    engine = ROOT / 'goal_src/jak1/engine'
    names = dict(re.findall(r'\(([\w-]+) #x([a-f0-9]+)\)', (engine/'ui/text-h.gc').read_text(), re.I))
    ids = dict(re.findall(r'\(([\w-]+) (\d+)\)', (engine/'game/task/game-task-h.gc').read_text()))
    phrases = None if recipe else {int(n, 16): s for n, s in re.findall(
        r'\(#x([\da-f]+)\s+"([^"]+)"', (ROOT/'decompiler_out/jak1/assets/game_text.txt').read_text(encoding='utf8'), re.I)}
    layout = (engine/'ui/progress/progress-static.gc').read_text().split(':level-name-id')[1:]
    assert len(layout) == len(AREAS[1])
    areas = {}
    for (_, rooms), section in zip(AREAS[1], layout):
        tasks = re.findall(r':task-id\s+\(game-task ([\w-]+)\).*?\(text-id ([\w-]+)\)', section, re.S)
        zone = rooms.split()[0]
        areas[zone] = [dict(Task=int(ids[k]), Name=names[t] if recipe else ' '.join(phrases[int(names[t], 16)].split()))
                       for k, t in tasks]
    assert len({c['Task'] for cells in areas.values() for c in cells}) == 101
    return areas


def points(game, zone):
    file = ROOT/f'decompiler_out/jak{game}/entities/{zone}-actors.json'
    for actor in json.loads(file.read_bytes()) or []:
        if not actor:
            continue
        data = actor.get('lump') or {}
        kind, pos = actor['etype'], actor['trans']
        def point(rule, name, amount=1, task=0, bit=0, xyz=pos):
            return dict(Kind=rule, Name=name, Id=actor['aid'], Room=zone,
                        X=round(xyz[0], 2), Y=round(xyz[1], 2), Z=round(xyz[2], 2),
                        Total=amount, Task=task, Bit=bit)
        eco = data.get('eco-info') or [0, 0]
        if game == 1:
            if kind == 'money':
                yield point('Loose', 'Precursor Orb')
            elif kind == 'crate' and eco[0] == 5:
                yield point('Container', 'Orb crate', eco[1])
            elif kind == 'crate' and eco[0] == 8:
                yield point('Fly', 'Scout Fly box', task=eco[1] & 65535, bit=eco[1] >> 16)
            elif kind == 'sunken-pipegame':
                for bit in (0, 1):
                    jar = data['path'][2 * (bit + 1)]
                    yield point('Fly', 'Scout Fly in a pipe', task=49, bit=bit,
                                xyz=[v / 4096 for v in jar])
            elif kind == 'orb-cache-top':
                yield point('Cache', 'Blue eco cache', data['orb-cache-count'])
            elif kind == 'plant-boss':
                yield point('Container', 'Dark Eco Plant', data['extra-count'][1])
            elif kind == 'gnawer' and 'extra-count' in data:
                yield point('Gnawer', 'Gnawing Lurker', data['extra-count'][1])
            elif kind == 'fuel-cell':
                yield point('Cell', 'Power Cell', task=actor['game_task'])
        elif kind == 'skill' and data.get('kill-mask') != 32768:
            # task-mask never marks two unused Jak II objects, including one in Dead Town.
            yield point('Loose', 'Precursor Orb')
        elif eco[0] == (22 if game == 2 else 24):
            name = ('Market basket' if 'basket' in kind else 'Market sack' if 'sack' in kind
                    else 'Urn' if 'urn' in kind else 'Metal crate' if data.get('crate-type') == "'metal"
                    else 'Blue crate' if data.get('crate-type') == "'blue" else 'Orb crate')
            yield point('Container', name, eco[1])


def sunspire():
    source = ROOT/'custom_assets/jak1/levels/sunspire/sunspire.jsonc'
    level = json.loads(re.sub(r'//[^\n]*', '', source.read_text(encoding='utf8')))
    objectives, markers = [], []
    # Matches sunspire-count-orbs in the level code. This bonus region has no
    # campaign task slot. A single actor can award both a fly and three orbs.
    for aid, a in enumerate(level['actors'], level['base_id']+1):
        def point(rule, name, total=1, task=0):
            x, y, z = a['trans'][:3]
            markers.append(dict(Kind=rule, Name=name, X=x, Y=y, Z=z, Room='sunspire',
                                Id=aid, Total=total, Task=task, Bit=0))
        data = a['lump']
        kind = a['etype']
        if kind == 'money':
            point('Loose','Precursor Orb')
        elif kind == 'sunspire-chest' and data['eco-info'][1] == '(pickup-type money)':
            point('Container','Orb crate',data['eco-info'][2])
        elif kind == 'orb-cache-top':
            point('Cache','Blue eco cache',data['orb-cache-count'][1])
        elif kind == 'sunspire-lurker':
            point('Bonus','Defeat the Lurker',2)
        elif kind == 'sunspire-fly-crate':
            point('Bonus','Scout Fly box',3)
            point('Fly','Scout Fly box')
        elif kind in ['fuel-cell', 'sunspire-prize']:
            name = {25012:'Reach the sanctuary',25013:'Explore the waterfall',25094:'Free 7 Scout Flies'}[aid]
            point('Cell',name,task=aid)
            objectives.append(dict(Task=aid,Name=name))
    assert sum(m['Total'] for m in markers if m['Kind'] not in ('Cell','Fly')) == 150
    return dict(Id='sunspire', Title='Sunspire Aqueduct', Rooms=['sunspire'],
                Markers=markers, Objectives=objectives)


def index(game):
    cells = power_cells() if game == 1 else {}
    areas = []
    for title, zones in AREAS[game]:
        rooms = zones.split()
        key = rooms[0]
        markers = [m for room in rooms for m in points(game, room)]
        tasks = cells.get(key, [])
        for p in markers:
            if p['Kind'] == 'Cell':
                p['Name'] = next(c['Name'] for c in tasks if c['Task'] == p['Task'])
        areas.append(dict(Id=key, Title=title, Rooms=rooms, Markers=markers, Objectives=tasks))
    totals = [sum(m['Total'] for m in a['Markers'] if m['Kind'] not in ('Fly','Cell')) for a in areas]
    assert sum(totals) == {1:2000, 2:95, 3:169}[game], totals
    if game == 1:
        assert totals == [50,50,150,150,150,50,50,200,200,200,50,50,200,200,50,200], totals
        for area in areas:
            assert sorted(m['Bit'] for m in area['Markers'] if m['Kind']=='Fly') == list(range(7))
        if (ROOT/'out/jak1/fr3/sunspire.fr3').is_file():
            areas.insert(2, sunspire())
    return areas


def journal(game, recipe=False):
    engine = ROOT/f'goal_src/jak{game}/engine'
    level_info = (engine/'level/level-info.gc').read_text(encoding='utf8')
    routes = dict(re.findall(r"""'continue-point\s+:name\s+"([^"]+)"\s+:level\s+'([\w-]+)""", level_info))
    missions = []
    if game != 1:
        tasks = (engine/'game/task/game-task.gc').read_text(encoding='utf8')
        labels = engine/('ui/text-id-h.gc' if game == 2 else 'ui/text-h.gc')
        label_ids = dict(re.findall(r'\(([\w-]+)\s+#x([\da-f]+)\)', labels.read_text(encoding='utf8'), re.I))
        text = '' if recipe else (ROOT/f'decompiler_out/jak{game}/assets/game_text.txt').read_text(encoding='utf8')
        phrases = {int(n,16):s for n,s in re.findall(r'\(#x([\da-f]+)\s+"([^"]+)"',text,re.I)}
        entries = tasks.split("(new 'static 'game-task-info")[1:]
        assert len(entries) == (110 if game == 2 else 138)
        for i, task in enumerate(entries):
            task = task.split("(new 'static 'game-task-node-info")[0]
            label = re.search(r':text-name \(text-id ([\w-]+)\)',task)
            if not label:
                continue
            name = re.search(r':name "([^"]+)"',task)[1]
            key = label_ids[label[1]]
            title = key if recipe else re.sub(r'<[^>]+>|~-?\d+H', '', phrases[int(key,16)])
            start = re.search(r':play-continue "([^"]+)"', task)
            node = re.search(r':play-node \(game-task-node ([\w-]+)\)',task)
            missions.append(dict(Task=i, Id=name, Name=title, Checkpoint=start[1] if start else '',
                                 Node=node[1] if node else ''))
    return dict(Routes=routes, Missions=missions)


def write_recipes():
    """Only source-defined room groups, IDs and routes. The launcher reads the player's disc."""
    dest = ROOT / 'atlas'
    dest.mkdir(exist_ok=True)
    for game, groups in AREAS.items():
        cells = power_cells(recipe=True) if game == 1 else {}
        areas = [dict(Title=title, Rooms=rooms.split(), Objectives=cells.get(rooms.split()[0], []))
                 for title, rooms in groups]
        recipe = dict(Areas=areas, Journal=journal(game, recipe=True),
                      Bonus=sunspire() if game == 1 else None)
        (dest / f'jak{game}.json').write_text(json.dumps(recipe, separators=(',', ':')), encoding='utf8')


def compile_reader():
    WORK.mkdir(parents=True, exist_ok=True)
    if not MESH.exists() or MESH.stat().st_mtime < max(p.stat().st_mtime for p in (
            SOURCE, NATIVE/'lib/common.lib', ROOT/'common/custom_data/Tfrag3Data.h')):
        subprocess.run(['clang-cl', '/nologo', '/MD', '/std:c++20', '/O2', '/EHsc', '/DNDEBUG',
                        '/DFMT_SHARED', '/I.', '/Ithird-party/fmt/include', str(SOURCE),
                        f'/Fo{WORK}/atlas-mesh.obj', f'/Fe{MESH}', '/link', f'/libpath:{NATIVE}/lib',
                        'common.lib', 'fmt.lib'], cwd=ROOT, check=True)


def triangles(game, zone):
    import numpy as np
    mesh = WORK/f'jak{game}-{zone}.tri'
    src = ROOT/f'out/jak{game}/fr3/{zone}.fr3'
    if not mesh.exists() or mesh.stat().st_mtime < max(src.stat().st_mtime, MESH.stat().st_mtime):
        env = dict(os.environ, PATH=f'{NATIVE}/bin{os.pathsep}{os.environ.get("PATH", "")}')
        subprocess.run([MESH, src, mesh], check=True, env=env, cwd=ROOT)
    return np.fromfile(mesh, np.float32).reshape(-1, 3, 3)


def plate(game, area, dest):
    import numpy as np
    from PIL import Image, ImageDraw, ImageFilter
    # Crop around the destination, including a little of the approach. Use the
    # same X/Z scale on both axes. The launcher uses these bounds for hit tests.
    places = np.array([[p[k] for k in 'XYZ'] for p in area['Markers']], np.float32)
    lo = places.min(0)
    hi = places.max(0)
    pad = 7.0 if area['Id']=='sunspire' else min(65., max(23., np.ptp(places, axis=0).max() * .105))
    cx, _, cz = (hi + lo) / 2
    span = hi - lo
    # Match the wide launcher viewport. Fit every pickup, then fill the extra
    # space with the real surrounding landscape, preserving the aspect ratio.
    aspect = 692/297
    w = max(span[0] + 2*pad, 63, (span[2]+2*pad)*aspect)
    h = w/aspect
    x0, z0 = float(cx-w/2), float(cz-h/2)
    scale = 1816 / w
    width, height = round(w*scale), round(h*scale)
    area['Bounds'] = [x0, z0, float(width / scale), float(height / scale)]
    t = np.concatenate([triangles(game, room) for room in area['Rooms']])
    q = t.mean(1)
    n = np.cross(t[:,1]-t[:,0], t[:,2]-t[:,0])
    ny = n[:,1] / (np.linalg.norm(n, axis=1)+1e-7)
    visible = ((ny > .09) & (q[:,1] < hi[1]+24) & (q[:,1] > lo[1]-50)
               & (abs(q[:,0]-cx) < w*.55+15) & (abs(q[:,2]-cz) < h*.55+15))
    # Deep water in the coastal levels. For underground regions the lowest
    # platforms, tunnels and walkways are all useful geometry.
    coast = game == 1 and area['Id'] in ('training','village1','beach','misty','village2','jungle')
    if coast:
        visible &= q[:,1] > -1.5
    sel = np.where(visible)[0]
    sel = sel[np.argsort(q[sel, 1])]
    # Z variation within a triangle is small relative to ink and contour widths.
    polygons = np.rint((t[sel][:,:,[0,2]]-[x0,z0])*scale).astype(int).reshape(-1,6)
    elevations = q[sel,1]
    ints = Image.new('F', (width, height), -1e5)
    draw = ImageDraw.Draw(ints)
    for tri, elevation in zip(polygons.tolist(), elevations.tolist()):
        draw.polygon(tri, fill=elevation)
    level = np.asarray(ints)
    land = level > -1e4
    bottom = float(lo[1]-10)
    amplitude = max(30., float(hi[1]-lo[1])+22.)
    tone = np.clip((level-bottom)/amplitude,0,1)
    def blur(arr, size):
        return np.asarray(Image.fromarray(np.uint8(arr*255)).filter(ImageFilter.GaussianBlur(size)),
                          dtype=np.float32)/255
    # Broad cast shadow, fine ridges and survey contours.
    smooth = blur(tone, 2.2)
    gy, gx = np.gradient(smooth)
    relief = np.clip((gx + gy)*3.7, -.30, .21)
    steep = np.clip(np.hypot(gx, gy)*9., 0, .66)
    shore = blur(land, 4.)
    isohypse = (np.abs((smooth * 15) % 1 - .5) < .044) * .09
    light = np.clip(.30 + .72*smooth + relief - steep - isohypse, 0, 1)
    light *= .72 + .28*shore
    strand = np.clip(1.-np.abs(shore-.28)*4.5, 0,1)
    dark = np.array([80.,53.,35.], np.float32)
    high = np.array([246.,217.,145.], np.float32)
    ink = dark + (high-dark)*light[:,:,None]
    sea = np.array([31.,63.,61.], np.float32)+np.array([48.,63.,48.], np.float32)*strand[:,:,None]
    rgb = np.where(land[:,:,None], ink, sea)
    rng = np.random.default_rng(sum(map(ord,area['Id'])))
    fibres = rng.normal(0,3.2,size=level.shape).astype(np.float32)
    haze = rng.random((height//16,width//16),dtype=np.float32)
    mottle = np.asarray(Image.fromarray(haze).resize((width,height),Image.Resampling.BILINEAR))
    rgb += (fibres+(mottle-.5)*10.)[:,:,None]
    # Light engraved survey lines, evenly spaced in both directions.
    yy, xx = np.ogrid[:height,:width]
    grid = max(12,round(50*scale))
    while grid < 100:
        grid *= 2
    while grid > 240:
        grid //= 2
    ruling = ((xx-width//2)%grid == 0) | ((yy-height//2)%grid == 0)
    rgb += np.where(land, -18., 23.)[:,:,None]*ruling[:,:,None]
    falloff = np.maximum(abs(xx/width-.5),abs(yy/height-.5))*2.
    rgb *= (1.0 - .22*falloff**5)[:,:,None]
    art = Image.fromarray(np.uint8(np.clip(rgb,0,255)))
    art.save(dest, quality=90, subsampling=0, optimize=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--game', choices=[1,2,3], type=int)
    parser.add_argument('--area', help='Render a single map without replacing the index')
    parser.add_argument('--catalog-only', action='store_true', help='Keep the existing terrain plates')
    parser.add_argument('--dest', type=Path, default=ART)
    parser.add_argument('--reader', type=Path, help='Use an already built local FR3 helper')
    parser.add_argument('--recipes', type=Path, help='Build disc-free setup recipes inside a staged data folder')
    args = parser.parse_args()
    global MESH, ROOT
    if args.recipes:
        ROOT = args.recipes.resolve(strict=True)
        write_recipes()
        return
    WORK.mkdir(parents=True,exist_ok=True)
    if args.reader:
        MESH = args.reader.resolve(strict=True)
    elif not args.catalog_only:
        compile_reader()
    for game in ([args.game] if args.game else AREAS):
        dest = args.dest / f'jak{game}'
        dest.mkdir(parents=True, exist_ok=True)
        areas = index(game)
        if args.catalog_only:
            old = json.loads((dest/'atlas.json').read_bytes())
        for area in areas:
            if args.catalog_only:
                area['Bounds'] = next(a['Bounds'] for a in old if a['Id']==area['Id'])
            elif not args.area or args.area == area['Id']:
                print(f"Jak {game}    {area['Title']}", flush=True)
                plate(game, area, dest / (area['Id'] + '.jpg'))
        if not args.area:
            (dest/'atlas.json').write_text(json.dumps(areas, separators=(',',':')),encoding='utf8')
            (dest/'journal.json').write_text(json.dumps(journal(game),separators=(',',':')),encoding='utf8')


if __name__ == '__main__':
    main()
