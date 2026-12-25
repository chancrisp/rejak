# Jak 1 WebAssembly startup verifier

The [local verifier](../../out/goal-wasm/index.html) boots all eight kernel objects and the first 46 of 346 engine entries through `math-camera`. It can read the complete training archive and check its dependencies. There is no rendered scene, live input or playable game yet.

1. Open the report in a desktop Chromium browser. Wait for **904 fresh WebAssembly instances passed**. Expand the engine or kernel row to see the startup trace.
2. Under **Check local TRA.DGO**, select [the training archive](../../out/jak1/iso/TRA.DGO) from this build. Expect **6,785,552 bytes verified** and **1,620 visibility offsets**. Choose the correct file again if the archive fails validation.
3. Select **Run again** to start fresh instances and recheck the selected file offline. Reloading the page clears the selection.

Keep the report and all generated files private. The report includes local kernel and engine compiler outputs. It contains hashes for the training archive and reads its contents only after selection. The separate scratch page under `out/goal-wasm/reader-check/` contains a full game archive.

## Rebuild

Use the existing release build from the project root. The engine checks need the x86 builds of `out/jak1/iso/KERNEL.CGO`, `out/jak1/iso/GAME.CGO` and matching files in `out/jak1/obj/`. The training tests and file picker also need `out/jak1/iso/TRA.DGO` and its matching objects. If that archive is absent, the build reports the skipped level checks. In a Windows x64 Visual Studio developer shell with LLVM and Ninja on PATH, run

```powershell
cmake --build out/build/Release --target goal-wasm-ir --parallel 4
python -B tools/goal_wasm/build.py --engine
python -B tools/goal_wasm/test_lower.py
node tools/goal_wasm/test_heap.mjs
node tools/goal_wasm/test_format.mjs
```

For a bitwise comparison with the native runtime on Windows x86-64, run the following from the same developer shell. Use only trusted local compiler outputs. The optional [reference executable](native_camera.cpp) runs native code from the 54 local object files. It starts no game loop, listener, audio or display. Only the captured numbers enter the private report as reference data. A normal engine build checks projection geometry without running this executable.

```powershell
cmake --build out/build/Release --target goal-wasm-ir goal-camera-reference --parallel 4
python -B tools/goal_wasm/build.py --engine --native-camera
```

The [build script](build.py) runs the linker, dispatcher, archive reader, engine, file and [integration checks](verify.mjs) before generating the [browser report](report.html). To repeat just the file and level suites, run `node tools/goal_wasm/test_file_stream.mjs` and `node tools/goal_wasm/test_level.mjs`. The exporter uses two passes, so the GOAL warning about redefining `PC_KERNEL_VERSION` occurs twice. [pckernel-h.gc](../../goal_src/jak1/pc/pckernel-h.gc#L40) sets an invalid default. [pckernel-impl.gc](../../goal_src/jak1/pc/pckernel-impl.gc#L12) supplies the version.

Without flags the build uses the available archives. Use `--kernel` for the kernel and scheduler only, or `--scheduler-only` to omit both archives. Each build replaces the local report. Run `--engine` last for the combined page. Use `CLANG` to select clang with wasm-ld and `--exporter` to select a different exporter path. The exporter is excluded from the default CMake build. All generated files stay under ignored `out/` directories.

## What actually runs

1. [export_ir.cpp](export_ir.cpp) runs OpenGOAL's front end on the kernel, selected engine sources and [kernel-test.gc](../../test/goalc/source_templates/kernel/kernel-test.gc). It exports typed instructions before native register allocation. The two source profiles select different conditional branches in GOAL. Both produce browser Wasm.
2. [lower.py](lower.py) turns each selected function into a resumable C function. LLVM compiles these to Wasm. A call records its return position and destination register, so a suspension can unwind the browser stack without losing GOAL locals or stack addresses.
3. [runtime.h](runtime.h) implements a bounded process pool, explicit call frames, a function table, handler dispatch and nonlocal exits during initialization. The state case invokes `process-by-name`, its predicate and `search-process-tree` compiled directly from [gkernel.gc](../../goal_src/jak1/kernel/gkernel.gc#L1477). Interned symbol equality and the other runtime services used here are implemented in C.
4. [oracle.py](oracle.py) extracts the assertions from [test_goal_kernel.cpp](../../test/goalc/test_goal_kernel.cpp#L74) outside the compiler. [run.mjs](run.mjs) instantiates each compiled module with zero imports, then compares its output and execution counters against the tests. The expected strings never enter the modules.

## Object loading and startup

The loader verifies all kernel payloads before it calls any kernel initializer. It follows [kernel.gd](../../goal_src/jak1/dgos/kernel.gd) and runs the following entries in order.

| Object | Patched sites | Verified behavior |
| --- | ---: | --- |
| gcommon | 526 | Binds globals and methods, defines types and exposes `identity` and `ash`. Tests cover positive, negative, zero and masked 64-bit shift counts. |
| gstring-h | 1 | Its empty top-level function returns normally. |
| gkernel-h | 496 | Creates kernel types, including the state and protect-frame layouts. Tests check size, parent and method count. |
| gkernel | 919 | Compiles the 961-instruction initializer and executes vector inspection, kernel contexts, stacks, listener, null process and pool setup. |
| pskernel | 159 | Defines `lowmemmap` and registers opaque platform functions. |
| gstring | 207 | Constructs the two 16 KiB console buffers and three temporary strings. |
| dgo-h | 40 | Registers two inspection methods. Both read fields and format strings from linear memory. |
| gstate | 49 | Installs the constructor, print method and `inherit-state`. A child receives all six parent handlers and retains its name and next field. The dispatcher also runs `looping-code`. |

[export_ir.cpp](export_ir.cpp) runs the native compiler a second time for instruction offsets and checks the IR matches. [objects.py](objects.py) checks function bytes against the local build and associates relocation sites with typed instructions. The kernel alone accounts for 226 linked function addresses and 34 compiled GOAL bodies.

[linker.h](linker.h) validates the packed x86 v3 archive and applies symbol, type, distance and internal pointer relocations. [object_runtime.h](object_runtime.h) binds exact payloads to the Wasm table. Native bytes remain data. Tagged symbols, names, types, static pairs, states and inherited methods use the layouts needed by these objects. [kernel_heap.h](kernel_heap.h) supplies two bounded, zeroing allocators with live GOAL heap descriptors. With the engine build, kernel boot uses 3,409,561 global and 1,057,896 debug bytes. After all 46 engine entries, the global heap uses 3,416,244 of 5,242,880 bytes and the debug heap uses 1,057,924 of 2,097,152. Reset clears the previously allocated ranges.

## Engine startup

The engine build binds 906 linked function addresses across the kernel and engine. It can execute 104 compiled GOAL bodies, including all 54 selected initializers, plus the two native thread hooks implemented in C. Other linked functions can be stored and inspected. Calling one traps. The 46 engine entries mark the current loading boundary. Each has a different amount of work, and most function bodies still need translation.

1. The exporter walks [game.gp](../../goal_src/jak1/game.gp#L1690) dependencies with OpenGOAL's make system. For example, [pc-debug-methods](../../goal_src/jak1/pc/debug/pc-debug-methods.gc#L17) needs definitions for `*load-state*` and `*game-info*` before the runtime loads those units. Both compiler passes read the dependencies. Only requested objects enter the Wasm bindings. The runtime still loads them in [GAME.CGO order](../../goal_src/jak1/dgos/game.gd).
2. [game_archive.mjs](game_archive.mjs) checks all headers, names, sizes, padding and total length of the uncompressed archive before delivering one requested payload at a time. The Node reader requested 437,598 of 8,768,528 bytes across 394 reads for this prefix, including metadata for all 346 entries. The report instead embeds a 416,320-byte repacked prefix. Wasm has a separate 43,764-byte staging area. These numbers exclude the module's reference bytes and linked segments.
3. `engine_load(index, length)` checks the next index, length and exact bytes, links the object, then runs its initializer. Each object has a separate symbol and type permission table. A rejected payload is retryable at the same index. If an initializer traps, the host must boot the kernel again. Reloading clears the loaded count, bindings, heaps and suspended continuations.
4. [startup.mjs](startup.mjs) checks the identity matrix, trigonometry coefficients, DMA tables, PC settings hierarchy, debug allocation and temporary strings. It calls compiled `lerp`, `seekl` and `rand-uint31-gen` and checks the results independently. It also runs active and idle dispatch after engine startup and after a clean reload.
5. [pad.gc](../../goal_src/jak1/engine/ps2/pad.gc) constructs four controller records and four histories. The portable service follows [CPadOpen](../../game/kernel/common/kmachine.cpp#L176) and [scePadPortOpen](../../game/sce/libpad.cpp#L17). Sticks are centered and each slot remains invalid until a real sample arrives. [gs.gc](../../goal_src/jak1/engine/gfx/hw/gs.gc#L705) builds a 192-byte packet. The checks cover the transfer tags, all nine register writes and the return tag. No graphics commands reach a GPU.
6. The engine now runs `file-io`, `loader-h`, `texture-h`, `level-h` and `math-camera-h`. The linker checks each imported type against its compiler-recorded method count. The level and level-group types require 29 and 27 slots. Tests inspect the texture globals, two inactive level slots, the reserved default slot and the camera type after each boot.

## Camera verification

[math-camera.gc](../../goal_src/jak1/engine/gfx/math-camera.gc) constructs the camera and calls the compiled update routine. Its field-of-view correction starts at zero and its initial projection is degenerate. The later [camera controller](../../goal_src/jak1/engine/camera/cam-update.gc#L317) has not run. The test supplies a correction of 1 for 4:3 and 16:9, then a 45-degree field of view with its corresponding correction for 4:3. These are test inputs. The runner restores the original camera and fog state before dispatch.

Chromium and Node matched the native build bit for bit across 264 camera words and two fog words in each of the four states, including signed zero at startup. The first corrected update uses the old fog coefficient and produces positive infinity in `sprite-2d[3].w`. The next update produces a finite value. The tests also check frustum edges, depth limits, culling radius and stable memory. A one-bit change to the final reference word was rejected. PC settings are still uninitialized, so the direction of the horizontal axis can depend on the mirror flag read through the false symbol at this stage.

## Local level archive

[The file service](file_runtime.h) supports a single read-only file up to 2,147,483,647 bytes. The compiled [file-stream constructor](../../goal_src/jak1/engine/load/file-io.gc) creates one tagged record on the first open. The global heap then uses 3,416,276 bytes. Reopening reuses the record. Method slot 4 returns length and rewinds. Seek, stage, read, EOF, close and reboot use two separate 64 KiB windows in Wasm. The host reads only explicitly selected ranges. There are no filesystem imports or write operations.

[The level verifier](level.mjs) checks the local [training archive](../../goal_src/jak1/dgos/tra.gd) in four steps.

1. Index all 19 objects through the stream. Headers and padding account for 1,306 bytes in 20 reads. Including payloads, Node recorded 136 reads covering every byte exactly once. Each payload chunk is checked against a SHA-256 digest of the corresponding local build object. The final object also retains a 64 KiB data window alongside its link table for dependency checks.
2. Validate the segment layouts of `training-obs` and `training-part`. Their native code stays inert. For the 17 data objects, decode the v4 header and the relevant pointer, symbol and type relocations in its v2 link table. The root and file-info records must agree on the type. The compiled GOAL `file-info-correct-version?` checks the projected metadata for five texture pages, eleven art groups and the map.
3. Resolve the map's five page IDs against the texture objects. Check all 1,620 visibility offsets against the declared 215,138-byte range. The [level-vis-info size method](../../goal_src/jak1/engine/level/level-h.gc#L87) reads the 1,024-byte dictionary length and returns 1,076. Node checks the padded size of `TRA.VIS` when available. Visibility decompression and rendering remain untested.
4. Close the stream even on failure. Both the browser and Node check dispatch and linear memory after successful verification. Node also checks failed reads, a changed byte inside the map, retry and heap stability.

Only selected metadata is resolved. Neither level slot becomes active. General asset relocation, the two level code initializers and texture uploads are still outstanding.

## Dispatch

The verifier starts in listener mode with no pending listener command. [gkernel.gc](../../goal_src/jak1/kernel/gkernel.gc#L1591) emits the ROOT profiling event and traverses the active root plus five child pools. The verifier counts the calls to `execute-process-tree` and checks the event names. It then exercises two jobs.

1. `queue_work` calls the compiled fixed-pool get, activate and set-to-run functions. The main thread receives a pointer to its own free process memory, a word count and a test value. On the next dispatch, `mem-set32!` writes four words. The compiled deactivate and return-process methods put the process back in its pool.
2. `queue_loop` reuses the slot for [looping-code](../../goal_src/jak1/kernel/gstate.gc#L465). The dispatcher runs it on three updates. Each suspend hook saves the caller's continuation and yields to the dispatcher. `stop_loop` calls deactivate on the suspended process.

The two assembly hooks use stable Wasm frames per live main thread. The thread PC points to the saved frame's resume index. The stack pointer used for GOAL debugging counts 16 logical bytes per frame. A new entry uses the six arguments saved by set-to-run. A resumed thread must have the matching continuation and stack position. The host exposes only these two test jobs. A failed boot or trapped dispatch requires a clean boot.

## Verification

On Windows, Chromium 152 passed 904 fresh instances twice. The second run used **Run again** after the loopback server exited. Each run included 800 scheduler cases, 100 kernel instances and four engine instances. Each engine instance ran the prefix twice, including rejection of an out-of-order load and a changed math payload. The local file picker rejected `TIT.DGO`, recovered with `TRA.DGO` and repeated the archive check on replay. Chromium reported no additional resource requests or console errors. Node 24.21.0 verified the same outputs on the real local archives and the repacked fixtures.

The scheduler-only, kernel-only and engine builds passed. The combined run passed 98 component tests across the Node suites below, plus 2,548 arithmetic checks. The combined loader is 1,018,320 bytes. Linear memory stayed at 10,496 KiB per combined instance and 384 KiB per scheduler instance, with zero host imports. The table times only scheduler updates. These measurements cannot predict game frame rate.

| Suite | Verified behavior |
| --- | --- |
| [Linker](test_linker.mjs) | 10 tests. The independent oracle checks all 2,397 patches. Every kernel entry is tested for payload mismatch and clean retry. |
| [Archive reader](test_game_archive.mjs) | 24 tests covering short reads, invalid metadata, ordering, duplicate names, cancellation on error and exact payloads. |
| [Engine](test_engine.mjs) | 10 tests checking 10,807 engine relocation sites by count and kind, type layouts, globals, rejection of 138 one-bit mutations, trap recovery, reboots and dispatch. |
| [Camera](test_camera.mjs) | 9 tests covering the constructor, GOAL math, aspect changes, projection, fog, invalid calls and recovery. |
| [File stream](test_file_stream.mjs) | 6 tests covering real file slices, seek and rewind, missing data, bounds, close, repeated dispatch and reboot recovery. |
| [Training level](test_level.mjs) | 8 tests covering v3 and v4 metadata, changed versions, broken links, texture IDs, visibility offsets and the installed GOAL size method. |
| [Heap](test_heap.mjs) | 11 tests. Overflow, alignment, zeroing, reset, exact limits, independent ranges and reuse. |
| [Dispatch](test_dispatch.mjs) | 9 tests. Checks 15 fixed processes, 2,304 main and 768 debug records, listener, tree order, masks, slot reuse and failed reload. Four loops survived 2,000 dispatches and 8,000 suspensions without heap or linear memory growth. |
| [Arithmetic](test_lower.py) | 2,548 checks covering 128-bit calls and returns, packed lanes, masked shifts, signed division traps, float rounding, signed zero and non-finite values. |
| [Formatting](test_format.mjs) | 11 tests covering supported directives, errors and output limits. |

The original standalone scheduler cases are still built for both source profiles.

| Check | Result |
| --- | --- |
| Basic | Two processes interleaved with 15 suspensions and seven live frames. Ten output updates ended at 54. The eleventh update completed the final recursive return. |
| RunFunctionInProcess | A normal child returned a symbol. The deactivated child returned false. |
| StateAndXmm | State entry and exit callbacks ran in order. Floats survived across yields and the ARM64 source branch retained 128-bit values. |
| ThrowXmm | An initialization exit discarded the child continuation. The caller retained its float and the extra ARM64 vector values. |
| Changed source | A separate compiled copy deepened recursion from five to seven. Maximum depth changed to nine and the last value to 72. Modified arguments, floats and vector lanes reached the output. |
| Failure handling | The depth-16 guard trapped on excessive recursion. Invalid startup and step calls trapped. All ten linker tests and eleven formatting tests passed. |

## Remaining work

Use trusted local fixtures only. The linked kernel has a 128 KiB archive buffer, four reusable main-thread continuations and a root driver. The separate scheduler fixture has eight slots including the root and no reuse. Both have 16 frames per process, eight arguments and a 16 KiB output buffer. Real dispatch has been verified for the two jobs above. General catch/throw, state transitions under the linked dispatcher, trans/post callbacks, arbitrary process heaps and platform services still need work.

Both source profiles have zero unhandled top-level instructions in `startup_scan`. Only x86 archive bindings run in the loader. The broader `kernel_scan` still flags 153 of 14,603 x86-profile instructions across 9 mnemonics and 169 of 14,522 ARM64-profile instructions across 10. The inventory measures compiler coverage, not game completion.

The next entries are `font-h`, `decomp-h` and `display`. A future browser pass should verify display initialization and follow the first real draw commands. The remaining engine and level services, package registration and [call to play](../../game/kernel/jak1/kmachine.cpp#L610) are still outstanding. Live input, rendering, sound and saves have no browser implementation here.
