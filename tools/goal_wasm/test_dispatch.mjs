// Run: node tools/goal_wasm/test_dispatch.mjs
// Verifies Jak 1 gkernel.gc initialization and kernel-dispatcher execution
// in out/goal-wasm/loader.wasm against local out/jak1/iso/KERNEL.CGO.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const module = new WebAssembly.Module(readFileSync(path.join(root, "out/goal-wasm/loader.wasm")));
const kernelArchive = readFileSync(path.join(root, "out/jak1/iso/KERNEL.CGO"));
const SCRATCH = 120000;
const PROC_STACK = 0x70 - 4; // process size 0x70 minus BASIC_OFFSET (gkernel-h.gc:223)
const DPROCESS_STACK = 0x8000;
const TREE = 1 << 8; // process-mask::process-tree (gkernel-h.gc:87)
const PAUSE_MENUS = (1 << 2) | (1 << 3) | (1 << 4); // pause | menu | progress
assert(kernelArchive.length <= SCRATCH, "KERNEL.CGO overlaps symbol lookup scratch");

function createRuntime() {
  const e = new WebAssembly.Instance(module).exports;
  const bytes = () => new Uint8Array(e.memory.buffer);
  const u32 = (p) => new DataView(e.memory.buffer).getUint32(p, true);
  const copy = (data = kernelArchive) => bytes().set(data, e.archive_ptr());
  const sym = (name) => {
    const ptr = e.archive_ptr() + SCRATCH;
    bytes().set(Buffer.from(`${name}\0`, "ascii"), ptr);
    const addr = e.lookup(ptr, 1);
    assert.notEqual(addr, 0, `missing symbol ${name}`);
    return addr;
  };
  const val = (name) => u32(sym(name));
  const method = (type, id) => u32(val(type) + 16 + id * 4);
  return { e, bytes, u32, copy, sym, val, method };
}

function checkNode(u32, node, type, name, mask, parent) {
  assert.deepEqual([u32(node - 4), u32(node), u32(node + 4), u32(node + 8), u32(node + 20), u32(node + 24)],
    [type, name, mask, parent, node + 24, node], `process-tree node @ #x${node.toString(16)}`);
}

function checkDeadPoolHeap(rt, name, count, heapSize) {
  const { e, u32, sym, val } = rt, s7 = e.s7(), dph = val(name), nullProc = val("*null-process*");
  checkNode(u32, dph, val("dead-pool-heap"), sym(name), TREE, s7);
  assert.deepEqual([u32(dph + 12), u32(dph + 16), u32(dph + 28)], [s7, s7, count], `${name} header`);
  const alive = dph + 76, dead = dph + 88, recs = dph + 100; // raw 80, 92, 104 (gkernel-h.gc:283)
  assert.deepEqual([u32(dph + 48), u32(dph + 52), u32(alive), u32(alive + 4), u32(alive + 8), u32(dead + 8)],
    [alive, s7, s7, alive, s7, recs], `${name} alive/dead lists`);
  let rec = u32(dead + 8);
  for (let i = 0; i < count; i++, rec = u32(rec + 8)) {
    assert(rec === recs + i * 12 && u32(rec) === nullProc, `${name} dead-list[${i}]`);
  }
  assert.equal(rec, s7, `${name} dead-list terminator`);
  const base = ((recs + count * 12 + 15) & ~15) >>> 0;
  assert.deepEqual([u32(dph + 60), u32(dph + 64), u32(dph + 68), u32(dph + 72)],
    [base, base + heapSize, base, base + heapSize], `${name} kheap`);
  assert(base + heapSize <= e.memory.buffer.byteLength, `${name} heap exceeds linear memory`);
}

function assertKernelInvariants(rt) {
  const { e, u32, sym, val, method } = rt, s7 = e.s7(), symT = sym("#t"), procType = val("process");
  assert(sym("#f") === s7 && symT !== s7 && u32(sym("global") - 4) === val("symbol"), "symbol tags");
  assert.equal(val("#t"), symT);
  assert.equal(val("#f"), s7);
  assert.equal(val("*enable-method-set*"), 0);
  assert.equal(u32(procType - 4), val("type"));
  const lowmem = val("lowmemmap");
  assert.deepEqual([u32(lowmem), u32(lowmem + 4), u32(lowmem + 8) & 0xffff],
    [sym("lowmemmap"), val("structure"), 68], "pskernel layout");
  for (const address of [method("lowmemmap", 3), val("kernel-copy-function"), val("resend-exception")]) {
    assert(address && !e.callable(address), "pskernel registration must remain opaque");
  }
  for (const [heap, debug, capacity] of [["global", 0, 5 << 20], ["debug", 1, 2 << 20]]) {
    const info = val(heap), base = u32(info);
    assert(base && !(base & 15) && e.heap_used(debug) > 0);
    assert.deepEqual([u32(info + 4), u32(info + 8), u32(info + 12)],
      [base + capacity, base + e.heap_used(debug), base + capacity], heap + " kheap");
  }
  assert.equal(val("*stdcon*"), val("*stdcon0*"));
  for (const name of ["*stdcon0*", "*stdcon1*", "*temp-string*", "*temp-string2*", "*pc-cpp-temp-string*"]) {
    const str = val(name);
    assert.deepEqual([u32(str - 4), u32(str), u32(str + 4)],
      [val("string"), name.startsWith("*stdcon") ? 16384 : 256, 0], name);
  }

  // System globals & binteger versions (gkernel.gc:24-138, kscheme.cpp:1792).
  assert.equal(val("*kernel-version*"), ((2 << 16) | 0) << 3);
  assert.equal(val("*irx-version*"), ((1 << 16) | 2) << 3);
  for (const [k, v] of [
    ["*use-old-listener-print*", s7], ["*kernel-boot-mode*", sym("listener")],
    ["*kernel-boot-level*", s7], ["*master-mode*", sym("game")], ["*pause-lock*", s7],
    ["*vis-boot*", s7], ["*listener-function*", s7], ["entity-deactivate-handler", val("nothing")],
  ]) assert.equal(val(k), v, k);
  assert((val("*kernel-packages*") & 7) === 2 && val("kernel-dispatcher") && val("execute-process-tree"));

  // Contexts, *dram-stack*, fake scratchpad (gkernel.gc:93-138).
  const ctx = val("*kernel-context*"), nctx = val("*null-kernel-context*");
  assert.deepEqual([u32(ctx - 4), u32(ctx), u32(ctx + 4), u32(ctx + 8), u32(ctx + 12),
    u32(ctx + 16), u32(ctx + 20), u32(ctx + 24), u32(ctx + 40)],
    [val("kernel-context"), (1 << 0) | (1 << 6), 0, 0, 2, 0x70004000, s7, s7, symT], "*kernel-context*");
  assert(nctx !== ctx && u32(nctx - 4) === val("kernel-context") && u32(nctx) === 0 && u32(nctx + 12) === 0);
  const dram = val("*dram-stack*"), scratch = val("*fake-scratchpad-data*");
  assert(dram > 0 && (dram & 15) === 0 && dram + DPROCESS_STACK <= e.memory.buffer.byteLength, "*dram-stack*");
  assert(scratch > 0 && (scratch & 0xffff) === 0 && val("*fake-scratchpad-stack*") === scratch &&
    val("*scratch-top*") === scratch, "64 KiB aligned scratchpad");

  // *listener-process*, main-thread, *null-process*, dead-state (gkernel.gc:2338-2435).
  const lp = val("*listener-process*"), lpBase = lp + PROC_STACK, mtAlloc = ((lpBase + 15) & ~15) >>> 0;
  const mt = u32(lp + 40);
  checkNode(u32, lp, procType, sym("listener"), 0, s7);
  assert.deepEqual([u32(lp + 12), u32(lp + 16), u32(lp + 28), u32(lp + 32), u32(lp + 36), u32(lp + 44),
    u32(lp + 68), u32(lp + 76), u32(lp + 80), u32(lp + 84)],
    [s7, s7, s7, sym("ready"), 1, mt, 2048, lpBase, lpBase + 2048, mtAlloc + 0x80 + 256], "*listener-process*");
  assert.equal(mt, mtAlloc + 4, "main-thread aligned on listener heap");
  assert.deepEqual([u32(mt - 4), u32(mt), u32(mt + 4), u32(mt + 8), u32(mt + 12), u32(mt + 16),
    u32(mt + 24), u32(mt + 28), u32(mt + 32)],
    [val("cpu-thread"), sym("main"), lp, s7, method("cpu-thread", 10), method("cpu-thread", 11),
      dram + DPROCESS_STACK, dram + DPROCESS_STACK, 256], "*listener-process*.main-thread");
  assert(u32(mt + 12) && u32(mt + 16), "thread suspend/resume hooks non-null");

  const np = val("*null-process*"), ds = val("dead-state");
  checkNode(u32, np, procType, sym("listener"), 0, s7);
  assert.deepEqual([u32(np + 32), u32(np + 36), u32(np + 40), u32(np + 44), u32(np + 68)],
    [sym("dead"), 0, s7, s7, 16], "*null-process*");
  assert.deepEqual([u32(ds - 4), u32(ds), u32(ds + 4), u32(ds + 8), u32(ds + 12), u32(ds + 16),
    u32(ds + 20), u32(ds + 24), u32(ds + 28)],
    [val("state"), sym("dead-state"), s7, s7, val("nothing"), s7, s7, s7, s7], "dead-state");

  // Fixed dead pools (gkernel.gc:2442-2453).
  for (const [name, count, sz] of [
    ["*16k-dead-pool*", 1, 16384], ["*8k-dead-pool*", 1, 8192], ["*4k-dead-pool*", 4, 4096],
    ["*target-dead-pool*", 1, 49152], ["*camera-dead-pool*", 7, 4096], ["*camera-master-dead-pool*", 1, 8192],
  ]) {
    const pool = val(name), seen = new Set();
    checkNode(u32, pool, val("dead-pool"), sym(name), TREE, s7);
    for (let p = u32(pool + 16); p !== s7; p = u32(u32(p) + 12)) {
      assert(p !== 0 && seen.size <= count, `${name} invalid/cyclic link`);
      const proc = u32(p);
      assert(!seen.has(proc) && p === proc + 24, `${name} link`);
      seen.add(proc);
      checkNode(u32, proc, procType, sym("dead"), 0, pool + 24);
      assert.deepEqual([u32(proc + 16), u32(proc + 28), u32(proc + 32), u32(proc + 36), u32(proc + 68),
        u32(proc + 76), u32(proc + 80), u32(proc + 84)],
        [s7, pool, sym("dead"), 0, sz, proc + PROC_STACK, proc + PROC_STACK + sz, proc + PROC_STACK], `${name} proc`);
    }
    assert.equal(seen.size, count, `${name} count`);
  }

  // Dynamic dead-pool-heaps & *dead-pool-list* (gkernel.gc:2456-2467).
  checkDeadPoolHeap(rt, "*nk-dead-pool*", 3 * 768, 3 * 984 * 1024);
  assert(val("*default-dead-pool*") === val("*nk-dead-pool*") && val("*pickup-dead-pool*") === val("*nk-dead-pool*"));
  if (val("*debug-segment*") !== s7) checkDeadPoolHeap(rt, "*debug-dead-pool*", 768, 1024 * 1024);
  let pair = val("*dead-pool-list*");
  for (const name of ["*4k-dead-pool*", "*8k-dead-pool*", "*16k-dead-pool*", "*nk-dead-pool*",
    "*target-dead-pool*", "*camera-dead-pool*", "*camera-master-dead-pool*"]) {
    assert((pair & 7) === 2 && u32(pair - 2) === sym(name), `*dead-pool-list* ${name}`);
    pair = u32(pair + 2);
  }
  assert((pair & 7) === 2 && u32(pair - 2) === pair && u32(pair + 2) === pair, "empty pair terminator");

  // Root *active-pool* LIFO child/brother tree (gkernel.gc:2469-2499).
  const active = val("*active-pool*"), treeType = val("process-tree");
  checkNode(u32, active, treeType, sym("active-pool"), TREE, s7);
  assert.equal(u32(active + 12), s7);
  let child = u32(active + 16);
  for (const [g, n, mask] of [
    ["*default-pool*", "default-pool", PAUSE_MENUS | TREE],
    ["*entity-pool*", "entity-pool", PAUSE_MENUS | (1 << 21) | TREE],
    ["*target-pool*", "target-pool", PAUSE_MENUS | TREE],
    ["*camera-pool*", "camera-pool", PAUSE_MENUS | (1 << 18) | TREE],
    ["*display-pool*", "display-pool", TREE],
  ]) {
    assert(child !== 0 && child !== s7, `missing active-pool child ${g}`);
    const node = u32(child);
    assert(node === val(g) && child === node + 24, `active-pool child ${g}`);
    checkNode(u32, node, treeType, sym(n), mask, active + 24);
    assert.equal(u32(node + 16), s7, `${g} idle`);
    child = u32(node + 12);
  }
  assert.equal(child, s7, "active-pool brother terminator");
}

test("zero imports, dispatch export, and pre-boot guard", () => {
  assert.deepEqual(WebAssembly.Module.imports(module), []);
  const { e } = createRuntime();
  assert.equal(typeof e.dispatch, "function", "missing dispatch export");
  assert.notEqual(e.dispatch(), 0, "dispatch must fail before boot");
});

test("trap-free invalid boot leaves runtime unbooted", () => {
  const { e, bytes, copy } = createRuntime();
  copy();
  for (const len of [0, 63, kernelArchive.length - 1, 131072, 131073, 0xffffffff]) {
    assert.notEqual(e.boot(len), 0, `bad length ${len}`);
    assert.notEqual(e.dispatch(), 0, `dispatch after bad length ${len}`);
  }
  const corrupt = new Uint8Array(kernelArchive);
  corrupt[0] ^= 0xff;
  bytes().set(corrupt, e.archive_ptr());
  assert.notEqual(e.boot(corrupt.length), 0, "corrupt header");
  assert.notEqual(e.dispatch(), 0, "dispatch after corrupt boot");
});

test("boots KERNEL.CGO, verifies invariants, and runs repeated idle dispatch", () => {
  const rt = createRuntime();
  rt.copy();
  assert.equal(rt.e.boot(kernelArchive.length), 0, "boot failed");
  assertKernelInvariants(rt);
  const mem = rt.e.memory.buffer.byteLength;
  const out = typeof rt.e.length === "function" ? rt.e.length() : null;
  for (let i = 0; i < 10; i++) {
    assert.equal(rt.e.dispatch(), 0, `dispatch #${i + 1}`);
    assert.equal(rt.e.visited(), 6);
    assert.equal(rt.e.events(2), i + 1);
    assert.equal(rt.e.events(0), 0);
  }
  assertKernelInvariants(rt);
  assert.equal(rt.e.memory.buffer.byteLength, mem, "memory grew on idle dispatch");
  if (out !== null) assert.equal(rt.e.length(), out, "unexpected output on idle dispatch");
});

test("failed reload resets state and clean reboot restores invariants", () => {
  const rt = createRuntime();
  rt.copy();
  assert.equal(rt.e.boot(kernelArchive.length), 0);
  assert.equal(rt.e.dispatch(), 0);
  const mem = rt.e.memory.buffer.byteLength;
  assert.notEqual(rt.e.boot(kernelArchive.length - 1), 0, "truncated reload");
  assert.notEqual(rt.e.dispatch(), 0, "dispatch after failed reload");
  rt.copy();
  assert.equal(rt.e.boot(kernelArchive.length), 0, "clean reload");
  assertKernelInvariants(rt);
  for (let i = 0; i < 3; i++) assert.equal(rt.e.dispatch(), 0, `post-reload dispatch #${i + 1}`);
  assert.equal(rt.e.memory.buffer.byteLength, mem, "memory grew across reload");

  const fresh = createRuntime();
  fresh.copy();
  assert.equal(fresh.e.boot(kernelArchive.length), 0, "fresh instance boot");
  assert.equal(fresh.e.dispatch(), 0, "fresh instance dispatch");
  assertKernelInvariants(fresh);
});

test("four processes respect pause and sleep-code, finish and reuse fixed slots", () => {
  const { e, copy, val, sym, u32 } = createRuntime();
  copy();
  assert.equal(e.boot(kernelArchive.length), 0);
  const put = (p, x) => new DataView(e.memory.buffer).setUint32(p, x, true);
  const ctx = val("*kernel-context*"), active = val("*default-pool*");
  const pool = val("*4k-dead-pool*"), previousMask = u32(ctx);
  const before = [e.heap_used(0), e.heap_used(1)];
  const patterns = [1, 0xabcdef01, 0x80000000, 0xffffffff];
  const procs = patterns.map(x => e.queue_work(x));
  assert.equal(new Set(procs).size, 4);
  assert.equal(u32(pool + 16), e.s7());
  assert.equal(e.queue_work(42), 0, "exhausted pool");
  const scratch = procs.map(p => u32(p + 84));
  for (const [i, proc] of procs.entries()) {
    assert.deepEqual([u32(proc + 32), u32(proc + 36), u32(proc + 8), u32(scratch[i])],
      [sym("waiting-to-run"), i + 2, active + 24, 0]);
  }

  put(ctx, previousMask | (1 << 2)); // prevent-from-run includes pause
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 10);
  assert.equal(e.events(0), 0);
  assert(procs.every(p => u32(p + 32) === sym("waiting-to-run")));
  put(ctx, previousMask);
  put(procs[2] + 4, 1 << 7); // sleep-code skips main and sets suspended
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 10);
  assert.equal(e.events(0), 4);
  assert.equal(e.events(1), 4);
  assert.equal(u32(active + 16), procs[2] + 24);
  assert.equal(u32(procs[2] + 32), sym("suspended"));
  assert.equal(u32(scratch[2]), 0);
  assert.equal(val("*stdcon*"), val("*stdcon1*"));
  put(procs[2] + 4, 0);
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 7);
  assert.equal(e.events(0), 5);
  assert.equal(e.events(1), 5);
  assert.equal(val("*stdcon*"), val("*stdcon0*"));
  assert.equal(u32(ctx + 20), e.s7());
  for (const [i, proc] of procs.entries()) {
    assert.deepEqual([u32(proc + 32), u32(proc + 36), u32(proc + 8)], [sym("dead"), 0, pool + 24]);
    assert.deepEqual([0, 4, 8, 12, 16].map(k => u32(scratch[i] + k)), [...Array(4).fill(patterns[i]), 0]);
  }
  assert.equal(u32(active + 16), e.s7());
  assert.equal(e.queue_work(123), procs[2]);
  assert.equal(u32(procs[2] + 36), 6);
  assert.equal(e.dispatch(), 0);
  assert.equal(u32(scratch[2]), 123);
  assert.deepEqual([e.heap_used(0), e.heap_used(1)], before);
  assert.notEqual(e.boot(0), 0);
  assert(procs.every(p => !u32(p - 4)) && scratch.every(p => !u32(p)), "stale data after reset");
});

test("unbound saved entry traps, disables further dispatch and permits a clean boot", () => {
  const rt = createRuntime();
  const { e, copy, val, u32 } = rt;
  copy();
  assert.equal(e.boot(kernelArchive.length), 0);
  const proc = e.queue_work(123);
  const thread = u32(proc + 40);
  const opaque = val("mem-print");
  assert(opaque && !e.callable(opaque));
  new DataView(e.memory.buffer).setUint32(thread + 36, opaque, true);
  assert.throws(() => e.dispatch(), WebAssembly.RuntimeError);
  assert.notEqual(e.dispatch(), 0);
  assert.equal(e.queue_work(456), 0);
  assert.equal(e.boot(kernelArchive.length), 0);
  assertKernelInvariants(rt);
  assert.equal(e.dispatch(), 0);
});

test("suspended threads resume independently without re-entering bootstrap", () => {
  const { e, copy, u32, val, sym } = createRuntime();
  copy();
  assert.equal(e.boot(kernelArchive.length), 0);
  const view = new DataView(e.memory.buffer);
  const first = e.queue_loop(), second = e.queue_loop();
  const a = u32(first + 40), b = u32(second + 40);
  assert(first && second && first !== second && a !== b);
  assert.notEqual(e.stop_loop(first), 0, "has not suspended yet");
  assert.equal(e.dispatch(), 0);
  const pcA = u32(a + 20), pcB = u32(b + 20);
  assert(pcA && pcB && pcA !== pcB && pcA !== val("set-to-run-bootstrap"));
  for (const thread of [a, b]) {
    assert(u32(thread + 24) < u32(thread + 28), "no saved stack");
    // Poison the original entry. Restarting the function would now trap.
    view.setUint32(thread + 36, val("mem-print"), true);
  }
  for (let tick = 2; tick <= 10; tick++) {
    const work = e.queue_work(tick);
    assert.equal(e.dispatch(), 0);
    assert.equal(e.visited(), 9);
    assert.equal(e.suspensions(), 2 * tick);
    assert.equal(u32(u32(work + 84)), tick);
    assert.deepEqual([u32(a + 20), u32(b + 20)], [pcA, pcB]);
    assert.equal(u32(first + 32), sym("suspended"));
    assert.equal(u32(second + 32), sym("suspended"));
    assert.equal(u32(val("*kernel-context*") + 20), e.s7());
  }
  assert.equal(e.stop_loop(first), 0);
  assert.notEqual(e.stop_loop(first), 0);
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 7);
  assert.equal(e.suspensions(), 21);
  assert.equal(e.stop_loop(second), 0);
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 6);
  assert.equal(u32(val("*default-pool*") + 16), e.s7());
});

test("a thread cannot resume from another thread's frames", () => {
  const { e, copy, u32 } = createRuntime();
  copy();
  assert.equal(e.boot(kernelArchive.length), 0);
  const a = u32(e.queue_loop() + 40), b = u32(e.queue_loop() + 40);
  assert.equal(e.dispatch(), 0);
  new DataView(e.memory.buffer).setUint32(a + 20, u32(b + 20), true);
  assert.throws(() => e.dispatch(), WebAssembly.RuntimeError);
  assert.equal(e.boot(kernelArchive.length), 0);
  assert.equal(e.suspensions(), 0);
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 6);
});

test("all four continuation slots stay independent across 2,000 dispatches", () => {
  const { e, copy } = createRuntime();
  copy();
  assert.equal(e.boot(kernelArchive.length), 0);
  const usage = () => [e.memory.buffer.byteLength, e.heap_used(0), e.heap_used(1)];
  const before = usage();
  const loops = Array.from({length: 4}, () => e.queue_loop());
  assert.equal(new Set(loops).size, 4);
  for (let i = 1; i <= 2000; i++) {
    assert.equal(e.dispatch(), 0);
    assert.equal(e.visited(), 10);
    assert.equal(e.suspensions(), i * 4);
  }
  assert.deepEqual([e.events(0), e.events(1), e.events(2)], [8000, 8000, 2000]);
  for (const proc of loops) assert.equal(e.stop_loop(proc), 0);
  assert.equal(e.dispatch(), 0);
  assert.equal(e.visited(), 6);
  assert.deepEqual(usage(), before);
});
