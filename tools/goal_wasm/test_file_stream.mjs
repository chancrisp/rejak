// Run: node tools/goal_wasm/test_file_stream.mjs
// Independent QA suite for the Jak 1 Wasm read-only file-stream API on
// out/goal-wasm/loader.wasm against local KERNEL.CGO, GAME.CGO, and TRA.DGO.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const loaderPath = path.join(root, "out/goal-wasm/loader.wasm");
const kernelPath = path.join(root, "out/jak1/iso/KERNEL.CGO");
const gamePath = path.join(root, "out/jak1/iso/GAME.CGO");
const traPath = path.join(root, "out/jak1/iso/TRA.DGO");

const wasmModule = new WebAssembly.Module(readFileSync(loaderPath));
const kernelBuf = readFileSync(kernelPath);
const gameBuf = readFileSync(gamePath);
const traBuf = readFileSync(traPath);

const SCRATCH = 120000;
const SYMBOL_STRING_OFFSET = 131072; // object_runtime.h: parallel symbol->string table (+128 KiB)
const INT32_MAX = 0x7fffffff;
const INT32_MIN = -0x80000000;
const SCE_SEEK_SET = 0;
const SCE_SEEK_CUR = 1;
const SCE_SEEK_END = 2;

const FILE_EXPORTS = [
  "file_open",
  "file_length",
  "file_seek",
  "file_capacity",
  "file_ptr",
  "file_data",
  "file_stage",
  "file_read",
  "file_close",
];

// Minimal DGO/CGO entry slicer for loading GAME.CGO through engine_limit().
function sliceDgoPrefix(buf, maxEntries) {
  assert(buf.length >= 64, "archive too small");
  const count = buf.readUInt32LE(0);
  const limit = Math.min(count, maxEntries);
  const entries = [];
  let pos = 64;
  for (let i = 0; i < limit; i++) {
    assert(pos + 64 <= buf.length, `truncated entry header ${i}`);
    const size = buf.readUInt32LE(pos);
    const nameField = buf.subarray(pos + 4, pos + 64);
    const nul = nameField.indexOf(0);
    assert(nul > 0, `invalid entry name at ${i}`);
    const name = nameField.subarray(0, nul).toString("ascii");
    const dataOffset = pos + 64;
    assert(dataOffset + size <= buf.length, `truncated payload for ${name}`);
    entries.push({ index: i, name, size, bytes: buf.subarray(dataOffset, dataOffset + size) });
    pos = (dataOffset + size + 15) & ~15;
  }
  return { count, entries };
}

function createRuntime() {
  const e = new WebAssembly.Instance(wasmModule).exports;
  const bytes = () => new Uint8Array(e.memory.buffer);
  const view = () => new DataView(e.memory.buffer);
  const u16 = (p) => view().getUint16(p, true);
  const u32 = (p) => view().getUint32(p, true);
  const i32 = (p) => view().getInt32(p, true);
  const copyKernel = (data = kernelBuf) => {
    assert(data.length <= SCRATCH, "KERNEL.CGO overlaps lookup scratch");
    bytes().set(data, e.archive_ptr());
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
  const method = (typeName, slot) => u32(val(typeName) + 16 + slot * 4);
  const readGoalString = (ptr) => {
    assert(ptr >= 4 && ptr + 4 <= e.memory.buffer.byteLength, `invalid string ptr 0x${ptr.toString(16)}`);
    assert.equal(u32(ptr - 4), val("string"), `0x${ptr.toString(16)} missing string type tag`);
    const len = u32(ptr);
    assert(ptr + 4 + len <= e.memory.buffer.byteLength, `string length ${len} out of bounds`);
    return Buffer.from(bytes().subarray(ptr + 4, ptr + 4 + len)).toString("ascii");
  };
  const symbolName = (symPtr) => {
    assert(symPtr >= 4 && symPtr + SYMBOL_STRING_OFFSET + 4 <= e.memory.buffer.byteLength,
      `invalid symbol ptr 0x${symPtr.toString(16)}`);
    assert.equal(u32(symPtr - 4), val("symbol"), `0x${symPtr.toString(16)} missing symbol type tag`);
    return readGoalString(u32(symPtr + SYMBOL_STRING_OFFSET));
  };
  return { e, bytes, u16, u32, i32, copyKernel, trySym, sym, val, method, readGoalString, symbolName };
}

function assertFileExports(e) {
  for (const name of FILE_EXPORTS) {
    assert.equal(typeof e[name], "function", `missing file export ${name}`);
  }
  assert.equal(e.file_write, undefined, "read-only file API must not export file_write");
}

function assertFuncTagged(rt, addr, label) {
  assert(addr >= 4 && addr < rt.e.memory.buffer.byteLength, `${label}: invalid address 0x${addr.toString(16)}`);
  const funcType = rt.u32(rt.val("identity") - 4);
  assert.notEqual(funcType, 0, "identity missing function type tag");
  assert.equal(rt.u32(addr - 4), funcType, `${label}: missing function type tag`);
}

function assertClosedOpsReject(e, label) {
  assert(e.file_length() < 0, `${label}: file_length() must reject`);
  assert.equal(e.file_seek(0, SCE_SEEK_SET), -1, `${label}: file_seek(0, SET) must reject`);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), -1, `${label}: file_seek(0, CUR) must reject`);
  assert.equal(e.file_seek(0, SCE_SEEK_END), -1, `${label}: file_seek(0, END) must reject`);
  assert.notEqual(e.file_stage(0, 0), 0, `${label}: file_stage(0, 0) must reject`);
  assert.notEqual(e.file_stage(0, 1), 0, `${label}: file_stage(0, 1) must reject`);
  assert.equal(e.file_read(0), -1, `${label}: file_read(0) must reject`);
  assert.equal(e.file_read(1), -1, `${label}: file_read(1) must reject`);
  assert.notEqual(e.file_close(), 0, `${label}: file_close() must reject`);
}

function bootAndLoadEngine(rt) {
  const { e } = rt;
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0, "kernel boot failed");
  const limit = e.engine_limit();
  const cap = e.engine_capacity();
  const ptr = e.engine_ptr();
  assert(Number.isInteger(limit) && limit >= 1, `invalid engine_limit ${limit}`);
  assert(cap > 0 && ptr > 0 && ptr + cap <= e.memory.buffer.byteLength, "engine stage out of bounds");
  const { entries } = sliceDgoPrefix(gameBuf, limit);
  assert.equal(entries.length, limit, "GAME.CGO shorter than engine_limit()");
  for (let i = 0; i < limit; i++) {
    const entry = entries[i];
    assert(entry.size <= cap, `GAME[${i}] (${entry.name}) size ${entry.size} exceeds engine_capacity ${cap}`);
    rt.bytes().set(entry.bytes, ptr);
    assert.equal(e.engine_load(i, entry.size), 0, `engine_load(${i}) [${entry.name}] failed`);
  }
  assert.equal(e.engine_count(), limit);
  return { limit, entries };
}

function stageSlice(rt, source, offset, length) {
  const { e } = rt;
  const cap = e.file_capacity();
  assert(length >= 0 && length <= cap, `stage length ${length} exceeds file_capacity ${cap}`);
  assert(offset >= 0 && offset + length <= source.length, `source slice [${offset}, ${offset + length}) OOB`);
  rt.bytes().set(source.subarray(offset, offset + length), e.file_ptr());
  assert.equal(e.file_stage(offset, length), 0, `file_stage(${offset}, ${length}) failed`);
}

function readAndVerify(rt, source, requestedLength, expectedOffset, expectedLength) {
  const { e } = rt;
  const cap = e.file_capacity();
  const dataPtr = e.file_data();
  rt.bytes().fill(0xa5, dataPtr, dataPtr + cap);
  const got = e.file_read(requestedLength);
  assert.equal(got, expectedLength, `file_read(${requestedLength}) at offset ${expectedOffset}`);
  assert(got <= cap, `file_read returned ${got} > file_capacity ${cap}`);
  const actual = Buffer.from(rt.bytes().subarray(dataPtr, dataPtr + got));
  const expected = source.subarray(expectedOffset, expectedOffset + got);
  assert.equal(Buffer.compare(actual, expected), 0, `byte mismatch at offset ${expectedOffset} (${got} bytes)`);
  if (got < cap) {
    assert.equal(rt.bytes()[dataPtr + got], 0xa5, `file_read wrote past ${got} bytes in file_data()`);
  }
  return got;
}

// ---------------------------------------------------------------------------
// Tests
// ---------------------------------------------------------------------------

test("file exports exist, buffers are bounded/disjoint, and pre-boot or failed-boot calls reject", () => {
  assert.deepEqual(WebAssembly.Module.imports(wasmModule), []);
  assert(traBuf.length > 64, "TRA.DGO fixture missing or truncated");

  const rt = createRuntime();
  const { e } = rt;
  assertFileExports(e);

  const memLen = e.memory.buffer.byteLength;
  const cap = e.file_capacity();
  const stagePtr = e.file_ptr();
  const dataPtr = e.file_data();
  assert(Number.isInteger(cap) && cap > 0, `invalid file_capacity ${cap}`);
  assert(stagePtr > 0 && stagePtr + cap <= memLen, "file_ptr() staging buffer out of bounds");
  assert(dataPtr > 0 && dataPtr + cap <= memLen, "file_data() output buffer out of bounds");
  assert(
    stagePtr + cap <= dataPtr || dataPtr + cap <= stagePtr,
    "file_ptr() and file_data() buffers must not overlap",
  );

  // Uninitialized / pre-boot guard.
  assert.equal(e.file_open(0), 0, "pre-boot file_open(0) must reject");
  assert.equal(e.file_open(traBuf.length), 0, "pre-boot file_open(TRA.DGO) must reject");
  assertClosedOpsReject(e, "pre-boot");

  // Failed boot leaves file API rejected.
  rt.copyKernel();
  assert.notEqual(e.boot(kernelBuf.length - 1), 0, "truncated kernel boot must fail");
  assert.equal(e.file_open(16), 0, "failed-boot file_open must reject");
  assertClosedOpsReject(e, "failed-boot");
});

test("file-io installs file-stream type, slot 4 file-stream-length, and valid file-stream layout", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertFileExports(e);

  const { entries } = bootAndLoadEngine(rt);
  assert(entries.some((entry) => entry.name === "file-io"), "engine_limit() must include file-io");

  // Verify file-stream type descriptor (kscheme.cpp:1642, file-io.gc:21-47).
  const fsType = rt.val("file-stream");
  assert.equal(rt.u32(fsType - 4), rt.val("type"), "file-stream type tag");
  assert.equal(rt.u32(fsType), rt.sym("file-stream"), "file-stream symbol");
  assert.equal(rt.u32(fsType + 4), rt.val("basic"), "file-stream parent must be basic");
  assert.equal(rt.u16(fsType + 8), 20, "file-stream size must be 20 (0x14)");
  assert.equal(rt.u16(fsType + 10), 32, "file-stream padded size must be 32");
  assert.equal(rt.u16(fsType + 12), 0, "file-stream heap_base must be 0");
  assert.equal(rt.u16(fsType + 14), 9, "file-stream method count must be 9");

  assertFuncTagged(rt, rt.method("file-stream", 0), "file-stream.new");
  assert.notEqual(rt.method("file-stream", 0), rt.method("basic", 0), "file-stream must override new");
  assertFuncTagged(rt, rt.method("file-stream", 3), "file-stream.inspect");

  const fsLenFn = rt.val("file-stream-length");
  assert.notEqual(fsLenFn, 0, "file-stream-length must be nonzero");
  assert.equal(
    rt.method("file-stream", 4),
    fsLenFn,
    "file-stream method slot 4 must match file-stream-length",
  );
  assert.notEqual(rt.method("file-stream", 4), rt.method("basic", 4), "file-stream slot 4 must override basic.length");

  // Verify file-info type and *file-temp-string* from file-io.gc:58-82.
  const fiType = rt.val("file-info");
  assert.equal(rt.u32(fiType - 4), rt.val("type"), "file-info type tag");
  assert.equal(rt.u32(fiType + 4), rt.val("basic"), "file-info parent");
  assert.equal(rt.u16(fiType + 8), 32, "file-info size");
  assert.equal(rt.u16(fiType + 14), 9, "file-info method count");
  assertFuncTagged(rt, rt.method("file-info", 2), "file-info.print");
  assertFuncTagged(rt, rt.method("file-info", 3), "file-info.inspect");

  const tempStr = rt.val("*file-temp-string*");
  assert.equal(rt.u32(tempStr - 4), rt.val("string"), "*file-temp-string* type tag");
  assert.equal(rt.u32(tempStr), 128, "*file-temp-string* length");
  assert.equal(rt.bytes()[tempStr + 4], 0, "*file-temp-string* must start empty");

  // Closed operations reject before file_open().
  assertClosedOpsReject(e, "post-load before open");

  // Open stream and inspect live FileStream layout (kernel_types.h:39-44, file-io.gc:21-35).
  const fs = e.file_open(traBuf.length);
  assert(fs >= 4 && (fs & 3) === 0 && fs + 16 <= e.memory.buffer.byteLength, `invalid file-stream ptr 0x${fs.toString(16)}`);
  assert.equal(rt.u32(fs - 4), fsType, "open file-stream basic tag");
  assert.equal(rt.u32(fs + 0), 0, "open file-stream flags must start 0");

  const mode = rt.u32(fs + 4);
  assert.equal(rt.symbolName(mode), "read", "read-only file-stream mode must be symbol 'read");

  const name = rt.u32(fs + 8);
  assert(
    name === e.s7() || (name >= 4 && rt.u32(name - 4) === rt.val("string")),
    `file-stream name 0x${name.toString(16)} must be #f or a GOAL string`,
  );

  const fd = rt.i32(fs + 12);
  assert(fd >= 0, `open file-stream file descriptor must be >= 0 (got ${fd})`);

  // Duplicate open must fail without disturbing the active stream.
  assert.equal(e.file_open(64), 0, "duplicate file_open(64) must fail");
  assert.equal(e.file_open(0), 0, "duplicate file_open(0) must fail");
  assert.equal(rt.i32(fs + 12), fd, "failed duplicate open mutated fd");
  assert.equal(e.file_length(), traBuf.length, "active stream lost after duplicate open");

  // Close stream and verify closed layout (kmachine.cpp:408-416) and rejection.
  assert.equal(e.file_close(), 0, "file_close() must succeed");
  assert(rt.i32(fs + 12) < 0, `closed file-stream fd must be < 0 (got ${rt.i32(fs + 12)})`);
  assert.equal(rt.u32(fs + 0), 0, "closed file-stream flags must be 0");
  assertClosedOpsReject(e, "after close");

  // Reopen cleanly after close.
  const fs2 = e.file_open(256);
  assert.notEqual(fs2, 0, "reopen after close failed");
  assert.equal(rt.u32(fs2 - 4), fsType, "reopened file-stream tag");
  assert(rt.i32(fs2 + 12) >= 0, "reopened file-stream fd must be >= 0");
  assert.equal(e.file_length(), 256);
  assert.equal(e.file_close(), 0);
});

test("real TRA.DGO byte slices read accurately across head, sub-window, multi-window, and EOF", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertFileExports(e);
  bootAndLoadEngine(rt);

  const cap = e.file_capacity();
  const fs = e.file_open(traBuf.length);
  assert.notEqual(fs, 0, "file_open(TRA.DGO) failed");

  // 1. Stage first window and perform multiple consecutive reads from it without re-staging.
  const win0Len = Math.min(cap, traBuf.length);
  stageSlice(rt, traBuf, 0, win0Len);

  // Read 64-byte DGO header from TRA.DGO and verify content.
  const hdrLen = Math.min(64, win0Len);
  readAndVerify(rt, traBuf, hdrLen, 0, hdrLen);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), hdrLen);
  if (hdrLen === 64) {
    const dataPtr = e.file_data();
    assert.equal(rt.u32(dataPtr), traBuf.readUInt32LE(0), "TRA.DGO entry count");
    assert.equal(
      Buffer.from(rt.bytes().subarray(dataPtr + 4, dataPtr + 11)).toString("ascii"),
      "TRA.DGO",
      "TRA.DGO header name",
    );
  }

  // Zero-length read leaves position unchanged.
  assert.equal(e.file_read(0), 0, "file_read(0) must return 0");
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), hdrLen);

  // Unaligned 1-byte and odd-length reads from the same staged window.
  let pos = hdrLen;
  if (pos < win0Len) {
    readAndVerify(rt, traBuf, 1, pos, 1);
    pos += 1;
    assert.equal(e.file_seek(0, SCE_SEEK_CUR), pos);
  }
  const oddLen = Math.min(257, win0Len - pos);
  if (oddLen > 0) {
    readAndVerify(rt, traBuf, oddLen, pos, oddLen);
    pos += oddLen;
    assert.equal(e.file_seek(0, SCE_SEEK_CUR), pos);
  }
  if (pos < win0Len) {
    const rest = win0Len - pos;
    readAndVerify(rt, traBuf, rest, pos, rest);
    pos += rest;
    assert.equal(e.file_seek(0, SCE_SEEK_CUR), pos);
  }

  // 2. Full-capacity read from the next window across the boundary.
  if (pos < traBuf.length) {
    const win1Len = Math.min(cap, traBuf.length - pos);
    stageSlice(rt, traBuf, pos, win1Len);
    readAndVerify(rt, traBuf, win1Len, pos, win1Len);
    pos += win1Len;
    assert.equal(e.file_seek(0, SCE_SEEK_CUR), pos);
  }

  // 3. Mid-file read starting at a non-zero offset inside a staged window.
  const midWinStart = Math.max(0, Math.floor(traBuf.length / 2) - 64);
  const midWinLen = Math.min(cap, traBuf.length - midWinStart);
  const innerSkip = Math.min(67, Math.max(0, midWinLen - 1));
  const midReadLen = Math.min(193, midWinLen - innerSkip);
  stageSlice(rt, traBuf, midWinStart, midWinLen);
  assert.equal(e.file_seek(midWinStart + innerSkip, SCE_SEEK_SET), midWinStart + innerSkip);
  readAndVerify(rt, traBuf, midReadLen, midWinStart + innerSkip, midReadLen);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), midWinStart + innerSkip + midReadLen);

  // 4. Tail short read at EOF and 0-byte read at exact EOF.
  const tailLen = Math.min(137, Math.max(1, cap - 1), traBuf.length);
  const tailOff = traBuf.length - tailLen;
  assert.equal(e.file_seek(-tailLen, SCE_SEEK_END), tailOff);
  stageSlice(rt, traBuf, tailOff, tailLen);
  const reqPastEof = Math.min(tailLen + 64, cap);
  readAndVerify(rt, traBuf, reqPastEof, tailOff, tailLen);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), traBuf.length);
  assert.equal(e.file_read(Math.min(16, cap)), 0, "read at exact EOF must return 0");
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), traBuf.length);
  assert.equal(rt.u32(fs + 0) & 1, 0, "valid reads must not set error flag");

  assert.equal(e.file_close(), 0);
});

test("file_seek whence 0/1/2, file_length rewind per klength, and 0..INT32_MAX logical sizes", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertFileExports(e);
  bootAndLoadEngine(rt);

  const len = traBuf.length;
  assert.notEqual(e.file_open(len), 0);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), 0);

  // SEEK_SET, SEEK_CUR, SEEK_END transitions within [0, len].
  assert.equal(e.file_seek(4096, SCE_SEEK_SET), 4096);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), 4096);
  assert.equal(e.file_seek(123, SCE_SEEK_CUR), 4219);
  assert.equal(e.file_seek(-219, SCE_SEEK_CUR), 4000);
  assert.equal(e.file_seek(0, SCE_SEEK_END), len);
  assert.equal(e.file_seek(-500, SCE_SEEK_END), len - 500);
  assert.equal(e.file_seek(-len, SCE_SEEK_END), 0);
  assert.equal(e.file_seek(len, SCE_SEEK_SET), len);

  // file_length() must return logical length and rewind to 0 (kmachine.cpp:334-348).
  assert.equal(e.file_length(), len);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), 0, "file_length() must rewind from EOF to 0");

  // Advance via real read, verify file_length() rewinds to 0 so the next read starts at 0.
  const winLen = Math.min(e.file_capacity(), len);
  const chunk = Math.min(64, winLen);
  stageSlice(rt, traBuf, 0, winLen);
  readAndVerify(rt, traBuf, chunk, 0, chunk);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), chunk);
  assert.equal(e.file_length(), len);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), 0, "file_length() must rewind after read");
  readAndVerify(rt, traBuf, chunk, 0, chunk);
  assert.equal(e.file_close(), 0);

  // Boundary logical size: 0 bytes.
  assert.notEqual(e.file_open(0), 0, "file_open(0) must succeed");
  assert.equal(e.file_length(), 0);
  assert.equal(e.file_seek(0, SCE_SEEK_SET), 0);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), 0);
  assert.equal(e.file_seek(0, SCE_SEEK_END), 0);
  assert.equal(e.file_stage(0, 0), 0, "file_stage(0, 0) on empty file");
  assert.equal(e.file_read(0), 0);
  assert.equal(e.file_read(1), 0, "read at EOF on 0-byte file must return 0");
  assert.equal(e.file_close(), 0);

  // Boundary logical size: INT32_MAX.
  assert.notEqual(e.file_open(INT32_MAX), 0, "file_open(INT32_MAX) must succeed");
  assert.equal(e.file_length(), INT32_MAX);
  assert.equal(e.file_seek(0, SCE_SEEK_END), INT32_MAX);
  assert.equal(e.file_seek(-10, SCE_SEEK_CUR), INT32_MAX - 10);
  assert.equal(e.file_length(), INT32_MAX);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), 0, "file_length() must rewind INT32_MAX stream");
  assert.equal(e.file_close(), 0);
});

test("malformed open lengths, seeks, staged windows, and reads are rejected safely", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertFileExports(e);
  bootAndLoadEngine(rt);

  const cap = e.file_capacity();

  // Invalid open sizes (negative signed i32).
  for (const badLen of [-1, -42, INT32_MIN]) {
    assert.equal(e.file_open(badLen), 0, `file_open(${badLen}) must fail`);
    assertClosedOpsReject(e, `after file_open(${badLen})`);
  }

  // Isolate each invalid seek/read/stage case in its own open/close cycle so
  // sticky error flag behavior (if any) does not cross-contaminate checks.
  const withOpen = (length, fn) => {
    const fs = e.file_open(length);
    assert.notEqual(fs, 0, `file_open(${length}) failed`);
    try {
      fn(fs);
    } finally {
      assert.equal(e.file_close(), 0, "file_close() cleanup failed");
    }
  };

  // Invalid seek whence values.
  for (const badWhence of [-1, 3, 99, INT32_MAX]) {
    withOpen(100, () => {
      assert.equal(e.file_seek(0, badWhence), -1, `file_seek(0, ${badWhence}) must fail`);
    });
  }

  // Negative target seek positions (never assuming seek-past-EOF semantics).
  for (const [offset, whence, label] of [
    [-1, SCE_SEEK_SET, "SET -1"],
    [INT32_MIN, SCE_SEEK_SET, "SET INT32_MIN"],
    [-1, SCE_SEEK_CUR, "CUR -1 from 0"],
    [INT32_MIN, SCE_SEEK_CUR, "CUR INT32_MIN from 0"],
    [-101, SCE_SEEK_END, "END -101 on 100-byte file"],
  ]) {
    withOpen(100, () => {
      assert.equal(e.file_seek(offset, whence), -1, `file_seek(${label}) must fail`);
    });
  }

  // Malformed file_stage(offset, byteLength) ranges.
  withOpen(traBuf.length, () => {
    for (const [off, len, label] of [
      [-1, 16, "negative offset"],
      [INT32_MIN, 1, "INT32_MIN offset"],
      [0, -1, "negative byteLength"],
      [0, INT32_MIN, "INT32_MIN byteLength"],
      [0, cap + 1, "byteLength > file_capacity"],
      [traBuf.length, 1, "window starts at EOF with nonzero length"],
      [traBuf.length - 10, 11, "window crosses EOF"],
      [traBuf.length + 1, 0, "offset past EOF"],
    ]) {
      assert.notEqual(e.file_stage(off, len), 0, `file_stage(${label}) must fail`);
    }
    // A valid stage still succeeds after rejected stage attempts.
    const okLen = Math.min(64, cap);
    stageSlice(rt, traBuf, 0, okLen);
    readAndVerify(rt, traBuf, okLen, 0, okLen);
  });

  // Overflowing offset + byteLength on an INT32_MAX stream.
  withOpen(INT32_MAX, () => {
    assert.notEqual(e.file_stage(INT32_MAX, 1), 0, "stage past INT32_MAX must fail");
    if (cap >= 2) {
      assert.notEqual(e.file_stage(INT32_MAX - 1, 2), 0, "stage crossing INT32_MAX must fail");
    }
  });

  // Negative requestedLength and unstaged/out-of-window reads.
  for (const badReq of [-1, INT32_MIN]) {
    withOpen(traBuf.length, () => {
      stageSlice(rt, traBuf, 0, Math.min(64, cap));
      assert.equal(e.file_read(badReq), -1, `file_read(${badReq}) must fail`);
    });
  }

  withOpen(traBuf.length, () => {
    assert.equal(e.file_read(16), -1, "read before staging any window must fail");
  });

  withOpen(traBuf.length, () => {
    const winLen = Math.min(64, cap);
    stageSlice(rt, traBuf, 100, winLen);
    assert.equal(e.file_read(16), -1, "read before staged window start must fail");
  });

  withOpen(traBuf.length, () => {
    const winLen = Math.min(64, cap);
    stageSlice(rt, traBuf, 0, winLen);
    assert.equal(e.file_seek(winLen, SCE_SEEK_SET), winLen);
    assert.equal(e.file_read(16), -1, "read at end of non-EOF staged window must fail");
  });

  // Partial-window mid-file read must never fabricate bytes past the staged window.
  withOpen(traBuf.length, () => {
    const winLen = Math.min(64, cap);
    const half = Math.floor(winLen / 2);
    stageSlice(rt, traBuf, 0, winLen);
    assert.equal(e.file_seek(half, SCE_SEEK_SET), half);
    const got = e.file_read(winLen);
    assert(got === -1 || got === winLen - half, `unexpected mid-file partial-window read result ${got}`);
    if (got > 0) {
      const actual = Buffer.from(rt.bytes().subarray(e.file_data(), e.file_data() + got));
      assert.equal(Buffer.compare(actual, traBuf.subarray(half, half + got)), 0);
      assert.equal(e.file_seek(0, SCE_SEEK_CUR), winLen);
    }
  });

  // Over-capacity read request must never return more than file_capacity().
  withOpen(traBuf.length, () => {
    stageSlice(rt, traBuf, 0, cap);
    const got = e.file_read(cap + 1);
    assert(got === -1 || (got > 0 && got <= cap), `file_read(cap + 1) returned ${got} (cap=${cap})`);
    if (got > 0) {
      const actual = Buffer.from(rt.bytes().subarray(e.file_data(), e.file_data() + got));
      assert.equal(Buffer.compare(actual, traBuf.subarray(0, got)), 0);
      assert.equal(e.file_seek(0, SCE_SEEK_CUR), got);
    }
  });
});

test("reboot resets open streams, memory stays bounded, and dispatch stays healthy", () => {
  const rt = createRuntime();
  const { e } = rt;
  assertFileExports(e);

  const { limit } = bootAndLoadEngine(rt);
  const memBefore = e.memory.buffer.byteLength;
  const cap = e.file_capacity();
  const chunk = Math.min(128, cap);

  // Open stream, read, and dispatch while stream is open.
  assert.notEqual(e.file_open(traBuf.length), 0);
  const heap0AfterOpen = typeof e.heap_used === "function" ? e.heap_used(0) : null;
  const heap1AfterOpen = typeof e.heap_used === "function" ? e.heap_used(1) : null;

  stageSlice(rt, traBuf, 0, chunk);
  readAndVerify(rt, traBuf, chunk, 0, chunk);
  assert.equal(e.dispatch(), 0, "dispatch while file stream is open");
  assert.equal(e.engine_count(), limit);
  assert.equal(e.file_seek(0, SCE_SEEK_CUR), chunk, "dispatch disturbed file stream position");

  // Repeated seek/length/stage/read/dispatch must not grow heaps or linear memory.
  for (let i = 0; i < 4; i++) {
    assert.equal(e.file_length(), traBuf.length);
    stageSlice(rt, traBuf, 0, chunk);
    readAndVerify(rt, traBuf, chunk, 0, chunk);
    assert.equal(e.dispatch(), 0, `dispatch #${i + 1}`);
  }
  assert.equal(e.memory.buffer.byteLength, memBefore, "linear memory grew during file I/O + dispatch");
  if (heap0AfterOpen !== null) assert.equal(e.heap_used(0), heap0AfterOpen, "global heap grew during file ops/dispatch");
  if (heap1AfterOpen !== null) assert.equal(e.heap_used(1), heap1AfterOpen, "debug heap grew during file ops/dispatch");

  // Clean kernel reboot while stream is STILL OPEN must clear the stream.
  rt.copyKernel();
  assert.equal(e.boot(kernelBuf.length), 0, "clean kernel reboot");
  assert.equal(e.engine_count(), 0);
  assertClosedOpsReject(e, "after clean reboot with open stream");

  // Reload engine, verify fresh stream works, then test failed reboot clears open stream.
  bootAndLoadEngine(rt);
  assert.notEqual(e.file_open(traBuf.length), 0, "file_open after clean reload");
  stageSlice(rt, traBuf, 0, chunk);
  readAndVerify(rt, traBuf, chunk, 0, chunk);

  rt.copyKernel();
  assert.notEqual(e.boot(kernelBuf.length - 1), 0, "truncated reboot must fail");
  assert.equal(e.engine_count(), 0);
  assert.equal(e.file_open(16), 0, "file_open must reject after failed reboot");
  assertClosedOpsReject(e, "after failed reboot with open stream");

  // Final clean recovery: reload, read tail of TRA.DGO, close, and verify idle dispatch.
  bootAndLoadEngine(rt);
  const tailLen = Math.min(64, cap);
  const tailOff = traBuf.length - tailLen;
  assert.notEqual(e.file_open(traBuf.length), 0);
  assert.equal(e.file_seek(tailOff, SCE_SEEK_SET), tailOff);
  stageSlice(rt, traBuf, tailOff, tailLen);
  readAndVerify(rt, traBuf, tailLen, tailOff, tailLen);
  assert.equal(e.file_close(), 0);
  assertClosedOpsReject(e, "after final close");

  for (let i = 0; i < 3; i++) {
    assert.equal(e.dispatch(), 0, `post-close dispatch #${i + 1}`);
    if (typeof e.visited === "function") assert.equal(e.visited(), 6);
  }
  assert.equal(e.memory.buffer.byteLength, memBefore, "linear memory grew across reboot recovery");
});
