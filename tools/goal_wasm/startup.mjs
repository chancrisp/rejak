// Shared by the offline report and Node. The Wasm module has no knowledge
// of the expected printout or the field values passed to its two inspectors.
const encodeName = new TextEncoder();
const decodeTrace = new TextDecoder("utf-8", {fatal: true});

function requireStartup(ok, message) {
  if (!ok) throw new Error("Object startup — " + message);
}

const bootOutput = "[00000000] vec4s\n\tx: 0.0000\n\ty: 0.0000\n\tz: 0.0000\n\tw: 0.0000\n";

function exerciseDispatch(e, seed, word, symbol, value, method) {
  const ctx = value("*kernel-context*"), idle = e.s7();
  const active = value("*default-pool*"), dead = value("*4k-dead-pool*");
  const heap = [e.heap_used(0), e.heap_used(1)];
  const string = p => decodeTrace.decode(new Uint8Array(e.memory.buffer, p + 4, word(p)));
  requireStartup(word(ctx + 12) === 2 && word(ctx + 20) === idle && word(active + 16) === idle,
                 "initial process context");
  requireStartup(e.callable(value("kernel-dispatcher")) && e.callable(value("execute-process-tree"))
    && !e.events(2) && !e.dispatch() && e.visited() === 6 && e.events(2) === 1 &&
    string(e.last_event(2)) === "ROOT" && !e.events(0) && !e.events(1), "idle traversal");

  const first = word(dead + 16);
  const pattern = (0xf0000000 + seed) >>> 0;
  const proc = e.queue_work(pattern);
  const thread = word(proc + 40), scratch = word(proc + 84);
  requireStartup(proc && proc === word(first) && word(active + 16) === first &&
    word(proc + 32) === symbol("waiting-to-run") && word(proc + 36) === 2 &&
    word(thread + 16) === method("cpu-thread", 11) &&
    word(thread + 20) === value("set-to-run-bootstrap") &&
    word(thread + 36) === value("mem-set32!") && word(thread + 44) === scratch &&
    word(thread + 60) === pattern && !word(scratch), "process scheduled before execution");
  requireStartup(!e.dispatch() && e.visited() === 7 && e.events(2) === 2 &&
    e.events(0) === 1 && e.events(1) === 1 && string(e.last_event(0)) === "code" &&
    string(e.last_event(1)) === "", "active process traversal");
  requireStartup([0, 4, 8, 12].every(i => word(scratch + i) === pattern) && !word(scratch + 16)
    && word(proc + 32) === symbol("dead") && !word(proc + 36) && word(dead + 16) === first &&
    word(active + 16) === idle && word(ctx + 20) === idle && word(ctx + 12) === 3,
    "GOAL memory writes, deactivation and pool return");
  requireStartup(!e.dispatch() && e.visited() === 6 && e.events(2) === 3 && e.events(0) === 1 &&
    e.events(1) === 1 && heap.every((bytes, i) => bytes === e.heap_used(i)), "idle after recycle");
  const loop = e.queue_loop();
  const loopThread = word(loop + 40);
  requireStartup(loop === proc && word(loop + 36) === 3 && !e.suspensions() &&
    word(loopThread + 36) === value("looping-code"), "reused process has stale state");
  for (let tick = 1; tick <= 3; tick++) {
    requireStartup(!e.dispatch() && e.visited() === 7 && e.suspensions() === tick &&
      word(loop + 32) === symbol("suspended") && word(loopThread + 20) !== value("set-to-run-bootstrap") &&
      word(ctx + 20) === idle, "loop suspension on update " + tick);
  }
  requireStartup(!e.stop_loop(loop) && word(loop + 32) === symbol("dead") &&
    word(dead + 16) === first && !e.dispatch() && e.visited() === 6 &&
    e.events(0) === 4 && e.events(1) === 4 && e.events(2) === 7, "loop cleanup");
  return "Process 2 · waiting → ran mem-set32! → returned to pool\n" +
    "Process 3 · looping-code suspended " + e.suspensions() + " times → returned to pool\n" +
    "Global heap " + heap[0].toLocaleString("en-US") + " bytes · debug heap " +
    heap[1].toLocaleString("en-US") + " bytes\n";
}

function runtimeView(e) {
  const bytes = new Uint8Array(e.memory.buffer);
  const view = new DataView(bytes.buffer);
  const word = p => view.getUint32(p, true);
  const symbol = name => {
    const scratch = e.archive_ptr() + 120000;
    bytes.set(encodeName.encode(name + "\0"), scratch);
    const ptr = e.lookup(scratch, 1);
    requireStartup(ptr, "missing symbol " + name);
    return ptr;
  };
  const value = name => word(symbol(name));
  const method = (type, index) => word(value(type) + 16 + 4 * index);
  return {bytes, view, word, symbol, value, method};
}

function exercise(e, seed, archiveLength) {
  const {bytes, view, word, symbol, value, method} = runtimeView(e);
  requireStartup(value("format") && value("format") === value("_format") &&
    value("mem-print") && !e.callable(value("mem-print")), "gcommon global bindings");
  const empty = value("*trace-list*");
  requireStartup((empty & 7) === 2 && word(empty - 2) === empty && word(empty + 2) === empty,
                 "missing empty pair");
  const arg = -0x123456789abcdefn + BigInt(seed);
  requireStartup(e.identity(arg) === arg, "identity lost high bits");
  for (const shift of [-65n, -64n, -63n, -1n, 0n, 1n, 63n, 64n, 65n, BigInt(seed)]) {
    const expected = shift < 0n ? arg >> (-shift & 63n) : BigInt.asIntN(64, arg << (shift & 63n));
    requireStartup(e.ash(arg, shift) === expected, "ash failed for shift " + shift);
  }
  for (const [name, parent, size, count, inspectOffset] of [
    ["vec4s", "uint128", 16, 9], ["bfloat", "basic", 8, 9], ["kernel-context", "basic", 48, 9],
    ["cpu-thread", "thread", 128, 12], ["dead-pool", "process-tree", 32, 16],
    ["dead-pool-heap", "dead-pool", 104, 27], ["protect-frame", "stack-frame", 16, 9],
    ["state", "protect-frame", 36, 9], ["dgo-entry", "structure", 8, 9, 4],
    ["dgo-file", "basic", 16, 9, 132],
  ]) {
    const type = value(name);
    requireStartup(type && word(type - 4) === value("type") && word(type) === symbol(name) &&
      word(symbol(name) - 4) === value("symbol") && word(type + 4) === value(parent) &&
      value(parent) && view.getUint16(type + 8, true) === size &&
      view.getUint16(type + 14, true) === count, "incorrect type " + name);
    if (inspectOffset === undefined) continue;
    const inspect = method(name, 3);
    requireStartup(inspect === e.segment(1) + inspectOffset && e.callable(inspect),
                   "wrong inspect method for " + name);
  }
  for (const fn of [value("inherit-state"), value("looping-code"), method("state", 0), method("state", 2)]) {
    requireStartup(fn && e.callable(fn), "missing gstate binding");
  }
  for (const name of ["enter-state", "send-event-function"]) {
    requireStartup(value(name) && !e.callable(value(name)), "unexpected dispatch for " + name);
  }
  for (const [child, parent, slot] of [
    ["cpu-thread", "thread", 1], ["cpu-thread", "thread", 9], ["process", "object", 7],
  ]) {
    requireStartup(method(parent, slot) && method(child, slot) === method(parent, slot),
                   "missing inherited method on " + child);
  }
  requireStartup(method("process", 10) !== method("process-tree", 10), "lost deactivate override");
  const dispatchTrace = exerciseDispatch(e, seed, word, symbol, value, method);

  const length = 0xffffffff - seed;
  const entry = e.inspect(0, seed, length, 0);
  const count = word(e.archive_ptr());
  const file = e.inspect(1, count, archiveLength, seed);
  requireStartup(entry && file && entry !== file, "inspect method did not return its object");
  const parent = e.new_state(), child = e.new_state();
  requireStartup(parent && child && parent !== child && !e.new_state(), "state allocation limit");
  requireStartup(word(child - 4) === value("state") && word(child) === symbol("dgo-file") &&
    word(child + 4) === e.s7() && word(child + 12) === value("looping-code") &&
    word(child + 24) === value("enter-state"), "state constructor fields");

  // Supply a different handler in every parent slot. Both the destination
  // and the returned pointer must be the child. Its name and next stay put.
  const handlers = [value("inherit-state"), value("enter-state"), e.s7(),
                    value("send-event-function"), value("looping-code"), method("state", 2)];
  for (const [i, handler] of handlers.entries()) {
    view.setUint32(parent + 8 + 4 * i, handler, true);
  }
  requireStartup(e.inherit() === child && word(child) === symbol("dgo-file") &&
    word(child + 4) === e.s7() && handlers.every((h, i) => word(child + 8 + 4 * i) === h),
    "inherit-state lost a handler or overwrote the child");
  requireStartup(e.print_state() === child, "state print method");

  const hex = ptr => ptr.toString(16).padStart(8, "0");
  const expected = bootOutput + "[" + hex(entry) + "] dgo-entry\n\toffset: " + seed + "\n\tlength: " + length +
    "\n[" + hex(file) + "] dgo-file\n\tnum-go-files: " + count + "\n\ttotal-length: " + archiveLength +
    "\n\trsvd: " + seed +
    "\n\tdata[0] @ #x" + (file + 12).toString(16) + "\n#<state dgo-file @ #x" + child.toString(16) + ">";
  const trace = decodeTrace.decode(bytes.subarray(e.output(), e.output() + e.length()));
  requireStartup(trace === expected, "method output mismatch\n" + trace);
  return dispatchTrace + "identity(" + seed + ") = " + e.identity(BigInt(seed)) +
    "\nash(" + seed + ", 3) = " + e.ash(BigInt(seed), 3n) + "\n" + trace;
}

const from64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));

async function compileLoader(loader) {
  const module = await WebAssembly.compile(from64(loader.binary));
  requireStartup(!WebAssembly.Module.imports(module).length, "unexpected host import");
  return module;
}

export async function verifyStartup(loader, archive, iterations = 100) {
  const module = await compileLoader(loader);
  const data = archive ?? from64(loader.fixture);
  const counts = [
    ["gcommon", 243, 141, 0, 142, 0], ["gstring-h", 0, 1, 0, 0, 0],
    ["gkernel-h", 201, 148, 0, 147, 0], ["gkernel", 551, 179, 0, 183, 6],
    ["pskernel", 66, 47, 0, 46, 0], ["gstring", 124, 40, 0, 43, 0],
    ["dgo-h", 19, 11, 0, 10, 0], ["gstate", 30, 10, 0, 9, 0],
  ];
  requireStartup(data.length <= 120000, "fixture overlaps verifier scratch space");
  let trace, bytes;
  for (let i = 0; i < iterations; i++) {
    const e = new WebAssembly.Instance(module).exports;
    bytes = e.memory.buffer.byteLength;
    const input = new Uint8Array(e.memory.buffer, e.archive_ptr(), data.length);
    input.set(data);
    requireStartup(!e.inspect(0, 0, 0, 0) && !e.new_state() && e.dispatch() && !e.queue_work(1),
                   "methods available before boot");
    for (let pass = 0; pass < 2; pass++) {
      const status = e.boot(data.length);
      requireStartup(!status, "link or identity check failed (" + status + ")");
      requireStartup(decodeTrace.decode(new Uint8Array(e.memory.buffer, e.output(), e.length()))
                     === bootOutput, "missing or stale vector inspection");
      for (const [unit, [name, ...row]] of counts.entries()) {
        requireStartup(row.every((n, j) => e.unit_patches(unit, j + 1) === n),
                       name + " relocation counts");
      }
      trace = exercise(e, i * 2 + pass, data.length);
      if (pass === 0) {
        requireStartup(e.boot(data.length - 1) !== 0 && !e.new_state() && !e.length() &&
                       e.dispatch() && !e.queue_work(1) && !e.heap_used(0) && !e.heap_used(1),
                       "truncation left a callable object");
      }
    }
    requireStartup(e.memory.buffer.byteLength === bytes, "memory grew");
  }
  const names = counts.map(([name]) => name).join(", ");
  return {iterations, bytes, trace: names + "\n\n" + trace, units: counts.length};
}

// pad.gc builds separate live data and button-history objects for each port.
// They are deliberately invalid until a future input service supplies a sample.
function checkPorts(e, word, value) {
  const pads = value("*cpad-list*"), history = value("*cpad-history-list*");
  requireStartup(pads && history && word(pads) === 4 && word(history) === 4 &&
    word(pads - 4) === value("cpad-list") && word(history - 4) === value("cpad-history-list"),
    "controller lists");
  const seen = new Set();
  for (let i = 0; i < 4; i++) {
    const pad = word(pads + 4 + i * 4), frames = word(history + 4 + i * 4);
    requireStartup(pad && frames && word(pad - 4) === value("cpad-info") &&
      word(frames - 4) === value("cpad-history"), "controller types " + i);
    seen.add(pad);
    seen.add(frames);
    requireStartup(word(pad + 32) === i && word(pad + 36) === i + 1 &&
      word(pad + 76) === 1 && !word(pad + 80), "controller port " + i);
    requireStartup(word(pad) === 128 && word(pad + 4) === 0x80808080 &&
      word(pad + 84) === 0xffff0100 && word(pad + 88) === 0xffff, "controller reset " + i);
    for (let j = 0; j < 30; j++) requireStartup(!word(frames + j * 4), "button history " + i);
  }
  requireStartup(seen.size === 8 && e.callable(value("cpad-invalid!")) &&
    value("service-cpads") && !e.callable(value("service-cpads")), "controller bindings");
}

// gs.gc default-buffer-init emits a DMA count tag with FLUSHA/DIRECT,
// a GIF tag, nine address/data writes and a DMA return tag.
function checkGraphicsSetup(e, view, word, value) {
  const buffer = value("*default-regs-buffer*"), start = buffer + 12;
  requireStartup(buffer && word(buffer - 4) === value("dma-buffer") && word(buffer) === 1024 &&
    word(buffer + 4) === start + 192 && word(buffer + 8) === start + 1024 &&
    e.callable(value("default-buffer-init")), "default graphics buffer");
  const quadwords = [
    [0x1000000an, 0x5000000a13000000n], [0x9000000000008001n, 0xeeeeeeeeeeeeeeeen],
    [0x44n, 66n], [0x10001c0n, 78n], [0x5000en, 71n], [0n, 73n], [5n, 8n],
    [0x60n, 20n], [0x8000000000n, 59n], [4n, 28n], [0xc88029n, 61n], [0x60000000n, 0n],
  ];
  for (const [i, [data, address]] of quadwords.entries()) {
    requireStartup(view.getBigUint64(start + 16 * i, true) === data &&
      view.getBigUint64(start + 16 * i + 8, true) === address, "graphics packet word " + i);
  }
  requireStartup(value("*fog-color*") === 0xc88029 && value("nothing") &&
    value("*pre-draw-hook*") === value("nothing") && value("*post-draw-hook*") === value("nothing") &&
    value("vector-identity!") && !e.callable(value("vector-identity!")), "display and vector bindings");
}

function checkLevelSetup(e, view, word, symbol, value, method) {
  for (const [name, size, methods] of [
    ["file-stream", 20, 9], ["load-dir", 16, 11], ["texture-page", 128, 15],
    ["level-vis-info", 52, 9], ["level", 2608, 29], ["level-group", 7924, 27], ["math-camera", 1060, 9],
  ]) {
    const type = value(name);
    requireStartup(type && word(type + 4) === value("basic") &&
      view.getUint16(type + 8, true) === size && view.getUint16(type + 14, true) === methods,
      name + " type layout");
  }
  requireStartup(e.callable(method("file-stream", 0)) && method("file-stream", 4) &&
    method("file-stream", 4) === value("file-stream-length") &&
    e.callable(value("file-info-correct-version?")), "file services");
  const later = value("*texture-relocate-later*");
  requireStartup(later && word(later - 4) === value("texture-relocate-later") &&
    word(later) === e.s7() && value("*texture-page-dir*") === e.s7(), "texture globals");
  const group = value("*level*");
  requireStartup(e.callable(method("level-vis-info", 5)), "level visibility size method");
  requireStartup(group && word(group - 4) === value("level-group") && word(group) === 2, "level group");
  for (let i = 0; i < 3; i++) {
    const level = group + 96 + i * 2608;
    requireStartup(word(level - 4) === value("level") && word(level + 12) === i &&
      word(level) === (i === 2 ? symbol("default") : e.s7()) &&
      word(level + 16) === symbol(i === 2 ? "reserved" : "inactive"), "level slot " + i);
  }
}

function checkCamera(e, reference) {
  const {bytes, view, word, value} = runtimeView(e);
  const c = value("*math-camera*"), fog = value("*math-camera-fog-correction*");
  requireStartup(c >= 4 && c + 1056 <= bytes.length && word(c - 4) === value("math-camera") &&
    fog && fog + 8 <= bytes.length, "camera or fog allocation");
  const cameraState = bytes.slice(c, c + 1056), fogState = bytes.slice(fog, fog + 8);
  const heaps = [e.heap_used(0), e.heap_used(1)];
  const field = offset => view.getFloat32(c + offset, true);
  const near = (actual, expected, tolerance = 0.0001) => Math.abs(actual - expected) < tolerance;
  let comparisons = 0;
  function sample(name) {
    if (!reference) return;
    const expected = reference[name];
    requireStartup(expected?.length === 266, "invalid camera reference " + name);
    for (let i = 0; i < expected.length; i++) {
      const base = i < 264 ? c : fog, offset = 4 * (i < 264 ? i : i - 264);
      if (word(base + offset) !== expected[i]) {
        throw new Error("Native mismatch at " + name + (i < 264 ? " camera+" : " fog+") + offset);
      }
      comparisons++;
    }
  }
  function project(name, wide, ratio, radius) {
    requireStartup(e.camera_update(+wide) === c, "camera update " + name);
    sample(name);
    const x = field(12), y = field(16);
    requireStartup(near(x, ratio) && near(y, x * (wide ? 9 / 16 : 3 / 4)) &&
      near(field(64), radius, 0.001), "camera ratios and culling " + name);
    // Project the edges and the depth limits using the GOAL perspective,
    // homogeneous scale and GS screen offsets in math-camera-h.gc.
    const w = field(200) * field(712);
    const depth = z => (field(196) * z + field(212)) / (w * z) + field(740);
    requireStartup(near(field(732), 2048) && near(field(736), 2048) &&
      near(Math.abs(field(156) * x / w), 256, 0.001) &&
      near(field(176) * y / w, -112, 0.001) &&
      near(depth(1024), 16760631, 1) && near(depth(40960000), 100, 1),
      "camera projection " + name);
  }
  try {
    sample("boot");
    requireStartup(field(0) === 1024 && field(4) === 40960000 && field(1052) === 0 &&
      word(c + 200) === 0x80000000, "initial camera before FOV correction");
    // Supply inputs normally set later by cam-update.gc. The first sprite
    // update still uses the previous frame's fog coefficient.
    view.setFloat32(c + 1052, 1, true);
    project("normal", false, 0.62480748, 1299.30054);
    requireStartup(field(344) === Infinity, "first sprite fog transition");
    project("wide", true, 0.62480748, 1259.93799);
    requireStartup(Number.isFinite(field(344)), "steady sprite fog transition");
    view.setFloat32(c + 8, 8192, true);
    view.setFloat32(c + 1052, Math.fround(0.00008583069) * 8192, true);
    project("zoom", false, 0.41421059, 1153.11621);
    requireStartup(heaps.every((used, i) => used === e.heap_used(i)) &&
      e.memory.buffer === bytes.buffer, "camera update allocated memory");
  } finally {
    bytes.set(cameraState, c);
    bytes.set(fogState, fog);
  }
  return "Camera startup · 4:3 · 16:9 · zoom" +
    (comparisons ? " · " + comparisons.toLocaleString("en-US") + " words matched native x86-64" : "");
}

// Check the state produced by the engine itself, including functions which
// are registered for later use but do not yet have an executable Wasm body.
function exerciseEngine(e, iteration, camera) {
  const {view, word, symbol, value, method} = runtimeView(e);
  const matrix = value("*identity-matrix*");
  requireStartup(matrix && !(matrix & 15) && e.callable(value("matrix-identity!")),
                 "matrix allocation or constructor");
  for (let i = 0; i < 16; i++) {
    requireStartup(view.getFloat32(matrix + 4 * i, true) === +(i % 5 === 0), "identity matrix lane " + i);
  }
  const sine = value("*sin-poly-vec*");
  requireStartup(sine && [0xbe2aa8f5, 0x3c086bf6, 0xb94d2072, 0x361aa27f].every(
    (bits, i) => word(sine + i * 4) === bits), "sine polynomial coefficients");
  const vif = value("*vif-disasm-table*");
  requireStartup(vif && word(vif) === 34 && word(vif + 8) === value("vif-disasm-element") &&
    value("*dma-disasm*") === symbol("#t") && e.callable(value("dma-initialize")), "DMA tables");
  requireStartup(value("disasm-dma-list") && !e.callable(value("disasm-dma-list")), "disassembler binding");
  for (const name of ["sin", "cos", "tan", "fog-corrector-setup", "update-math-camera"]) {
    requireStartup(value(name) && e.callable(value(name)), "missing camera dependency " + name);
  }
  const base = value("pc-settings"), child = value("pc-settings-jak1");
  requireStartup(base && child && word(child + 4) === base && view.getUint16(child + 14, true) === 51 &&
    method("pc-settings", 16) && method("pc-settings", 16) === method("pc-settings-jak1", 16) &&
    method("pc-settings-jak1", 21) && method("pc-settings-jak1", 21) !== method("pc-settings", 21),
    "PC settings inheritance");
  for (const [name, length] of [["*pc-temp-string*", 1024], ["*pc-temp-string-1*", 2048]]) {
    const str = value(name);
    requireStartup(str && word(str - 4) === value("string") && word(str) === length && !word(str + 4), name);
  }
  const debug = value("*entity-debug-inspect*");
  requireStartup(debug && word(debug - 4) === value("entity-debug-inspect") && !word(debug) &&
    [4, 8, 12].every(i => word(debug + i) === e.s7()), "debug object constructor");

  requireStartup(method("pc-settings-jak1", 24) && method("pc-settings", 26) &&
    method("pc-settings-jak1", 26) === method("pc-settings", 26), "debug method inheritance");
  checkPorts(e, word, value);
  checkGraphicsSetup(e, view, word, value);
  checkLevelSetup(e, view, word, symbol, value, method);
  const cameraTrace = checkCamera(e, camera);

  // Single-precision results at every operation, including extrapolation.
  const f = Math.fround;
  for (const [a, b, t] of [[0, 1, .5], [8, -2, 1.25], [-3.14, 17.2, -.1], [1e7, 1, .999]]) {
    const result = f(f(a) + f(f(t) * f(f(b) - f(a))));
    requireStartup(e.engine_lerp(a, b, t) === result, "lerp");
  }
  for (const [x, target, step] of [[4, 4, 0], [2, 4, 9], [8, -6, 3], [-7, 11, 4], [-2147483648, 1, 2]]) {
    const distance = Math.max(-step, Math.min(step, target - x));
    requireStartup(e.engine_seek(x, target, step) === x + distance, "seekl");
  }
  // math.gc sign-extends the low word before its logical right shift.
  // When negative the OR operand is 0xffffffff, not just a carry bit.
  const generator = value("*random-generator*");
  let seed = 0x666edd1e;
  requireStartup(generator && word(generator) === seed && value("*_vu-reg-R_*") === 0x3fb58402,
                 "random generator seed");
  for (let i = 0; i < 128; i++) {
    const product = 16807 * seed, low = product | 0;
    seed = (low + (low < 0 ? -1 : 2 * Math.floor(product / 2 ** 32))) & 0x7fffffff;
    requireStartup(e.engine_next() === seed && word(generator) === seed, "random draw " + i);
  }
  const dispatch = exerciseDispatch(e, iteration, word, symbol, value, method);
  return "Identity matrix · sine coefficients · DMA tables · PC settings\n" +
    "4 controller ports · 9 default graphics register writes\n" +
    "File services · texture globals · 2 inactive level slots · reserved default slot\n" +
    cameraTrace + "\n4 interpolations · 5 integer steps · 128 random draws\n\n" + dispatch;
}

export async function verifyEngine(loader, readPrefix, {kernel, game, iterations = 4, onReady} = {}) {
  const module = await compileLoader(loader);
  const {expected, fixture, count, next} = loader.engine;
  const data = kernel ?? from64(loader.fixture);
  const archive = game ?? new Blob([from64(fixture)]);
  requireStartup(data.length <= 120000, "kernel overlaps lookup scratch");
  let trace, bytes, capacity, patches;
  for (let i = 0; i < iterations; i++) {
    const e = new WebAssembly.Instance(module).exports;
    const memory = new Uint8Array(e.memory.buffer);
    bytes = memory.length;
    capacity = e.engine_capacity();
    requireStartup(e.engine_limit() === expected.length &&
      capacity === Math.max(...expected.map(o => o.size)), "engine manifest");
    memory.set(data, e.archive_ptr());
    for (let pass = 0; pass < 2; pass++) {
      requireStartup(!e.boot(data.length) && !e.engine_count(), "engine reboot");
      requireStartup(e.engine_load(1, expected[1].size) && !e.engine_count(), "out-of-order load");
      patches = 0;
      const result = await readPrefix(archive, expected, (index, payload, name) => {
        requireStartup(payload.length <= capacity, name + " exceeds staging buffer");
        memory.set(payload, e.engine_ptr());
        if (name === "math") {
          // Reject a same-size mutation, then retry in place without losing the prefix.
          const tail = e.engine_ptr() + payload.length - 1;
          memory[tail] ^= 1;
          requireStartup(e.engine_load(index, payload.length) && e.engine_count() === index,
                         "bad math payload accepted or prefix lost");
          memory[tail] ^= 1;
        }
        let status;
        try {
          status = e.engine_load(index, payload.length);
        } catch (error) {
          throw new Error("GAME.CGO " + name + " initializer trapped — " + error.message);
        }
        requireStartup(!status && e.engine_count() === index + 1, name + " load status " + status);
        for (let kind = 1; kind <= 5; kind++) patches += e.unit_patches(8 + index, kind);
      });
      requireStartup(result.loaded === expected.length && result.count === (game ? count : expected.length) &&
        result.next === (game ? next : null), "unexpected GAME.CGO boundary");
      requireStartup(patches === 10807, "engine relocation total " + patches);
      trace = exerciseEngine(e, 2 * i + pass, loader.engine.camera);
      requireStartup(e.memory.buffer.byteLength === bytes, "engine memory grew");
    }
    if (i === iterations - 1 && onReady) await onReady(e);
  }
  return {iterations, bytes, capacity, patches, units: expected.length, count, next,
    trace: trace + "\n" + expected.map(o => o.name).join(", ")};
}
