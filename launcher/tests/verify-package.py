"""Read-only checks against the compressed Windows release, without disc data or installed tools."""
import argparse
from hashlib import sha256
import json
from pathlib import Path, PurePosixPath
import re
from zipfile import ZipFile


def verify(path, version):
    digest = sha256()
    with path.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(block)
    if path.with_suffix(".zip.sha256").read_text().split() != [digest.hexdigest(), path.name]:
        raise ValueError("The SHA-256 file does not match the ZIP")

    with ZipFile(path) as archive:
        seen = set()
        for name in archive.namelist():
            parts = PurePosixPath(name).parts
            if not name.startswith("ReJak/") or ".." in parts or ":" in name or "\\" in name:
                raise ValueError(f"Unexpected archive path: {name}")
            if name.casefold() in seen:
                raise ValueError(f"Duplicate Windows path: {name}")
            seen.add(name.casefold())
            if re.search(r"(?i)/(?:iso_data|decompiler_out|out|saves|\.rejak[^/]*)/|/buildinfo\.json$|/VAG(?:WAD|DIR)"
                         r"|\.(?:iso|cgo|dgo|fr3|vis|wad|ayb|iop|irx|go|str|sbk|mus|tri|bin|pdb|sav|mp3|mp4|ogg)$", name):
                raise ValueError(f"Unexpected generated or private content: {name}")
            if name.lower().endswith(".wav") and name != "ReJak/data/game/assets/jak1/trophies/unlock.wav":
                raise ValueError(f"Unexpected audio: {name}")

        def require(relative):
            name = "ReJak/" + relative
            if archive.getinfo(name).file_size == 0:
                raise ValueError(f"Empty release file: {name}")

        if archive.read("ReJak/version.txt").decode().strip() != version:
            raise ValueError("Unexpected release version")
        if not re.fullmatch(rb"[0-9a-f]{16}", archive.read("ReJak/data/build-id.txt").strip()):
            raise ValueError("Invalid build ID")
        updates = archive.read("ReJak/data/code-update.txt").decode().split()
        if updates[:1] != [archive.read("ReJak/data/build-id.txt").decode().strip()]:
            raise ValueError("The code update list is for another build")
        for filename in ("Readme.txt", "ReJak.exe", "bin/extractor.exe", "bin/rejak-atlas.exe",
                         "launcher/ReJak.Launcher.exe", "launcher/ReJak.Launcher.dll",
                         "launcher/ReJak.Launcher.runtimeconfig.json", "launcher/coreclr.dll",
                         "launcher/PresentationFramework.dll", "data/game/assets/fonts/jak2_jak3_korean_db.json",
                         "data/game/assets/fonts/NotoSansJP-Medium.ttf", "data/goal_src/goal-lib.gc",
                         "data/game/graphics/opengl_renderer/shaders/collision.frag",
                         "licenses/ReJak.txt", "licenses/Libraries.txt", "licenses/NET.txt", "licenses/NET libraries.txt"):
            require(filename)

        for game, regions, objectives, missions in (("jak1", 16, 101, 0), ("jak2", 15, 0, 65), ("jak3", 15, 0, 61)):
            for src in (f"goal_src/{game}/game.gp", f"decompiler/config/{game}/{game}_config.jsonc",
                        f"game/assets/{game}/game_text.gp", f"game/assets/{game}/game_subtitle.gp"):
                require("data/" + src)
            recipe = json.loads(archive.read(f"ReJak/data/atlas/{game}.json"))
            areas = recipe["Areas"]
            cells = [o for area in areas for o in area["Objectives"]]
            tasks = recipe["Journal"]["Missions"]
            if (len(areas) != regions or len(cells) != objectives or
                    sum(bool(m["Checkpoint"]) for m in tasks) != missions or
                    any("Markers" in area or not area["Rooms"] for area in areas) or
                    any(not re.fullmatch("[0-9a-fA-F]+", item["Name"]) for item in cells + tasks)):
                raise ValueError(f"Unexpected room or mission recipe: {game}")
            if game == "jak1":
                require("data/custom_assets/jak1/levels/sunspire/sunspire.glb")
                if recipe["Bonus"]["Id"] != "sunspire":
                    raise ValueError("Sunspire is missing")
        corrupt = archive.testzip()
        if corrupt:
            raise ValueError(f"Corrupt ZIP entry: {corrupt}")
        print(f"Verified {version} Windows ZIP, {len(seen)} entries, all three games and SHA-256.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=Path)
    parser.add_argument("version")
    args = parser.parse_args()
    verify(args.archive, args.version)
