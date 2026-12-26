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


def check_refreshes(sdl, repeats):
    """Deliver WM_DISPLAYCHANGE to our own hidden SDL window only."""
    sdl.SDL_CreateWindow.argtypes = [c.c_char_p, c.c_int, c.c_int, c.c_uint64]
    sdl.SDL_CreateWindow.restype = c.c_void_p
    sdl.SDL_DestroyWindow.argtypes = [c.c_void_p]
    sdl.SDL_DestroyWindow.restype = None
    sdl.SDL_GetWindowProperties.argtypes = [c.c_void_p]
    sdl.SDL_GetWindowProperties.restype = c.c_uint32
    sdl.SDL_GetPointerProperty.argtypes = [c.c_uint32, c.c_char_p, c.c_void_p]
    sdl.SDL_GetPointerProperty.restype = c.c_void_p
    send = c.windll.user32.SendMessageW
    send.argtypes = [c.c_void_p, c.c_uint, c.c_size_t, c.c_ssize_t]
    send.restype = c.c_ssize_t

    def desktops():
        count = c.c_int()
        ids = sdl.SDL_GetDisplays(c.byref(count))
        try:
            if not ids or count.value <= 0:
                raise RuntimeError("No active displays")
            snapshot = []
            for display in ids[: count.value]:
                mode = sdl.SDL_GetDesktopDisplayMode(display)
                if not mode:
                    raise RuntimeError(sdl.SDL_GetError())
                snapshot.append((display, mode.contents.values()))
            return snapshot
        finally:
            sdl.SDL_free(ids)

    window = sdl.SDL_CreateWindow(b"ReJak display test", 320, 180, 8)  # SDL_WINDOW_HIDDEN
    if not window:
        raise RuntimeError(sdl.SDL_GetError())
    try:
        props = sdl.SDL_GetWindowProperties(window)
        hwnd = sdl.SDL_GetPointerProperty(props, b"SDL.window.win32.hwnd", None)
        if not hwnd:
            raise RuntimeError("Missing Windows handle for the test window")
        initial = desktops()
        width, height = initial[0][1][1:3]
        times = []
        for i in range(repeats):
            start = time.perf_counter_ns()
            send(hwnd, 0x007E, 32, width | (height << 16))
            times.append((time.perf_counter_ns() - start) / 1e6)
            if desktops() != initial:
                raise RuntimeError(f"Desktop modes changed during refresh {i + 1}")
        return times
    finally:
        sdl.SDL_DestroyWindow(window)


def scan(path, refreshes):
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
    ids = None
    try:
        timings = check_refreshes(sdl, refreshes) if refreshes else []
        ids = sdl.SDL_GetDisplays(c.byref(count))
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
    return displays, timings


def compare(paths, samples, refreshes):
    # SDL caches the first scan. Start fresh each time, alternating build order.
    reference = None
    times = [[], []]
    refresh_times = [[], []]
    for i in range(samples):
        for build in (i % 2, 1 - i % 2):
            data, timings = json.loads(subprocess.check_output(
                [sys.executable, __file__, "--scan", str(paths[build]), "--refreshes", str(refreshes)]
            ))
            refresh_times[build].extend(timings)
            modes = [row[:3] for row in data]
            if reference is None:
                reference = modes
            if modes != reference:
                raise SystemExit(f"Display or mode list changed during scan {i + 1} of {paths[build]}")
            times[build].append([row[3] for row in data])
    for i, (_, _, modes) in enumerate(reference):
        old, new = [statistics.median(sample[i] for sample in run) for run in times]
        print(f"Display {i + 1} matched all {len(modes)} modes. Median {old:.2f} -> {new:.2f} ms")
    if refreshes:
        old, new = map(statistics.median, refresh_times)
        print(f"{samples * refreshes} desktop refreshes per build matched. Median {old:.2f} -> {new:.2f} ms")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("libraries", type=Path, nargs="*", metavar="SDL3.dll")
    parser.add_argument("--scan", type=Path, help=argparse.SUPPRESS)
    parser.add_argument("--samples", type=int, default=3)
    parser.add_argument("--refreshes", type=int, default=0,
                        help="Simulate this many display notifications per sample in a hidden window")
    args = parser.parse_args()
    if sys.platform != "win32":
        parser.error("This check requires Windows")
    if args.refreshes < 0:
        parser.error("Refresh count cannot be negative")
    if args.scan:
        print(json.dumps(scan(args.scan, args.refreshes)))
    elif len(args.libraries) != 2 or args.samples < 1:
        parser.error("Supply the original DLL, the updated DLL and a positive sample count")
    else:
        compare(args.libraries, args.samples, args.refreshes)
