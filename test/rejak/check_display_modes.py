"""Compare two local Windows SDL3 builds without changing any display settings."""

import argparse
import ctypes as c
import json
from pathlib import Path
import statistics
import subprocess
import sys
import time


class DisplayMode(c.Structure):
    # SDL_DisplayMode, third-party/SDL/include/SDL3/SDL_video.h
    _fields_ = [
        ("display", c.c_uint32),
        ("format", c.c_uint32),
        ("width", c.c_int),
        ("height", c.c_int),
        ("density", c.c_float),
        ("rate", c.c_float),
        ("numerator", c.c_int),
        ("denominator", c.c_int),
        ("internal", c.c_void_p),
    ]

    def values(self):
        # Display IDs and private pointers are local to the SDL instance.
        return [getattr(self, key) for key, _ in self._fields_[1:-1]]


def scan(path):
    sdl = c.CDLL(str(path.resolve(strict=True)))
    count_ptr = c.POINTER(c.c_int)
    mode_ptr = c.POINTER(DisplayMode)
    display_id = c.c_uint32
    sdl.SDL_Init.restype = c.c_bool
    sdl.SDL_GetError.restype = c.c_char_p
    sdl.SDL_GetDisplays.argtypes = [count_ptr]
    sdl.SDL_GetDisplays.restype = c.POINTER(display_id)
    sdl.SDL_GetDisplayName.argtypes = [display_id]
    sdl.SDL_GetDisplayName.restype = c.c_char_p
    sdl.SDL_GetDesktopDisplayMode.argtypes = [display_id]
    sdl.SDL_GetDesktopDisplayMode.restype = mode_ptr
    sdl.SDL_GetFullscreenDisplayModes.argtypes = [display_id, count_ptr]
    sdl.SDL_GetFullscreenDisplayModes.restype = c.POINTER(mode_ptr)
    sdl.SDL_free.argtypes = [c.c_void_p]
    sdl.SDL_free.restype = sdl.SDL_Quit.restype = None

    if not sdl.SDL_Init(0x20):  # SDL_INIT_VIDEO
        raise RuntimeError(sdl.SDL_GetError())
    displays = []
    count = c.c_int()
    ids = sdl.SDL_GetDisplays(c.byref(count))
    try:
        if not ids or count.value <= 0:
            raise RuntimeError("No active displays")
        for display in ids[: count.value]:
            name = sdl.SDL_GetDisplayName(display)
            desktop = sdl.SDL_GetDesktopDisplayMode(display)
            if not name or not desktop:
                raise RuntimeError(sdl.SDL_GetError())
            size = c.c_int()
            start = time.perf_counter_ns()
            modes = sdl.SDL_GetFullscreenDisplayModes(display, c.byref(size))
            elapsed = (time.perf_counter_ns() - start) / 1e6
            try:
                if not modes or size.value <= 0:
                    raise RuntimeError("No modes for " + name.decode())
                values = [mode.contents.values() for mode in modes[: size.value]]
                displays.append([name.decode(), desktop.contents.values(), values, elapsed])
            finally:
                sdl.SDL_free(modes)
    finally:
        sdl.SDL_free(ids)
        sdl.SDL_Quit()
    return displays


def compare(paths, samples):
    # SDL caches the first scan. Start fresh each time, alternating build order.
    reference = None
    times = [[], []]
    for i in range(samples):
        for build in (i % 2, 1 - i % 2):
            data = json.loads(subprocess.check_output(
                [sys.executable, __file__, "--scan", str(paths[build])]
            ))
            modes = [row[:3] for row in data]
            if reference is None:
                reference = modes
            if modes != reference:
                raise SystemExit(f"Display or mode list changed during scan {i + 1} of {paths[build]}")
            times[build].append([row[3] for row in data])
    for i, (_, _, modes) in enumerate(reference):
        old, new = [statistics.median(sample[i] for sample in run) for run in times]
        print(f"Display {i + 1} matched all {len(modes)} modes. Median {old:.2f} -> {new:.2f} ms")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("libraries", type=Path, nargs="*", metavar="SDL3.dll")
    parser.add_argument("--scan", type=Path, help=argparse.SUPPRESS)
    parser.add_argument("--samples", type=int, default=3)
    args = parser.parse_args()
    if sys.platform != "win32":
        parser.error("This check requires Windows")
    if args.scan:
        print(json.dumps(scan(args.scan)))
    elif len(args.libraries) != 2 or args.samples < 1:
        parser.error("Supply the original DLL, the updated DLL and a positive sample count")
    else:
        compare(args.libraries, args.samples)
