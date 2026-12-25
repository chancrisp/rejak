import {existsSync, openAsBlob, readFileSync, statSync} from "node:fs";
import assert from "node:assert/strict";
import {verify, verifyMutation} from "./run.mjs";
import {readDgoIndex, readGamePrefix} from "./game_archive.mjs";
import {verifyEngine, verifyStartup} from "./startup.mjs";
import {verifyTraining} from "./level.mjs";

async function checkTraining(e, manifest) {
  const file = await openAsBlob("out/jak1/iso/TRA.DGO");
  const ranges = [];
  const traced = {size: file.size, slice(start, end) {
    ranges.push([start, end]);
    return file.slice(start, end);
  }};
  const memory = e.memory.buffer;
  const check = blob => verifyTraining(e, blob, manifest, readDgoIndex);
  const result = await check(traced);
  assert.deepEqual(result, {bytes: file.size, entries: 19, code: 2, textures: 5, art: 11, bsp: 1,
    leaves: 1620, visBytes: 215138});
  const vis = "out/jak1/iso/TRA.VIS";
  if (existsSync(vis)) assert.equal(statSync(vis).size, Math.ceil(result.visBytes / 16) * 16);
  let position = 0;
  for (const [start, end] of ranges.sort(([a], [b]) => a - b)) {
    assert.equal(start, position, "gap or duplicate archive bytes");
    assert(end > start && end - start <= e.file_capacity());
    position = end;
  }
  assert.equal(position, file.size);
  const heaps = () => [e.heap_used(0), e.heap_used(1)];
  const used = heaps();
  assert.equal(e.dispatch(), 0);
  // Change a byte well inside the BSP, outside the headers and link table.
  const changed = file.size - 100000;
  const byte = new Uint8Array(await file.slice(changed, changed + 1).arrayBuffer());
  byte[0] ^= 1;
  await assert.rejects(check(new Blob([file.slice(0, changed), byte, file.slice(changed + 1)])),
    /training-vis differs/);
  await assert.rejects(check(file.slice(0, -1)), /truncated/);
  await assert.rejects(check({size: file.size, slice: (a, b) => file.slice(a, b - 1)}), /short read/);
  await assert.rejects(check({size: file.size, slice() { throw new Error("unavailable"); }}), /unavailable/);
  assert.equal(e.file_length(), -1);
  assert.deepEqual(await check(file), result);
  assert.equal(e.dispatch(), 0);
  assert.deepEqual(heaps(), used);
  assert.equal(e.memory.buffer, memory);
  console.log("TRA.DGO:", file.size, "bytes in", ranges.length, "reads, 17 GOAL version checks,",
    result.leaves, "visibility offsets, corruption, short read, I/O error, recovery and dispatch passed");
}

const {profiles, loader} = JSON.parse(readFileSync(0, "utf8"));
if (loader) {
  const kernel = readFileSync("out/jak1/iso/KERNEL.CGO");
  const full = await verifyStartup(loader, kernel);
  const fixture = await verifyStartup(loader);
  assert.equal(fixture.bytes, full.bytes);
  assert.equal(fixture.units, 8);
  assert.match(full.trace, /num-go-files: 8\n/);
  assert.equal(fixture.trace, full.trace);
  if (loader.engine) {
    const game = await openAsBlob("out/jak1/iso/GAME.CGO");
    const onReady = loader.engine.training ? e => checkTraining(e, loader.engine.training) : undefined;
    const real = await verifyEngine(loader, readGamePrefix, {kernel, game, onReady});
    const offline = await verifyEngine(loader, readGamePrefix);
    assert.deepEqual(offline, real);
    console.log("GAME.CGO and browser prefix:", real.units, "of", real.count, "objects,",
                real.patches, "relocations,", real.capacity, "bytes staging, next", real.next);
  }
  console.log("Object startup on KERNEL.CGO and browser fixture:", full.iterations,
              "fresh instances + reloads each,", full.bytes, "bytes");
}
const rows = await verify(profiles);
for (const r of rows) {
  console.log(r.name, r.label, r.iterations, "passed", r.ticks, "updates",
              r.bytes, "bytes", r.meanUs.toFixed(2), "µs/update");
}
console.log("Mutated GOAL passed", verifyMutation(readFileSync("out/goal-wasm/mutated.wasm")));

const overflow = new WebAssembly.Module(readFileSync("out/goal-wasm/overflow.wasm"));
const fresh = () => new WebAssembly.Instance(overflow).exports;
assert.throws(() => fresh().step(), WebAssembly.RuntimeError);
assert.throws(() => fresh().start(4), WebAssembly.RuntimeError);
const e = fresh();
e.start(0);
assert.throws(() => e.step(), WebAssembly.RuntimeError);
assert.equal(e.max_depth(), 16);
assert.equal(e.suspensions(), 0);
const twice = fresh();
twice.start(0);
assert.throws(() => twice.start(0), WebAssembly.RuntimeError);
console.log("Depth limit and invalid call order passed");
