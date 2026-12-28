"""Build the standalone verifier with the existing OpenGOAL front end and clang."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys

sys.dont_write_bytecode = True
from lower import ENTRIES, Module
from objects import ENGINE_UNITS, KERNEL_UNITS, ObjectModule
from oracle import expected

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
OUT = ROOT / "out/goal-wasm"
SOURCE = ROOT / "test/goalc/source_templates/kernel/kernel-test.gc"
TESTS = ROOT / "test/goalc/test_goal_kernel.cpp"
KERNEL = ROOT / "out/jak1/iso/KERNEL.CGO"
GAME = KERNEL.with_name("GAME.CGO")
TRAINING = KERNEL.with_name("TRA.DGO")


def find_clang():
    scoop = Path.home() / "scoop/apps/llvm/current/bin/clang.exe"
    return os.environ.get("CLANG") or (scoop if scoop.exists() else shutil.which("clang"))


def compile_c(clang, c, wasm):
    subprocess.run([clang, "--target=wasm32", "-std=c11", "-nostdlib", "-ffreestanding",
                    "-O2", "-Wall", "-Wextra", "-Werror", "-Wl,--no-entry", "-I", HERE,
                    c, "-o", wasm], check=True)


def compile_wasm(clang, name, module):
    c, wasm = OUT / (name + ".c"), OUT / (name + ".wasm")
    c.write_text(module.generate(), encoding="utf-8")
    compile_c(clang, c, wasm)
    print(f"{name}: {len(module.funcs)} GOAL bodies, {wasm.stat().st_size} bytes", flush=True)
    return base64.b64encode(wasm.read_bytes()).decode("ascii")


def pack_fixture(archive, names, objects):
    # Private compiler outputs only. Never bundle the rest of GAME.CGO.
    fixture = bytearray(struct.pack("<I60s", len(names), archive))
    for name, obj in zip(names, objects, strict=True):
        fixture.extend(struct.pack("<I60s", len(obj), name.encode("ascii")))
        fixture.extend(obj)
        fixture.extend(bytes(-len(obj) % 16))
    return fixture


def training_manifest(obj_dir):
    """Only metadata and chunk hashes go in the report. No level payloads."""
    source = (ROOT / "goal_src/jak1/dgos/tra.gd").read_text(encoding="utf-8")
    window = 64 * 1024
    entries = []
    for filename in re.findall(r'"([\w-]+\.g?o)"', re.sub(r";.*", "", source)):
        path = obj_dir / filename
        size = path.stat().st_size
        with path.open("rb") as f:
            _, link_size, version = struct.unpack("<III", f.read(12))
            if version != (4 if path.suffix == ".go" else 3):
                raise ValueError(f"Unexpected object version in {filename}")
            f.seek(0)
            chunks = [hashlib.sha256(chunk).hexdigest() for chunk in iter(lambda: f.read(window), b"")]
        entries.append(dict(name=path.stem.removesuffix("-ag"), size=size, chunks=chunks,
                            links=link_size if version == 4 else 0))
    return dict(window=window, entries=entries)


def native_camera_reference(executable):
    """Run only on explicitly requested, trusted local x86-64 builds."""
    if not executable.is_file():
        raise SystemExit("Build the goal-camera-reference CMake target first")
    # stderr stays on the console so a failed reference run can be diagnosed.
    result = subprocess.run([executable], cwd=ROOT, check=True, stdout=subprocess.PIPE,
                            text=True, timeout=30)
    samples = {}
    for line in result.stdout.splitlines():
        if not line.startswith("camera-sample "):
            continue
        _, name, *words = line.split()
        if name in samples or len(words) != 266 or not all(
                re.fullmatch(r"[0-9a-fA-F]{8}", word) for word in words):
            raise ValueError(f"Invalid native camera sample {name}")
        samples[name] = [int(word, 16) for word in words]
    if list(samples) != ["boot", "normal", "wide", "zoom"]:
        raise ValueError("Missing or out-of-order native camera samples")
    return samples


def build_loader(exporter, clang, engine, native_camera=False):
    obj_dir = ROOT / "out/jak1/obj"
    for name in KERNEL_UNITS + (ENGINE_UNITS if engine else ()):
        if not (obj_dir / (name + ".o")).is_file():
            raise SystemExit(f"Missing {name}.o in {obj_dir}. Rebuild the x86 Jak 1 objects.")
    ir = OUT / "objects.json"
    targets = ENGINE_UNITS if engine else ()
    subprocess.run([exporter, "--objects", ir, "x86", *targets], cwd=ROOT, check=True)
    module = ObjectModule(json.loads(ir.read_text(encoding="utf-8")), obj_dir, engine)
    binary = compile_wasm(clang, "loader", module)
    kernel = module.objects[:len(KERNEL_UNITS)]
    fixture = pack_fixture(b"KERNEL.CGO", KERNEL_UNITS, kernel)
    loader = dict(binary=binary, fixture=base64.b64encode(fixture).decode("ascii"))
    tests = ["test_linker.mjs", "test_dispatch.mjs"]
    if engine:
        objects = module.objects[len(KERNEL_UNITS):]
        manifest = [dict(name=name, size=len(obj))
                    for name, obj in zip(ENGINE_UNITS, objects, strict=True)]
        prefix = pack_fixture(b"GAME.CGO", ENGINE_UNITS, objects)
        # Record the stopping point for the offline page. verify.mjs compares
        # these two fields against its independent scan of the full archive.
        with GAME.open("rb") as archive:
            count = int.from_bytes(archive.read(4), "little")
            archive.seek(len(prefix))
            header = archive.read(64)
        next_name = header[4:].rstrip(b"\0").decode("ascii") if header else None
        loader["engine"] = dict(expected=manifest, count=count, next=next_name,
                                fixture=base64.b64encode(prefix).decode("ascii"))
        if native_camera:
            loader["engine"]["camera"] = native_camera_reference(
                exporter.with_name("goal-camera-reference.exe"))
        tests += ["test_game_archive.mjs", "test_engine.mjs", "test_camera.mjs"]
        if TRAINING.is_file():
            loader["engine"]["training"] = training_manifest(obj_dir)
            tests += ["test_file_stream.mjs", "test_level.mjs"]
        else:
            print(f"Skipping local level checks. Missing {TRAINING}", flush=True)
    compile_c(clang, HERE / "test_archive.c", OUT / "test_archive.wasm")
    for test in tests:
        subprocess.run(["node", HERE / test], cwd=ROOT, check=True)
    return loader


def build(exporter, clang, profile, source, name):
    ir = OUT / (name + ".json")
    subprocess.run([exporter, source.relative_to(ROOT).as_posix(), ir, profile],
                   cwd=ROOT, check=True)
    data = json.loads(ir.read_text(encoding="utf-8"))
    if source == SOURCE:
        scan = data["kernel_scan"]
        print(f"{profile} kernel inventory: {sum(scan['unhandled'].values())} unhandled "
              f"instructions across {len(scan['unhandled'])} mnemonics "
              f"out of {scan['instructions']} instructions")
    return compile_wasm(clang, name, Module(data))


def mutation():
    text = SOURCE.read_text(encoding="utf-8")
    for before, after, count in [
        ("(recurse 5 stack-var)", "(recurse 7 stack-var)", 1),
        ("1 2 3 4 5 6", "71 2 3 4 5 6", 1),
        ("(x 12.34)", "(x 23.5)", 1),
        ("(set! x 10.10)", "(set! x 13.25)", 2),
        ("#x1818181818181818", "#xabababababababab", 2),
    ]:
        if text.count(before) != count:
            raise ValueError(f"Unexpected source for mutation {before!r}")
        text = text.replace(before, after)
    path = OUT / "mutated.gc"
    path.write_text(text, encoding="utf-8")
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--kernel", action="store_true", help="Test just the Jak 1 kernel and scheduler")
    group.add_argument("--engine", action="store_true", help="Require both KERNEL.CGO and GAME.CGO")
    group.add_argument("--scheduler-only", action="store_true", help="Skip the native archive checks")
    parser.add_argument("--native-camera", action="store_true",
                        help="Compare with trusted local Windows x86-64 objects (requires --engine)")
    parser.add_argument("--exporter", type=Path,
                        default=ROOT / ("out/build/Release/bin/goal-wasm-ir.exe"
                                        if os.name == "nt" else "build/bin/goal-wasm-ir"))
    args = parser.parse_args()
    if args.native_camera and not args.engine:
        parser.error("--native-camera requires --engine")
    clang = find_clang()
    if not args.exporter.is_file():
        parser.error("Build the CMake target goal-wasm-ir first or specify --exporter")
    if not clang or not shutil.which("node"):
        parser.error("Need Node and a clang/wasm-ld toolchain. Set CLANG to the compiler path.")
    if args.engine and not GAME.is_file():
        parser.error(f"Missing {GAME}. Build the x86 Jak 1 game first.")
    if (args.kernel or args.engine) and not KERNEL.is_file():
        parser.error(f"Missing {KERNEL}. Build the x86 Jak 1 kernel first.")
    OUT.mkdir(parents=True, exist_ok=True)
    loader = None
    if KERNEL.is_file() and not args.scheduler_only:
        loader = build_loader(args.exporter.resolve(), clang, GAME.is_file() and not args.kernel,
                              args.native_camera)
    profiles = []
    for profile in ("x86", "arm64"):
        binary = build(args.exporter.resolve(), clang, profile, SOURCE, profile)
        reference = expected(TESTS, arm64=profile == "arm64")
        cases = [{"label": key, "expected": reference[key]} for key in ENTRIES]
        profiles.append(dict(name=profile, binary=binary, cases=cases))
    build(args.exporter.resolve(), clang, "arm64", mutation(), "mutated")
    # Force real recursion beyond the bounded linear-memory stack.
    overflow = OUT / "overflow.gc"
    overflow.write_text(SOURCE.read_text(encoding="utf-8").replace(
        "(recurse 5 stack-var)", "(recurse 20 stack-var)"), encoding="utf-8")
    build(args.exporter.resolve(), clang, "x86", overflow, "overflow")
    payload = json.dumps(dict(profiles=profiles, loader=loader), ensure_ascii=True).replace("<", r"\u003c")
    subprocess.run(["node", HERE / "verify.mjs"], input=payload, text=True, check=True, cwd=ROOT)
    report = (HERE / "report.html").read_text(encoding="utf-8")
    runner = "\n".join((HERE / name).read_text(encoding="utf-8")
                       for name in ("run.mjs", "game_archive.mjs", "startup.mjs", "level.mjs"))
    page = report.replace("/* RUNNER */", runner).replace("/* PROFILES */", payload)
    (OUT / "index.html").write_text(page, encoding="utf-8")
    print(OUT / "index.html")


if __name__ == "__main__":
    main()
