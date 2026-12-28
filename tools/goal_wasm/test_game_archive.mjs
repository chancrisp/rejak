// Run from any directory: node tools/goal_wasm/test_game_archive.mjs
// The real-archive tests need GAME.CGO, TRA.DGO and TIT.DGO in out/jak1/iso/ plus out/jak1/obj/.
// Each is skipped if its archive has not been built.
import assert from "node:assert/strict";
import { existsSync, openAsBlob, readFileSync } from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { readDgoIndex, readGamePrefix } from "./game_archive.mjs";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const cgoPath = path.join(root, "out/jak1/iso/GAME.CGO");
const skip = existsSync(cgoPath) ? false : "GAME.CGO has not been built";

function fixed(name) {
  const field = Buffer.alloc(60);
  field.write(name, "latin1");
  return field;
}

function u32(value) {
  const bytes = Buffer.alloc(4);
  bytes.writeUInt32LE(value);
  return bytes;
}

function pack(objects, name = "GAME.CGO") {
  const parts = [u32(objects.length), fixed(name)];
  for (const { name, data } of objects) {
    parts.push(u32(data.length), fixed(name), data, Buffer.alloc((16 - (data.length % 16)) % 16));
  }
  return Buffer.concat(parts);
}

// A Blob that records every requested range and supports only size and slice.
function traced(blob) {
  const reads = [];
  return {
    reads,
    size: blob.size,
    slice(start, end) {
      reads.push([start, end]);
      return blob.slice(start, end);
    },
  };
}

// Payload sizes cover no padding, one byte of padding and 15 bytes of padding.
const objects = [16, 31, 1, 40].map((size, i) => ({
  name: "obj-" + i,
  data: Buffer.alloc(size, 0xa0 + i),
}));
const expect = (list) => list.map(({ name, data }) => ({ name, size: data.length }));
const prefix = expect(objects.slice(0, 2));
const good = pack(objects);
// Header positions: 64, 144, 240, 320. Final payload: 384..424, padding to 432.
assert.equal(good.length, 432);

async function rejects(bytes, expected, pattern) {
  let calls = 0;
  await assert.rejects(readGamePrefix(new Blob([bytes]), expected, () => calls++), pattern);
  assert.equal(calls, 0, "payload delivered from an invalid archive");
}

function changed(edit) {
  const copy = Buffer.from(good);
  edit(copy);
  return copy;
}

test("delivers owned payloads in order", async () => {
  for (let n = 1; n <= objects.length; n++) {
    const got = [];
    const result = await readGamePrefix(new Blob([good]), expect(objects.slice(0, n)),
      (index, bytes, name) => {
        assert(bytes instanceof Uint8Array);
        assert.equal(bytes.byteLength, bytes.buffer.byteLength);
        got.push({ index, name, data: Buffer.from(bytes) });
      });
    assert.deepEqual(got, objects.slice(0, n).map((o, index) => ({ index, ...o })));
    assert.deepEqual(result, { count: 4, loaded: n, next: objects[n]?.name ?? null });
  }
});

test("accepts repeated names because order identifies objects", async () => {
  const repeated = [objects[0], { ...objects[1], name: "obj-0" }];
  const names = [];
  await readGamePrefix(new Blob([pack(repeated)]), expect(repeated), (i, b, name) => names.push(name));
  assert.deepEqual(names, ["obj-0", "obj-0"]);
});

test("reads headers first, then one payload at a time", async () => {
  const blob = traced(new Blob([good]));
  let active = false;
  const readsAtCall = [];
  await readGamePrefix(blob, prefix, async () => {
    assert(!active, "consumer calls overlap");
    active = true;
    await new Promise((resolve) => setTimeout(resolve, 5));
    readsAtCall.push(blob.reads.length);
    active = false;
  });
  assert.deepEqual(blob.reads, [
    [0, 64], [64, 128], [144, 208], [239, 304], [305, 384], [424, 432],
    [128, 144], [208, 239],
  ]);
  assert.deepEqual(readsAtCall, [7, 8]);
});

test("rejects every truncation and any trailing data", async () => {
  for (let length = 0; length < good.length; length++) await rejects(good.subarray(0, length), prefix, /GAME\.CGO/);
  await rejects(Buffer.concat([good, Buffer.alloc(1)]), prefix, /archive length/);
  await rejects(Buffer.concat([good, Buffer.alloc(16)]), prefix, /archive length/);
});

test("rejects every nonzero padding and name tail byte", async () => {
  const ranges = [[12, 64], [239, 240], [305, 320], [424, 432]];
  for (const at of [64, 144, 240, 320]) ranges.push([at + 10, at + 64]);
  for (const [start, end] of ranges) {
    for (let i = start; i < end; i++) {
      await rejects(changed((b) => { b[i] = 1; }), prefix, /invalid name|padding/);
    }
  }
});

test("rejects bad counts, sizes and names anywhere in the archive", async () => {
  const cases = [
    [(b) => b.writeUInt32LE(0, 0), /expected at least 2 objects, found 0/],
    [(b) => b.writeUInt32LE(1, 0), /expected at least 2 objects, found 1/],
    [(b) => b.writeUInt32LE(3, 0), /archive length/],
    [(b) => b.writeUInt32LE(5, 0), /truncated header for object 4/],
    [(b) => b.writeUInt32LE(0xffffffff, 0), /too many objects/],
    [(b) => b.write("KERNEL.C", 4), /wrong archive name/],
    [(b) => b.writeUInt32LE(0, 240), /empty payload for obj-2/],
    [(b) => b.writeUInt32LE(0xffffffff, 320), /truncated payload for obj-3/],
    [(b) => b.fill(0, 244, 304), /invalid name for object 2/],
    [(b) => b.fill(0x61, 324, 384), /invalid name for object 3/],
    [(b) => { b[325] = 0xff; }, /invalid name for object 3/],
  ];
  for (const [edit, pattern] of cases) await rejects(changed(edit), prefix, pattern);
});

test("rejects the wrong name, order or size before delivery", async () => {
  await rejects(good, [prefix[0], { name: "other", size: 31 }], /object 1 is obj-1, expected other/);
  await rejects(good, [prefix[1], prefix[0]], /object 0 is obj-0, expected obj-1/);
  await rejects(good, [prefix[0], { name: "obj-1", size: 30 }], /obj-1 has 31 bytes, expected 30/);
  for (const bad of [null, [], [null], Array(1), [{ name: "", size: 1 }], [{ name: "obj-0" }], [{ name: "obj-0", size: 0 }],
    [{ name: "obj-0", size: 1.5 }]]) {
    await rejects(good, bad, /invalid expected object list/);
  }
});

test("rejects a missing consumer before any reads", async () => {
  const blob = traced(new Blob([good]));
  await assert.rejects(readGamePrefix(blob, prefix, null), /missing payload consumer/);
  assert.deepEqual(blob.reads, []);
});

test("a consumer failure propagates and stops further reads", async () => {
  for (const fail of [(e) => { throw e; }, (e) => Promise.reject(e)]) {
    const blob = traced(new Blob([good]));
    const error = new Error("mismatch");
    let calls = 0;
    await assert.rejects(readGamePrefix(blob, expect(objects), (index) => {
      calls++;
      if (index === 1) return fail(error);
    }), (e) => e === error);
    assert.equal(calls, 2);
    assert.deepEqual(blob.reads.slice(6), [[128, 144], [208, 239]]);
  }
});

test("a short or failed read rejects", async () => {
  const short = { size: good.length, slice: (a, b) => new Blob([good]).slice(a, Math.min(b, 420)) };
  await rejectsRead(short, /short read at byte 424/);
  const file = traced(new Blob([good]));
  const interrupted = {
    size: file.size,
    slice: (a, b) => file.slice(a, a === 208 ? b - 1 : b),
  };
  const delivered = [];
  await assert.rejects(readGamePrefix(interrupted, expect(objects), i => delivered.push(i)),
    /short read at byte 208/);
  assert.deepEqual(delivered, [0]);
  assert.deepEqual(file.reads.slice(6), [[128, 144], [208, 238]]);
  const broken = { size: good.length, slice: () => ({ arrayBuffer: () => Promise.reject(new Error("gone")) }) };
  await rejectsRead(broken, /gone/);
  async function rejectsRead(blob, pattern) {
    let calls = 0;
    await assert.rejects(readGamePrefix(blob, prefix, () => calls++), pattern);
    assert.equal(calls, 0);
  }
});

// The oracle is the build output: game.gd gives the order and obj/ gives the bytes.
function sourceObjects(count) {
  const gd = readFileSync(path.join(root, "goal_src/jak1/dgos/game.gd"), "utf8").replace(/;.*/g, "");
  return [...gd.matchAll(/"([^"]+)\.(g?o)"/g)].slice(0, count).map(([, name, ext]) => ({
    name,
    data: readFileSync(path.join(root, "out/jak1/obj", name + "." + ext)),
  }));
}

test("streams the real archive prefix within bounds", { skip }, async (t) => {
  const file = await openAsBlob(cgoPath);
  for (const n of [1, 20, 40, 45, 46]) {
    const source = sourceObjects(n + 1);
    const wanted = source.slice(0, n);
    const blob = traced(file);
    const started = performance.now();
    const result = await readGamePrefix(blob, expect(wanted), (index, bytes, name) => {
      assert.equal(name, wanted[index].name);
      assert(wanted[index].data.equals(bytes), name + " differs from out/jak1/obj");
    });
    const elapsed = performance.now() - started;
    assert.deepEqual(result, { count: 346, loaded: n, next: source[n].name });

    const headers = blob.reads.slice(0, -n), payloads = blob.reads.slice(-n);
    assert(headers.length <= result.count + 2);
    assert(headers.every(([a, b]) => b - a <= 79));
    assert.deepEqual(payloads.map(([a, b]) => b - a), wanted.map((o) => o.data.length));
    const total = blob.reads.reduce((sum, [a, b]) => sum + b - a, 0);
    t.diagnostic(`${n} loaded: ${blob.reads.length} reads, ${total} of ${file.size} bytes, ${elapsed.toFixed(1)} ms`);
  }
});

test("accepts a repacked prefix of the real objects", { skip }, async () => {
  const wanted = sourceObjects(46);
  let calls = 0;
  const result = await readGamePrefix(new Blob([pack(wanted)]), expect(wanted), (index, bytes) => {
    assert(wanted[index].data.equals(bytes));
    calls++;
  });
  assert.equal(calls, 46);
  assert.deepEqual(result, { count: 46, loaded: 46, next: null });
});

// readDgoIndex: the same layout under another archive name, without payload reads.
const level = pack(objects, "TRA.DGO");
const levelIndex = {
  name: "TRA.DGO",
  count: 4,
  entries: [
    { name: "obj-0", offset: 128, size: 16 },
    { name: "obj-1", offset: 208, size: 31 },
    { name: "obj-2", offset: 304, size: 1 },
    { name: "obj-3", offset: 384, size: 40 },
  ],
};
const badLevel = (edit) => {
  const copy = Buffer.from(level);
  edit(copy);
  return copy;
};
const rejectsIndex = (bytes, pattern, name = "TRA.DGO") =>
  assert.rejects(readDgoIndex(new Blob([bytes]), name), pattern);

test("indexes absolute payload offsets without reading payloads", async () => {
  const blob = traced(new Blob([level]));
  assert.deepEqual(await readDgoIndex(blob, "TRA.DGO"), levelIndex);
  assert.deepEqual(blob.reads, [[0, 64], [64, 128], [144, 208], [239, 304], [305, 384], [424, 432]]);
  for (const [i, { offset, size }] of levelIndex.entries.entries()) {
    assert(level.subarray(offset, offset + size).equals(objects[i].data));
  }
});

test("indexes an unpadded final object, repeated names and an empty archive", async () => {
  const repeated = pack([objects[1], { name: "obj-1", data: Buffer.alloc(32) }], "TRA.DGO");
  const blob = traced(new Blob([repeated]));
  assert.deepEqual((await readDgoIndex(blob, "TRA.DGO")).entries, [
    { name: "obj-1", offset: 128, size: 31 }, { name: "obj-1", offset: 224, size: 32 },
  ]);
  assert.deepEqual(blob.reads, [[0, 64], [64, 128], [159, 224]]);
  assert.deepEqual(await readDgoIndex(new Blob([pack([], "TRA.DGO")]), "TRA.DGO"),
    { name: "TRA.DGO", count: 0, entries: [] });
});

test("indexes past a payload near 4 GiB with small reads", async () => {
  const size = 0xfffffff1, end = 128 + 0x100000000;
  const chunks = new Map([
    [0, Buffer.concat([u32(2), fixed("TRA.DGO")])],
    [64, Buffer.concat([u32(size), fixed("huge")])],
    [128 + size, Buffer.concat([Buffer.alloc(15), u32(16), fixed("last")])],
  ]);
  let bytesRead = 0;
  const blob = {
    size: end + 80,
    slice(start, stop) {
      const data = chunks.get(start);
      assert(data && stop - start === data.length, `unexpected read ${start}..${stop}`);
      bytesRead += data.length;
      return new Blob([data]);
    },
  };
  assert.deepEqual((await readDgoIndex(blob, "TRA.DGO")).entries,
    [{ name: "huge", offset: 128, size }, { name: "last", offset: end + 64, size: 16 }]);
  assert.equal(bytesRead, 207);
});

test("index rejects every truncation and any trailing data", async () => {
  for (let length = 0; length < level.length; length++) await rejectsIndex(level.subarray(0, length), /^Error: TRA\.DGO: /);
  for (const extra of [1, 16, 64]) await rejectsIndex(Buffer.concat([level, Buffer.alloc(extra)]), /archive length/);
});

test("index rejects every nonzero padding and name tail byte", async () => {
  const names = [[11, 64], ...[64, 144, 240, 320].map((at) => [at + 9, at + 64])];
  for (const [ranges, pattern] of [
    [names, /invalid name|wrong archive name/],
    [[[239, 240], [305, 320]], /nonzero padding before/],
    [[[424, 432]], /nonzero final padding/],
  ]) {
    for (const [start, end] of ranges) {
      for (let i = start; i < end; i++) await rejectsIndex(badLevel((b) => { b[i] = 1; }), pattern);
    }
  }
});

test("index rejects bad counts, sizes and names", async () => {
  for (const [edit, pattern] of [
    [(b) => b.writeUInt32LE(0, 0), /archive length/],
    [(b) => b.writeUInt32LE(3, 0), /archive length/],
    [(b) => b.writeUInt32LE(5, 0), /truncated header for object 4/],
    [(b) => b.writeUInt32LE(4097, 0), /too many objects: 4097/],
    [(b) => b.writeUInt32LE(0, 64), /empty payload for obj-0/],
    [(b) => b.writeUInt32LE(0xffffffff, 320), /truncated payload for obj-3/],
    [(b) => b.fill(0, 68, 128), /invalid name for object 0/],
    [(b) => b.fill(0x61, 324, 384), /invalid name for object 3/],
    [(b) => { b[245] = 0x20; }, /invalid name for object 2/],
    [(b) => b.write("oZlB", 0, "latin1"), /too many objects/],
  ]) await rejectsIndex(badLevel(edit), pattern);
});

test("index requires the exact expected archive name", async () => {
  for (const name of ["TIT.DGO", "tra.dgo", "TRA.DG", "TRA.DGO2"]) {
    await rejectsIndex(level, /wrong archive name/, name);
  }
  const blob = traced(new Blob([level]));
  for (const name of [undefined, null, "", 7, "TRA DGO", "TRA.DGO\n", "x".repeat(60)]) {
    await assert.rejects(readDgoIndex(blob, name), /invalid expected archive name/);
  }
  assert.deepEqual(blob.reads, []);
});

test("index rejects a short or failed read at every step", async () => {
  const steps = [0, 64, 144, 239, 305, 424];
  for (const at of steps) {
    const cut = { size: level.length, slice: (a, b) => new Blob([level]).slice(a, a === at ? b - 1 : b) };
    await assert.rejects(readDgoIndex(cut, "TRA.DGO"), new RegExp(`short read at byte ${at}$`));
    const error = new Error("gone");
    const broken = { size: level.length, slice: (a, b) => a === at
      ? { arrayBuffer: () => Promise.reject(error) } : new Blob([level]).slice(a, b) };
    await assert.rejects(readDgoIndex(broken, "TRA.DGO"), (e) => e === error);
  }
});

// Independent oracle: dgos/*.gd gives order and names, obj/ gives the exact bytes.
for (const [archive, count] of [["TRA.DGO", 19], ["TIT.DGO", 15], ["GAME.CGO", 346]]) {
  const file = path.join(root, "out/jak1/iso", archive);
  const missing = existsSync(file) ? false : archive + " has not been built";
  test(`indexes the real ${archive} against the build`, { skip: missing }, async (t) => {
    const gd = readFileSync(path.join(root, "goal_src/jak1/dgos", archive.slice(0, -4).toLowerCase() + ".gd"), "utf8");
    const files = [...gd.replace(/;.*/g, "").matchAll(/"([^"]+\.g?o)"/g)].map((m) => m[1]);
    assert.equal(files.length, count);
    const raw = readFileSync(file);
    const blob = traced(await openAsBlob(file));
    const started = performance.now();
    const index = await readDgoIndex(blob, archive);
    const elapsed = performance.now() - started;

    let end = 64;
    const expected = files.map((name) => {
      const data = readFileSync(path.join(root, "out/jak1/obj", name));
      const offset = end + 64;
      assert(raw.subarray(offset, offset + data.length).equals(data), name + " differs from out/jak1/obj");
      end = offset + Math.ceil(data.length / 16) * 16;
      return { name: name.replace(/(-ag\.go|\.g?o)$/, ""), offset, size: data.length };
    });
    assert.equal(end, raw.length);
    assert.deepEqual(index, { name: archive, count, entries: expected });

    assert(blob.reads.length <= count + 2);
    assert(blob.reads.every(([a, b]) => b - a <= 79));
    assert(blob.reads.every(([a, b]) => expected.every(({ offset, size }) => b <= offset || a >= offset + size)),
      "a payload byte was read");
    const total = blob.reads.reduce((sum, [a, b]) => sum + b - a, 0);
    const largest = Math.max(...blob.reads.map(([a, b]) => b - a));
    t.diagnostic(`${archive}: ${blob.reads.length} reads, ${total} of ${raw.length} bytes, largest ${largest}, ${elapsed.toFixed(1)} ms`);
  });
}

test("bad blob shapes and invalid expected names reject without reads", async () => {
  const slice = () => assert.fail("invalid input must fail before I/O");
  for (const blob of [null, {}, {size: 64}, ...[Infinity, -1, "64", 64.5, 2 ** 53].map(size => ({size, slice}))]) {
    await assert.rejects(readDgoIndex(blob, "TRA.DGO"), /invalid archive blob/);
  }
  for (const name of ["invalid name", "a".repeat(60), "\x7f"]) {
    await assert.rejects(readGamePrefix({size: 64, slice}, [{name, size: 1}], () => {}),
      /invalid expected object list/);
  }
});
