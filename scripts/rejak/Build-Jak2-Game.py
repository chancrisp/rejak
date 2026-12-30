"""Jak II's local edit/build loop. Keep the compiler alive only while this command is open."""
import argparse
import hashlib
import json
import os
import subprocess
import sys
import time
from pathlib import Path


def collect(index, directory):
    """One directory scan, with size and the native timestamp for each entry."""
    with os.scandir(directory) as entries:
        for entry in entries:
            if entry.is_dir(follow_symlinks=False):
                collect(index, entry.path)
            elif entry.is_file():
                stat = entry.stat()
                index[entry.path] = stat.st_size, stat.st_mtime_ns


def inputs(root, tool, disc):
    files = {}
    for name in ("goal_src/common", "goal_src/jak2", "custom_assets/jak2",
                 "game/assets/jak2", "decompiler_out/jak2/assets", "decompiler_out/jak2/raw_obj"):
        collect(files, root / name)
    collect(files, disc)
    # Jak II imports these three sources from Jak I in lib/project-lib.gp.
    extra = ["goal_src/goal-lib.gc", "goal_src/goos-lib.gs", "goal_src/jak1/pc/pckernel-common.gc",
             "goal_src/jak1/pc/pckernel-h.gc", "goal_src/jak1/pc/debug/pc-debug-common.gc",
             "decompiler_out/jak2/textures/tpage-dir.txt"]
    for file in [Path(__file__), tool, *tool.parent.glob("*.dll"), *(root / name for name in extra)]:
        stat = file.stat()
        files[str(file)] = stat.st_size, stat.st_mtime_ns
    return files


def products(root):
    files = {}
    for area in ("obj", "iso", "fr3"):
        folder = root / "out/jak2" / area
        if folder.is_dir():
            collect(files, folder)
    return files


def fingerprint(src, dst):
    digest = hashlib.sha256()
    for index in (src, dst):
        digest.update(repr(sorted(index.items())).encode("utf-8"))
    return digest.hexdigest()


def can_reuse(previous, current, outputs):
    # A project recipe, bootstrap file, compiler, asset, or source list change
    # needs a fresh compiler. Backdated sources can defeat the timestamp graph.
    if previous.keys() != current.keys():
        return False
    for path, stamp in current.items():
        if stamp == previous[path]:
            continue
        source = Path(path)
        if (source.suffix != ".gc" or stamp[1] <= previous[path][1] or
                source.name in ("compiler-setup.gc", "kernel-defs.gc", "vf-macros.gc", "goal-lib.gc")):
            return False
        obj = outputs / (source.stem + ".o")
        if not os.path.isfile(obj) or stamp[1] <= os.stat(obj).st_mtime_ns:
            return False
    return True


def remember(cache, src, dst):
    # Only GOAL source edits are eligible for reuse. A single digest covers the
    # old source stamps as well as all other inputs, tools, and built products.
    snapshot = {"digest": fingerprint(src, dst),
                "sources": {p: stamp for p, stamp in src.items() if p.endswith(".gc")}}
    pending = cache.with_suffix(".pending")
    pending.write_text(json.dumps(snapshot, separators=(",", ":")), encoding="utf-8")
    os.replace(pending, cache)


def recover(cache, current, dst, outputs):
    try:
        snapshot = json.loads(cache.read_text(encoding="utf-8"))
        previous = {p: stamp for p, stamp in current.items() if not p.endswith(".gc")}
        previous.update((p, tuple(stamp)) for p, stamp in snapshot["sources"].items())
        if snapshot["digest"] == fingerprint(previous, dst) and can_reuse(previous, current, outputs):
            return previous
    except (OSError, ValueError, TypeError, AttributeError, KeyError, IndexError):
        # Missing, old-format, or interrupted build state is always a cache miss.
        pass
    return None


def runtime_busy(runtime):
    # PowerShell checks running processes before startup. The game can start
    # again while the editor is waiting for Enter. Windows denies write access
    # to its mapped executable. OPEN_EXISTING never creates or truncates it.
    if os.name == "nt" and runtime.is_file():
        try:
            with runtime.open("r+b"):
                pass
        except PermissionError:
            return True
    return False


class Compiler:
    def __init__(self, root, tool, disc, edit):
        self.root = root
        self.edit = edit
        self.command = [str(tool), str(disc), "--folder", "--game", "jak2", "--proj-path",
                        str(root), "--compile", "--disable-ansi"]
        self.process = None

    def close(self):
        if self.process:
            # Drain any buffered diagnostics as well as closing stdin. Waiting
            # on a child with a full output pipe could hang an interrupted build.
            self.process.communicate()
            self.process = None

    def build(self, log, request):
        if self.process is None:
            self.loop = self.edit or request != "build"
            command = self.command + (["--compile-loop"] if self.loop else [])
            self.process = subprocess.Popen(command, cwd=self.root, stdin=subprocess.PIPE,
                                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        try:
            if self.loop:
                self.process.stdin.write((request + "\n").encode("ascii"))
                self.process.stdin.flush()
            complete = False
            with log.open("wb") as stream:
                for line in self.process.stdout:
                    stream.write(line)
                    if line.strip() == b"REJAK_BUILD_OK":
                        return self.loop and complete
                    if line.startswith((b"Found that ", b"Successfully built all ",
                                        b"Nothing to do", b"Nothing needs rebuilding")):
                        print(line.decode(errors="replace").strip(), flush=True)
                        complete |= not line.startswith(b"Found that ")
            return self.process.wait() == 0 and complete and not self.loop
        except BrokenPipeError:
            return False


def build(args):
    root = args.project.resolve()
    work = root / "out/rejak-jak2"
    work.mkdir(parents=True, exist_ok=True)
    log = work / "build-game.log"
    cache = work / "game.inputs"
    objects = root / "out/jak2/obj"
    runtime = work / "native/bin/ReJak.exe"
    previous = saved = None
    compiler = Compiler(root, args.tool, args.disc, args.edit)
    request = "reset" if args.rebuild else ""
    ok = False
    try:
        while True:
            start = time.perf_counter()
            src = inputs(root, args.tool, args.disc)
            dst = products(root)
            cold = request == "reset"
            if cold or saved != dst or not previous or not can_reuse(previous, src, objects):
                compiler.close()
            # A syntax error discards the compiler. If no outputs changed before
            # the failure, a fresh process can still reuse the last good build.
            cached = recover(cache, src, dst, objects) if not compiler.process and not cold else None
            if not args.edit and cached == src:
                print("Jak II game inputs and outputs unchanged. Skipping compile.")
                return 0
            if compiler.process and src == previous:
                print("Jak II game inputs and outputs unchanged.")
                ok = True
            elif args.edit and runtime_busy(runtime):
                print("Close Jak II or unlock its executable, then press Enter to retry.")
                ok = False
            else:
                action = "build"
                if cached is not None and args.tool.parent == runtime.parent:
                    # Never request this protocol from a stock/pinned importer.
                    action = "warm" if src == cached else "resume"
                    print("Reusing verified Jak II objects...", flush=True)
                elif not compiler.process:
                    print("Starting the Jak II compiler...", flush=True)
                ok = compiler.build(log, action)
                if ok:
                    saved = products(root)
                    # Don't bless mixed results if a file was saved during compilation.
                    if src != inputs(root, args.tool, args.disc):
                        print("Inputs changed during the build. Build again before playing.")
                        ok = False
                    else:
                        previous = src
                        remember(cache, src, saved)
                else:
                    print(log.read_text(encoding="utf-8", errors="replace")[-1400:], file=sys.stderr)
                    print(f"Build failed. See {log}", file=sys.stderr)
                if not ok:
                    compiler.close()
            print(f"Game build took {time.perf_counter() - start:.3f} s.", flush=True)
            if not args.edit:
                break
            while True:
                try:
                    request = input("Enter to build, reset to reload, q to quit > ").strip().lower()
                except EOFError:
                    request = "q"
                if request in ("", "reset", "q"):
                    break
            if request == "q":
                break
    finally:
        compiler.close()
    return 0 if ok else 1


if __name__ == "__main__":
    command = argparse.ArgumentParser(description=__doc__)
    command.add_argument("--project", type=Path, required=True)
    command.add_argument("--tool", type=Path, required=True)
    command.add_argument("--disc", type=Path, required=True)
    command.add_argument("--edit", action="store_true")
    command.add_argument("--rebuild", action="store_true")
    sys.exit(build(command.parse_args()))
