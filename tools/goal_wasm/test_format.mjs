// Run: node tools/goal_wasm/test_format.mjs
// Set CLANG to override the compiler path.
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const outDir = path.resolve(here, "../../out/wasm-format-test");
const scoopClang = path.join(homedir(), "scoop/apps/llvm/current/bin/clang.exe");
const clang = process.env.CLANG ?? (existsSync(scoopClang) ? scoopClang : "clang");

const driver = `
#include "format.h"
#define EXPORT(name) __attribute__((export_name(#name)))
static uint64_t scratch[4096];
EXPORT(scratch) void* get_scratch(void) { return scratch; }
EXPORT(output) const char* get_output(void) { return output; }
EXPORT(length) uint32_t get_length(void) { return output_len; }
EXPORT(format) void run(const char* fmt, const uint64_t* args, unsigned count) {
  goal_format(fmt, args, count);
}
`;

mkdirSync(outDir, { recursive: true });
const source = path.join(outDir, "driver.c");
const wasm = path.join(outDir, "driver.wasm");
writeFileSync(source, driver);
execFileSync(
  clang,
  ["--target=wasm32", "-std=c11", "-nostdlib", "-O2", "-Wall", "-Wextra", "-Werror",
    "-Wl,--no-entry", "-I", here, source, "-o", wasm],
  { stdio: "inherit" },
);
const module = new WebAssembly.Module(readFileSync(wasm));

// Args: bigint is a raw 64-bit value, string is passed by address.
function instance() {
  const { exports } = new WebAssembly.Instance(module);
  return {
    format(fmt, ...args) {
      const view = new DataView(exports.memory.buffer);
      const base = exports.scratch();
      let end = base + args.length * 8;
      const string = (s) => {
        const start = end;
        const bytes = Buffer.from(`${s}\0`, "latin1");
        assert(start + bytes.length <= base + 32768, "test scratch exhausted");
        new Uint8Array(exports.memory.buffer).set(bytes, start);
        end += bytes.length;
        return start;
      };
      args.forEach((arg, i) => {
        const value = typeof arg === "string" ? BigInt(string(arg)) : arg;
        view.setBigUint64(base + i * 8, BigInt.asUintN(64, value), true);
      });
      exports.format(string(fmt), base, args.length);
    },
    get length() {
      return exports.length();
    },
    get text() {
      const bytes = Buffer.from(exports.memory.buffer, exports.output(), exports.length() + 1);
      assert.equal(bytes.at(-1), 0, "missing trailing NUL");
      return bytes.toString("latin1", 0, bytes.length - 1);
    },
  };
}

function formatted(fmt, ...args) {
  const i = instance();
  i.format(fmt, ...args);
  return i.text;
}

// Upper bits are garbage on purpose: ~f must only read the low 32.
function f32(value) {
  const view = new DataView(new ArrayBuffer(4));
  view.setFloat32(0, value);
  return 0xdeadbeef00000000n | BigInt(view.getUint32(0));
}

const traps = (fn) =>
  assert.throws(fn, (e) => e instanceof WebAssembly.RuntimeError && /unreachable/.test(e.message));

test("module has no imports", () => {
  assert.deepEqual(WebAssembly.Module.imports(module), []);
});

test("starts empty and appends", () => {
  const i = instance();
  assert.equal(i.text, "");
  i.format("a~%");
  i.format("");
  i.format("~~b");
  assert.equal(i.text, "a\n~b");
});

test("~D", () => {
  for (const n of [0n, 7n, -1n, 10n, 2n ** 32n, 2n ** 63n - 1n, -(2n ** 63n)]) {
    assert.equal(formatted("~D", n), String(n));
  }
});

test("~16X", () => {
  assert.equal(formatted("~16X", 0n), "0000000000000000");
  assert.equal(formatted("~16X", -1n), "ffffffffffffffff");
  assert.equal(formatted("#x~16X~16X", 0x0123456789abcdefn, 0x18n),
    "#x0123456789abcdef0000000000000018");
});

test("~f", () => {
  const cases = [
    [10.1, "10.1000"], [12.34, "12.3400"], [45.63, "45.6300"], [0, "0.0000"], [-0, "0.0000"],
    [-1, "-1.0000"], [-0.5, "-0.5000"], [0.0625, "0.0625"], [1234567, "1234567.0000"],
    [0.03125, "0.0312"], [0.99999, "0.9999"], // truncated like the native kernel
    [1e-10, "0.0000"], [NaN, "NaN"], [Infinity, "NaN"], [-Infinity, "NaN"],
  ];
  for (const [value, expected] of cases) {
    assert.equal(formatted("~f", f32(value)), expected);
  }
  assert.match(formatted("~f", f32(3.4028234663852886e38)), /^3402823\d{32}\.0000$/);
});

test("~A", () => {
  assert.equal(formatted("[~A][~A]", "some-symbol", ""), "[some-symbol][]");
  assert.equal(formatted("~A", "~D"), "~D"); // contents are not reinterpreted
});

test("mixed arguments are consumed in order; extras are ignored", () => {
  assert.equal(formatted("~D ~f ~A ~16X~%", -3n, f32(1.5), "x", 255n, 9n),
    "-3 1.5000 x 00000000000000ff\n");
});

test("object inspection formats", () => {
  assert.equal(formatted("~T[~8x] #x~X", 255n, 0x12abn), "\t[000000ff] #x12ab");
  assert.equal(formatted("~X", 0n), "0");
});

test("traps on unsupported or malformed directives", () => {
  for (const fmt of ["~", "~d", "~F", "~8", "~8X", "~1", "~16", "~16x", "~16D", "~S", "~a"]) {
    traps(() => formatted(fmt, 1n, 1n));
  }
});

test("traps on missing arguments and invalid string addresses", () => {
  const raw = new WebAssembly.Instance(module).exports;
  traps(() => raw.format(0, raw.scratch(), 0));
  traps(() => raw.format(raw.scratch(), 0, 1));
  for (const fmt of ["~D", "~f", "~16X", "~8x", "~X", "~A"]) {
    traps(() => formatted(fmt));
  }
  traps(() => formatted("~D ~D", 1n));
  traps(() => formatted("~A", 0n));
  traps(() => formatted("~A", 1n << 32n));
});

test("fills to capacity, then traps with the NUL intact", () => {
  const i = instance();
  i.format("x".repeat(16383));
  assert.equal(i.length, 16383);
  traps(() => i.format("y"));
  traps(() => formatted("x".repeat(16382) + "~D", 10n));
  assert.equal(i.text, "x".repeat(16383));
});
