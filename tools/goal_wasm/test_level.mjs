// Run after the engine build. Exercise the decoders independently of the
// build hashes so an early digest rejection cannot hide a parsing bug.
import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import test from "node:test";
import {checkLevelCode, checkTrainingMap, levelAssetKind} from "./level.mjs";

const read = file => readFileSync(new URL("../../out/" + file, import.meta.url));
const object = file => read("jak1/obj/" + file);
const level = object("training-vis.go");
const cap = 65536;

function kind(bytes, links = bytes.subarray(16 + bytes.readUInt32LE(12))) {
  return levelAssetKind(bytes.subarray(0, cap), links, bytes.length);
}

function changed(bytes, at, value) {
  const copy = Buffer.from(bytes);
  copy.writeUInt32LE(value, at);
  return copy;
}

test("v3 objects require three contiguous link and code segments", () => {
  for (const filename of ["training-obs.o", "training-part.o"]) {
    const data = object(filename);
    checkLevelCode(data, data.length);
    assert.throws(() => checkLevelCode(data.subarray(0, 67), data.length), /short code/);
    for (let word = 0; word < 68; word += 4) {
      assert.throws(() => checkLevelCode(changed(data, word, 0xffffffff), data.length), /invalid/);
    }
  }
});

test("v4 kinds come from link records, including an art group with no archive suffix", () => {
  assert.equal(kind(level), 0);
  assert.equal(kind(object("ecovalve-ag.go")), 1);
  assert.equal(kind(object("tpage-1309.go")), 2);
  const bytes = Buffer.from(level);
  // Changing text in the data segment must not change the type.
  const path = bytes.indexOf("training-vis-bt.go");
  assert(path >= 0);
  bytes.write("tpage-1309.go", path);
  assert.equal(kind(bytes), 0);
});

test("v4 outer and embedded headers, file-info and filename offsets are bounded", () => {
  const bytes = object("ecovalve-ag.go");
  const info = bytes.readUInt32LE(20), table = 16 + bytes.readUInt32LE(12);
  for (const pos of [0, 4, 8, 12, 16, 20, 16 + info - 4, 16 + info, 16 + info + 4,
                     table, table + 4, table + 8]) {
    assert.throws(() => kind(changed(bytes, pos, 0)), /invalid|short/);
  }
  for (const pos of [20, 16 + info + 4]) {
    for (const n of [4, 17, 0xfffffff4]) {
      assert.throws(() => kind(changed(bytes, pos, n)), /offset/);
    }
  }
});

test("v4 requires both metadata pointers and all type relocations", () => {
  const bytes = object("ecovalve-ag.go");
  const links = bytes.subarray(16 + bytes.readUInt32LE(12));
  for (const name of ["art-group", "file-info", "string"]) {
    const bad = Buffer.from(links);
    const at = bad.indexOf(name);
    assert(at > 12);
    bad[at] ^= 1;
    assert.throws(() => kind(bytes, bad), /asset type/);
    bad[at] ^= 1;
    bad[at - 1] = 1; // symbol instead of type
    assert.throws(() => kind(bytes, bad), /metadata type/);
  }
  for (const first of [0, 2, 255]) {
    const bad = Buffer.from(links);
    bad[12] = first;
    assert.throws(() => kind(bytes, bad), /pointer/);
  }
  const bad = Buffer.from(links);
  bad[bad.length - 1] = 1;
  assert.throws(() => kind(bytes, bad), /padding/);
  bad.fill(255, 12);
  assert.throws(() => kind(bytes, bad), /pointer run/);
});

const end = 16 + level.readUInt32LE(12);
const first = level.subarray(0, cap), tail = level.subarray(end - cap, end);
const pages = new Set([1309, 1311, 1310, 1308, 775]);

test("map references resolve to the loaded pages and a bounded visibility directory", () => {
  const links = Buffer.from(level.subarray(end));
  assert.equal(levelAssetKind(first, links, level.length, tail), 0);
  const map = checkTrainingMap(first, tail, pages);
  assert.deepEqual(map, {vis: 48020, leaves: 1620, visBytes: 215138, dictionarySize: 1024});
  const ids = first.readUInt32LE(16 + 60) + 16 - (end - cap);
  const invalid = (at, value) => () => checkTrainingMap(first, changed(tail, at, value), pages);
  assert.throws(invalid(ids, tail.readUInt32LE(ids + 4)), /unresolved texture page/);
  assert.throws(invalid(ids, 0), /unresolved texture page/);
  assert.throws(invalid(map.vis + 16, 0xffffffff), /visibility dictionary/);
  assert.throws(invalid(map.vis + 28, 0), /visibility dictionary/);
  assert.throws(invalid(map.vis + 24, 0xffffffff), /visibility dictionary/);
  for (const i of [0, 810, 1619]) {
    assert.throws(invalid(map.vis + 48 + 4 * i, map.visBytes), /visibility string offset/);
  }
  const symbol = links.indexOf("training-vis\0");
  assert(symbol > 12);
  links[symbol] ^= 1;
  assert.throws(() => levelAssetKind(first, links, level.length, tail), /unexpected map symbol/);
});

function boot() {
  const e = new WebAssembly.Instance(new WebAssembly.Module(read("goal-wasm/loader.wasm"))).exports;
  const kernel = read("jak1/iso/KERNEL.CGO"), game = read("jak1/iso/GAME.CGO");
  const memory = Buffer.from(e.memory.buffer);
  assert.equal(e.file_check_version(0), -1);
  memory.set(kernel, e.archive_ptr());
  assert.equal(e.boot(kernel.length), 0);
  let at = 64;
  for (let i = 0; i < e.engine_limit(); i++) {
    const size = game.readUInt32LE(at);
    at += 64;
    memory.set(game.subarray(at, at + size), e.engine_ptr());
    assert.equal(e.engine_load(i, size), 0);
    at += Math.ceil(size / 16) * 16;
  }
  assert.equal(e.file_capacity(), cap);
  assert(e.file_open(level.length));
  const check = (bytes, type) => {
    const size = Math.min(cap, bytes.length);
    memory.set(bytes.subarray(0, size), e.file_ptr());
    assert.equal(e.file_seek(0, 0), 0);
    assert.equal(e.file_stage(0, size), 0);
    assert.equal(e.file_read(size), size);
    return e.file_check_version(type);
  };
  return {e, memory, check};
}

test("compiled GOAL checks major versions, tolerates minor changes and identifies bad files", () => {
  const {e, memory, check} = boot();
  for (const [bytes, type, major] of [[level, 0, 30], [object("ecovalve-ag.go"), 1, 6],
                                    [object("tpage-1309.go"), 2, 7]]) {
    const at = 16 + bytes.readUInt32LE(20) + 8;
    assert.equal(bytes.readUInt32LE(at), major);
    assert.equal(check(bytes, type), 1);
    assert.equal(check(changed(bytes, at + 4, 42), type), 1);
    assert.equal(check(changed(bytes, at, major + 1), type), 0);
    assert.equal(check(bytes, type), 1);
  }
  const trace = memory.toString("utf8", e.output(), e.output() + e.length());
  assert.match(trace, /training-vis-bt\.go is version 31\.0, but needs to be 30\.x/);
  assert.match(trace, /ecovalve-ag\.go is version 7\.0, but needs to be 6\.x/);
  assert.match(trace, /tpage-1309\.go is version 8\.0, but needs to be 7\.x/);
  assert.equal(e.file_close(), 0);
  assert.equal(e.dispatch(), 0);
});

test("Wasm independently rejects missing, stale or malformed file-info data", () => {
  const {e, check} = boot();
  const info = 16 + level.readUInt32LE(20), name = 16 + level.readUInt32LE(info + 4);
  assert.equal(e.file_check_version(0), -1);
  for (const pos of [0, 8, 12, 16, 20, info - 4, info, info + 4, name - 4, name, name + 4]) {
    assert.equal(check(changed(level.subarray(0, cap), pos, 0), 0), -1, "offset " + pos);
  }
  for (const pos of [20, info + 4, name]) {
    assert.equal(check(changed(level.subarray(0, cap), pos, 0xfffffff4), 0), -1);
  }
  for (const end of [0, 23, info + 12, name + 4, name + 4 + level.readUInt32LE(name)]) {
    assert.equal(check(level.subarray(0, end), 0), -1);
  }
  assert.equal(check(level, 3), -1);
  assert.equal(check(level, 0), 1);
  assert.equal(e.file_stage(0, 1), 0);
  assert.equal(e.file_check_version(0), -1);
  assert.equal(check(level, 0), 1);
  assert.equal(e.file_seek(-1, 0), -1);
  assert.equal(e.file_read(1), -1);
  assert.equal(e.file_check_version(0), -1);
  assert.equal(e.file_close(), 0);
  assert.equal(e.file_check_version(0), -1);
});

test("installed level-vis-info size method reads the real dictionary length and rejects bad ranges", () => {
  const {e, memory} = boot();
  const {vis} = checkTrainingMap(first, tail, pages);
  const size = bytes => {
    memory.set(bytes, e.file_ptr());
    assert.equal(e.file_seek(end - cap, 0), end - cap);
    assert.equal(e.file_stage(end - cap, bytes.length), 0);
    assert.equal(e.file_read(bytes.length), bytes.length);
    return e.file_vis_size(vis);
  };
  assert.equal(e.file_vis_size(vis), -1);
  assert.equal(size(tail), 1076);
  for (const offset of [0, 1, vis + 1, cap - 12, 0xfffffff4]) assert.equal(e.file_vis_size(offset), -1);
  assert.equal(size(changed(tail, vis + 24, 128)), 180);
  assert.equal(size(changed(tail, vis + 24, 0xffffffff)), -1);
  assert.equal(size(changed(tail, vis - 4, 0)), -1);
  assert.equal(size(tail.subarray(0, vis + 47)), -1);
  assert.equal(e.file_close(), 0);
  assert.equal(e.file_vis_size(vis), -1);
});
