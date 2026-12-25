// Run: node tools/goal_wasm/test_engine.mjs
// Independent raw-archive QA suite for Jak 1 GAME.CGO prefix loading in
// out/goal-wasm/loader.wasm against local out/jak1/iso/KERNEL.CGO and GAME.CGO.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const loaderPath = path.join(root, "out/goal-wasm/loader.wasm");
const kernelPath = path.join(root, "out/jak1/iso/KERNEL.CGO");
const gamePath = path.join(root, "out/jak1/iso/GAME.CGO");

const wasmModule = new WebAssembly.Module(readFileSync(loaderPath));
const kernelBuf = readFileSync(kernelPath);
const gameBuf = readFileSync(gamePath);

const SCRATCH = 120000;
const KERNEL_UNIT_COUNT = 8;
const N_SEG = 3;

const LINK_END = 0;
const LINK_SYMBOL = 1;
const LINK_TYPE = 2;
const LINK_DIST_64 = 3;
const LINK_DIST_32 = 4;
const LINK_PTR = 5;

const FIRST_FOUR_SPECS = [
  { name: "types-h", size: 717, patches: [14, 5, 0, 4, 0] },
  { name: "vu1-macros", size: 3923, patches: [39, 34, 0, 34, 0] },
  { name: "math", size: 4276, patches: [59, 27, 0, 38, 0] },
  { name: "vector-h", size: 23570, patches: [376, 213, 0, 225, 0] },
];

// IEEE-754 float32 of 1.418091058731079 masked with #x3F800000 | (bits & #x007FFFFF) (math.gc:125-134).
const MATH_VU_REG_R_INIT = 0x3fb58402;
const MATH_RANDOM_GEN_SEED = 0x666edd1e;

// ---------------------------------------------------------------------------
// Independent raw DGO/CGO and OpenGOAL v3 x86 object parser
// ---------------------------------------------------------------------------

function readFixedName(buf, start, width = 60) {
  const slice = buf.subarray(start, start + width);
  const nul = slice.indexOf(0);
  assert(nul > 0, `invalid fixed name at offset ${start}`);
  for (let i = 0; i < nul; i++) {
    assert(slice[i] > 0x20 && slice[i] < 0x7f, `non-printable byte in name at ${start + i}`);
  }
  for (let i = nul; i < width; i++) {
    assert.equal(slice[i], 0, `non-zero name padding at ${start + i}`);
  }
  return slice.subarray(0, nul).toString("ascii");
}

function parseDgoRaw(buf, expectedArchiveName) {
  assert(buf.length >= 64, `archive too small: ${buf.length}`);
  const count = buf.readUInt32LE(0);
  const archiveName = readFixedName(buf, 4, 60);
  if (expectedArchiveName !== undefined) {
    assert.equal(archiveName, expectedArchiveName, "archive header name mismatch");
  }
  const entries = [];
  let pos = 64;
  for (let i = 0; i < count; i++) {
    assert(pos + 64 <= buf.length, `truncated entry header ${i}`);
    const size = buf.readUInt32LE(pos);
    const name = readFixedName(buf, pos + 4, 60);
    const dataOffset = pos + 64;
    assert.equal(dataOffset & 15, 0, `unaligned payload for ${name}`);
    assert(dataOffset + size <= buf.length, `truncated payload for ${name}`);
    const bytes = Buffer.from(buf.subarray(dataOffset, dataOffset + size));
    entries.push({ index: i, name, size, headerOffset: pos, dataOffset, bytes });
    pos = dataOffset + size;
    while (pos & 15) {
      assert(pos < buf.length, `truncated alignment padding after ${name}`);
      assert.equal(buf[pos], 0, `non-zero alignment padding after ${name} at ${pos}`);
      pos++;
    }
  }
  assert.equal(pos, buf.length, `trailing bytes in ${archiveName}: ${buf.length - pos}`);
  return { archiveName, count, entries };
}

function parseV3ObjectRaw(obj) {
  assert(obj.length >= 68, `v3 object too small: ${obj.length}`);
  assert.equal(obj.subarray(0, 4).toString("latin1"), "GOAL", "bad v3 magic");
  assert.equal(obj.readUInt16LE(4), 1, "unexpected GOAL major version");
  assert.equal(obj.readUInt32LE(8), 3, "unexpected object version");
  assert.equal(obj.readUInt32LE(12), N_SEG, "unexpected segment count");

  const linkBlockLength = obj.readUInt32LE(64);
  assert(linkBlockLength >= 68 && linkBlockLength <= obj.length, "invalid link_block_length");

  const linkInfos = [];
  const codeInfos = [];
  for (let s = 0; s < N_SEG; s++) {
    linkInfos.push({ offset: obj.readUInt32LE(16 + s * 8), size: obj.readUInt32LE(20 + s * 8) });
    codeInfos.push({ offset: obj.readUInt32LE(40 + s * 8), size: obj.readUInt32LE(44 + s * 8) });
  }

  // ObjectGenerator packs both link tables and code segments top-level first (2, 1, 0).
  let linkAt = 68;
  let codeAt = linkBlockLength;
  for (let s = N_SEG - 1; s >= 0; s--) {
    assert.equal(linkInfos[s].offset, linkAt - 4, `non-contiguous link table for seg ${s}`);
    assert(linkInfos[s].size <= linkBlockLength - linkAt, `link table OOB for seg ${s}`);
    linkAt += linkInfos[s].size;
    assert.equal(codeInfos[s].offset, codeAt - linkBlockLength, `non-contiguous code for seg ${s}`);
    assert(codeInfos[s].size <= obj.length - codeAt, `code segment OOB for seg ${s}`);
    codeAt += codeInfos[s].size;
  }
  assert.equal(linkAt, linkBlockLength, "link tables do not fill link block");
  assert.equal(codeAt, obj.length, "code segments do not fill object");

  const siteCounts = [0, 0, 0, 0, 0, 0];
  const symbols = new Set();
  const types = new Map();

  for (let s = 0; s < N_SEG; s++) {
    const start = 4 + linkInfos[s].offset;
    const end = start + linkInfos[s].size;
    const segSize = codeInfos[s].size;
    let p = start;
    let sawEnd = false;
    while (p < end) {
      const tag = obj[p++];
      if (tag === LINK_END) {
        sawEnd = true;
        break;
      }
      if (tag === LINK_SYMBOL || tag === LINK_TYPE) {
        const nameStart = p;
        while (p < end && obj[p] !== 0) p++;
        assert(p < end && p > nameStart, `bad link name in seg ${s}`);
        const name = obj.subarray(nameStart, p).toString("ascii");
        p++;
        let methods = 0;
        if (tag === LINK_TYPE) {
          assert(p < end, `truncated type method count in seg ${s}`);
          methods = obj[p++];
        }
        assert(p + 4 <= end, `truncated patch count in seg ${s}`);
        const count = obj.readUInt32LE(p);
        p += 4;
        assert(p + count * 4 <= end, `truncated patch offsets in seg ${s}`);
        for (let k = 0; k < count; k++, p += 4) {
          const site = obj.readUInt32LE(p);
          assert(site + 4 <= segSize, `patch offset OOB in seg ${s}`);
        }
        if (tag === LINK_SYMBOL) symbols.add(name);
        else types.set(name, methods);
        if (segSize > 0) siteCounts[tag] += count;
      } else if (tag === LINK_DIST_64 || tag === LINK_DIST_32) {
        assert(p + 13 <= end, `truncated distance record in seg ${s}`);
        const target = obj[p];
        const from = obj.readUInt32LE(p + 1);
        const to = obj.readUInt32LE(p + 5);
        const site = obj.readUInt32LE(p + 9);
        const width = tag === LINK_DIST_64 ? 8 : 4;
        p += 13;
        assert(target < N_SEG && from <= segSize && site + width <= segSize, `bad distance record in seg ${s}`);
        if (codeInfos[target].size > 0) assert(to < codeInfos[target].size, `distance target OOB in seg ${s}`);
        if (segSize > 0) siteCounts[tag]++;
      } else if (tag === LINK_PTR) {
        assert(p + 8 <= end, `truncated pointer record in seg ${s}`);
        const site = obj.readUInt32LE(p);
        const to = obj.readUInt32LE(p + 4);
        p += 8;
        assert(site + 4 <= segSize && to < segSize, `bad pointer record in seg ${s}`);
        if (segSize > 0) siteCounts[tag]++;
      } else {
        assert.fail(`unsupported v3 link tag ${tag} in seg ${s}`);
      }
    }
    assert(sawEnd && p === end, `malformed link table terminator in seg ${s}`);
  }

  return {
    linkBlockLength,
    linkInfos,
    codeInfos,
    segSizes: codeInfos.map((c) => c.size),
    siteCounts,
    symbols,
    types,
  };
}

const kernelArchive = parseDgoRaw(kernelBuf, "KERNEL.CGO");
const gameArchive = parseDgoRaw(gameBuf, "GAME.CGO");
assert(kernelBuf.length <= SCRATCH, "KERNEL.CGO overlaps lookup scratch");

const parsedGameCache = new Map();
function parsedGameEntry(index) {
  if (!parsedGameCache.has(index)) {
    parsedGameCache.set(index, parseV3ObjectRaw(gameArchive.entries[index].bytes));
  }
  return parsedGameCache.get(index);
}

// ---------------------------------------------------------------------------
// Runtime helper & source-based invariants for first 4 GAME.CGO objects
// ---------------------------------------------------------------------------

function createRuntime() {
  const e = new WebAssembly.Instance(wasmModule).exports;
  const bytes = () => new Uint8Array(e.memory.buffer);
  const view = () => new DataView(e.memory.buffer);
  const u16 = (p) => view().getUint16(p, true);
  const u32 = (p) => view().getUint32(p, true);
  const f32 = (p) => view().getFloat32(p, true);
  const copyKernel = (data = kernelBuf) => bytes().set(data, e.archive_ptr());
  const stageEngine = (data) => {
    assert(data.length <= e.engine_capacity(), `payload ${data.length} exceeds engine_capacity ${e.engine_capacity()}`);
    bytes().set(data, e.engine_ptr());
  };
  const trySym = (name) => {
    const ptr = e.archive_ptr() + SCRATCH;
    bytes().set(Buffer.from(`${name}\0`, "ascii"), ptr);
    return e.lookup(ptr, 1);
  };
  const sym = (name) => {
    const addr = trySym(name);
    assert.notEqual(addr, 0, `missing symbol ${name}`);
    return addr;
  };
  const val = (name) => u32(sym(name));
  const tryVal = (name) => {
    const addr = trySym(name);
    return addr ? u32(addr) : 0;
  };
  const method = (typeName, id) => u32(val(typeName) + 16 + id * 4);
  return { e, bytes, u16, u32, f32, copyKernel, stageEngine, trySym, sym, val, tryVal, method };
}

function assertEngineExports(e) {
  for (const name of [
    "boot", "archive_ptr", "lookup", "unit_patches", "dispatch",
    "engine_ptr", "engine_capacity", "engine_load", "engine_count", "engine_limit",
    "engine_lerp", "engine_seek", "engine_next",
  ]) {
    assert.equal(typeof e[name], "function", `missing export ${name}`);
  }
}

function assertUnitPatches(e, gameIndex, expectedCounts) {
  for (let kind = 1; kind <= 5; kind++) {
    assert.equal(
      e.unit_patches(KERNEL_UNIT_COUNT + gameIndex, kind),
      expectedCounts[kind],
      `unit_patches(8 + ${gameIndex}, ${kind}) mismatch`,
    );
  }
}

function assertUnitPatchesZero(e, gameIndex) {
  for (let kind = 1; kind <= 5; kind++) {
    assert.equal(
      e.unit_patches(KERNEL_UNIT_COUNT + gameIndex, kind),
      0,
      `expected zero unit_patches(8 + ${gameIndex}, ${kind})`,
    );
  }
}

function assertFuncTagged(rt, addr, label) {
  assert(addr >= 4 && addr < rt.e.memory.buffer.byteLength, `${label}: invalid function address 0x${addr.toString(16)}`);
  const funcType = rt.u32(rt.val("identity") - 4);
  assert.notEqual(funcType, 0, "identity missing function type tag");
  assert.equal(rt.u32(addr - 4), funcType, `${label}: missing function type tag`);
}

function assertTypeLayout(rt, name, parent, size, heapBase, methodCount, { hasInspect = true } = {}) {
  const t = rt.val(name);
  assert(t >= 4 && t + 16 + methodCount * 4 <= rt.e.memory.buffer.byteLength, `type ${name} out of bounds`);
  assert.equal(rt.u32(t - 4), rt.val("type"), `${name}: basic tag must be type`);
  assert.equal(rt.u32(t), rt.sym(name), `${name}: symbol field`);
  assert.equal(rt.u32(t + 4), rt.val(parent), `${name}: parent must be ${parent}`);
  assert.equal(rt.u16(t + 8), size, `${name}: size`);
  assert.equal(rt.u16(t + 10), (size + 15) & ~15, `${name}: padded size`);
  assert.equal(rt.u16(t + 12), heapBase, `${name}: heap_base`);
  assert.equal(rt.u16(t + 14), methodCount, `${name}: method count`);
  if (hasInspect) {
    assertFuncTagged(rt, rt.method(name, 3), `${name}.inspect`);
  }
  return t;
}

// Sentinel symbols that must be uninitialized (0 or unresolved) before their unit loads.
// Check both allocated and static data. Some names can already be known to
// earlier units before their initializer sets the symbol's value.
const UNIT_SENTINELS = {
  "types-h": ["time-frame", "part-id"],
  "vu1-macros": ["transform-regs", "*transform-regs*"],
  math: ["rgba", "xyzw", "xyzwh", "random-generator", "*_vu-reg-R_*", "*random-generator*"],
  "vector-h": ["bit-array", "vector", "vector-array", "box8s-array", "*null-vector*", "*identity-vector*", "*zero-vector*"],
  matrix: ["*identity-matrix*"],
  trigonometry: ["*sin-poly-vec*"],
  "dma-disasm": ["*vif-disasm-table*"],
  "pckernel-h": ["*pc-temp-string*", "*entity-debug-inspect*"],
  "pckernel-impl": ["*mood-override-table*"],
  pad: ["*cpad-list*", "*cpad-history-list*"],
  gs: ["*default-regs-buffer*", "*fog-color*"],
  "display-h": ["*pre-draw-hook*", "*post-draw-hook*"],
  vector: ["vector-identity!"],
};

function assertUnitUninitialized(rt, index) {
  const sentinels = UNIT_SENTINELS[gameArchive.entries[index].name];
  if (!sentinels) return;
  for (const name of sentinels) {
    assert.equal(rt.tryVal(name), 0, `${name} must be uninitialized before GAME[${index}] loads`);
  }
}

// Source-based checks for [0] types-h, [1] vu1-macros, [2] math, [3] vector-h.
const UNIT_CHECKS = [
  // [0] engine/util/types-h.gc
  (rt) => {
    const int64Type = rt.val("int64");
    const uint32Type = rt.val("uint32");
    assert.equal(rt.u32(int64Type - 4), rt.val("type"), "int64 must be a bootstrapped type");
    assert.equal(rt.u32(uint32Type - 4), rt.val("type"), "uint32 must be a bootstrapped type");
    assertTypeLayout(rt, "time-frame", "int64", 8, 0, 9);
    assertTypeLayout(rt, "part-id", "uint32", 4, 0, 9);
  },

  // [1] engine/ps2/vu1-macros.gc
  (rt) => {
    assertTypeLayout(rt, "transform-regs", "structure", 496, 0, 9);
    const regs = rt.val("*transform-regs*");
    assert(regs > 0 && (regs & 15) === 0, `*transform-regs* must be non-null and 16-byte aligned (got 0x${regs.toString(16)})`);
    assert(regs + 496 <= rt.e.memory.buffer.byteLength, "*transform-regs* exceeds linear memory");
    const slice = rt.bytes().subarray(regs, regs + 496);
    assert(slice.every((b) => b === 0), "*transform-regs* static storage must be zero-initialized");
  },

  // [2] engine/math/math.gc
  (rt, { heapBefore } = {}) => {
    assertTypeLayout(rt, "rgba", "uint32", 4, 0, 9);
    assertTypeLayout(rt, "xyzw", "uint128", 16, 0, 9, { hasInspect: false });
    assertTypeLayout(rt, "xyzwh", "uint128", 16, 0, 9, { hasInspect: false });
    assertTypeLayout(rt, "random-generator", "basic", 8, 0, 9);

    // (rand-vu-init 1.418091058731079) executed during top-level initialization.
    assert.equal(rt.val("*_vu-reg-R_*"), MATH_VU_REG_R_INIT, "*_vu-reg-R_* must be seeded by rand-vu-init");

    // (define *random-generator* (new 'global 'random-generator)) + seed = #x666edd1e.
    const rg = rt.val("*random-generator*");
    assert(rg >= 4 && (rg & 15) === 4, `*random-generator* must be a basic pointer (got 0x${rg.toString(16)})`);
    assert.equal(rt.u32(rg - 4), rt.val("random-generator"), "*random-generator* type tag");
    assert.equal(rt.u32(rg), MATH_RANDOM_GEN_SEED, "*random-generator*.seed");
    if (heapBefore !== undefined && typeof rt.e.heap_used === "function") {
      assert(rt.e.heap_used(0) >= heapBefore + 8, "*random-generator* must allocate from global heap");
    }

    for (const fnName of [
      "truncate", "integral?", "fractional-part", "log2", "seek", "lerp",
      "lerp-scale", "lerp-clamp", "seekl", "rand-vu-init", "rand-vu",
      "rand-vu-nostep", "rand-vu-float-range", "rand-vu-percent?",
      "rand-vu-int-range", "rand-vu-int-count", "rand-uint31-gen",
    ]) {
      assertFuncTagged(rt, rt.val(fnName), `math:${fnName}`);
    }
    if (typeof rt.e.callable === "function") {
      assert.equal(rt.e.callable(rt.val("rand-vu-init")), 1, "rand-vu-init must be callable");
    }
  },

  // [3] engine/math/vector-h.gc
  (rt) => {
    assertTypeLayout(rt, "bit-array", "basic", 13, 0, 13);
    assert.notEqual(rt.method("bit-array", 0), rt.method("basic", 0), "bit-array overrides new");
    for (const slot of [0, 3, 4, 5, 9, 10, 11, 12]) {
      assertFuncTagged(rt, rt.method("bit-array", slot), `bit-array.method[${slot}]`);
    }

    for (const [name, parent, size, heapBase, count, opts] of [
      ["vector4ub", "structure", 4, 0, 9],
      ["vector4b", "structure", 4, 0, 9],
      ["vector2h", "structure", 4, 0, 9],
      ["vector2uh", "structure", 4, 0, 9],
      ["vector3h", "structure", 6, 0, 9],
      ["vector2w", "structure", 8, 0, 9],
      ["vector3w", "structure", 12, 0, 9],
      ["vector4w", "structure", 16, 0, 9],
      ["vector4w-2", "structure", 32, 0, 9],
      ["vector4w-3", "structure", 48, 0, 9],
      ["vector4w-4", "structure", 64, 0, 9],
      ["vector4h", "structure", 8, 0, 9],
      ["vector8h", "structure", 16, 0, 9],
      ["vector16b", "structure", 16, 0, 9],
      ["vector", "structure", 16, 0, 9],
      ["vector4s-3", "structure", 48, 0, 9],
      ["vector-array", "inline-array-class", 16, 16, 9],
      ["rgbaf", "vector", 16, 0, 9],
      ["plane", "vector", 16, 0, 9],
      ["sphere", "vector", 16, 0, 9],
      ["isphere", "vec4s", 16, 0, 9, { hasInspect: false }],
      ["box8s", "structure", 32, 0, 9],
      ["box8s-array", "inline-array-class", 16, 32, 9],
      ["cylinder", "structure", 40, 0, 11],
      ["cylinder-flat", "structure", 40, 0, 11],
      ["vertical-planes", "structure", 64, 0, 9],
      ["vertical-planes-array", "basic", 16, 0, 9],
      ["qword", "structure", 16, 0, 9],
      ["vector3s", "structure", 12, 0, 9],
    ]) {
      assertTypeLayout(rt, name, parent, size, heapBase, count, opts);
    }

    // Custom print methods and inheritance from vector / vec4s.
    assertFuncTagged(rt, rt.method("vector4w", 2), "vector4w.print");
    const vecPrint = rt.method("vector", 2);
    assertFuncTagged(rt, vecPrint, "vector.print");
    for (const sub of ["rgbaf", "plane", "sphere"]) {
      assert.equal(rt.method(sub, 2), vecPrint, `${sub} must inherit vector.print`);
      assert.notEqual(rt.method(sub, 3), rt.method("vector", 3), `${sub} overrides inspect`);
    }
    assert.equal(rt.method("isphere", 2), rt.method("vec4s", 2), "isphere inherits vec4s.print");
    assert.equal(rt.method("isphere", 3), rt.method("vec4s", 3), "isphere inherits vec4s.inspect");

    // cylinder / cylinder-flat declare slots 9 and 10; bodies are not loaded until cylinder.o.
    for (const cyl of ["cylinder", "cylinder-flat"]) {
      assert.equal(rt.method(cyl, 9), 0, `${cyl} slot 9 unbound before cylinder.o`);
      assert.equal(rt.method(cyl, 10), 0, `${cyl} slot 10 unbound before cylinder.o`);
    }

    // Static vectors (vector-h.gc:205-217, 507).
    const seenAddrs = new Set();
    for (const [name, expected] of [
      ["*null-vector*", [0, 0, 0, 1]],
      ["*identity-vector*", [1, 1, 1, 1]],
      ["*x-vector*", [1, 0, 0, 1]],
      ["*y-vector*", [0, 1, 0, 1]],
      ["*z-vector*", [0, 0, 1, 1]],
      ["*up-vector*", [0, 1, 0, 1]],
      ["*zero-vector*", [0, 0, 0, 0]],
    ]) {
      const addr = rt.val(name);
      assert(addr > 0 && (addr & 15) === 0, `${name} must be non-null and 16-byte aligned`);
      assert(!seenAddrs.has(addr), `${name} must have distinct static storage`);
      seenAddrs.add(addr);
      assert.deepEqual([0, 4, 8, 12].map((o) => rt.f32(addr + o)), expected, `${name} components`);
    }

    for (const fnName of [
      "vector-dot", "vector-dot-vu", "vector4-dot", "vector4-dot-vu",
      "vector+!", "vector-!", "vector-zero!", "vector-reset!", "vector-copy!",
    ]) {
      assertFuncTagged(rt, rt.val(fnName), `vector-h:${fnName}`);
    }
  },
];

function verifyLoadedPrefix(rt, count) {
  assert.equal(rt.e.engine_count(), count);
  for (let i = 0; i < count; i++) {
    assertUnitPatches(rt.e, i, parsedGameEntry(i).siteCounts);
    if (UNIT_CHECKS[i]) UNIT_CHECKS[i](rt);
  }
}

function loadPrefix(rt, count) {
  for (let i = 0; i < count; i++) {
    const entry = gameArchive.entries[i];
    const heapBefore = typeof rt.e.heap_used === "function" ? rt.e.heap_used(0) : undefined;
    rt.stageEngine(entry.bytes);
    assert.equal(rt.e.engine_load(i, entry.size), 0, `engine_load(${i}) [${entry.name}] failed`);
    assert.equal(rt.e.engine_count(), i + 1, `engine_count after loading ${entry.name}`);
    assertUnitPatches(rt.e, i, parsedGameEntry(i).siteCounts);
    if (UNIT_CHECKS[i]) UNIT_CHECKS[i](rt, { heapBefore });
  }
}

// ---------------------------------------------------------------------------
// Tests
// ---------------------------------------------------------------------------

test("raw archive parser validates KERNEL.CGO, GAME.CGO prefix, and zero loader imports", () => {
  assert.deepEqual(WebAssembly.Module.imports(wasmModule), []);
  assert.equal(kernelArchive.count, KERNEL_UNIT_COUNT);
  assert.deepEqual(
    kernelArchive.entries.map((e) => e.name),
    ["gcommon", "gstring-h", "gkernel-h", "gkernel", "pskernel", "gstring", "dgo-h", "gstate"],
  );
  for (const entry of kernelArchive.entries) parseV3ObjectRaw(entry.bytes);

  assert.equal(gameArchive.count, 346);
  for (let i = 0; i < FIRST_FOUR_SPECS.length; i++) {
    const spec = FIRST_FOUR_SPECS[i];
    const entry = gameArchive.entries[i];
    assert.equal(entry.name, spec.name, `GAME.CGO[${i}] name`);
    assert.equal(entry.size, spec.size, `GAME.CGO[${i}] size`);
    const parsed = parsedGameEntry(i);
    assert.deepEqual(parsed.siteCounts.slice(1), spec.patches, `GAME.CGO[${i}] patch counts`);
  }
});

test("existing loader boots KERNEL.CGO, patches all 8 kernel units, and dispatches cleanly", () => {
  const rt = createRuntime();
  const { e } = rt;
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0, "kernel boot failed");
  for (let i = 0; i < KERNEL_UNIT_COUNT; i++) {
    const parsed = parseV3ObjectRaw(kernelArchive.entries[i].bytes);
    for (let kind = 1; kind <= 5; kind++) {
      assert.equal(e.unit_patches(i, kind), parsed.siteCounts[kind], `kernel unit_patches(${i}, ${kind})`);
    }
  }
  assertFuncTagged(rt, rt.val("identity"), "kernel:identity");
  assertTypeLayout(rt, "vec4s", "uint128", 16, 0, 9);
  assertTypeLayout(rt, "inline-array-class", "basic", 16, 0, 9, { hasInspect: true });
  assert.equal(e.dispatch(), 0, "kernel idle dispatch");
});

test("engine exports, bounded staging buffer, and pre-boot guard", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertEngineExports(e);

  const limit = e.engine_limit();
  const cap = e.engine_capacity();
  const ptr = e.engine_ptr();
  assert(Number.isInteger(limit) && limit >= 1 && limit <= gameArchive.count, `invalid engine_limit ${limit}`);
  assert(cap > 0 && ptr > 0 && ptr + cap <= e.memory.buffer.byteLength, "engine staging buffer out of bounds");

  for (let i = 0; i < limit; i++) {
    assert(gameArchive.entries[i].size <= cap, `GAME[${i}] (${gameArchive.entries[i].name}) exceeds engine_capacity`);
  }

  // Pre-boot guard: engine_load must fail and never increment engine_count().
  assert.equal(e.engine_count(), 0);
  rt.stageEngine(gameArchive.entries[0].bytes);
  assert.notEqual(e.engine_load(0, gameArchive.entries[0].size), 0, "engine_load must fail before boot");
  assert.equal(e.engine_count(), 0);
  assertUnitPatchesZero(e, 0);

  // Failed boots keep runtime unbooted.
  rt.copyKernel();
  for (const badLen of [0, kernelBuf.length - 1]) {
    assert.notEqual(e.boot(badLen), 0, `boot(${badLen}) must fail`);
    rt.stageEngine(gameArchive.entries[0].bytes);
    assert.notEqual(e.engine_load(0, gameArchive.entries[0].size), 0, `engine_load after boot(${badLen})`);
    assert.equal(e.engine_count(), 0);
    assertUnitPatchesZero(e, 0);
  }
});

test("valid boot loads GAME.CGO prefix up to engine_limit() in order and verifies globals/types", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertEngineExports(e);

  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0, "kernel boot failed");
  const limit = e.engine_limit();
  const memBefore = e.memory.buffer.byteLength;
  assert.equal(e.engine_count(), 0);
  for (let i = 0; i < limit; i++) {
    assertUnitPatchesZero(e, i);
    assertUnitUninitialized(rt, i);
  }

  for (let i = 0; i < limit; i++) {
    const entry = gameArchive.entries[i];
    const heapBefore = typeof e.heap_used === "function" ? e.heap_used(0) : undefined;
    rt.stageEngine(entry.bytes);
    assert.equal(e.engine_load(i, entry.size), 0, `engine_load(${i}) [${entry.name}]`);
    assert.equal(e.engine_count(), i + 1);
    assertUnitPatches(e, i, parsedGameEntry(i).siteCounts);
    if (UNIT_CHECKS[i]) UNIT_CHECKS[i](rt, { heapBefore });
    // Earlier units remain intact and uninitialized tail stays untouched.
    for (let prev = 0; prev < i; prev++) {
      assertUnitPatches(e, prev, parsedGameEntry(prev).siteCounts);
      if (UNIT_CHECKS[prev]) UNIT_CHECKS[prev](rt);
    }
    for (let next = i + 1; next < limit; next++) {
      assertUnitPatchesZero(e, next);
      assertUnitUninitialized(rt, next);
    }
  }

  assert.equal(e.memory.buffer.byteLength, memBefore, "linear memory grew during engine_load");

  // Past-limit indexes fail without incrementing engine_count().
  const sample = gameArchive.entries[0];
  rt.stageEngine(sample.bytes);
  for (const badIdx of [limit, limit + 1, 0xffffffff]) {
    assert.notEqual(e.engine_load(badIdx, sample.size), 0, `past-limit index ${badIdx}`);
    assert.equal(e.engine_count(), limit);
  }
});

test("wrong-order loads, duplicate loads, and invalid lengths do not increment engine_count()", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertEngineExports(e);
  const limit = e.engine_limit();
  const cap = e.engine_capacity();

  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);

  // Out-of-order and out-of-range calls at count 0.
  if (limit >= 2) {
    rt.stageEngine(gameArchive.entries[1].bytes);
    assert.notEqual(e.engine_load(1, gameArchive.entries[1].size), 0, "loading index 1 before 0");
    assert.equal(e.engine_count(), 0);
    assertUnitPatchesZero(e, 1);

    rt.stageEngine(gameArchive.entries[0].bytes);
    assert.notEqual(e.engine_load(1, gameArchive.entries[0].size), 0, "index 1 with payload 0");
    assert.equal(e.engine_count(), 0);
  }
  rt.stageEngine(gameArchive.entries[0].bytes);
  for (const badIdx of [limit, limit + 1, 0xffffffff]) {
    assert.notEqual(e.engine_load(badIdx, gameArchive.entries[0].size), 0, `bad index ${badIdx}`);
    assert.equal(e.engine_count(), 0);
  }

  // Invalid lengths on index 0.
  const entry0 = gameArchive.entries[0];
  rt.stageEngine(entry0.bytes);
  const badLens = [0, 67, entry0.size - 1, cap + 1, 0xffffffff];
  if (entry0.size + 1 <= cap) badLens.push(entry0.size + 1);
  for (const len of badLens) {
    assert.notEqual(e.engine_load(0, len), 0, `bad length ${len} on index 0`);
    assert.equal(e.engine_count(), 0);
    assertUnitPatchesZero(e, 0);
  }

  // Clean boot, load index 0, then test duplicate load, skipped index, and wrong payload.
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);
  loadPrefix(rt, 1);

  rt.stageEngine(entry0.bytes);
  assert.notEqual(e.engine_load(0, entry0.size), 0, "reloading index 0 must fail");
  assert.equal(e.engine_count(), 1, "reloading index 0 incremented engine_count");

  if (limit >= 3) {
    rt.copyKernel();
    assert.equal(e.boot(kernelBuf.length), 0);
    loadPrefix(rt, 1);
    rt.stageEngine(gameArchive.entries[2].bytes);
    assert.notEqual(e.engine_load(2, gameArchive.entries[2].size), 0, "skipping index 1 must fail");
    assert.equal(e.engine_count(), 1, "skipped index incremented engine_count");
    assertUnitPatchesZero(e, 2);
  }

  if (limit >= 2) {
    rt.copyKernel();
    assert.equal(e.boot(kernelBuf.length), 0);
    loadPrefix(rt, 1);
    rt.stageEngine(entry0.bytes);
    assert.notEqual(e.engine_load(1, entry0.size), 0, "mismatched payload for index 1 must fail");
    assert.equal(e.engine_count(), 1, "mismatched payload incremented engine_count");
    assertUnitPatchesZero(e, 1);
  }
});

test("one-bit corruption in every prefix entry fails without incrementing engine_count() and recovers after reboot", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertEngineExports(e);
  const limit = e.engine_limit();

  for (let i = 0; i < limit; i++) {
    const entry = gameArchive.entries[i];
    const parsed = parsedGameEntry(i);
    const flipOffsets = [
      ["magic", 0],
      ["code", Math.min(parsed.linkBlockLength + 4, entry.size - 1)],
      ["tail", entry.size - 1],
    ];

    for (const [label, offset] of flipOffsets) {
      rt.copyKernel();
      assert.equal(e.boot(kernelBuf.length), 0);
      loadPrefix(rt, i);

      const corrupted = Buffer.from(entry.bytes);
      corrupted[offset] ^= 1;
      rt.stageEngine(corrupted);
      assert.notEqual(
        e.engine_load(i, corrupted.length),
        0,
        `1-bit ${label} corruption at GAME[${i}] (${entry.name}) offset ${offset} must fail`,
      );
      assert.equal(
        e.engine_count(), i,
        `1-bit ${label} corruption at GAME[${i}] incremented engine_count to ${e.engine_count()}`,
      );
      assertUnitPatchesZero(e, i);
      assertUnitUninitialized(rt, i);
    }

    // Clean retry after kernel reboot must load the entire supported prefix.
    rt.copyKernel();
    assert.equal(e.boot(kernelBuf.length), 0, `clean reboot after GAME[${i}] corruption`);
    assert.equal(e.engine_count(), 0);
    for (let j = 0; j < limit; j++) assertUnitPatchesZero(e, j);
    loadPrefix(rt, limit);
    verifyLoadedPrefix(rt, limit);
  }
});

test("clean kernel reboot resets engine state and allows clean reload", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertEngineExports(e);
  const limit = e.engine_limit();

  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);
  const memBefore = e.memory.buffer.byteLength;
  loadPrefix(rt, limit);
  verifyLoadedPrefix(rt, limit);

  // Rebooting kernel on the same instance must clear engine_count, patches, and engine globals.
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0, "second kernel boot");
  assert.equal(e.engine_count(), 0, "kernel reboot must reset engine_count");
  for (let i = 0; i < limit; i++) {
    assertUnitPatchesZero(e, i);
    assertUnitUninitialized(rt, i);
  }

  // Reloading after reboot succeeds cleanly with zero memory growth.
  loadPrefix(rt, limit);
  verifyLoadedPrefix(rt, limit);
  assert.equal(e.memory.buffer.byteLength, memBefore, "memory grew across reboot/reload");
});

test("repeated dispatch after loaded engine prefix preserves state and memory bounds", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertEngineExports(e);
  const limit = e.engine_limit();

  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);
  loadPrefix(rt, limit);
  verifyLoadedPrefix(rt, limit);

  const memBefore = e.memory.buffer.byteLength;
  const heap0Before = typeof e.heap_used === "function" ? e.heap_used(0) : null;
  const heap1Before = typeof e.heap_used === "function" ? e.heap_used(1) : null;

  for (let i = 0; i < 10; i++) {
    assert.equal(e.dispatch(), 0, `dispatch #${i + 1} after engine prefix`);
    assert.equal(e.engine_count(), limit);
    if (typeof e.visited === "function") assert.equal(e.visited(), 6);
    if (typeof e.events === "function") {
      assert.equal(e.events(2), i + 1);
      assert.equal(e.events(0), 0);
    }
  }

  verifyLoadedPrefix(rt, limit);
  assert.equal(e.memory.buffer.byteLength, memBefore, "linear memory grew on repeated dispatch");
  if (heap0Before !== null) assert.equal(e.heap_used(0), heap0Before, "global heap grew on idle dispatch");
  if (heap1Before !== null) assert.equal(e.heap_used(1), heap1Before, "debug heap grew on idle dispatch");
});

test("math calls and engine symbols are unavailable before installation and after a failed reboot", () => {
  const rt = createRuntime();
  const { e } = rt;
  const unavailable = () => {
    assert.equal(rt.trySym("*random-generator*"), 0);
    assert.throws(() => e.engine_lerp(1, 2, .5), WebAssembly.RuntimeError);
    assert.throws(() => e.engine_seek(1, 2, 1), WebAssembly.RuntimeError);
    assert.throws(() => e.engine_next(), WebAssembly.RuntimeError);
  };
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);
  loadPrefix(rt, 2);
  unavailable();
  const math = gameArchive.entries[2];
  rt.stageEngine(math.bytes);
  assert.equal(e.engine_load(2, math.size), 0);
  assert.equal(e.engine_lerp(1, 2, .5), 1.5);
  assert.equal(e.engine_seek(1, 2, 1), 2);
  assert.equal(e.engine_next(), 2021055633);
  assert.notEqual(e.boot(kernelBuf.length - 1), 0);
  assert.equal(e.engine_count(), 0);
  unavailable();
});

test("a trapped engine initializer requires a clean boot before more calls", () => {
  const rt = createRuntime();
  const { e } = rt;
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);
  const gs = gameArchive.entries.find(entry => entry.name === "gs");
  loadPrefix(rt, gs.index);
  // Replace the dma-buffer constructor with an uncompiled native address.
  // The unmodified gs payload must trap when it tries to allocate its buffer.
  const disabled = rt.val("mem-print");
  assert(disabled && !e.callable(disabled));
  const method = rt.val("dma-buffer") + 16;
  new DataView(e.memory.buffer).setUint32(method, disabled, true);
  rt.stageEngine(gs.bytes);
  assert.throws(() => e.engine_load(gs.index, gs.size), WebAssembly.RuntimeError);
  assert.equal(e.engine_count(), gs.index);
  assert.notEqual(e.engine_load(gs.index, gs.size), 0);
  assert.notEqual(e.dispatch(), 0);
  assert.equal(e.queue_work(1), 0);
  assert.throws(() => e.engine_next(), WebAssembly.RuntimeError);
  assert.equal(e.boot(kernelBuf.length), 0);
  loadPrefix(rt, e.engine_limit());
  assert.notEqual(rt.method("dma-buffer", 0), disabled);
  assert.equal(e.dispatch(), 0);
});
