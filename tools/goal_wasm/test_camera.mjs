// Run: node tools/goal_wasm/test_camera.mjs
// Independent QA suite for Jak 1 math-camera startup and
// camera_update(wide) in out/goal-wasm/loader.wasm against local
// out/jak1/iso/KERNEL.CGO, out/jak1/iso/GAME.CGO, and out/goal-wasm/objects.json.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const loaderPath = path.join(root, "out/goal-wasm/loader.wasm");
const kernelPath = path.join(root, "out/jak1/iso/KERNEL.CGO");
const gamePath = path.join(root, "out/jak1/iso/GAME.CGO");
const scanPath = path.join(root, "out/goal-wasm/objects.json");

const wasmModule = new WebAssembly.Module(readFileSync(loaderPath));
const kernelBuf = readFileSync(kernelPath);
const gameBuf = readFileSync(gamePath);
const objectIR = JSON.parse(readFileSync(scanPath, "utf8"));

const SCRATCH = 120000;
const KERNEL_UNIT_COUNT = 8;
const N_SEG = 3;
const MATH_CAMERA_H_INDEX = 44;
const MATH_CAMERA_INDEX = 45;
const TARGET_ENGINE_LIMIT = 46; // covers GAME.CGO[0..45] through math-camera

const LINK_END = 0;
const LINK_SYMBOL = 1;
const LINK_TYPE = 2;
const LINK_DIST_64 = 3;
const LINK_DIST_32 = 4;
const LINK_PTR = 5;

// Field offsets relative to a GOAL basic pointer (4 bytes past type tag)
// or structure pointer, grounded in math-camera-h.gc, math-camera.gc, and
// compiler IR in out/goal-wasm/objects.json.
const CAM_OFF = {
  d: 0,
  f: 4,
  fov: 8,
  xRatio: 12,
  yRatio: 16,
  xPix: 20,
  xClip: 24,
  xClipRatioIn: 28,
  xClipRatioOver: 32,
  yPix: 36,
  yClip: 40,
  yClipRatioIn: 44,
  yClipRatioOver: 48,
  cullInfo: 52,
  fogStart: 116,
  fogEnd: 120,
  fogMax: 124,
  fogMin: 128,
  reset: 132,
  smoothStep: 136,
  smoothT: 140,
  perspective: 156,
  isometric: 220,
  sprite2d: 284,
  sprite2dHvdf: 348,
  cameraRot: 364,
  invCameraRot: 428,
  invCameraRotSmooth: 492,
  invCameraRotSmoothFrom: 556,
  cameraTemp: 572,
  prevCameraTemp: 636,
  hmgeScale: 700,
  invHmgeScale: 716,
  hvdfOff: 732,
  guard: 748,
  visGifs: 764,
  pfog0: 828,
  pfog1: 832,
  trans: 844,
  plane: 860,
  guardPlane: 924,
  shrubMat: 988,
  fovCorrectionFactor: 1052,
};

const CULL_OFF = {
  xFact: 0,
  yFact: 4,
  zFact: 8,
  camRadius: 12,
  camX: 16,
  camY: 20,
  xzDirAx: 24,
  xzDirAz: 28,
  xzDirBx: 32,
  xzDirBz: 36,
  xzCrossAb: 40,
  yzDirAy: 44,
  yzDirAz: 48,
  yzDirBy: 52,
  yzDirBz: 56,
  yzCrossAb: 60,
};

const FOG_CORR_OFF = {
  fogEnd: 0,
  fogStart: 4,
};

// pc-settings-jak1.cheats offset (uint64) and mirror cheat bit (bit 8 = 0x100)
// read directly in math-camera.gc line 215 (#when PC_PORT).
const PC_SETTINGS_CHEATS_OFF = 396;
const PC_CHEAT_MIRROR_MASK = 0x100n;

// Exact bit patterns grounded in math-camera.gc & compiler IR:
const FLT_MAX_BITS = 0x7f7fffff;
const NEG_FLT_MAX_BITS = 0xff7fffff;
// PC port 1-ULP z-buffer hack: #x4b002032 -> #x4b002031 (8396849.0f).
const ISOMETRIC_Z_PC_HACK_BITS = 0x4b002031;

// ---------------------------------------------------------------------------
// Float32 bit helpers and exact GOAL math oracle (trigonometry.gc + math-camera.gc)
// ---------------------------------------------------------------------------

const f32 = Math.fround;
const _f32Scratch = new ArrayBuffer(4);
const _f32View = new Float32Array(_f32Scratch);
const _u32View = new Uint32Array(_f32Scratch);

function f2bits(x) {
  _f32View[0] = x;
  return _u32View[0];
}

function bits2f(bits) {
  _u32View[0] = bits >>> 0;
  return _f32View[0];
}

function hex32(bits) {
  return "0x" + (bits >>> 0).toString(16).padStart(8, "0");
}

function ulpDistance(a, b) {
  const ba = f2bits(a);
  const bb = f2bits(b);
  if (ba === bb) return 0;
  if (Number.isNaN(a) || Number.isNaN(b)) return Infinity;
  if (!Number.isFinite(a) || !Number.isFinite(b)) return Infinity;
  const oa = (ba & 0x80000000) ? (~ba >>> 0) : ((ba | 0x80000000) >>> 0);
  const ob = (bb & 0x80000000) ? (~bb >>> 0) : ((bb | 0x80000000) >>> 0);
  return Math.abs(oa - ob);
}

function assertF32Ulps(actual, expected, maxUlps, label) {
  const a = f32(actual);
  const e = f32(expected);
  if (Number.isNaN(e)) {
    assert(Number.isNaN(a), `${label}: expected NaN, got ${a} (${hex32(f2bits(a))})`);
    return;
  }
  if (!Number.isFinite(e)) {
    assert.equal(a, e, `${label}: expected ${e}, got ${a}`);
    return;
  }
  if (e === 0 && maxUlps === 0) {
    assert.equal(
      f2bits(a),
      f2bits(e),
      `${label}: zero sign mismatch actual=${hex32(f2bits(a))} expected=${hex32(f2bits(e))}`,
    );
    return;
  }
  const d = ulpDistance(a, e);
  assert(
    d <= maxUlps,
    `${label}: actual=${a} (${hex32(f2bits(a))}) expected=${e} (${hex32(f2bits(e))}) ulps=${d} > ${maxUlps}`,
  );
}

// OpenGOAL guarded single-precision division (matches PS2 EE FPU / compiled IR):
// when divisor == 0.0, returns +/-FLT_MAX with sign = sign(a) ^ sign(b).
function goalDiv(a, b) {
  a = f32(a);
  b = f32(b);
  if (b === 0) {
    const bits = (FLT_MAX_BITS ^ (f2bits(a) & 0x80000000) ^ (f2bits(b) & 0x80000000)) >>> 0;
    return bits2f(bits);
  }
  return f32(a / b);
}

// OpenGOAL sqrtf macro: sqrt(|x|) (matches PS2 sqrt.s / compiled IR branch >= 0).
function goalSqrt(x) {
  x = f32(x);
  return f32(Math.sqrt(x >= 0 ? x : f32(-x)));
}

// Exact float32 evaluation of trigonometry.gc sin / cos / tan.
function goalSin(arg0) {
  const i = Math.trunc(f32(arg0));
  const wrapped = (i << 16) >> 16; // (sar (shl (the int arg0) 48) 48)
  const r = f32(f32(0.000095873795) * f32(wrapped));
  const r2 = f32(r * r);
  const r3 = f32(r * r2);
  let acc = f32(f32(0.999998) * r);
  acc = f32(acc + f32(f32(-0.16666014) * r3));
  const r5 = f32(r3 * r2);
  acc = f32(acc + f32(f32(0.008326521) * r5));
  const r7 = f32(r5 * r2);
  acc = f32(acc + f32(f32(-0.0001956241) * r7));
  const r9 = f32(r7 * r2);
  acc = f32(acc + f32(f32(0.0000023042373) * r9));
  return acc;
}

function goalCos(arg0) {
  return goalSin(f32(f32(16384.0) + f32(arg0)));
}

function goalTan(arg0) {
  return goalDiv(goalSin(arg0), goalCos(arg0));
}

// Complete reference model of update-math-camera when *pc-settings* == #f
// (so with-pc is skipped, while the unguarded PC_PORT mirror-cheat check still
// reads *(u64*)(*pc-settings* + 396) & 0x100).
function computeExpectedCamera({
  d = 1024.0,
  f = 40960000.0,
  fov = 11650.845,
  xPix = 256.0,
  xClip = 1024.0,
  yPix = 112.0,
  yClip = 448.0,
  fogStart = 40960.0,
  fogEnd = 819200.0,
  fogMax = 255.0,
  fogMin = 150.0,
  fovCorrectionFactor = 0.0,
  prevPfog0 = 0.0,
  wide = false,
  mirrorActive = false,
} = {}) {
  d = f32(d);
  f = f32(f);
  fov = f32(fov);
  xPix = f32(xPix);
  xClip = f32(xClip);
  yPix = f32(yPix);
  yClip = f32(yClip);
  fogStart = f32(fogStart);
  fogEnd = f32(fogEnd);
  fogMax = f32(fogMax);
  fogMin = f32(fogMin);
  fovCorrectionFactor = f32(fovCorrectionFactor);
  prevPfog0 = f32(prevPfog0);

  const xRatio = goalTan(f32(f32(0.5) * fov));
  const aspect = wide ? goalDiv(16.0, 9.0) : goalDiv(4.0, 3.0);
  const yRatio = f32(goalDiv(1.0, aspect) * xRatio);

  // cull-info
  const yThing = goalDiv(f32(1.0 + f32(f32(4.0 * yRatio) * yRatio)), f32(1.0 + f32(yRatio * yRatio)));
  const xFact = goalDiv(
    f32(1.0 + f32(f32(4.0 * xRatio) * xRatio)),
    f32(xRatio * goalSqrt(f32(1.0 + f32(f32(16.0 * xRatio) * xRatio)))),
  );
  const yFact = goalDiv(
    f32(1.0 + f32(f32(4.0 * yRatio) * yRatio)),
    f32(yRatio * goalSqrt(f32(1.0 + f32(f32(16.0 * yRatio) * yRatio)))),
  );
  const ym4 = f32(f32(-4.0) + yThing);
  const ym1 = f32(f32(-1.0) + yThing);
  const zFact = goalSqrt(f32(f32(f32(f32(ym4 * ym4) * yRatio) * yRatio) + f32(ym1 * ym1)));
  const nearX = f32(xRatio * d);
  const nearY = f32(yRatio * d);
  const camRadius = goalSqrt(f32(f32(f32(nearX * nearX) + f32(nearY * nearY)) + f32(d * d)));

  const dx = f32(d * xRatio);
  const dx4 = f32(4.0 * dx);
  const invX1 = goalDiv(1.0, goalSqrt(f32(f32(dx * dx) + f32(d * d))));
  const invX2 = goalDiv(1.0, goalSqrt(f32(f32(dx4 * dx4) + f32(d * d))));
  const xzDirAx = f32(dx * invX1);
  const xzDirAz = f32(d * invX1);
  const xzDirBx = f32(dx4 * invX2);
  const xzDirBz = f32(d * invX2);
  const xzCrossAb = f32(f32(dx * d) - f32(d * dx4));

  const dy = f32(d * yRatio);
  const dy4 = f32(4.0 * dy);
  const invY1 = goalDiv(1.0, goalSqrt(f32(f32(dy * dy) + f32(d * d))));
  const invY2 = goalDiv(1.0, goalSqrt(f32(f32(dy4 * dy4) + f32(d * d))));
  const yzDirAy = f32(dy * invY1);
  const yzDirAz = f32(d * invY1);
  const yzDirBy = f32(dy4 * invY2);
  const yzDirBz = f32(d * invY2);
  const yzCrossAb = f32(f32(dy * d) - f32(d * dy4));

  // fog-corrector-setup
  const fcEnd = f32(fogEnd * fovCorrectionFactor);
  const fcStart = f32(fogStart * fovCorrectionFactor);

  // perspective & depth/fog constants
  const minDepth = f32(100.0);
  const maxDepth = f32(16760631.0);
  const fogSlope = goalDiv(f32(d * f32(fogMin - fogMax)), f32(fcEnd - fcStart));
  const depthHalfRange = f32(f32(-0.5) * f32(maxDepth - minDepth));
  const halfDepthSlope = goalDiv(depthHalfRange, f32(d * f32(f - d)));

  let p0x = f32(fovCorrectionFactor * f32(0.0 - goalDiv(xPix, f32(xRatio * d))));
  const p1y = f32(fovCorrectionFactor * f32(0.0 - goalDiv(yPix, f32(yRatio * d))));
  const p2z = f32(f32(fovCorrectionFactor * f32(f + d)) * halfDepthSlope);
  const p2w = f32(goalDiv(fovCorrectionFactor, d) * fogSlope);
  const p3z = f32(f32(f32(f32(f32(-2.0) * halfDepthSlope) * f) * d) * fovCorrectionFactor);

  const hvdfX = f32(2048.0);
  const hvdfY = f32(2048.0);
  const hvdfZ = f32(f32(0.5) * f32(maxDepth + minDepth));
  const hvdfW = goalDiv(f32(f32(fcEnd * fogMax) - f32(fcStart * fogMin)), f32(fcEnd - fcStart));

  const hmgeScale = [
    goalDiv(1.0, xClip),
    goalDiv(1.0, yClip),
    goalDiv(1.0, depthHalfRange),
    goalDiv(1.0, fogSlope),
  ];
  const invHmgeScale = [xClip, yClip, depthHalfRange, fogSlope];
  const hvdfOff = [hvdfX, hvdfY, hvdfZ, hvdfW];
  const guard = [goalDiv(xClip, xPix), goalDiv(yClip, yPix), f32(1.0), f32(1.0)];

  // PC_PORT hack: 1- on float bits of (- 16777215.0 hvdf-z) + mirror check
  const isoZRaw = f32(f32(16777215.0) - hvdfZ);
  const isoZBits = (f2bits(isoZRaw) - 1) >>> 0;
  const isoZ = bits2f(isoZBits);
  if (mirrorActive) {
    p0x = f32(p0x * f32(-1.0));
  }
  const isoW = fogSlope;

  // sprite-2d (reads old math-cam->pfog0 BEFORE pfog0 is updated!)
  const perspX = f32(f32(-1.9996) * p0x);
  const sprite1y = f32(0.0 - f32(goalDiv(p1y, p0x) * perspX));
  const sprite2z = f32(0.0 - perspX);
  const sprite3z = f32(f32(500000000.0) * perspX);
  const sprite3w = f32(f32(f32(60.0) * perspX) * prevPfog0);

  const pfog0 = fogSlope;
  const pfog1 = hvdfW;
  const pfog0Bits = f2bits(pfog0);

  return {
    xRatio,
    yRatio,
    cull: {
      xFact,
      yFact,
      zFact,
      camRadius,
      camX: f32(0.0),
      camY: f32(0.0),
      xzDirAx,
      xzDirAz,
      xzDirBx,
      xzDirBz,
      xzCrossAb,
      yzDirAy,
      yzDirAz,
      yzDirBy,
      yzDirBz,
      yzCrossAb,
    },
    fogCorr: { fogEnd: fcEnd, fogStart: fcStart },
    perspective: [
      p0x, 0, 0, 0,
      0, p1y, 0, 0,
      0, 0, p2z, p2w,
      0, 0, p3z, 0,
    ].map(f32),
    isometric: [
      1, 0, 0, 0,
      0, 0.5, 0, 0,
      0, 0, -1, 0,
      0, 0, isoZ, isoW,
    ].map(f32),
    isoZBits,
    sprite2d: [
      perspX, 0, 0, 0,
      0, sprite1y, 0, 0,
      0, 0, sprite2z, 0,
      0, 0, sprite3z, sprite3w,
    ].map(f32),
    sprite2dHvdf: [hvdfX, hvdfY, hvdfZ, hvdfW],
    hmgeScale,
    invHmgeScale,
    hvdfOff,
    guard,
    pfog0,
    pfog1,
    // vis-gifs: math-camera.gc lines 234-250 overwrite vis-gifs[0] twice with
    // #x303e4000/#x303ec000, set vis-gifs[1].strip to low 32 bits of (shl #x20164000 32) = 0,
    // and leave vis-gifs[2..3] untouched (zeros).
    visGifs: [
      [pfog0Bits, 0x303e4000, 1042, 0x303ec000],
      [pfog0Bits, 0x00000000, 65, 0x301ec000],
      [0, 0, 0, 0],
      [0, 0, 0, 0],
    ],
  };
}

// ---------------------------------------------------------------------------
// Independent raw DGO/CGO and OpenGOAL v3 object parser
// ---------------------------------------------------------------------------

function readFixedName(buf, start, width = 60) {
  const slice = buf.subarray(start, start + width);
  const nul = slice.indexOf(0);
  assert(nul > 0, `invalid fixed name at offset ${start}`);
  return slice.subarray(0, nul).toString("ascii");
}

function parseDgoRaw(buf, expectedArchiveName) {
  assert(buf.length >= 64, `archive too small: ${buf.length}`);
  const count = buf.readUInt32LE(0);
  const archiveName = readFixedName(buf, 4, 60);
  assert.equal(archiveName, expectedArchiveName, "archive header name mismatch");
  const entries = [];
  let pos = 64;
  for (let i = 0; i < count; i++) {
    assert(pos + 64 <= buf.length, `truncated entry header ${i}`);
    const size = buf.readUInt32LE(pos);
    const name = readFixedName(buf, pos + 4, 60);
    const dataOffset = pos + 64;
    assert.equal(dataOffset & 15, 0, `unaligned payload for ${name}`);
    assert(dataOffset + size <= buf.length, `truncated payload for ${name}`);
    entries.push({ index: i, name, size, bytes: Buffer.from(buf.subarray(dataOffset, dataOffset + size)) });
    pos = dataOffset + size;
    while (pos & 15) pos++;
  }
  assert.equal(pos, buf.length, `trailing bytes in ${archiveName}`);
  return { archiveName, count, entries };
}

function parseV3ObjectRaw(obj) {
  assert(obj.length >= 68, `v3 object too small: ${obj.length}`);
  assert.equal(obj.subarray(0, 4).toString("latin1"), "GOAL", "bad v3 magic");
  assert.equal(obj.readUInt32LE(8), 3, "unexpected object version");
  assert.equal(obj.readUInt32LE(12), N_SEG, "unexpected segment count");
  const linkBlockLength = obj.readUInt32LE(64);
  const linkInfos = [];
  const codeInfos = [];
  for (let s = 0; s < N_SEG; s++) {
    linkInfos.push({ offset: obj.readUInt32LE(16 + s * 8), size: obj.readUInt32LE(20 + s * 8) });
    codeInfos.push({ offset: obj.readUInt32LE(40 + s * 8), size: obj.readUInt32LE(44 + s * 8) });
  }
  const siteCounts = [0, 0, 0, 0, 0, 0];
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
        while (p < end && obj[p] !== 0) p++;
        p++;
        if (tag === LINK_TYPE) p++;
        const count = obj.readUInt32LE(p);
        p += 4 + count * 4;
        if (segSize > 0) siteCounts[tag] += count;
      } else if (tag === LINK_DIST_64 || tag === LINK_DIST_32) {
        p += 13;
        if (segSize > 0) siteCounts[tag]++;
      } else if (tag === LINK_PTR) {
        p += 8;
        if (segSize > 0) siteCounts[tag]++;
      } else {
        assert.fail(`unsupported v3 link tag ${tag}`);
      }
    }
    assert(sawEnd && p === end, `malformed link table in seg ${s}`);
  }
  return { linkBlockLength, codeInfos, siteCounts };
}

const kernelArchive = parseDgoRaw(kernelBuf, "KERNEL.CGO");
const gameArchive = parseDgoRaw(gameBuf, "GAME.CGO");
assert(kernelBuf.length <= SCRATCH, "KERNEL.CGO overlaps lookup scratch");

// ---------------------------------------------------------------------------
// Runtime helper
// ---------------------------------------------------------------------------

function createRuntime() {
  const e = new WebAssembly.Instance(wasmModule).exports;
  const bytes = () => new Uint8Array(e.memory.buffer);
  const view = () => new DataView(e.memory.buffer);
  const u16 = (p) => view().getUint16(p, true);
  const i32 = (p) => view().getInt32(p, true);
  const u32 = (p) => view().getUint32(p, true);
  const u64 = (p) => view().getBigUint64(p, true);
  const f32At = (p) => view().getFloat32(p, true);
  const setF32 = (p, v) => view().setFloat32(p, v, true);
  const copyKernel = () => bytes().set(kernelBuf, e.archive_ptr());
  const stageEngine = (data) => {
    assert(data.length <= e.engine_capacity(), `payload ${data.length} exceeds engine_capacity`);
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
  const readVec4 = (addr) => [0, 4, 8, 12].map((o) => f32At(addr + o));
  const readMat4 = (addr) => Array.from({ length: 16 }, (_, i) => f32At(addr + i * 4));
  const readU32s = (addr, n) => Array.from({ length: n }, (_, i) => u32(addr + i * 4));
  const mirrorCheatActive = () => {
    const pcSettings = val("*pc-settings*");
    assert.equal(pcSettings, e.s7(), "*pc-settings* must stay #f (s7) at startup");
    return (u64(pcSettings + PC_SETTINGS_CHEATS_OFF) & PC_CHEAT_MIRROR_MASK) !== 0n;
  };
  return {
    e, bytes, view, u16, i32, u32, u64, f32At, setF32,
    copyKernel, stageEngine, trySym, sym, val, tryVal, method,
    readVec4, readMat4, readU32s, mirrorCheatActive,
  };
}

function requireCameraBuild(e) {
  assert.equal(
    typeof e.camera_update,
    "function",
    "missing Wasm export camera_update(int wide) (old build without math-camera support)",
  );
  const limit = e.engine_limit();
  assert(
    limit >= TARGET_ENGINE_LIMIT,
    `engine_limit()=${limit} < ${TARGET_ENGINE_LIMIT}; loader.wasm does not include GAME.CGO[${MATH_CAMERA_INDEX}] (math-camera)`,
  );
}

function bootAndLoad(rt, count) {
  const { e } = rt;
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0, "kernel boot failed");
  for (let i = 0; i < count; i++) {
    const entry = gameArchive.entries[i];
    rt.stageEngine(entry.bytes);
    assert.equal(e.engine_load(i, entry.size), 0, `engine_load(${i}) [${entry.name}] failed`);
  }
  assert.equal(e.engine_count(), count);
}

function assertTypeLayout(rt, name, parent, size, heapBase, methodCount) {
  const t = rt.val(name);
  assert(t >= 4 && t + 16 + methodCount * 4 <= rt.e.memory.buffer.byteLength, `type ${name} OOB`);
  assert.equal(rt.u32(t - 4), rt.val("type"), `${name}: basic tag`);
  assert.equal(rt.u32(t), rt.sym(name), `${name}: symbol`);
  assert.equal(rt.u32(t + 4), rt.val(parent), `${name}: parent`);
  assert.equal(rt.u16(t + 8), size, `${name}: size`);
  assert.equal(rt.u16(t + 10), (size + 15) & ~15, `${name}: padded size`);
  assert.equal(rt.u16(t + 12), heapBase, `${name}: heap_base`);
  assert.equal(rt.u16(t + 14), methodCount, `${name}: method count`);
}

function assertFuncTagged(rt, addr, label) {
  assert(addr >= 4 && addr < rt.e.memory.buffer.byteLength, `${label}: invalid fn ptr ${hex32(addr)}`);
  const funcType = rt.u32(rt.val("identity") - 4);
  assert.equal(rt.u32(addr - 4), funcType, `${label}: missing function tag`);
}

function assertIdentityMatrix(rt, addr, label) {
  const m = rt.readMat4(addr);
  for (let i = 0; i < 16; i++) {
    assert.equal(f2bits(m[i]), f2bits(i % 5 === 0 ? 1.0 : 0.0), `${label}[${i}]`);
  }
}

function assertAllZeroF32(rt, addr, count, label) {
  for (let i = 0; i < count; i++) {
    assert.equal(rt.u32(addr + i * 4), 0, `${label}[${i}] expected zero`);
  }
}

function assertCameraMatchesOracle(rt, cam, exp, { maxUlps = 2, label = "camera" } = {}) {
  const fogCorr = rt.val("*math-camera-fog-correction*");
  assertF32Ulps(rt.f32At(cam + CAM_OFF.xRatio), exp.xRatio, maxUlps, `${label}.x-ratio`);
  assertF32Ulps(rt.f32At(cam + CAM_OFF.yRatio), exp.yRatio, maxUlps, `${label}.y-ratio`);

  // cull-info
  const cullBase = cam + CAM_OFF.cullInfo;
  for (const [field, off] of Object.entries(CULL_OFF)) {
    const tol = (field === "camX" || field === "camY") ? 0 : maxUlps;
    assertF32Ulps(rt.f32At(cullBase + off), exp.cull[field], tol, `${label}.cull-info.${field}`);
  }

  // *math-camera-fog-correction*
  assertF32Ulps(rt.f32At(fogCorr + FOG_CORR_OFF.fogEnd), exp.fogCorr.fogEnd, maxUlps, `${label}.fog-corr.fog-end`);
  assertF32Ulps(rt.f32At(fogCorr + FOG_CORR_OFF.fogStart), exp.fogCorr.fogStart, maxUlps, `${label}.fog-corr.fog-start`);

  // camera-rot is reset to identity by update-math-camera
  assertIdentityMatrix(rt, cam + CAM_OFF.cameraRot, `${label}.camera-rot`);

  // perspective (4x4)
  const persp = rt.readMat4(cam + CAM_OFF.perspective);
  for (let i = 0; i < 16; i++) {
    const tol = (i === 0 || i === 5 || i === 10 || i === 11 || i === 14) ? maxUlps : 0;
    assertF32Ulps(persp[i], exp.perspective[i], tol, `${label}.perspective[${i}]`);
  }

  // isometric (4x4) — exact bits for PC port 1-ULP z-buffer hack at [3].z (index 14)
  const iso = rt.readMat4(cam + CAM_OFF.isometric);
  for (let i = 0; i < 16; i++) {
    if (i === 14) {
      assert.equal(
        rt.u32(cam + CAM_OFF.isometric + 14 * 4),
        exp.isoZBits,
        `${label}.isometric[3].z exact PC hack bits`,
      );
    } else {
      const tol = i === 15 ? maxUlps : 0;
      assertF32Ulps(iso[i], exp.isometric[i], tol, `${label}.isometric[${i}]`);
    }
  }

  // sprite-2d (4x4)
  const s2d = rt.readMat4(cam + CAM_OFF.sprite2d);
  for (let i = 0; i < 16; i++) {
    const tol = (i === 0 || i === 5 || i === 10 || i === 14 || i === 15) ? maxUlps : 0;
    assertF32Ulps(s2d[i], exp.sprite2d[i], tol, `${label}.sprite-2d[${i}]`);
  }

  // vectors: sprite-2d-hvdf, hmge-scale, inv-hmge-scale, hvdf-off, guard
  for (const [name, off, arr] of [
    ["sprite-2d-hvdf", CAM_OFF.sprite2dHvdf, exp.sprite2dHvdf],
    ["hmge-scale", CAM_OFF.hmgeScale, exp.hmgeScale],
    ["inv-hmge-scale", CAM_OFF.invHmgeScale, exp.invHmgeScale],
    ["hvdf-off", CAM_OFF.hvdfOff, exp.hvdfOff],
    ["guard", CAM_OFF.guard, exp.guard],
  ]) {
    const actual = rt.readVec4(cam + off);
    for (let i = 0; i < 4; i++) {
      assertF32Ulps(actual[i], arr[i], maxUlps, `${label}.${name}[${i}]`);
    }
  }

  // pfog0, pfog1
  assertF32Ulps(rt.f32At(cam + CAM_OFF.pfog0), exp.pfog0, maxUlps, `${label}.pfog0`);
  assertF32Ulps(rt.f32At(cam + CAM_OFF.pfog1), exp.pfog1, maxUlps, `${label}.pfog1`);

  // vis-gifs[0..3]: fog0 holds raw float32 bits of pfog0; remaining words are exact constants.
  const actualPfog0Bits = rt.u32(cam + CAM_OFF.pfog0);
  for (let slot = 0; slot < 4; slot++) {
    const words = rt.readU32s(cam + CAM_OFF.visGifs + slot * 16, 4);
    const want = exp.visGifs[slot];
    if (slot <= 1) {
      assert.equal(words[0], actualPfog0Bits, `${label}.vis-gifs[${slot}].fog0 matches pfog0 bits`);
    } else {
      assert.equal(words[0], want[0], `${label}.vis-gifs[${slot}].fog0`);
    }
    for (let w = 1; w < 4; w++) {
      assert.equal(words[w], want[w], `${label}.vis-gifs[${slot}][${w}]`);
    }
  }
}

// ---------------------------------------------------------------------------
// 1. Archive, IR field-offset grounding, and Wasm export/limit contract
// ---------------------------------------------------------------------------

test("GAME.CGO[44..45] and objects.json ground math-camera layout and IR constants", () => {
  assert.deepEqual(WebAssembly.Module.imports(wasmModule), [], "loader.wasm must have zero host imports");
  assert.equal(kernelArchive.count, KERNEL_UNIT_COUNT);

  const hEntry = gameArchive.entries[MATH_CAMERA_H_INDEX];
  const cEntry = gameArchive.entries[MATH_CAMERA_INDEX];
  assert.equal(hEntry.name, "math-camera-h");
  assert.equal(hEntry.size, 7840);
  assert.equal(cEntry.name, "math-camera");
  assert.equal(cEntry.size, 17034);
  const hParsed = parseV3ObjectRaw(hEntry.bytes);
  const cParsed = parseV3ObjectRaw(cEntry.bytes);
  assert(hParsed.siteCounts[LINK_SYMBOL] > 0 && hParsed.siteCounts[LINK_TYPE] > 0);
  assert(cParsed.siteCounts[LINK_SYMBOL] > 0 && cParsed.siteCounts[LINK_TYPE] > 0);

  // Independently verify field offsets against compiled IR in out/goal-wasm/objects.json.
  const fnByName = new Map(objectIR.functions.map((f) => [f.name, f]));
  const newCam = fnByName.get("math-camera/(method new math-camera)");
  const fogSetup = fnByName.get("math-camera/fog-corrector-setup");
  const updateCam = fnByName.get("math-camera/update-math-camera");
  assert(newCam && fogSetup && updateCam, "objects.json missing math-camera IR functions");

  // Verify fog-corrector-setup loads math-cam.fog-end (+120), fog-start (+116), fov-correction-factor (+1052)
  // and stores corrector.fog-end (+0), fog-start (+4).
  const fogLoads = fogSetup.code.filter((o) => o.op === "load").map((o) => o.offset);
  const fogStores = fogSetup.code.filter((o) => o.op === "store").map((o) => o.offset);
  assert.deepEqual(fogLoads, [CAM_OFF.fogEnd, CAM_OFF.fovCorrectionFactor, CAM_OFF.fogStart, CAM_OFF.fovCorrectionFactor]);
  assert.deepEqual(fogStores, [FOG_CORR_OFF.fogEnd, FOG_CORR_OFF.fogStart]);

  // Verify (method new math-camera) stores expected default constants at exact offsets.
  const storeFloatByOff = new Map();
  for (let i = 1; i < newCam.code.length; i++) {
    const prev = newCam.code[i - 1];
    const cur = newCam.code[i];
    if (prev.op === "float" && cur.op === "store" && cur.in[0] === prev.out[0] && cur.in[1] === 16) {
      storeFloatByOff.set(cur.offset, prev.value);
    }
  }
  assert.equal(storeFloatByOff.get(CAM_OFF.d), 1024);
  assert.equal(storeFloatByOff.get(CAM_OFF.f), 40960000);
  assert.equal(f32(storeFloatByOff.get(CAM_OFF.fov)), f32(11650.845));
  assert.equal(storeFloatByOff.get(CAM_OFF.xPix), 256);
  assert.equal(storeFloatByOff.get(CAM_OFF.xClip), 1024);
  assert.equal(storeFloatByOff.get(CAM_OFF.yPix), 112);
  assert.equal(storeFloatByOff.get(CAM_OFF.yClip), 448);
  assert.equal(storeFloatByOff.get(CAM_OFF.fogStart), 40960);
  assert.equal(storeFloatByOff.get(CAM_OFF.fogEnd), 819200);
  assert.equal(storeFloatByOff.get(CAM_OFF.fogMax), 255);
  assert.equal(storeFloatByOff.get(CAM_OFF.fogMin), 150);
  assert.equal(storeFloatByOff.get(CAM_OFF.smoothStep), 0);
  assert.equal(storeFloatByOff.get(CAM_OFF.smoothT), 0);
  assert.equal(storeFloatByOff.get(CAM_OFF.isometric), 1);
  assert.equal(storeFloatByOff.get(CAM_OFF.isometric + 20), 0.5);
  assert.equal(storeFloatByOff.get(CAM_OFF.isometric + 40), -1);

  // Verify update-math-camera checks *pc-settings* == #f, reads cheats at +396, and tests mirror bit 256.
  const pcGets = updateCam.code.filter((o) => o.op === "get" && o.name === "*pc-settings*");
  assert(pcGets.length >= 6, "expected *pc-settings* accesses in update-math-camera IR");
  const cheatsLoad = updateCam.code.find((o) => o.op === "load" && o.offset === PC_SETTINGS_CHEATS_OFF && o.size === 8);
  assert(cheatsLoad, "expected 8-byte *pc-settings*.cheats load at +396 in update-math-camera IR");
});

test("math-camera-h prefix (GAME.CGO[0..44]) installs camera types and leaves *pc-settings* = #f", () => {
  const rt = createRuntime();
  const { e } = rt;
  assert(e.engine_limit() >= MATH_CAMERA_INDEX, `engine_limit()=${e.engine_limit()} < ${MATH_CAMERA_INDEX}`);
  bootAndLoad(rt, MATH_CAMERA_INDEX);
  assertTypeLayout(rt, "vis-gif-tag", "structure", 16, 0, 9);
  assertTypeLayout(rt, "cull-info", "structure", 64, 0, 9);
  assertTypeLayout(rt, "math-camera", "basic", 1060, 0, 9);
  assert.equal(rt.val("*pc-settings*"), e.s7(), "*pc-settings* must stay #f after pckernel-impl");
  assert.equal(rt.tryVal("*math-camera*"), 0, "*math-camera* must be 0 before GAME.CGO[45] loads");
  assert.equal(rt.tryVal("update-math-camera"), 0, "update-math-camera must be 0 before GAME.CGO[45] loads");
  assert.equal(e.dispatch(), 0, "idle dispatch after math-camera-h prefix");
});

test("loader.wasm exposes camera_update(wide) and covers GAME.CGO[45] (math-camera)", () => {
  const rt = createRuntime();
  requireCameraBuild(rt.e);
});

// ---------------------------------------------------------------------------
// 2. Pre-boot, partial-prefix, and failed-reboot availability guards
// ---------------------------------------------------------------------------

test("camera_update(wide) returns 0 before boot, before math-camera loads, and after failed reboot", () => {
  const rt = createRuntime();
  const { e } = rt;
  requireCameraBuild(e);

  // Before kernel boot
  assert.equal(e.camera_update(0), 0, "camera_update(0) before boot must return 0");
  assert.equal(e.camera_update(1), 0, "camera_update(1) before boot must return 0");

  // After kernel boot, 0 engine units loaded
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0);
  assert.equal(e.camera_update(0), 0, "camera_update(0) at engine_count 0 must return 0");
  assert.equal(e.camera_update(1), 0, "camera_update(1) at engine_count 0 must return 0");

  // Load 0..44 (through math-camera-h, stopping right before math-camera)
  for (let i = 0; i < MATH_CAMERA_INDEX; i++) {
    const entry = gameArchive.entries[i];
    rt.stageEngine(entry.bytes);
    assert.equal(e.engine_load(i, entry.size), 0, `engine_load(${i}) [${entry.name}]`);
  }
  assert.equal(e.engine_count(), MATH_CAMERA_INDEX);
  assertTypeLayout(rt, "vis-gif-tag", "structure", 16, 0, 9);
  assertTypeLayout(rt, "cull-info", "structure", 64, 0, 9);
  assertTypeLayout(rt, "math-camera", "basic", 1060, 0, 9);
  assert.equal(rt.val("*pc-settings*"), e.s7(), "*pc-settings* must be #f after pckernel-impl");
  assert.equal(rt.tryVal("*math-camera*"), 0, "*math-camera* must be uninitialized before math-camera");
  assert.equal(rt.tryVal("update-math-camera"), 0, "update-math-camera uninitialized before math-camera");
  assert.equal(e.camera_update(0), 0, "camera_update(0) before unit 45 must return 0");
  assert.equal(e.camera_update(1), 0, "camera_update(1) before unit 45 must return 0");

  // Load unit 45 (math-camera), confirm availability, then trigger failed reboot
  const camEntry = gameArchive.entries[MATH_CAMERA_INDEX];
  rt.stageEngine(camEntry.bytes);
  assert.equal(e.engine_load(MATH_CAMERA_INDEX, camEntry.size), 0, "engine_load(45) [math-camera]");
  const cam = rt.val("*math-camera*");
  assert.equal(e.camera_update(0), cam, "camera_update(0) must return existing *math-camera*");

  rt.copyKernel();
  assert.notEqual(e.boot(kernelBuf.length - 1), 0, "truncated reboot must fail");
  assert.equal(e.engine_count(), 0);
  assert.equal(e.camera_update(0), 0, "camera_update(0) after failed reboot must return 0");
  assert.equal(e.camera_update(1), 0, "camera_update(1) after failed reboot must return 0");
});

// ---------------------------------------------------------------------------
// 3. Startup camera creation, types, bindings, PC settings (#f), and initial 4x3 state
// ---------------------------------------------------------------------------

test("math-camera startup allocates *math-camera* and computes exact initial NTSC 4x3 state", () => {
  const rt = createRuntime();
  const { e } = rt;
  requireCameraBuild(e);

  bootAndLoad(rt, MATH_CAMERA_INDEX);
  const heap0Before = e.heap_used(0);
  const heap1Before = e.heap_used(1);

  const camEntry = gameArchive.entries[MATH_CAMERA_INDEX];
  const camParsed = parseV3ObjectRaw(camEntry.bytes);
  rt.stageEngine(camEntry.bytes);
  assert.equal(e.engine_load(MATH_CAMERA_INDEX, camEntry.size), 0, "engine_load(45) [math-camera]");
  for (let kind = 1; kind <= 5; kind++) {
    assert.equal(
      e.unit_patches(KERNEL_UNIT_COUNT + MATH_CAMERA_INDEX, kind),
      camParsed.siteCounts[kind],
      `math-camera unit_patches kind ${kind}`,
    );
  }

  // PC settings startup remains #f (not faked/allocated).
  assert.equal(rt.val("*pc-settings*"), e.s7(), "*pc-settings* must stay #f");
  const mirrorActive = rt.mirrorCheatActive();

  // Types & bindings
  assertTypeLayout(rt, "fog-corrector", "structure", 8, 0, 9);
  assertTypeLayout(rt, "math-camera", "basic", 1060, 0, 9);
  assert.notEqual(rt.method("math-camera", 0), rt.method("basic", 0), "math-camera overrides new");
  assert.equal(e.callable(rt.method("math-camera", 0)), 1, "(method new math-camera) callable");

  for (const fn of ["fog-corrector-setup", "update-math-camera", "sin", "cos", "tan", "matrix-identity!"]) {
    const addr = rt.val(fn);
    assertFuncTagged(rt, addr, fn);
    assert.equal(e.callable(addr), 1, `${fn} must be callable`);
  }
  for (const fn of [
    "math-cam-start-smoothing",
    "move-target-from-pad",
    "transform-point-vector!",
    "transform-point-qword!",
    "transform-point-vector-scale!",
    "init-for-transform",
  ]) {
    assertFuncTagged(rt, rt.val(fn), fn);
  }
  // sprite-distorter-generate-tables is extern and still 0 at unit 45.
  assert.equal(rt.tryVal("sprite-distorter-generate-tables"), 0, "sprite-distorter-generate-tables should be 0");

  // Global heap allocations
  const fogCorr = rt.val("*math-camera-fog-correction*");
  const cam = rt.val("*math-camera*");
  assert(fogCorr > 0 && (fogCorr & 15) === 0, `*math-camera-fog-correction* 16-byte aligned (${hex32(fogCorr)})`);
  assert(cam >= 4 && (cam & 15) === 4, `*math-camera* tagged basic ptr (${hex32(cam)})`);
  assert.equal(rt.u32(cam - 4), rt.val("math-camera"), "*math-camera* type tag");
  assert(cam + 1056 <= e.memory.buffer.byteLength, "*math-camera* fits in linear memory");
  assert.notEqual(cam, fogCorr);
  // kernel_alloc aligns the next start. Its cursor stops at the requested
  // size, before the last allocation's trailing alignment padding.
  const align16 = n => Math.ceil(n / 16) * 16;
  assert.equal(cam - 4, fogCorr + align16(8), "camera follows the fog corrector");
  assert.equal(e.heap_used(0), align16(align16(heap0Before) + 8) + 1060, "camera heap cursor");
  assert.equal(e.heap_used(1), heap1Before, "debug heap unchanged during math-camera init");

  // Direct constructor fields set by (method new math-camera)
  assert.equal(rt.f32At(cam + CAM_OFF.d), 1024.0, "d");
  assert.equal(rt.f32At(cam + CAM_OFF.f), 40960000.0, "f");
  assert.equal(rt.f32At(cam + CAM_OFF.fov), f32(11650.845), "fov");
  assert.equal(rt.f32At(cam + CAM_OFF.xPix), 256.0, "x-pix");
  assert.equal(rt.f32At(cam + CAM_OFF.xClip), 1024.0, "x-clip");
  assert.equal(rt.f32At(cam + CAM_OFF.yPix), 112.0, "y-pix");
  assert.equal(rt.f32At(cam + CAM_OFF.yClip), 448.0, "y-clip");
  assert.equal(rt.f32At(cam + CAM_OFF.fogStart), 40960.0, "fog-start");
  assert.equal(rt.f32At(cam + CAM_OFF.fogEnd), 819200.0, "fog-end");
  assert.equal(rt.f32At(cam + CAM_OFF.fogMax), 255.0, "fog-max");
  assert.equal(rt.f32At(cam + CAM_OFF.fogMin), 150.0, "fog-min");
  assert.equal(rt.i32(cam + CAM_OFF.reset), 1, "reset");
  assert.equal(rt.f32At(cam + CAM_OFF.smoothStep), 0.0, "smooth-step");
  assert.equal(rt.f32At(cam + CAM_OFF.smoothT), 0.0, "smooth-t");
  assert.equal(rt.f32At(cam + CAM_OFF.fovCorrectionFactor), 0.0, "fov-correction-factor starts at 0.0");

  // Rotation matrices and translation
  assertIdentityMatrix(rt, cam + CAM_OFF.cameraRot, "startup.camera-rot");
  assertIdentityMatrix(rt, cam + CAM_OFF.invCameraRot, "startup.inv-camera-rot");
  assert.deepEqual(rt.readVec4(cam + CAM_OFF.trans), [0, 0, 0, 1], "startup.trans");

  // Untouched zero-initialized fields remain 0
  assertAllZeroF32(rt, cam + CAM_OFF.xClipRatioIn, 2, "x-clip-ratio-in/over");
  assertAllZeroF32(rt, cam + CAM_OFF.yClipRatioIn, 2, "y-clip-ratio-in/over");
  assertAllZeroF32(rt, cam + CAM_OFF.invCameraRotSmooth, 16, "inv-camera-rot-smooth");
  assertAllZeroF32(rt, cam + CAM_OFF.invCameraRotSmoothFrom, 4, "inv-camera-rot-smooth-from");
  assertAllZeroF32(rt, cam + CAM_OFF.cameraTemp, 16, "camera-temp");
  assertAllZeroF32(rt, cam + CAM_OFF.prevCameraTemp, 16, "prev-camera-temp");
  assertAllZeroF32(rt, cam + CAM_OFF.plane, 16, "plane[4]");
  assertAllZeroF32(rt, cam + CAM_OFF.guardPlane, 16, "guard-plane[4]");
  assertAllZeroF32(rt, cam + CAM_OFF.shrubMat, 16, "shrub-mat");

  // Verify exact initial 4x3 state against GOAL float32 oracle (fov-correction-factor == 0, prevPfog0 == 0).
  const expected = computeExpectedCamera({ wide: false, fovCorrectionFactor: 0.0, prevPfog0: 0.0, mirrorActive });
  assert.equal(expected.isoZBits, ISOMETRIC_Z_PC_HACK_BITS);
  assertCameraMatchesOracle(rt, cam, expected, { maxUlps: 2, label: "startup-4x3" });

  // Grounding check against true mathematical tan(32 deg): GOAL's 16-bit angle
  // truncation (5825 vs 5825.4224) introduces ~6.2e-5 error (< 1e-4).
  const xRatio = rt.f32At(cam + CAM_OFF.xRatio);
  const yRatio = rt.f32At(cam + CAM_OFF.yRatio);
  assert(Math.abs(xRatio - Math.tan((32 * Math.PI) / 180)) < 1e-4, "x-ratio near tan(32 deg)");
  assertF32Ulps(yRatio, f32(0.75 * xRatio), 1, "4x3 y-ratio == 0.75 * x-ratio");

  // Startup degenerate fov-correction-factor == 0.0 clamps /0 to +/-FLT_MAX (no NaN/Inf).
  assert.equal(rt.u32(cam + CAM_OFF.pfog0), NEG_FLT_MAX_BITS, "startup pfog0 == -FLT_MAX");
  assert.equal(rt.u32(cam + CAM_OFF.pfog1), FLT_MAX_BITS, "startup pfog1 == +FLT_MAX");
  assert.equal(rt.f32At(cam + CAM_OFF.perspective + 11 * 4), -0, "startup perspective[2].w preserves negative zero");
  assert.equal(rt.f32At(cam + CAM_OFF.sprite2d + 5 * 4), 0, "startup sprite-2d[1].y == 0 (not NaN)");

  // Geometric culling invariants (independent of polynomial approximation)
  const cull = (k) => rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF[k]);
  assert(Math.abs(Math.hypot(cull("xzDirAx"), cull("xzDirAz")) - 1.0) < 2e-6, "xz-dir-a unit length");
  assert(Math.abs(Math.hypot(cull("xzDirBx"), cull("xzDirBz")) - 1.0) < 2e-6, "xz-dir-b unit length");
  assert(Math.abs(Math.hypot(cull("yzDirAy"), cull("yzDirAz")) - 1.0) < 2e-6, "yz-dir-a unit length");
  assert(Math.abs(Math.hypot(cull("yzDirBy"), cull("yzDirBz")) - 1.0) < 2e-6, "yz-dir-b unit length");
  assert(Math.abs(cull("xzDirAx") / cull("xzDirAz") - xRatio) < 2e-6, "xz-dir-a slope == x-ratio");
  assert(Math.abs(cull("xzDirBx") / cull("xzDirBz") - 4 * xRatio) < 5e-6, "xz-dir-b slope == 4*x-ratio");
  assert(Math.abs(cull("yzDirAy") / cull("yzDirAz") - yRatio) < 2e-6, "yz-dir-a slope == y-ratio");
  assert(Math.abs(cull("yzDirBy") / cull("yzDirBz") - 4 * yRatio) < 5e-6, "yz-dir-b slope == 4*y-ratio");
  assert(
    Math.abs(cull("camRadius") - 1024 * Math.sqrt(1 + xRatio * xRatio + yRatio * yRatio)) < 1e-3,
    "cam-radius == d * sqrt(1 + x^2 + y^2)",
  );
  assert(Math.abs(cull("xzCrossAb") - (-3 * xRatio * 1024 * 1024)) < 1.0, "xz-cross-ab == -3 * x * d^2");
  assert(Math.abs(cull("yzCrossAb") - (-3 * yRatio * 1024 * 1024)) < 1.0, "yz-cross-ab == -3 * y * d^2");
});

// ---------------------------------------------------------------------------
// 4. camera_update(0) (aspect4x3) vs camera_update(1) (aspect16x9)
// ---------------------------------------------------------------------------

test("camera_update(0) and camera_update(1) switch NTSC 4x3 and 16x9 in place without allocating", () => {
  const rt = createRuntime();
  const { e } = rt;
  requireCameraBuild(e);
  bootAndLoad(rt, MATH_CAMERA_INDEX + 1);

  const cam = rt.val("*math-camera*");
  const mirrorActive = rt.mirrorCheatActive();
  const memBefore = e.memory.buffer.byteLength;
  const heap0Before = e.heap_used(0);
  const heap1Before = e.heap_used(1);

  // Switch to NTSC aspect16x9
  assert.equal(e.camera_update(1), cam, "camera_update(1) returns existing tagged *math-camera*");
  assert.equal(rt.val("*math-camera*"), cam, "*math-camera* symbol unchanged");
  assert.equal(rt.val("*pc-settings*"), e.s7(), "*pc-settings* remains #f");

  const exp16x9 = computeExpectedCamera({
    wide: true,
    fovCorrectionFactor: 0.0,
    prevPfog0: bits2f(NEG_FLT_MAX_BITS),
    mirrorActive,
  });
  assertCameraMatchesOracle(rt, cam, exp16x9, { maxUlps: 2, label: "startup-16x9" });

  // Verify 4x3 -> 16x9 directional changes:
  // x-ratio & xz culling stay identical; y-ratio shrinks by exact 3/4; cam-radius shrinks; y-fact grows.
  const exp4x3 = computeExpectedCamera({
    wide: false,
    fovCorrectionFactor: 0.0,
    prevPfog0: bits2f(NEG_FLT_MAX_BITS),
    mirrorActive,
  });
  assert.equal(rt.f32At(cam + CAM_OFF.xRatio), exp4x3.xRatio, "x-ratio invariant across 4x3/16x9 when *pc-settings*=#f");
  assertF32Ulps(rt.f32At(cam + CAM_OFF.yRatio), f32(0.75 * exp4x3.yRatio), 1, "16x9 y-ratio == 0.75 * 4x3 y-ratio");
  assert(rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF.camRadius) < exp4x3.cull.camRadius, "16x9 cam-radius < 4x3");
  assert(rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF.yFact) > exp4x3.cull.yFact, "16x9 y-fact > 4x3");
  assert.equal(rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF.xFact), exp4x3.cull.xFact, "x-fact invariant");
  assert.equal(rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF.xzCrossAb), exp4x3.cull.xzCrossAb, "xz-cross-ab invariant");
  assertF32Ulps(
    rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF.yzCrossAb),
    f32(0.75 * exp4x3.cull.yzCrossAb),
    1,
    "16x9 yz-cross-ab == 0.75 * 4x3",
  );

  // Switch back to NTSC aspect4x3
  assert.equal(e.camera_update(0), cam, "camera_update(0) returns existing tagged *math-camera*");
  assertCameraMatchesOracle(rt, cam, exp4x3, { maxUlps: 2, label: "return-to-4x3" });

  assert.equal(e.memory.buffer.byteLength, memBefore, "no linear memory growth");
  assert.equal(e.heap_used(0), heap0Before, "no global heap allocation in camera_update");
  assert.equal(e.heap_used(1), heap1Before, "no debug heap allocation in camera_update");
});

// ---------------------------------------------------------------------------
// 5. Non-degenerate lens, perspective projection, reverse-Z depth, fog, and sprite-2d
// ---------------------------------------------------------------------------

test("non-zero fov-correction-factor produces valid projection, reverse-Z depth, fog invariance, and sprite-2d", () => {
  const rt = createRuntime();
  const { e } = rt;
  requireCameraBuild(e);
  bootAndLoad(rt, MATH_CAMERA_INDEX + 1);

  const cam = rt.val("*math-camera*");
  const mirrorActive = rt.mirrorCheatActive();

  // Set realistic cam-update.gc fov-correction-factor = 1.0.
  rt.setF32(cam + CAM_OFF.fovCorrectionFactor, 1.0);

  // Call #1 after startup: sprite-2d[3].w reads OLD pfog0 (-FLT_MAX) before
  // pfog0 is overwritten, so 60 * persp_x * (-FLT_MAX) intentionally overflows
  // to +/-Infinity in original GOAL math-camera.gc (lines 220 vs 224).
  assert.equal(e.camera_update(0), cam);
  const expFirst = computeExpectedCamera({
    wide: false,
    fovCorrectionFactor: 1.0,
    prevPfog0: bits2f(NEG_FLT_MAX_BITS),
    mirrorActive,
  });
  assertCameraMatchesOracle(rt, cam, expFirst, { maxUlps: 2, label: "cff1-first-4x3" });
  assert(!Number.isFinite(rt.f32At(cam + CAM_OFF.sprite2d + 15 * 4)), "first transition sprite-2d[3].w overflows to Inf");
  assert(Number.isFinite(rt.f32At(cam + CAM_OFF.pfog0)), "pfog0 is now finite");

  // Call #2: steady state — sprite-2d[3].w now uses the finite pfog0.
  assert.equal(e.camera_update(0), cam);
  const expSteady43 = computeExpectedCamera({
    wide: false,
    fovCorrectionFactor: 1.0,
    prevPfog0: expFirst.pfog0,
    mirrorActive,
  });
  assertCameraMatchesOracle(rt, cam, expSteady43, { maxUlps: 2, label: "cff1-steady-4x3" });
  assert(Number.isFinite(rt.f32At(cam + CAM_OFF.sprite2d + 15 * 4)), "steady sprite-2d[3].w is finite");

  // Physical GS projection invariants (derived from math-camera.gc lines 13-22 & transform-point-vector!):
  // For camera-space (x, y, z, 1):
  //   clip = P * p; Q = 1 / (clip.w * hmge_scale.w); screen = clip.xyz * Q + hvdf_off.xyz; fog = clip.w + hvdf_off.w
  const P = rt.readMat4(cam + CAM_OFF.perspective);
  const hmge = rt.readVec4(cam + CAM_OFF.hmgeScale);
  const invHmge = rt.readVec4(cam + CAM_OFF.invHmgeScale);
  const hvdf = rt.readVec4(cam + CAM_OFF.hvdfOff);
  const xRatio = rt.f32At(cam + CAM_OFF.xRatio);
  const yRatio43 = rt.f32At(cam + CAM_OFF.yRatio);

  for (let i = 0; i < 4; i++) {
    assert(Math.abs(hmge[i] * invHmge[i] - 1.0) < 1e-6, `hmge-scale[${i}] * inv-hmge-scale[${i}] == 1`);
  }

  const project = (x, y, z) => {
    const cx = P[0] * x;
    const cy = P[5] * y;
    const cz = P[10] * z + P[14];
    const cw = P[11] * z;
    const q = 1 / (cw * hmge[3]);
    return {
      H: cx * q + hvdf[0],
      V: cy * q + hvdf[1],
      D: cz * q + hvdf[2],
      F: cw + hvdf[3],
    };
  };

  // Near plane (z = d = 1024) maps to max_depth (16760631); far plane (z = f = 40960000) maps to min_depth (100).
  assert(Math.abs(project(0, 0, 1024).D - 16760631.0) < 1.0, "near plane maps to max-depth");
  assert(Math.abs(project(0, 0, 40960000).D - 100.0) < 1.0, "far plane maps to min-depth");
  // Frustum edges map to +/- x-pix (256) and +/- y-pix (112) around hvdf center (2048, 2048).
  const expectedEdgeH = mirrorActive ? 2048 + 256 : 2048 - 256;
  assert(Math.abs(project(xRatio * 10000, 0, 10000).H - expectedEdgeH) < 1e-3, "right frustum edge H");
  assert(Math.abs(project(0, yRatio43 * 10000, 10000).V - (2048 - 112)) < 1e-3, "top frustum edge V");
  // Fog maps fog-start (40960) -> fog-max (255) and fog-end (819200) -> fog-min (150).
  assert(Math.abs(project(0, 0, 40960).F - 255.0) < 1e-3, "fog at fog-start == fog-max");
  assert(Math.abs(project(0, 0, 819200).F - 150.0) < 1e-3, "fog at fog-end == fog-min");

  // Switch to 16x9 with cff = 1.0: P[0].x invariant, |P[1].y| and |sprite-2d[1].y| scale by 4/3.
  assert.equal(e.camera_update(1), cam);
  const expSteady169 = computeExpectedCamera({
    wide: true,
    fovCorrectionFactor: 1.0,
    prevPfog0: expSteady43.pfog0,
    mirrorActive,
  });
  assertCameraMatchesOracle(rt, cam, expSteady169, { maxUlps: 2, label: "cff1-steady-16x9" });
  assertF32Ulps(rt.f32At(cam + CAM_OFF.perspective + 5 * 4), f32((4 / 3) * P[5]), 2, "16x9 P[1].y == (4/3)*4x3 P[1].y");

  // Fog invariance under fov-correction-factor = 0.5: P[2].w and hvdf-off.w stay identical!
  const p2wAt1 = rt.f32At(cam + CAM_OFF.perspective + 11 * 4);
  const hvdfWAt1 = rt.f32At(cam + CAM_OFF.hvdfOff + 12);
  rt.setF32(cam + CAM_OFF.fovCorrectionFactor, 0.5);
  assert.equal(e.camera_update(0), cam);
  const expHalf = computeExpectedCamera({
    wide: false,
    fovCorrectionFactor: 0.5,
    prevPfog0: expSteady169.pfog0,
    mirrorActive,
  });
  assertCameraMatchesOracle(rt, cam, expHalf, { maxUlps: 2, label: "cff0.5-4x3" });
  assertF32Ulps(rt.f32At(cam + CAM_OFF.perspective + 11 * 4), p2wAt1, 1, "P[2].w invariant to fov-correction-factor");
  assertF32Ulps(rt.f32At(cam + CAM_OFF.hvdfOff + 12), hvdfWAt1, 1, "hvdf-off.w invariant to fov-correction-factor");
});

// ---------------------------------------------------------------------------
// 6. Edge cases: camera-rot reset, FOV sweep & 0-FOV, fog/depth degeneracies
// ---------------------------------------------------------------------------

test("edge cases: camera-rot reset, inv-camera-rot/trans preservation, FOV and degenerate fog/depth", () => {
  const rt = createRuntime();
  const { e } = rt;
  requireCameraBuild(e);
  bootAndLoad(rt, MATH_CAMERA_INDEX + 1);

  const cam = rt.val("*math-camera*");
  const mirrorActive = rt.mirrorCheatActive();

  // 1) camera-rot is reset to identity; inv-camera-rot and trans are preserved.
  for (let i = 0; i < 16; i++) {
    rt.setF32(cam + CAM_OFF.cameraRot + i * 4, 7.5 + i);
    rt.setF32(cam + CAM_OFF.invCameraRot + i * 4, -3.25 + i);
  }
  const customTrans = [123.5, -456.25, 789.0, 1.0];
  customTrans.forEach((v, i) => rt.setF32(cam + CAM_OFF.trans + i * 4, v));
  assert.equal(e.camera_update(0), cam);
  assertIdentityMatrix(rt, cam + CAM_OFF.cameraRot, "camera-rot reset");
  for (let i = 0; i < 16; i++) {
    assert.equal(rt.f32At(cam + CAM_OFF.invCameraRot + i * 4), f32(-3.25 + i), `inv-camera-rot[${i}] preserved`);
  }
  assert.deepEqual(rt.readVec4(cam + CAM_OFF.trans), customTrans, "trans preserved");

  // 2) FOV = 16384.0 (90 deg -> half = 45 deg -> tan ~= 1.0) and narrower FOV = 5825.4224 (~32 deg)
  rt.setF32(cam + CAM_OFF.fovCorrectionFactor, 1.0);
  assert.equal(e.camera_update(0), cam); // settle pfog0
  for (const [label, fovVal, wide] of [
    ["fov-90-4x3", 16384.0, false],
    ["fov-32-16x9", 5825.4224, true],
  ]) {
    const prevPfog0 = rt.f32At(cam + CAM_OFF.pfog0);
    rt.setF32(cam + CAM_OFF.fov, fovVal);
    assert.equal(e.camera_update(wide ? 1 : 0), cam);
    const exp = computeExpectedCamera({ fov: fovVal, fovCorrectionFactor: 1.0, prevPfog0, wide, mirrorActive });
    assertCameraMatchesOracle(rt, cam, exp, { maxUlps: 2, label });
    if (fovVal === 16384.0) {
      assert(Math.abs(rt.f32At(cam + CAM_OFF.xRatio) - 1.0) < 1e-5, "tan(45 deg) ~= 1.0");
    }
  }

  // 3) Degenerate FOV = 0.0 -> x-ratio = 0, y-ratio = 0, guarded div clamps x-fact/y-fact/P[0].x/P[1].y to +/-FLT_MAX.
  {
    const prevPfog0 = rt.f32At(cam + CAM_OFF.pfog0);
    rt.setF32(cam + CAM_OFF.fov, 0.0);
    assert.equal(e.camera_update(0), cam);
    const exp = computeExpectedCamera({ fov: 0.0, fovCorrectionFactor: 1.0, prevPfog0, wide: false, mirrorActive });
    assertCameraMatchesOracle(rt, cam, exp, { maxUlps: 2, label: "fov-zero" });
    assert.equal(rt.f32At(cam + CAM_OFF.xRatio), 0.0);
    assert.equal(rt.f32At(cam + CAM_OFF.yRatio), 0.0);
    assert.equal(rt.u32(cam + CAM_OFF.cullInfo + CULL_OFF.xFact), FLT_MAX_BITS, "fov=0 x-fact == +FLT_MAX");
    assert.equal(rt.u32(cam + CAM_OFF.cullInfo + CULL_OFF.yFact), FLT_MAX_BITS, "fov=0 y-fact == +FLT_MAX");
    assert.equal(rt.f32At(cam + CAM_OFF.cullInfo + CULL_OFF.camRadius), 1024.0, "fov=0 cam-radius == d");
  }

  // Restore default FOV for fog/depth degeneracy checks
  rt.setF32(cam + CAM_OFF.fov, 11650.845);
  assert.equal(e.camera_update(0), cam);

  // 4) Degenerate fog-start == fog-end with non-zero fov-correction-factor = 1.0 -> +/-FLT_MAX clamping
  {
    const prevPfog0 = rt.f32At(cam + CAM_OFF.pfog0);
    rt.setF32(cam + CAM_OFF.fogStart, 40960.0);
    rt.setF32(cam + CAM_OFF.fogEnd, 40960.0);
    assert.equal(e.camera_update(0), cam);
    const exp = computeExpectedCamera({
      fogStart: 40960.0,
      fogEnd: 40960.0,
      fovCorrectionFactor: 1.0,
      prevPfog0,
      wide: false,
      mirrorActive,
    });
    assertCameraMatchesOracle(rt, cam, exp, { maxUlps: 2, label: "fog-equal-range" });
    assert.equal(rt.u32(cam + CAM_OFF.pfog0), NEG_FLT_MAX_BITS, "fog-start==fog-end pfog0 == -FLT_MAX");
    assert.equal(rt.u32(cam + CAM_OFF.pfog1), FLT_MAX_BITS, "fog-start==fog-end pfog1 == +FLT_MAX");
  }

  // 5) Equal fog-min == fog-max -> fog-slope == 0.0, hmge-scale.w == +FLT_MAX, hvdf-w == fog-max
  {
    const prevPfog0 = rt.f32At(cam + CAM_OFF.pfog0);
    rt.setF32(cam + CAM_OFF.fogEnd, 819200.0);
    rt.setF32(cam + CAM_OFF.fogMin, 255.0);
    rt.setF32(cam + CAM_OFF.fogMax, 255.0);
    assert.equal(e.camera_update(0), cam);
    const exp = computeExpectedCamera({
      fogMin: 255.0,
      fogMax: 255.0,
      fovCorrectionFactor: 1.0,
      prevPfog0,
      wide: false,
      mirrorActive,
    });
    assertCameraMatchesOracle(rt, cam, exp, { maxUlps: 2, label: "fog-flat" });
    assert.equal(rt.f32At(cam + CAM_OFF.pfog0), 0.0, "flat fog slope == 0");
    assert.equal(rt.u32(cam + CAM_OFF.hmgeScale + 12), FLT_MAX_BITS, "flat fog hmge-scale.w == +FLT_MAX");
    assertF32Ulps(rt.f32At(cam + CAM_OFF.hvdfOff + 12), 255.0, 1, "flat fog hvdf-off.w == 255");
  }

  // 6) Degenerate d == f -> half-depth-buffer-slope == -FLT_MAX, perspective[2].z/[3].z overflow to Inf cleanly
  {
    rt.setF32(cam + CAM_OFF.fogMin, 150.0);
    assert.equal(e.camera_update(0), cam); // settle pfog0
    const prevPfog0 = rt.f32At(cam + CAM_OFF.pfog0);
    rt.setF32(cam + CAM_OFF.f, 1024.0);
    assert.equal(e.camera_update(0), cam);
    const exp = computeExpectedCamera({
      f: 1024.0,
      fovCorrectionFactor: 1.0,
      prevPfog0,
      wide: false,
      mirrorActive,
    });
    assertCameraMatchesOracle(rt, cam, exp, { maxUlps: 2, label: "near-equals-far" });
    assert.equal(rt.f32At(cam + CAM_OFF.perspective + 10 * 4), -Infinity, "d==f perspective[2].z == -Infinity");
    assert.equal(rt.f32At(cam + CAM_OFF.perspective + 14 * 4), Infinity, "d==f perspective[3].z == +Infinity");
  }
});

// ---------------------------------------------------------------------------
// 7. Repeated updates, interleaved scheduler dispatch, and clean kernel reboot/reload
// ---------------------------------------------------------------------------

test("repeated camera_update, interleaved dispatch/work/loop, and clean reboot preserve invariants", () => {
  const rt = createRuntime();
  const { e } = rt;
  requireCameraBuild(e);
  const limit = e.engine_limit();
  bootAndLoad(rt, limit);

  const cam = rt.val("*math-camera*");
  const mirrorActive = rt.mirrorCheatActive();
  const memBefore = e.memory.buffer.byteLength;
  const heap0Before = e.heap_used(0);
  const heap1Before = e.heap_used(1);

  // Alternate 4x3 and 16x9 24 times; verify determinism and zero heap/memory growth.
  const steady43 = computeExpectedCamera({
    wide: false,
    fovCorrectionFactor: 0.0,
    prevPfog0: bits2f(NEG_FLT_MAX_BITS),
    mirrorActive,
  });
  const steady169 = computeExpectedCamera({
    wide: true,
    fovCorrectionFactor: 0.0,
    prevPfog0: bits2f(NEG_FLT_MAX_BITS),
    mirrorActive,
  });

  for (let i = 0; i < 24; i++) {
    const wide = i & 1;
    assert.equal(e.camera_update(wide), cam, `repeat #${i} camera_update(${wide})`);
    assertCameraMatchesOracle(rt, cam, wide ? steady169 : steady43, { maxUlps: 2, label: `repeat-${i}` });
  }
  assert.equal(e.memory.buffer.byteLength, memBefore, "memory grew on repeated camera_update");
  assert.equal(e.heap_used(0), heap0Before, "global heap grew on repeated camera_update");
  assert.equal(e.heap_used(1), heap1Before, "debug heap grew on repeated camera_update");

  // Interleave camera_update with kernel dispatch, one-shot work process, and suspended loop process.
  assert.equal(e.dispatch(), 0, "idle dispatch after camera_update");
  assert.equal(e.visited(), 6);

  const pattern = 0xf0ca1234;
  const proc = e.queue_work(pattern);
  assert(proc > 0, "queue_work succeeded");
  const scratch = rt.u32(proc + 84);
  assert.equal(e.camera_update(1), cam, "camera_update while work queued");
  assert.equal(e.dispatch(), 0, "dispatch work process");
  assert.equal(e.visited(), 7);
  for (let o = 0; o < 16; o += 4) assert.equal(rt.u32(scratch + o), pattern, "work process wrote pattern");
  assertCameraMatchesOracle(rt, cam, steady169, { maxUlps: 2, label: "after-work-dispatch" });

  const loop = e.queue_loop();
  assert.equal(loop, proc, "loop reuses recycled process");
  for (let tick = 1; tick <= 3; tick++) {
    assert.equal(e.camera_update(tick & 1), cam, `camera_update during loop tick ${tick}`);
    assert.equal(e.dispatch(), 0, `loop dispatch tick ${tick}`);
    assert.equal(e.suspensions(), tick);
  }
  assert.equal(e.stop_loop(loop), 0, "stop_loop");
  assert.equal(e.dispatch(), 0, "idle dispatch after stop_loop");
  assert.equal(e.visited(), 6);
  assert.equal(e.camera_update(0), cam, "camera_update after loop cleanup");
  assertCameraMatchesOracle(rt, cam, steady43, { maxUlps: 2, label: "after-loop-cleanup" });
  assert.equal(e.heap_used(0), heap0Before, "global heap returned to baseline after dispatch");
  assert.equal(e.heap_used(1), heap1Before, "debug heap returned to baseline after dispatch");

  // Clean kernel reboot and full reload across 2 cycles resets and recreates *math-camera* cleanly.
  for (let cycle = 1; cycle <= 2; cycle++) {
    rt.copyKernel();
    assert.equal(e.boot(kernelBuf.length), 0, `reboot cycle ${cycle}`);
    assert.equal(e.engine_count(), 0);
    assert.equal(rt.tryVal("*math-camera*"), 0, `reboot cycle ${cycle}: *math-camera* cleared`);
    assert.equal(e.camera_update(0), 0, `reboot cycle ${cycle}: camera_update(0) unavailable`);
    assert.equal(e.camera_update(1), 0, `reboot cycle ${cycle}: camera_update(1) unavailable`);

    for (let i = 0; i < limit; i++) {
      const entry = gameArchive.entries[i];
      rt.stageEngine(entry.bytes);
      assert.equal(e.engine_load(i, entry.size), 0, `cycle ${cycle} load ${entry.name}`);
    }
    const camAfter = rt.val("*math-camera*");
    assert(camAfter >= 4 && (camAfter & 15) === 4, `cycle ${cycle} recreated *math-camera*`);
    assert.equal(rt.f32At(camAfter + CAM_OFF.fovCorrectionFactor), 0.0, `cycle ${cycle} fov-correction-factor reset`);
    assert.equal(rt.val("*pc-settings*"), e.s7(), `cycle ${cycle} *pc-settings* == #f`);
    const startupExp = computeExpectedCamera({
      wide: false,
      fovCorrectionFactor: 0.0,
      prevPfog0: 0.0,
      mirrorActive: rt.mirrorCheatActive(),
    });
    assertCameraMatchesOracle(rt, camAfter, startupExp, { maxUlps: 2, label: `cycle-${cycle}-startup` });
    assert.equal(e.camera_update(1), camAfter, `cycle ${cycle} camera_update(1)`);
    assertCameraMatchesOracle(rt, camAfter, steady169, { maxUlps: 2, label: `cycle-${cycle}-16x9` });
    assert.equal(e.memory.buffer.byteLength, memBefore, `cycle ${cycle} memory did not grow`);
  }
});
