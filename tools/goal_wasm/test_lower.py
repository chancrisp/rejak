"""Check scalar and packed instructions against BigInt and IEEE-754 results."""
import subprocess

from build import OUT, compile_c, find_clang
from lower import Module


COMPARISONS = {"eq": "==", "ne": "!=", "lt": "<", "le": "<=", "gt": ">", "ge": ">="}


def driver():
    # Kernel startup passes an all-zero vec4s to inspect. Use nonzero lanes
    # here so an accidental uint64_t narrowing at either boundary is visible.
    caller = dict(name="caller", bindings={}, slots=0, params=1, code=[
        {"op": "reset", "in": [], "out": [0]},
        {"op": "function", "name": "callee", "in": [], "out": [1]},
        {"op": "call", "in": [1, 0], "out": [1, 2], "packed_args": [True]},
        {"op": "return", "in": [2], "out": [3], "packed": True},
    ])
    callee = dict(name="callee", bindings={}, slots=0, params=1, code=[
        {"op": "reset", "in": [], "out": [0]},
        {"op": "return", "in": [0], "out": [1], "packed": True},
    ])
    module = Module({"functions": [caller, callee]})
    yield """#define FN_COUNT 2
#define REG_COUNT 8
#define STACK_SLOTS 1
#include "runtime.h" """
    yield module.function(caller)
    yield module.function(callee)
    yield """static void (*const functions[])(Process*, Frame*) = {fn_0, fn_1};
EXPORT(roundtrip) uint64_t roundtrip(uint64_t lo, uint64_t hi, unsigned high) {
  Process* p = &pool[0];
  budget = 10;
  Word arg = ((Word)hi << 64) | lo;
  push_packed(p, FIRST_FUNCTION, 0, &arg, 1);
  drive(p);
  return high ? p->result >> 64 : (uint64_t)p->result;
}"""
    for kind in ("xor128", "movq", "movd", "pcpyld", "pcpyud", "mul32", "mul64", "div32", "shl", "shr", "sar",
                 "shlv", "shrv", "sarv", "and", "or", "xor", "not", "fadd", "fsub", "fmul",
                 "fdiv", "fsqrt", "i2f"):
        op = {"op": kind, "out": [2], "in": [0, 1], "amount": 33}
        if kind in ("movq", "movd"):
            op.update({"op": "move", "truncate": 64 if kind == "movq" else 32, "in": [0]})
        instruction = module.statement(op, 0, lambda i: f"x[{i}]", 0)
        yield f"""EXPORT({kind}) uint64_t test_{kind}(uint64_t a, uint64_t b, uint64_t c,
                                                uint64_t d, unsigned high) {{
  (void)finish;
  (void)invoke;
  Word x[] = {{((Word)b << 64) | a, ((Word)d << 64) | c, 0}};
  {instruction}
  return high ? x[2] >> 64 : (uint64_t)x[2];
}}"""
    for kind in ("move", "return"):
        op = {"op": kind, "out": [1], "in": [0], "sign_extend": 32}
        yield f"""EXPORT(float_{kind}) uint64_t test_float_{kind}(uint64_t a) {{
  Word x[] = {{a, 0}};
  {module.statement(op, 0, lambda i: f"x[{i}]", 0)}
  return (uint64_t)x[1];
}}"""
    # Invalid conversions and unordered comparisons differ between the profiles.
    for profile in ("x86", "arm64"):
        module = Module({"functions": [], "profile": profile})
        op = {"op": "f2i", "out": [1], "in": [0]}
        yield f"""EXPORT({profile}_f2i) uint64_t test_{profile}_f2i(uint64_t a) {{
  Word x[] = {{a, 0}};
  {module.statement(op, 0, lambda i: f"x[{i}]", 0)}
  return (uint64_t)x[1];
}}"""
        for name, cmp in COMPARISONS.items():
            op = {"op": "branch", "float": True, "signed": False, "cmp": cmp,
                  "in": [0, 1], "out": [], "target": 1}
            yield f"""EXPORT({profile}_{name}) int test_{profile}_{name}(uint64_t a, uint64_t b) {{
  Word x[] = {{a, b}};
  {module.statement(op, 0, lambda i: f"x[{i}]", 0)}
  return 0;
L1:
  return 1;
}}"""


CHECKS = """
const assert = require("node:assert/strict");
const wasm = new WebAssembly.Module(require("node:fs").readFileSync("arithmetic.wasm"));
assert.deepEqual(WebAssembly.Module.imports(wasm), []);
const e = new WebAssembly.Instance(wasm).exports;
const u = x => BigInt.asUintN(64, x), s = x => BigInt.asIntN(64, x), i = x => BigInt.asIntN(32, x);
let count = 0;
for (const a of [0n, 1n, -1n, 0x80000000n, 0x12345678ffeeddccn, 0xffeeddcc12345678n]) {
  assert.equal(u(e.roundtrip(a, ~a, 0)), u(a));
  assert.equal(u(e.roundtrip(a, ~a, 1)), u(~a));
  count += 2;
  for (const b of [0n, 1n, 32n, -1n, 65n, 0x7fffffffn, -193n]) {
    const call = (key, high = 0) => u(e[key](a, 12345678n, b, -87654321n, high));
    const check = (key, expected, high) => {
      assert.equal(call(key, high), u(expected), key + " on " + a + ", " + b);
      count++;
    };
    check("pcpyld", b);
    check("pcpyld", a, 1);
    check("pcpyud", 12345678n);
    check("pcpyud", -87654321n, 1);
    check("xor128", a ^ b);
    check("xor128", 12345678n ^ -87654321n, 1);
    check("movq", a);
    check("movq", 0n, 1);
    check("movd", BigInt.asUintN(32, a));
    check("movd", 0n, 1);
    check("not", ~a);
    check("xor", a ^ b);
    check("and", a & b);
    check("or", a | b);
    check("shl", a << 33n);
    check("shr", u(a) >> 33n);
    check("sar", s(a) >> 33n);
    check("shlv", a << (b & 63n));
    check("shrv", u(a) >> (b & 63n));
    check("sarv", s(a) >> (b & 63n));
    check("mul32", i(a * b));
    check("mul64", a * b);
    if (i(b) === 0n || (i(a) === -2147483648n && i(b) === -1n)) {
      assert.throws(() => call("div32"), WebAssembly.RuntimeError);
      count++;
    } else {
      check("div32", i(a) / i(b));
    }
  }
}
// Check signed zero, underflow, rounding, overflow and non-finite results.
const view = new DataView(new ArrayBuffer(4));
const bits = x => { view.setFloat32(0, x); return BigInt(view.getUint32(0)); };
const real = x => { view.setUint32(0, Number(x)); return view.getFloat32(0); };
for (const a of [0, -0, 1, -7.1, 1e-45, 3.4e38, Infinity, -Infinity, NaN].map(Math.fround)) {
  for (const b of [0, -0, -1.3, 1e-38, 3.4e38, Infinity, -Infinity, NaN].map(Math.fround)) {
    for (const [op, result] of [["fadd", a + b], ["fsub", a - b], ["fmul", a * b],
                                ["fdiv", a / b]]) {
      const actual = real(e[op](bits(a), 0n, bits(b), 0n, 0));
      assert.equal(actual, Math.fround(result), op + " on " + a + ", " + b);
      count++;
    }
  }
}
const same = (actual, expected, message) => {
  assert.equal(actual, expected, message);
  count++;
};
// The destination is overwritten, not used as an operand. Upper bits are ignored.
const garbage = 0xdeadbeef00000000n;
for (const a of [0, -0, 1, 2, 7.1, 1e-45, 1.1754944e-38, 3.4028235e38, Infinity, -1, -1e-45,
                 -Infinity, NaN].map(Math.fround)) {
  same(real(e.fsqrt(garbage | bits(a), 0n, 12345n, 0n, 0)), Math.fround(Math.sqrt(a)), "fsqrt " + a);
}
// Only the signed low word is converted. Large values round to nearest even.
for (const a of [0n, 1n, -1n, 32767n, -32768n, 16777217n, 16777219n, -16777217n, 2147483583n,
                 2147483584n, 2147483647n, 0x80000000n, 0xffffffffn, 0x100000001n, garbage]) {
  same(u(e.i2f(u(a), 0n, 0n, 0n, 0)), bits(Math.fround(Number(i(a)))), "i2f " + a);
}
const MIN = -2147483648, MAX = 2147483647;
for (const [a, x86, arm64 = x86] of [
  [0, 0], [-0, 0], [0.99999994, 0], [-0.99999994, 0], [1.5, 1], [-1.5, -1], [1e-45, 0],
  [16777216, 16777216], [65535.996, 65535], [-32768.5, -32768], [2147483520, 2147483520],
  [-2147483520, -2147483520], [MIN, MIN], [2147483648, MIN, MAX], [-2147483904, MIN],
  [4294967296, MIN, MAX], [3.4e38, MIN, MAX], [-3.4e38, MIN], [Infinity, MIN, MAX],
  [-Infinity, MIN], [NaN, MIN, 0],
]) {
  const input = garbage | bits(Math.fround(a));
  same(u(e.x86_f2i(input)), u(BigInt(x86)), "x86 f2i " + a);
  same(u(e.arm64_f2i(input)), u(BigInt(arm64)), "arm64 f2i " + a);
}
// movd zero-extends, then GOAL sign-extends the FPR's bits into a GPR.
for (const a of [0n, 0x3f800000n, 0x80000000n, 0xbf800000n, 0x7fc00000n, 0xffc00000n]) {
  for (const move of ["float_move", "float_return"]) same(u(e[move](garbage | a)), u(i(a)), move + " " + a);
}
const values = [0, -0, 1, -1, 1e-45, -1e-45, 3.4e38, Infinity, -Infinity, NaN].map(Math.fround);
for (const a of values) {
  for (const b of values) {
    // Both targets take < and <= on unordered. Only x86 je also does, and only its jne doesn't.
    const nan = Number.isNaN(a) || Number.isNaN(b);
    const taken = {lt: nan || a < b, le: nan || a <= b, gt: a > b, ge: a >= b};
    for (const [profile, eq] of [["x86", nan || a === b], ["arm64", a === b]]) {
      for (const [key, expected] of Object.entries({...taken, eq, ne: !eq})) {
        same(e[profile + "_" + key](garbage | bits(a), garbage | bits(b)), Number(expected),
             profile + " " + key + " on " + a + ", " + b);
      }
    }
  }
}
console.log(count, "Wasm arithmetic checks passed");
"""


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    source = OUT / "arithmetic.c"
    source.write_text("\n".join(driver()), encoding="utf-8")
    compile_c(find_clang(), source, OUT / "arithmetic.wasm")
    subprocess.run(["node", "-"], input=CHECKS, text=True, cwd=OUT, check=True)
