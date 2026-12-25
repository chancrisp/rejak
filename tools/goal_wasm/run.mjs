// Used unchanged by Node and the standalone browser report.
const decode = new TextDecoder("utf-8", {fatal: true});

function check(ok, message) {
  if (!ok) throw new Error(message);
}

function execute(module, index) {
  const e = new WebAssembly.Instance(module).exports;
  const before = e.memory.buffer.byteLength;
  check(e.length() === 0, "Instance started with stale output");
  e.start(index);
  const boundaries = [e.length()];
  let active, ticks = 0;
  const then = performance.now();
  do {
    check(++ticks <= 64, "Process did not finish");
    active = e.step();
    boundaries.push(e.length());
  } while (active);
  const elapsed = performance.now() - then;
  const trace = decode.decode(new Uint8Array(e.memory.buffer, e.output(), e.length()));
  check(before === e.memory.buffer.byteLength, "Wasm memory grew");
  return {trace, boundaries, ticks, elapsed, bytes: before, depth: e.max_depth(),
          yields: e.suspensions(), unwinds: e.unwinds(), transitions: e.transitions(),
          comparisons: e.name_checks()};
}

export async function verify(profiles, iterations = 100) {
  const rows = [];
  for (const {name, cases, binary} of profiles) {
    const bytes = Uint8Array.from(atob(binary), c => c.charCodeAt(0));
    const module = await WebAssembly.compile(bytes);
    check(!WebAssembly.Module.imports(module).length, "Unexpected host dependency");
    for (const [index, {label, expected}] of cases.entries()) {
      let total = 0, run;
      for (let i = 0; i < iterations; ++i) {
        run = execute(module, index);
        const where = name + " " + label + " run " + (i + 1);
        check(run.trace === expected, where + " output mismatch\n" + run.trace);
        if (label === "Basic") {
          // Ten output updates, then one silent update to finish the last recursive call.
          check(run.depth === 7 && run.yields === 15 && run.ticks === 11 &&
                run.boundaries[0] === 2 && run.boundaries[10] === run.boundaries[11] &&
                run.boundaries.slice(1, 11).every((len, j) => len > run.boundaries[j]),
                where + " lost a continuation");
        } else if (label === "StateAndXmm") {
          check(run.comparisons === 1 && run.transitions === 4 &&
                run.ticks === (name === "arm64" ? 6 : 5) &&
                run.yields === (name === "arm64" ? 9 : 7), where + " state transitions");
        } else if (label === "ThrowXmm") {
          check(run.unwinds === (name === "arm64" ? 2 : 1) &&
                run.boundaries[0] === run.boundaries[1], where + " nonlocal exit");
        } else if (label === "RunFunctionInProcess") {
          check(run.unwinds === 1 && run.ticks === 1, where + " synchronous child exit");
        } else {
          throw new Error("Unknown test " + label);
        }
        total += run.elapsed;
      }
      rows.push({...run, name, label, iterations, meanUs: total * 1000 / (run.ticks * iterations)});
    }
  }
  return rows;
}

export function verifyMutation(bytes) {
  const module = new WebAssembly.Module(bytes);
  const changed = execute(module, 0);
  const values = [...changed.trace.matchAll(/proc2: (\d+)/g)].map(m => Number(m[1]));
  check(changed.depth === 9 && values.length === 10 && values.every((v, i) => v === 8 * i),
        "Deeper recursive GOAL calls did not change stack depth and stride");
  check(changed.trace.includes("TARGET FUNCTION 71 2 3"), "Lost caller argument");
  const state = execute(module, 2);
  check(state.trace.split("run xmm-check 23.5000").length === 4, "Lost float across suspend");
  const thrown = execute(module, 3);
  check(thrown.trace.includes("now its 13.2500") &&
        [state, thrown].every(r => r.trace.includes("#xabababababababab0808080808080808")),
        "Lost a scalar or 128-bit value during a context switch");
  return {depth: changed.depth, values};
}
