// Run: node tools/goal_wasm/test_heap.mjs
// Set CLANG to override the compiler path.
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const outDir = path.resolve(here, "../../out/goal-wasm/heap-check");
const scoopClang = path.join(homedir(), "scoop/apps/llvm/current/bin/clang.exe");
const clang = process.env.CLANG ?? (existsSync(scoopClang) ? scoopClang : "clang");

const driver = `
#include "kernel_heap.h"
#define EXPORT(name) __attribute__((export_name(#name)))
EXPORT(alloc) uint32_t t_alloc(unsigned debug, uint32_t bytes) { return kernel_alloc(debug, bytes); }
EXPORT(make) uint32_t t_make(unsigned debug, uint32_t type, uint32_t size) {
  return kernel_new(debug, type, size);
}
EXPORT(reset) void t_reset(void) { kernel_heap_reset(); }
EXPORT(used) uint32_t t_used(unsigned debug) { return kernel_heap_used(debug); }
EXPORT(base) uint32_t t_base(unsigned debug) { return kernel_heap_base(debug); }
EXPORT(top) uint32_t t_top(unsigned debug) { return kernel_heap_top(debug); }
`;

mkdirSync(outDir, { recursive: true });
const source = path.join(outDir, "driver.c");
const wasm = path.join(outDir, "driver.wasm");
writeFileSync(source, driver);

const flags = ["--target=wasm32", "-std=c11", "-nostdlib", "-ffreestanding", "-O2",
  "-Wall", "-Wextra", "-Werror", "-I", here];
execFileSync(clang, [...flags, "-Wl,--no-entry", source, "-o", wasm], { stdio: "inherit" });
const module = new WebAssembly.Module(readFileSync(wasm));

const GLOBAL = 0;
const DEBUG = 1;
const SIZE = [5 * 1024 * 1024, 2 * 1024 * 1024];
const TYPE = 0x12345678;
const align = (n) => Math.ceil(n / 16) * 16;

// Wasm i32 results are signed in JS.
function instance() {
  const { exports: e } = new WebAssembly.Instance(module);
  return {
    alloc: (debug, bytes) => e.alloc(debug, bytes) >>> 0,
    make: (debug, type, size) => e.make(debug, type, size) >>> 0,
    used: (debug) => e.used(debug) >>> 0,
    base: (debug) => e.base(debug) >>> 0,
    top: (debug) => e.top(debug) >>> 0,
    reset: () => e.reset(),
    bytes: (start, length) => new Uint8Array(e.memory.buffer, start, length),
    word: (address) => new DataView(e.memory.buffer).getUint32(address, true),
    get memory() {
      return e.memory.buffer.byteLength;
    },
  };
}

const zeroed = (h, start, length) => h.bytes(start, length).every((b) => b === 0);

test("module has no imports", () => {
  assert.deepEqual(WebAssembly.Module.imports(module), []);
});

test("heaps are aligned, disjoint and inside linear memory", () => {
  const h = instance();
  for (const debug of [GLOBAL, DEBUG]) {
    assert(h.base(debug) > 0);
    assert.equal(h.base(debug) % 16, 0);
    assert.equal(h.top(debug) - h.base(debug), SIZE[debug]);
    assert(h.top(debug) <= h.memory);
    assert.equal(h.used(debug), 0);
  }
  assert(h.top(GLOBAL) <= h.base(DEBUG) || h.top(DEBUG) <= h.base(GLOBAL));
});

test("aligns starts and measures the unrounded current pointer", () => {
  const h = instance();
  let end = 0;
  for (const bytes of [1, 15, 16, 17, 4, 0x70, 33]) {
    const start = align(end);
    assert.equal(h.alloc(GLOBAL, bytes), h.base(GLOBAL) + start);
    end = start + bytes;
    assert.equal(h.used(GLOBAL), end);
  }
});

test("rejects bad sizes, overflow and unknown heaps without side effects", () => {
  const h = instance();
  h.alloc(GLOBAL, 20);
  h.alloc(DEBUG, 20);
  for (const debug of [GLOBAL, DEBUG]) {
    for (const bytes of [0, SIZE[debug], SIZE[debug] + 1, 0x7fffffff, 0x80000000,
      0xffffffdf, 0xffffffe0, 0xfffffff0, 0xfffffff1, 0xffffffff]) {
      assert.equal(h.alloc(debug, bytes), 0, `alloc ${bytes}`);
      assert.equal(h.make(debug, TYPE, bytes), 0, `make ${bytes}`);
    }
    for (const size of [1, 2, 3]) {
      assert.equal(h.make(debug, TYPE, size), 0);
    }
    assert.equal(h.make(debug, 0, 16), 0);
  }
  for (const debug of [2, 3, 0x80000000, 0xffffffff]) {
    assert.equal(h.alloc(debug, 16), 0);
    assert.equal(h.make(debug, TYPE, 16), 0);
    assert.equal(h.used(debug), 0);
    assert.equal(h.base(debug), 0);
    assert.equal(h.top(debug), 0);
  }
  assert.equal(h.used(GLOBAL), 20);
  assert.equal(h.used(DEBUG), 20);
});

test("allows exactly the capacity", () => {
  for (const debug of [GLOBAL, DEBUG]) {
    const h = instance();
    assert.equal(h.alloc(debug, SIZE[debug] + 1), 0);
    assert.equal(h.alloc(debug, SIZE[debug]), h.base(debug));
    assert.equal(h.used(debug), SIZE[debug]);
    assert.equal(h.alloc(debug, 1), 0);
    h.reset();

    // A last slot smaller than the alignment, then no room at all once the start is rounded up.
    h.alloc(debug, SIZE[debug] - 16);
    assert.equal(h.alloc(debug, 17), 0);
    assert.equal(h.used(debug), SIZE[debug] - 16);
    assert.equal(h.alloc(debug, 1), h.top(debug) - 16);
    assert.equal(h.used(debug), SIZE[debug] - 15);
    assert.equal(h.alloc(debug, 1), 0);
  }
});

test("clears exactly the aligned allocation, for every tail length", () => {
  const h = instance();
  const base = h.base(GLOBAL);
  for (let bytes = 1; bytes <= 64; bytes++) {
    h.reset();
    h.bytes(base, 128).fill(0xa5);
    assert.equal(h.alloc(GLOBAL, bytes), base);
    assert(zeroed(h, base, align(bytes)), `${bytes} bytes not cleared`);
    assert(h.bytes(base + align(bytes), 128 - align(bytes)).every((b) => b === 0xa5),
      `${bytes} bytes cleared too much`);
  }
});

test("reset clears previously issued addresses before any reallocation", () => {
  const h = instance();
  for (const debug of [GLOBAL, DEBUG]) {
    const p = h.make(debug, TYPE, 17);
    h.bytes(p, 28).fill(0x55);
    assert.equal(h.word(p - 4), TYPE);
  }
  h.reset();
  for (const debug of [GLOBAL, DEBUG]) {
    assert.equal(h.used(debug), 0);
    assert(zeroed(h, h.base(debug), 32));
  }
});

test("full heaps clear on reuse and never touch each other or grow memory", () => {
  const h = instance();
  const memory = h.memory;
  for (const debug of [GLOBAL, DEBUG]) {
    const other = 1 - debug;
    h.reset();
    h.bytes(0, h.memory).subarray(h.base(debug), h.top(debug)).fill(0xa5);
    h.bytes(h.base(other), SIZE[other]).fill(0x5a);
    assert.equal(h.alloc(debug, SIZE[debug]), h.base(debug));
    assert(zeroed(h, h.base(debug), SIZE[debug]));
    assert(h.bytes(h.base(other), SIZE[other]).every((b) => b === 0x5a));
    assert.equal(h.used(other), 0);
    assert.equal(h.alloc(other, 16), h.base(other)); // still usable while its neighbour is full
  }
  assert.equal(h.memory, memory);
});

test("new writes the type tag before the returned address", () => {
  const h = instance();
  for (const debug of [GLOBAL, DEBUG]) {
    h.bytes(h.base(debug), 64).fill(0xa5);
    const object = h.make(debug, 0xfedcba98, 0x20);
    assert.equal(object, h.base(debug) + 4);
    assert.equal(h.word(object - 4), 0xfedcba98);
    assert(zeroed(h, object, 0x1c));
    assert.equal(h.make(debug, TYPE, 4), h.base(debug) + 0x24); // tag only
    assert.equal(h.used(debug), 0x24);
  }
});

// Layout constants from gkernel-h.gc: a process is 0x70 bytes plus its stack.
test("repeated process allocations keep their contents until exhaustion, then after reset", () => {
  const h = instance();
  const size = 0x70 + 16 * 1024;
  const expected = Math.floor(SIZE[GLOBAL] / size);
  for (let round = 0; round < 3; round++) {
    const processes = [];
    for (let object; (object = h.make(GLOBAL, TYPE + round, size)); ) {
      assert.equal(object % 16, 4);
      assert(zeroed(h, object, size - 4), "stale data in new process");
      h.bytes(object, size - 4).fill(processes.length % 255 + 1);
      processes.push(object);
    }
    assert.equal(processes.length, expected);
    assert.equal(h.used(GLOBAL), expected * size);
    processes.forEach((object, i) => {
      assert.equal(object, h.base(GLOBAL) + i * size + 4);
      assert.equal(h.word(object - 4), TYPE + round);
      assert(h.bytes(object, size - 4).every((b) => b === i % 255 + 1), `process ${i} changed`);
    });
    h.reset();
    assert.equal(h.used(GLOBAL), 0);
  }
});

test("mixed allocations match a bounds model", () => {
  const h = instance();
  const current = [0, 0];
  let seed = 1;
  const random = (n) => {
    seed = (Math.imul(seed, 1103515245) + 12345) >>> 0;
    return Math.floor((seed / 2 ** 32) * n);
  };
  let failures = 0;
  for (let i = 0; i < 5000; i++) {
    const debug = random(2);
    const bytes = random(random(4) ? 400 : 60000) + 4;
    const tagged = random(2);
    const start = align(current[debug]);
    const fits = start + bytes <= SIZE[debug];
    const got = tagged ? h.make(debug, TYPE, bytes) : h.alloc(debug, bytes);
    assert.equal(got, fits ? h.base(debug) + start + (tagged ? 4 : 0) : 0);
    if (fits) current[debug] = start + bytes;
    else failures++;
    assert.equal(h.used(GLOBAL), current[0]);
    assert.equal(h.used(DEBUG), current[1]);
  }
  assert(failures > 0, "model never reached the limit");
});
