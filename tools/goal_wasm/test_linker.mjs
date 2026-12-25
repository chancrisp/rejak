// Run from repo root: node tools/goal_wasm/test_linker.mjs
// Independent oracle and WebAssembly test suite for out/goal-wasm/loader.wasm
// targeting OpenGOAL Jak 1 v3 x86 object linking (dgo-h from out/jak1/iso/KERNEL.CGO).
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, "../..");
const cgoPath = path.join(repoRoot, "out/jak1/iso/KERNEL.CGO");
const wasmPath = path.join(repoRoot, "out/goal-wasm/loader.wasm");

const ARCHIVE_CAPACITY = 131072;
const LOOKUP_SCRATCH_OFFSET = 120000;
const N_SEG = 3;

const LINK_TABLE_END = 0;
const LINK_SYMBOL_OFFSET = 1;
const LINK_TYPE_PTR = 2;
const LINK_DISTANCE_TO_OTHER_SEG_64 = 3;
const LINK_DISTANCE_TO_OTHER_SEG_32 = 4;
const LINK_PTR = 5;
const LINK_ARM64_SYMBOL_MOV32 = 6;
const LINK_ARM64_OTHER_SEG_MOV32 = 7;

const DGO_H_SYMBOLS = [
  "_format",
  "basic",
  "dgo-entry",
  "dgo-file",
  "method-set!",
  "structure",
  "type",
];

const DGO_H_TYPES = [
  ["function", 9],
  ["string", 9],
];

// ---------------------------------------------------------------------------
// Independent DGO / OpenGOAL v3 x86 parser & relocation oracle
// Derived from common/link_types.h, game/kernel/jak1/klink.cpp,
// game/kernel/common/klink.cpp, and goalc/emitter/ObjectGenerator.cpp.
// ---------------------------------------------------------------------------

function readCStringFixed(buf, start, maxLen) {
  const slice = buf.subarray(start, start + maxLen);
  const nul = slice.indexOf(0);
  const end = nul === -1 ? maxLen : nul;
  return slice.subarray(0, end).toString("latin1");
}

function align16(n) {
  return (n + 15) & ~15;
}

export function parseDgoArchive(buf) {
  assert(buf.length >= 64, `DGO archive too small: ${buf.length}`);
  const objectCount = buf.readUInt32LE(0);
  const archiveName = readCStringFixed(buf, 4, 60);
  const entries = [];
  let pos = 64;

  for (let i = 0; i < objectCount; i++) {
    assert(pos + 64 <= buf.length, `Truncated ObjectHeader at entry ${i}`);
    const size = buf.readUInt32LE(pos);
    const name = readCStringFixed(buf, pos + 4, 60);
    const dataStart = pos + 64;
    assert(dataStart % 16 === 0, `Unaligned object payload at ${dataStart}`);
    assert(dataStart + size <= buf.length, `Truncated payload for ${name}`);
    entries.push({
      index: i,
      name,
      size,
      headerOffset: pos,
      dataOffset: dataStart,
      bytes: Buffer.from(buf.subarray(dataStart, dataStart + size)),
    });
    pos = dataStart + align16(size);
  }

  return { archiveName, objectCount, entries, endOffset: pos };
}

export function parseV3Object(objBuf) {
  assert(objBuf.length >= 68, `v3 object too small: ${objBuf.length}`);
  const magic = objBuf.subarray(0, 4).toString("latin1");
  assert.equal(magic, "GOAL", `Unexpected magic: ${JSON.stringify(magic)}`);

  const goalVersionMajor = objBuf.readUInt16LE(4);
  const goalVersionMinor = objBuf.readUInt16LE(6);
  const objectFileVersion = objBuf.readUInt32LE(8);
  const segmentCount = objBuf.readUInt32LE(12);
  assert.equal(goalVersionMajor, 1, `Unsupported GOAL major version: ${goalVersionMajor}`);
  assert.equal(objectFileVersion, 3, `Unsupported object version: ${objectFileVersion}`);
  assert.equal(segmentCount, N_SEG, `Unsupported segment count: ${segmentCount}`);

  const linkInfos = [];
  const codeInfos = [];
  for (let s = 0; s < N_SEG; s++) {
    linkInfos.push({
      offset: objBuf.readUInt32LE(16 + s * 8),
      size: objBuf.readUInt32LE(16 + s * 8 + 4),
    });
    codeInfos.push({
      offset: objBuf.readUInt32LE(40 + s * 8),
      size: objBuf.readUInt32LE(40 + s * 8 + 4),
    });
  }
  const linkBlockLength = objBuf.readUInt32LE(64);
  assert(
    linkBlockLength >= 68 && linkBlockLength <= objBuf.length,
    `Invalid link_block_length: ${linkBlockLength}`,
  );

  const rawSegments = [];
  const linkTables = [];
  const siteCounts = { 1: 0, 2: 0, 3: 0, 4: 0, 5: 0 };
  const symbols = new Set();
  const types = new Map();

  for (let s = 0; s < N_SEG; s++) {
    const ci = codeInfos[s];
    const codeStart = linkBlockLength + ci.offset;
    assert(codeStart + ci.size <= objBuf.length, `Segment ${s} code out of bounds`);
    rawSegments.push(Buffer.from(objBuf.subarray(codeStart, codeStart + ci.size)));

    const li = linkInfos[s];
    const linkStart = 4 + li.offset; // link_infos.offset is relative to m_link_block_ptr (file + 4)
    const linkEnd = linkStart + li.size;
    assert(
      linkStart >= 68 && linkEnd <= linkBlockLength,
      `Segment ${s} link table [${linkStart}, ${linkEnd}) out of bounds`,
    );

    const records = [];
    let p = linkStart;
    let sawEnd = false;
    while (p < linkEnd) {
      const tag = objBuf[p++];
      if (tag === LINK_TABLE_END) {
        sawEnd = true;
        break;
      } else if (tag === LINK_SYMBOL_OFFSET) {
        const nameStart = p;
        while (p < linkEnd && objBuf[p] !== 0) p++;
        assert(p < linkEnd, `Unterminated symbol name in seg ${s}`);
        const name = objBuf.subarray(nameStart, p).toString("latin1");
        p++;
        assert(p + 4 <= linkEnd, `Truncated symbol offset_count in seg ${s}`);
        const count = objBuf.readUInt32LE(p);
        p += 4;
        assert(p + count * 4 <= linkEnd, `Truncated symbol offsets in seg ${s}`);
        const offsets = [];
        for (let k = 0; k < count; k++) {
          offsets.push(objBuf.readUInt32LE(p));
          p += 4;
        }
        records.push({ tag, name, offsets });
        symbols.add(name);
        if (ci.size > 0) siteCounts[1] += count;
      } else if (tag === LINK_TYPE_PTR) {
        const nameStart = p;
        while (p < linkEnd && objBuf[p] !== 0) p++;
        assert(p < linkEnd, `Unterminated type name in seg ${s}`);
        const name = objBuf.subarray(nameStart, p).toString("latin1");
        p++;
        assert(p + 5 <= linkEnd, `Truncated type header in seg ${s}`);
        const methodCount = objBuf[p++];
        const count = objBuf.readUInt32LE(p);
        p += 4;
        assert(p + count * 4 <= linkEnd, `Truncated type offsets in seg ${s}`);
        const offsets = [];
        for (let k = 0; k < count; k++) {
          offsets.push(objBuf.readUInt32LE(p));
          p += 4;
        }
        records.push({ tag, name, methodCount, offsets });
        types.set(name, methodCount);
        if (ci.size > 0) siteCounts[2] += count;
      } else if (tag === LINK_DISTANCE_TO_OTHER_SEG_64 || tag === LINK_DISTANCE_TO_OTHER_SEG_32) {
        assert(p + 13 <= linkEnd, `Truncated cross-seg record in seg ${s}`);
        const targetSeg = objBuf[p++];
        assert(targetSeg < N_SEG, `Invalid target_seg ${targetSeg}`);
        const mineOff = objBuf.readUInt32LE(p);
        const tgtOff = objBuf.readUInt32LE(p + 4);
        const patchLoc = objBuf.readUInt32LE(p + 8);
        p += 12;
        records.push({ tag, targetSeg, mineOff, tgtOff, patchLoc });
        if (ci.size > 0) siteCounts[tag] += 1;
      } else if (tag === LINK_PTR) {
        assert(p + 8 <= linkEnd, `Truncated ptr record in seg ${s}`);
        const patchLoc = objBuf.readUInt32LE(p);
        const targetOff = objBuf.readUInt32LE(p + 4);
        p += 8;
        records.push({ tag, patchLoc, targetOff });
        if (ci.size > 0) siteCounts[5] += 1;
      } else {
        throw new Error(`Unsupported relocation tag ${tag} in seg ${s}`);
      }
    }
    assert(sawEnd, `Missing LINK_TABLE_END in seg ${s}`);
    linkTables.push(records);
  }

  return {
    goalVersionMajor,
    goalVersionMinor,
    objectFileVersion,
    segmentCount,
    linkBlockLength,
    linkInfos,
    codeInfos,
    rawSegments,
    linkTables,
    siteCounts,
    symbols,
    types,
  };
}

export function applyV3Relocations(parsed, { segmentBases, s7, resolveSymbol, resolveType }) {
  const outSegments = parsed.rawSegments.map((seg) => Buffer.from(seg));
  const counts = { 1: 0, 2: 0, 3: 0, 4: 0, 5: 0 };

  for (let s = 0; s < N_SEG; s++) {
    const segBuf = outSegments[s];
    if (segBuf.length === 0) continue;
    assert(segmentBases[s] !== 0, `Non-empty segment ${s} has base 0`);

    for (const rec of parsed.linkTables[s]) {
      if (rec.tag === LINK_SYMBOL_OFFSET) {
        const symAddr = resolveSymbol(rec.name) >>> 0;
        assert(symAddr !== 0, `Unresolved symbol: ${rec.name}`);
        const symOffset = (symAddr - (s7 >>> 0)) | 0;
        for (const off of rec.offsets) {
          assert(off + 4 <= segBuf.length, `Tag 1 patch OOB: seg ${s} off ${off}`);
          const current = segBuf.readInt32LE(off);
          if (current === -1) {
            segBuf.writeUInt32LE(symAddr, off);
          } else {
            segBuf.writeInt32LE(symOffset, off);
          }
          counts[1]++;
        }
      } else if (rec.tag === LINK_TYPE_PTR) {
        const typeAddr = resolveType(rec.name) >>> 0;
        assert(typeAddr !== 0, `Unresolved type: ${rec.name}`);
        for (const off of rec.offsets) {
          assert(off + 4 <= segBuf.length, `Tag 2 patch OOB: seg ${s} off ${off}`);
          segBuf.writeUInt32LE(typeAddr, off);
          counts[2]++;
        }
      } else if (rec.tag === LINK_DISTANCE_TO_OTHER_SEG_64) {
        assert(rec.patchLoc + 8 <= segBuf.length, `Tag 3 patch OOB: seg ${s} off ${rec.patchLoc}`);
        const mine = ((segmentBases[s] >>> 0) + rec.mineOff) >>> 0;
        const tgtBase = segmentBases[rec.targetSeg] >>> 0;
        const diff = tgtBase === 0
          ? -BigInt(mine)
          : BigInt((tgtBase + rec.tgtOff) >>> 0) - BigInt(mine);
        segBuf.writeBigInt64LE(diff, rec.patchLoc);
        counts[3]++;
      } else if (rec.tag === LINK_DISTANCE_TO_OTHER_SEG_32) {
        assert(rec.patchLoc + 4 <= segBuf.length, `Tag 4 patch OOB: seg ${s} off ${rec.patchLoc}`);
        const mine = ((segmentBases[s] >>> 0) + rec.mineOff) >>> 0;
        const tgtBase = segmentBases[rec.targetSeg] >>> 0;
        const diff = tgtBase === 0
          ? (-mine) | 0
          : (((tgtBase + rec.tgtOff) >>> 0) - mine) | 0;
        segBuf.writeInt32LE(diff, rec.patchLoc);
        counts[4]++;
      } else if (rec.tag === LINK_PTR) {
        assert(rec.patchLoc + 4 <= segBuf.length, `Tag 5 patch OOB: seg ${s} off ${rec.patchLoc}`);
        const value = ((segmentBases[s] >>> 0) + rec.targetOff) >>> 0;
        segBuf.writeUInt32LE(value, rec.patchLoc);
        counts[5]++;
      }
    }
  }

  return { segments: outSegments, counts };
}

// ---------------------------------------------------------------------------
// Synthetic DGO / v3 x86 builders (zero embedded game assets)
// ---------------------------------------------------------------------------

function u8(v) {
  return Buffer.from([v & 0xff]);
}

function u32le(v) {
  const b = Buffer.alloc(4);
  b.writeUInt32LE(v >>> 0, 0);
  return b;
}

function cstr(s) {
  return Buffer.concat([Buffer.from(s, "latin1"), u8(0)]);
}

function recSym(name, offsets) {
  return Buffer.concat([
    u8(LINK_SYMBOL_OFFSET),
    cstr(name),
    u32le(offsets.length),
    ...offsets.map(u32le),
  ]);
}

function recType(name, methodCount, offsets) {
  return Buffer.concat([
    u8(LINK_TYPE_PTR),
    cstr(name),
    u8(methodCount),
    u32le(offsets.length),
    ...offsets.map(u32le),
  ]);
}

function recCrossSeg(tag, targetSeg, mineOff, tgtOff, patchLoc) {
  return Buffer.concat([u8(tag), u8(targetSeg), u32le(mineOff), u32le(tgtOff), u32le(patchLoc)]);
}

function recPtr(patchLoc, targetOff) {
  return Buffer.concat([u8(LINK_PTR), u32le(patchLoc), u32le(targetOff)]);
}

function buildDgoArchive(entries, archiveName = "KERNEL.CGO") {
  const parts = [];
  const hdr = Buffer.alloc(64);
  hdr.writeUInt32LE(entries.length >>> 0, 0);
  hdr.write(archiveName.slice(0, 59), 4, "latin1");
  parts.push(hdr);

  for (const { name, data, declaredSize, rawName } of entries) {
    const oh = Buffer.alloc(64);
    oh.writeUInt32LE((declaredSize ?? data.length) >>> 0, 0);
    if (rawName) {
      rawName.copy(oh, 4, 0, Math.min(rawName.length, 60));
    } else {
      oh.write(name.slice(0, 59), 4, "latin1");
    }
    parts.push(oh, data);
    const pad = align16(data.length) - data.length;
    if (pad > 0) parts.push(Buffer.alloc(pad));
  }
  return Buffer.concat(parts);
}

function buildV3Object({
  segments = [Buffer.alloc(0), Buffer.alloc(0), Buffer.alloc(0)],
  linkTables = [u8(0), u8(0), u8(0)],
  magic = "GOAL",
  major = 1,
  minor = 0,
  objVersion = 3,
  segmentCount = 3,
  mutateHeader = null,
}) {
  const hdr = Buffer.alloc(68);
  hdr.write(magic.slice(0, 4), 0, "latin1");
  hdr.writeUInt16LE(major, 4);
  hdr.writeUInt16LE(minor, 6);
  hdr.writeUInt32LE(objVersion >>> 0, 8);
  hdr.writeUInt32LE(segmentCount >>> 0, 12);

  // Match ObjectGenerator::generate_header_v3: segments emitted in order 2, 1, 0.
  let linkOff = 64;
  let totalLink = 0;
  for (let s = N_SEG - 1; s >= 0; s--) {
    hdr.writeUInt32LE(linkOff >>> 0, 16 + s * 8);
    hdr.writeUInt32LE(linkTables[s].length >>> 0, 16 + s * 8 + 4);
    linkOff += linkTables[s].length;
    totalLink += linkTables[s].length;
  }

  let codeOff = 0;
  for (let s = N_SEG - 1; s >= 0; s--) {
    hdr.writeUInt32LE(codeOff >>> 0, 40 + s * 8);
    hdr.writeUInt32LE(segments[s].length >>> 0, 40 + s * 8 + 4);
    codeOff += segments[s].length;
  }

  hdr.writeUInt32LE((68 + totalLink) >>> 0, 64);
  if (mutateHeader) mutateHeader(hdr);

  return Buffer.concat([
    hdr,
    linkTables[2],
    linkTables[1],
    linkTables[0],
    segments[2],
    segments[1],
    segments[0],
  ]);
}

function buildSyntheticAllTagsObject() {
  // Segment 0 (MAIN): 32 bytes
  //   0..3:  type ptr ("function")
  //   4..7:  tag 1 symbol offset ("basic", orig 0x0badbeef -> sym_addr - s7)
  //   8..11: tag 1 symbol absolute ("dgo-entry", orig -1 -> sym_addr)
  //  12..15: tag 5 intra-seg ptr -> seg0 + 24
  //  16..23: tag 3 64-bit cross-seg diff -> seg2 + 16 (mine=24)
  //  24..31: untouched sentinel bytes
  const seg0 = Buffer.alloc(32, 0x5a);
  seg0.writeUInt32LE(0xaeaeaeae, 0);
  seg0.writeUInt32LE(0x0badbeef, 4);
  seg0.writeInt32LE(-1, 8);
  seg0.writeUInt32LE(0x11223344, 12);
  seg0.writeBigUInt64LE(0n, 16);

  // Segment 1 (DEBUG): 40 bytes
  //   0..3:  type ptr ("string")
  //   4..7:  tag 4 same-seg diff -> seg1 + 32 (mine=8)
  //   8..15: tag 3 cross-seg diff -> seg0 + 4 (mine=16)
  //  16..19: tag 1 symbol offset ("_format", orig 0x0afeaffe -> sym_addr - s7)
  //  20..23: tag 5 intra-seg ptr -> seg1 + 0
  //  24..39: untouched sentinel bytes
  const seg1 = Buffer.alloc(40, 0x3c);
  seg1.writeUInt32LE(0xbebebebe, 0);
  seg1.writeUInt32LE(0, 4);
  seg1.writeBigUInt64LE(0n, 8);
  seg1.writeUInt32LE(0x0afeaffe, 16);
  seg1.writeUInt32LE(0x55667788, 20);

  // Segment 2 (TOP_LEVEL): 28 bytes
  //   0..3:  type ptr ("function")
  //   4..7:  tag 1 symbol absolute ("method-set!", orig -1 -> sym_addr)
  //   8..11: tag 4 cross-seg diff -> seg1 + 24 (mine=12)
  //  12..15: tag 4 cross-seg diff -> seg0 + 24 (mine=16)
  //  16..27: untouched sentinel bytes
  const seg2 = Buffer.alloc(28, 0xa5);
  seg2.writeUInt32LE(0xaeaeaeae, 0);
  seg2.writeInt32LE(-1, 4);
  seg2.writeUInt32LE(0, 8);
  seg2.writeUInt32LE(0, 12);

  const link0 = Buffer.concat([
    recSym("basic", [4]),
    recSym("dgo-entry", [8]),
    recType("function", 9, [0]),
    recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_64, 2, 24, 16, 16),
    recPtr(12, 24),
    u8(LINK_TABLE_END),
  ]);
  const link1 = Buffer.concat([
    recSym("_format", [16]),
    recType("string", 9, [0]),
    recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_32, 1, 8, 32, 4),
    recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_64, 0, 16, 4, 8),
    recPtr(20, 0),
    u8(LINK_TABLE_END),
  ]);
  const link2 = Buffer.concat([
    recSym("method-set!", [4]),
    recType("function", 9, [0]),
    recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_32, 1, 12, 24, 8),
    recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_32, 0, 16, 24, 12),
    u8(LINK_TABLE_END),
  ]);

  return buildV3Object({ segments: [seg0, seg1, seg2], linkTables: [link0, link1, link2] });
}

function buildMinimalValidObject(seg2LinkTable, seg2Size = 32) {
  const seg2 = Buffer.alloc(seg2Size, 0x42);
  seg2.writeUInt32LE(0x0badbeef, 4);
  return buildV3Object({
    segments: [Buffer.alloc(0), Buffer.alloc(0), seg2],
    linkTables: [u8(0), u8(0), seg2LinkTable],
  });
}

// ---------------------------------------------------------------------------
// Wasm loader wrapper
// ---------------------------------------------------------------------------

function createLoader(module) {
  const { exports } = new WebAssembly.Instance(module);
  for (const name of [
    "memory",
    "archive_ptr",
    "link_object",
    "segment",
    "segment_size",
    "patches",
    "s7",
    "lookup",
  ]) {
    assert(name in exports, `Missing required Wasm export: ${name}`);
  }
  assert(exports.memory instanceof WebAssembly.Memory, "memory export is not WebAssembly.Memory");

  const mem = () => new Uint8Array(exports.memory.buffer);

  return {
    exports,
    archivePtr() {
      return exports.archive_ptr() >>> 0;
    },
    memoryByteLength() {
      return exports.memory.buffer.byteLength;
    },
    s7() {
      return exports.s7() >>> 0;
    },
    segmentAddr(i) {
      return exports.segment(i) >>> 0;
    },
    segmentSize(i) {
      return exports.segment_size(i) >>> 0;
    },
    segmentBytes(i) {
      const addr = exports.segment(i) >>> 0;
      const size = exports.segment_size(i) >>> 0;
      if (size === 0) return Buffer.alloc(0);
      assert(
        addr > 0 && addr + size <= exports.memory.buffer.byteLength,
        `segment(${i}) [${addr}, ${addr + size}) out of linear memory (${exports.memory.buffer.byteLength})`,
      );
      return Buffer.from(mem().subarray(addr, addr + size));
    },
    patches(kind) {
      return exports.patches(kind) >>> 0;
    },
    lookup(name, kind) {
      const scratch = (exports.archive_ptr() >>> 0) + LOOKUP_SCRATCH_OFFSET;
      const encoded = Buffer.from(`${name}\0`, "latin1");
      assert(
        LOOKUP_SCRATCH_OFFSET + encoded.length <= ARCHIVE_CAPACITY,
        "lookup name exceeds scratch capacity",
      );
      mem().set(encoded, scratch);
      return exports.lookup(scratch, kind) >>> 0;
    },
    linkBytes(buf, overrideLength = buf.length) {
      const ptr = exports.archive_ptr() >>> 0;
      assert(
        ptr + ARCHIVE_CAPACITY <= exports.memory.buffer.byteLength,
        "archive buffer exceeds linear memory",
      );
      if (buf.length > 0) {
        const copyLen = Math.min(buf.length, ARCHIVE_CAPACITY);
        mem().set(buf.subarray(0, copyLen), ptr);
      }
      return exports.link_object(overrideLength);
    },
  };
}

function assertLinkedMatchesOracle(loader, parsedObj) {
  const segBases = [0, 1, 2].map((i) => loader.segmentAddr(i));
  const segSizes = [0, 1, 2].map((i) => loader.segmentSize(i));
  const archStart = loader.archivePtr();
  const archEnd = archStart + ARCHIVE_CAPACITY;

  for (let i = 0; i < N_SEG; i++) {
    assert.equal(segSizes[i], parsedObj.codeInfos[i].size, `segment_size(${i}) mismatch`);
    if (segSizes[i] === 0) {
      assert.equal(segBases[i], 0, `empty segment(${i}) should have address 0`);
    } else {
      assert(segBases[i] > 0, `non-empty segment(${i}) has address 0`);
      const end = segBases[i] + segSizes[i];
      assert(end <= loader.memoryByteLength(), `segment(${i}) extends past Wasm memory`);
      assert(
        end <= archStart || segBases[i] >= archEnd,
        `segment(${i}) [${segBases[i]}, ${end}) overlaps archive buffer [${archStart}, ${archEnd})`,
      );
    }
  }

  // Non-empty segments must not overlap each other.
  for (let i = 0; i < N_SEG; i++) {
    if (segSizes[i] === 0) continue;
    for (let j = i + 1; j < N_SEG; j++) {
      if (segSizes[j] === 0) continue;
      const disjoint =
        segBases[i] + segSizes[i] <= segBases[j] || segBases[j] + segSizes[j] <= segBases[i];
      assert(disjoint, `segments ${i} and ${j} overlap in linear memory`);
    }
  }

  const s7 = loader.s7();
  assert(s7 > 0, "s7() must be nonzero");

  const expected = applyV3Relocations(parsedObj, {
    segmentBases: segBases,
    s7,
    resolveSymbol: (name) => loader.lookup(name, 1),
    resolveType: (name) => loader.lookup(name, 2),
  });

  for (let tag = 1; tag <= 5; tag++) {
    assert.equal(loader.patches(tag), expected.counts[tag], `patches(${tag}) mismatch`);
  }

  for (let i = 0; i < N_SEG; i++) {
    if (segSizes[i] === 0) continue;
    const actual = loader.segmentBytes(i);
    assert.equal(actual.length, expected.segments[i].length, `segment ${i} length mismatch`);
    const mismatchIdx = actual.findIndex((b, idx) => b !== expected.segments[i][idx]);
    assert.equal(
      mismatchIdx,
      -1,
      `segment ${i} byte mismatch at offset ${mismatchIdx}: actual=0x${
        mismatchIdx >= 0 ? actual[mismatchIdx].toString(16) : ""
      } expected=0x${
        mismatchIdx >= 0 ? expected.segments[i][mismatchIdx].toString(16) : ""
      }`,
    );
  }
}

// ---------------------------------------------------------------------------
// Load local KERNEL.CGO fixture dynamically (never embedded)
// ---------------------------------------------------------------------------

assert(existsSync(cgoPath), `Missing local game archive: ${cgoPath}`);
const kernelCgo = readFileSync(cgoPath);
const parsedArchive = parseDgoArchive(kernelCgo);
const dgoHEntry = parsedArchive.entries.find((e) => e.name === "dgo-h");
assert(dgoHEntry, "KERNEL.CGO does not contain dgo-h");
const parsedDgoH = parseV3Object(dgoHEntry.bytes);

// ---------------------------------------------------------------------------
// 1. Independent Oracle Verification on local KERNEL.CGO
// ---------------------------------------------------------------------------

test("independent oracle parses KERNEL.CGO and derives exact dgo-h metadata", () => {
  assert.equal(kernelCgo.length, 92224);
  assert(kernelCgo.length <= ARCHIVE_CAPACITY);
  assert.equal(parsedArchive.archiveName, "KERNEL.CGO");
  assert.equal(parsedArchive.objectCount, 8);
  assert.equal(parsedArchive.endOffset, kernelCgo.length);

  // Every object in KERNEL.CGO must parse as valid v3 x86 with zero ARM64 relocations.
  for (const entry of parsedArchive.entries) {
    const parsed = parseV3Object(entry.bytes);
    assert.equal(parsed.objectFileVersion, 3);
    assert.equal(parsed.segmentCount, 3);
  }

  assert.equal(dgoHEntry.index, 6);
  assert.equal(dgoHEntry.size, 1226);
  assert.equal(parsedDgoH.linkBlockLength, 484);
  assert.deepEqual(
    parsedDgoH.codeInfos.map((c) => c.size),
    [0, 571, 171],
  );
  assert.deepEqual(parsedDgoH.siteCounts, { 1: 19, 2: 11, 3: 0, 4: 10, 5: 0 });
  assert.deepEqual([...parsedDgoH.symbols].sort(), DGO_H_SYMBOLS);
  assert.deepEqual([...parsedDgoH.types.entries()].sort(), DGO_H_TYPES);

  // Dry-run oracle patching with deterministic mock addresses and verify every patched & unpatched byte.
  const mockS7 = 0x20000;
  const mockSymMap = new Map(DGO_H_SYMBOLS.map((name, i) => [name, mockS7 + 0x100 + i * 8]));
  const mockTypeMap = new Map(DGO_H_TYPES.map(([name], i) => [name, 0x30000 + i * 0x40]));
  const mockSegBases = [0, 0x40000, 0x41000];
  const patched = applyV3Relocations(parsedDgoH, {
    segmentBases: mockSegBases,
    s7: mockS7,
    resolveSymbol: (n) => mockSymMap.get(n) ?? 0,
    resolveType: (n) => mockTypeMap.get(n) ?? 0,
  });

  assert.deepEqual(patched.counts, { 1: 19, 2: 11, 3: 0, 4: 10, 5: 0 });
  assert.equal(patched.segments[1].readUInt32LE(0), mockTypeMap.get("function"));
  assert.equal(patched.segments[1].readUInt32LE(320), mockTypeMap.get("string"));
  assert.equal(patched.segments[1].readInt32LE(35), mockSymMap.get("_format") - mockS7);
  assert.equal(patched.segments[1].readInt32LE(19), 324 - 23);
  assert.equal(
    patched.segments[2].readInt32LE(74),
    (mockSegBases[1] + 4) - (mockSegBases[2] + 78),
  );
  assert.equal(
    patched.segments[2].readInt32LE(156),
    (mockSegBases[1] + 132) - (mockSegBases[2] + 160),
  );

  // Also self-verify the synthetic all-5-tags fixture parses and patches cleanly in the oracle.
  const synthParsed = parseV3Object(buildSyntheticAllTagsObject());
  const synthPatched = applyV3Relocations(synthParsed, {
    segmentBases: [0x50000, 0x51000, 0x52000],
    s7: mockS7,
    resolveSymbol: (n) => mockSymMap.get(n) ?? 0,
    resolveType: (n) => mockTypeMap.get(n) ?? 0,
  });
  assert.deepEqual(synthPatched.counts, { 1: 4, 2: 3, 3: 2, 4: 3, 5: 2 });
  assert.equal(synthPatched.segments[0].readInt32LE(4), mockSymMap.get("basic") - mockS7);
  assert.equal(synthPatched.segments[0].readUInt32LE(8), mockSymMap.get("dgo-entry"));
  assert.equal(synthPatched.segments[0].readUInt32LE(12), 0x50000 + 24);
  assert.equal(synthPatched.segments[0].readBigInt64LE(16), BigInt(0x52000 + 16) - BigInt(0x50000 + 24));
  assert.equal(synthPatched.segments[1].readBigInt64LE(8), BigInt(0x50000 + 4) - BigInt(0x51000 + 16));
});

// ---------------------------------------------------------------------------
// 2. Wasm Loader Tests (out/goal-wasm/loader.wasm)
// ---------------------------------------------------------------------------

let wasmModule = null;
if (existsSync(wasmPath)) {
  wasmModule = new WebAssembly.Module(readFileSync(wasmPath));
}

function requireWasm() {
  assert(wasmModule, `Missing Wasm loader binary: ${wasmPath}`);
  return wasmModule;
}

test("loader.wasm has zero imports and exposes the expected ABI", () => {
  const mod = requireWasm();
  assert.deepEqual(WebAssembly.Module.imports(mod), []);
  const loader = createLoader(mod);
  assert(loader.archivePtr() + ARCHIVE_CAPACITY <= loader.memoryByteLength());
  assert(loader.s7() > 0);
});

test("links dgo-h from KERNEL.CGO and matches independent byte-for-byte oracle", () => {
  const loader = createLoader(requireWasm());
  const rc = loader.linkBytes(kernelCgo);
  assert.equal(rc, 0, `link_object(KERNEL.CGO) failed with ${rc}`);

  // Verify allowed symbol & type lookups and rejection of unknown / cross-kind names.
  const symAddrs = new Set();
  for (const name of DGO_H_SYMBOLS) {
    const addr = loader.lookup(name, 1);
    assert(addr > 0, `Expected nonzero symbol address for ${name}`);
    symAddrs.add(addr);
  }
  assert.equal(symAddrs.size, DGO_H_SYMBOLS.length, "Duplicate symbol addresses");

  const typeAddrs = new Set();
  for (const [name] of DGO_H_TYPES) {
    const addr = loader.lookup(name, 2);
    assert(addr > 0, `Expected nonzero type address for ${name}`);
    typeAddrs.add(addr);
  }
  assert.equal(typeAddrs.size, DGO_H_TYPES.length, "Duplicate type addresses");

  for (const bad of ["", "nonexistent", "gkernel", "ultimate-memcpy", "_format "]) {
    assert.equal(loader.lookup(bad, 1), 0, `Unexpected symbol hit for ${JSON.stringify(bad)}`);
    assert.equal(loader.lookup(bad, 2), 0, `Unexpected type hit for ${JSON.stringify(bad)}`);
  }
  assert.equal(loader.lookup("_format", 2), 0, "Symbol _format must not resolve as type");
  assert.equal(loader.lookup("method-set!", 2), 0, "Symbol method-set! must not resolve as type");
  assert.equal(loader.lookup("function", 1), 0, "Type function must not resolve as dgo-h symbol");
  assert.equal(loader.lookup("string", 1), 0, "Type string must not resolve as dgo-h symbol");
  assert.equal(loader.lookup("_format", 0), 0, "Invalid lookup kind 0 must return 0");
  assert.equal(loader.lookup("function", 3), 0, "Invalid lookup kind 3 must return 0");

  // Full byte-for-byte comparison against independent oracle.
  assertLinkedMatchesOracle(loader, parsedDgoH);

  // Explicit spot-checks on key dgo-h relocation sites.
  const seg1 = loader.segmentBytes(1);
  const seg2 = loader.segmentBytes(2);
  assert.equal(seg1.readUInt32LE(0), loader.lookup("function", 2));
  assert.equal(seg1.readUInt32LE(320), loader.lookup("string", 2));
  assert.equal(seg1.readInt32LE(35), (loader.lookup("_format", 1) - loader.s7()) | 0);
  assert.equal(seg1.readInt32LE(19), 324 - 23);
  assert.equal(
    seg2.readInt32LE(74),
    ((loader.segmentAddr(1) + 4) - (loader.segmentAddr(2) + 78)) | 0,
  );
  assert.equal(
    seg2.readInt32LE(156),
    ((loader.segmentAddr(1) + 132) - (loader.segmentAddr(2) + 160)) | 0,
  );
});

test("links synthetic v3 x86 dgo-h covering all 5 tags (including tag 1 -1 abs, tag 3 64-bit, tag 5 ptr) and all 3 segments", () => {
  const loader = createLoader(requireWasm());
  const obj = buildSyntheticAllTagsObject();
  const parsed = parseV3Object(obj);
  const archive = buildDgoArchive([{ name: "dgo-h", data: obj }]);

  const rc = loader.linkBytes(archive);
  assert.equal(rc, 0, `Synthetic all-tags link failed with ${rc}`);
  assert.deepEqual(
    [1, 2, 3, 4, 5].map((k) => loader.patches(k)),
    [4, 3, 2, 3, 2],
  );
  assertLinkedMatchesOracle(loader, parsed);
});

test("both distance widths resolve an empty target to GOAL null", () => {
  const loader = createLoader(requireWasm());
  const seg2 = Buffer.alloc(32, 0x77);
  seg2.writeUInt32LE(0, 8);
  const obj = buildV3Object({
    segments: [Buffer.alloc(0), Buffer.alloc(0), seg2],
    linkTables: [
      u8(0),
      u8(0),
      Buffer.concat([recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_32, 0, 16, 0, 8),
                     recCrossSeg(LINK_DISTANCE_TO_OTHER_SEG_64, 1, 32, 0x12345678, 16), u8(0)]),
    ],
  });
  const parsed = parseV3Object(obj);
  const archive = buildDgoArchive([{ name: "dgo-h", data: obj }]);

  const rc = loader.linkBytes(archive);
  assert.equal(rc, 0, `Empty-target link failed with ${rc}`);
  assertLinkedMatchesOracle(loader, parsed);
});

test("rejects malformed archives, object headers, tables and overlapping patches", () => {
  const loader = createLoader(requireWasm());
  const wrapped = data => buildDgoArchive([{name: "dgo-h", data}]);
  const record = (...parts) => buildMinimalValidObject(Buffer.concat([...parts, u8(0)]));
  const reject = (label, buf, code) => {
    const rc = loader.linkBytes(buf);
    assert.notEqual(rc, 0, label);
    if (code !== undefined) assert.equal(rc, code, label);
    for (const i of [0, 1, 2]) {
      assert.equal(loader.segmentAddr(i), 0, label);
      assert.equal(loader.segmentSize(i), 0, label);
    }
    for (const kind of [1, 2, 3, 4, 5]) assert.equal(loader.patches(kind), 0, label);
  };

  for (const len of [0, 32, dgoHEntry.headerOffset + 32, dgoHEntry.dataOffset,
                     dgoHEntry.dataOffset + dgoHEntry.size - 1, kernelCgo.length - 1]) {
    reject("truncated at " + len, kernelCgo.subarray(0, len));
  }
  for (const len of [ARCHIVE_CAPACITY + 1, -1]) {
    assert.equal(loader.linkBytes(kernelCgo, len), 1, "invalid caller length");
  }
  const entry = {name: "dgo-h", data: dgoHEntry.bytes};
  reject("no objects", buildDgoArchive([]), 3);
  reject("wrong name", buildDgoArchive([{...entry, name: "other"}]), 3);
  reject("duplicate name", buildDgoArchive([entry, entry]), 4);
  reject("unterminated name", buildDgoArchive([{...entry, rawName: Buffer.alloc(60, 65)}]), 2);
  for (const declaredSize of [5000, 0xfffffff0]) {
    reject("declared size", buildDgoArchive([{...entry, declaredSize}]), 2);
    reject("prior entry size", buildDgoArchive([{...entry, name: "other", declaredSize}, entry]), 2);
  }
  const padded = wrapped(entry.data);
  padded[padded.length - 1] = 1;
  reject("nonzero padding", padded, 2);
  reject("short v3 header", wrapped(entry.data.subarray(0, 67)), 5);

  for (const [field, offset, values] of [
    ["magic", 0, [0, 0xffffffff]], ["major", 4, [2]], ["object version", 8, [2, 4, 5]],
    ["segment count", 12, [0, 2, 4]], ["link offset", 32, [4, 0xfffffff0]],
    ["link size", 36, [999]], ["code offset", 56, [0xfffffff0]], ["code size", 60, [4096]],
    ["link block length", 64, [64, 4096]],
  ]) {
    for (const v of values) {
      const obj = Buffer.from(entry.data);
      obj.writeUInt32LE(v, offset);
      reject(field + " = " + v, wrapped(obj), 5);
    }
  }
  const empty = Buffer.alloc(0);
  const sized = (a, b) => wrapped(buildV3Object({segments: [Buffer.alloc(a), Buffer.alloc(b), empty]}));
  assert.equal(loader.linkBytes(sized(4096, 0)), 0);
  reject("arena overflow", sized(4097, 0), 9);
  reject("alignment overflow", sized(1, 4081), 9);
  reject("empty segment with a resolver record", wrapped(buildV3Object({
    linkTables: [Buffer.concat([recSym("basic", []), u8(0)]), u8(0), u8(0)],
  })), 6);
  for (const [label, raw] of [
    ["missing end marker", recSym("_format", [4])],
    ["trailing payload", Buffer.from([0, 0])],
    ["unterminated name", Buffer.concat([u8(1), Buffer.from("_format")])],
    ["truncated offsets", Buffer.concat([u8(1), cstr("_format"), u32le(2), u32le(4)])],
    ["offset count overflow", Buffer.concat([u8(1), cstr("_format"), u32le(0x40000001), u32le(4)])],
    ["truncated type", Buffer.concat([u8(2), cstr("function"), u8(9)])],
    ...[3, 4, 5].map(tag => ["truncated tag " + tag, Buffer.from([tag, 2, 0, 0, 0])]),
  ]) reject(label, wrapped(buildMinimalValidObject(raw)), 6);
  for (const tag of [LINK_ARM64_SYMBOL_MOV32, LINK_ARM64_OTHER_SEG_MOV32, 0xfe]) {
    reject("unsupported tag " + tag, wrapped(record(u8(tag))), 7);
  }
  for (const [label, rec, code] of [
    ["unknown symbol", recSym("unknown-symbol", [4]), 10],
    ["unknown type", recType("unknown-type", 9, [4]), 10],
    ["type as symbol", recSym("string", [4]), 10],
    ["symbol as type", recType("_format", 9, [4]), 10],
    ["wrong method count", recType("function", 8, [4]), 10],
    ["other object's symbol", recSym("enter-state", [4]), 10],
    ["maximum name", recSym("a".repeat(255), [4]), 10],
    ["name too long", recSym("a".repeat(256), [4]), 6],
    ["symbol beyond end", recSym("_format", [30]), 8],
    ["symbol offset overflow", recSym("_format", [0xfffffffc]), 8],
    ["type beyond end", recType("function", 9, [30]), 8],
    ["64-bit write beyond end", recCrossSeg(3, 2, 16, 4, 28), 8],
    ["32-bit write beyond end", recCrossSeg(4, 2, 16, 4, 30), 8],
    ["bad segment", recCrossSeg(4, 3, 16, 4, 8), 8],
    ["bad source", recCrossSeg(4, 2, 33, 4, 8), 8],
    ["bad target", recCrossSeg(4, 2, 16, 32, 8), 8],
    ["pointer beyond end", recPtr(30, 0), 8],
    ["pointer target beyond end", recPtr(4, 32), 8],
    ["duplicate patch", recSym("basic", [4, 4]), 8],
  ]) reject(label, wrapped(record(rec)), code);
  reject("partial overlap", wrapped(record(recPtr(0, 8), recCrossSeg(3, 2, 16, 8, 3))), 8);
  assert.equal(loader.linkBytes(kernelCgo), 0);
  assertLinkedMatchesOracle(loader, parsedDgoH);
});

test("same-instance reload clears prior segments and counts", () => {
  const loader = createLoader(requireWasm());
  const obj = buildSyntheticAllTagsObject();
  for (const [buf, parsed] of [
    [kernelCgo, parsedDgoH],
    [buildDgoArchive([{name: "dgo-h", data: obj}]), parseV3Object(obj)],
    [kernelCgo, parsedDgoH],
  ]) {
    assert.equal(loader.linkBytes(buf), 0);
    assertLinkedMatchesOracle(loader, parsed);
  }
});

test("relocates all eight kernel objects independently using test-only addresses", () => {
  const mod = new WebAssembly.Module(readFileSync(path.join(repoRoot, "out/goal-wasm/test_archive.wasm")));
  assert.deepEqual(WebAssembly.Module.imports(mod), []);
  const e = new WebAssembly.Instance(mod).exports;
  const mem = new Uint8Array(e.memory.buffer);
  mem.set(kernelCgo, e.input());
  for (const alias of [0, 1]) assert.equal(e.alias(kernelCgo.length, alias), 1);
  assert.deepEqual(Buffer.from(mem.subarray(e.input(), e.input() + kernelCgo.length)), kernelCgo);
  let sites = 0;
  for (const entry of parsedArchive.entries) {
    const parsed = parseV3Object(entry.bytes);
    assert.equal(e.link(kernelCgo.length, entry.headerOffset + 4), 0, entry.name);
    // The C driver interns distinct test addresses in order of first reference.
    const interned = new Map();
    const address = key => {
      if (!interned.has(key)) interned.set(key, e.base() + interned.size * 4);
      return interned.get(key);
    };
    const out = new Uint32Array(e.memory.buffer, e.result(), 12);
    const expected = applyV3Relocations(parsed, {
      segmentBases: out.slice(0, 3), s7: e.base(),
      resolveSymbol: name => address("symbol " + name),
      resolveType: name => address("type " + name),
    });
    for (let i = 0; i < 3; ++i) {
      const bytes = expected.segments[i];
      assert.equal(out[3 + i], bytes.length);
      assert.deepEqual(Buffer.from(mem.subarray(out[i], out[i] + bytes.length)), bytes, entry.name);
    }
    for (let k = 1; k <= 5; k++) {
      assert.equal(out[6 + k], expected.counts[k], entry.name);
      sites += out[6 + k];
    }
  }
  assert.equal(sites, 2397);
});

test("failed startup invalidates every object and permits a clean retry", () => {
  const loader = createLoader(requireWasm());
  const e = loader.exports;
  const input = new Uint8Array(e.memory.buffer, e.archive_ptr(), kernelCgo.length);
  for (const obj of parsedArchive.entries) {
    input.set(kernelCgo);
    assert.equal(e.boot(input.length), 0);
    const method = e.segment(1) + 4;
    assert.equal(e.callable(method), 1);
    const payload = obj.dataOffset;
    // Same name and valid layout, but native code from a different build.
    input[payload + obj.bytes.readUInt32LE(64) + 4] ^= 1;
    assert.equal(e.boot(input.length), 100);
    assert.equal(e.callable(method), 0);
    assert.notEqual(e.dispatch(), 0);
    assert.equal(e.inspect(0, 1, 2, 3), 0);
    assert.equal(e.new_state(), 0);
    for (const i of [0, 1, 2]) assert.equal(e.segment(i), 0);
    for (const tag of [1, 2, 3, 4, 5]) {
      assert.equal(e.patches(tag), 0);
      for (let i = 0; i < parsedArchive.entries.length; i++) assert.equal(e.unit_patches(i, tag), 0);
    }
    input.set(kernelCgo);
    input[payload + 68] = 7;
    assert.equal(e.boot(input.length), 7);
    assert.equal(e.segment(1), 0);
    assert.equal(e.new_state(), 0);
    input.set(kernelCgo);
    assert.equal(e.boot(input.length), 0);
    assert(e.inspect(0, 1, 2, 3));
  }
});

test("a registered GOAL method reads its linked string and reload restores it", () => {
  const e = createLoader(requireWasm()).exports;
  const memory = Buffer.from(e.memory.buffer);
  memory.set(kernelCgo, e.archive_ptr());
  assert.equal(e.boot(kernelCgo.length), 0);
  const debug = memory.subarray(e.segment(1), e.segment(1) + e.segment_size(1));
  const offset = debug.indexOf("offset: ~D");
  assert(offset > 0);
  debug[offset] = "O".charCodeAt(0);
  const inspect = () => {
    assert(e.inspect(0, 71, 31, 0));
    return memory.toString("ascii", e.output(), e.output() + e.length());
  };
  assert.match(inspect(), /Offset: 71/);
  assert.equal(e.boot(kernelCgo.length), 0);
  assert.match(inspect(), /offset: 71/);
});
