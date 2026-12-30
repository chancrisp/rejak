"""Run python -B custom_assets/jak1/levels/sunspire/source/build.py to author
the GLB and entity file. Requires Pillow and NumPy. The existing GLB supplies
the local texture palette. The usual OpenGOAL game.gp build consumes both
outputs directly and doesn't need the authoring tools. Use --check-surfaces
after geometry changes to check for overlapping faces and stretched textures.
With --goalc PATH, also compile the level and its gameplay code in this checkout.
"""
import argparse
import json
import subprocess
from pathlib import Path

from actors import cameras, clearance_checks, placements
from mesh import ROOT, World, write_asset
from validation import audit
from valley import finish, sculpt


def manifest(actors):
    level = dict(long_name="sunspire", iso_name="SUNSPIRE", nickname="ssp",
                 gltf_file="custom_assets/jak1/levels/sunspire/sunspire.glb",
                 automatic_wall_detection=True, automatic_wall_angle=48.0,
                 double_sided_collide=False, base_id=25000,
                 art_groups=["plat-eco-ag","ecovalve-ag","babak-ag","orb-cache-top-ag"],
                 textures=[["village1-vis-alpha"]], tex_remap="village1",
                 sky="village1", tpages=[], ambients=[], cameras=cameras())
    prelude = json.dumps(level, indent=2)[:-2]
    rows = []
    for i, actor in enumerate(actors):
        fields = [f'      "{k}": {json.dumps(v)}' for k, v in actor.items()]
        rows.append(f"    // {25001+i}   {actor['lump']['name']}\n    {{\n" +
                    ",\n".join(fields) + "\n    }")
    return ("// Sunspire Aqueduct. Edit source/valley.py and source/actors.py, then run source/build.py.\n"
            + prelude + ',\n  "actors": [\n' + ",\n".join(rows) + "\n  ]\n}\n")


def compile_level(compiler):
    repo = ROOT.parents[3]
    out = repo / "out/jak1"
    graphics = out / "fr3/SUNSPIRE.fr3"
    package = out / "iso/SSP.DGO"
    # The engine only tracks the BSP as an output of build-level. If the
    # companion graphics file was lost, invalidate the BSP's input as well.
    if not graphics.is_file() or not graphics.stat().st_size:
        (ROOT / "sunspire.jsonc").touch()
    # Building SSP through game.gp also refreshes sunspire-obs.o. Repacking
    # an old object by hand can pair an obsolete actor layout with new art.
    command = '(begin (load-project "goal_src/jak1/game.gp") (make "out/jak1/iso/SSP.DGO"))'
    subprocess.run([compiler, "--game", "jak1", "--disable-ansi", "-c", command],
                   cwd=repo, check=True)
    for path in (package, graphics):
        if not path.is_file() or not path.stat().st_size:
            raise RuntimeError(f"Missing build output {path}")
        print(f"{path.name} {path.stat().st_size:,} bytes")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=ROOT/"sunspire.glb")
    target = parser.add_mutually_exclusive_group()
    target.add_argument("--out", type=Path, default=ROOT)
    target.add_argument("--goalc", type=Path, metavar="PATH", help="Build the playable SSP.DGO with goalc")
    parser.add_argument("--check-surfaces", action="store_true", help="Check for coplanar overlaps and distorted UVs")
    args = parser.parse_args()
    if args.goalc and not args.goalc.is_file():
        parser.error(f"Cannot find goalc at {args.goalc}")
    w = World()
    lands, bridge, falls = sculpt(w)
    actors = placements(w, lands, bridge, falls)
    w.reserved = clearance_checks(w, lands, actors)
    finish(w, lands, actors)
    contacts = audit(w, actors, check_surfaces=args.check_surfaces)
    if contacts:
        raise ValueError("Obstructed play space\n" + "\n".join(contacts))
    args.out.mkdir(exist_ok=True, parents=True)
    text = manifest(actors)
    w.save(args.out/"sunspire.glb", args.source, check_surfaces=args.check_surfaces)
    write_asset(args.out/"sunspire.jsonc", text.encode("utf-8"))
    print(f"{len(actors)} actors, {len(w.arenas)} patrols and {len(w.platforms)} platform clearances")
    if args.goalc:
        compile_level(args.goalc.resolve())


if __name__ == "__main__":
    main()
