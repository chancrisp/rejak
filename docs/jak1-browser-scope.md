# Jak 1 in a browser

**Local status** — The [WebAssembly verifier](../tools/goal_wasm/README.md) boots all eight kernel objects and the first 46 of 346 entries in `GAME.CGO` through `math-camera`. The startup state and three supplied projection cases matched all 1,064 native camera and fog words. The live camera controller has yet to run. Chromium and Node verified the math, four controller records, nine graphics register writes, level slots and process dispatch. Startup coverage does not measure progress toward a playable game. There is no browser renderer or live input yet.

**Training data** — The [local report](../out/goal-wasm/index.html) accepts a user-selected [TRA.DGO](../out/jak1/iso/TRA.DGO). It reads all 6,785,552 bytes, validates both code objects without executing them, runs GOAL version checks on 17 data objects and checks the map's five texture page references and 1,620 visibility offsets. Chromium verified a wrong-file retry and a second offline run. Both runtime level slots remain inactive. Linking the map, decoding visibility, uploading textures and executing the level code are separate steps.

**Browser continuation** — The next entries are `font-h`, `decomp-h` and `display`. Verify display initialization and trace genuine draw commands toward the first rendered frame. Boot still needs the rest of [GAME.CGO](../goal_src/jak1/dgos/game.gd), package registration and [play](../game/kernel/jak1/kmachine.cpp#L610). The largest engine entry is 1,349,024 bytes. The current 43,764-byte engine staging buffer fits only the selected prefix. The local file reader uses separate 64 KiB input and output windows.

**Decision requested after scoping** — Is first-time disc import acceptable for a public player? A visitor who has no game files could only start immediately if the site can lawfully supply the game. No such distribution rights were established here. Resolve that question before funding the full port.

## What the player would do

Open an HTTPS page on a desktop computer, select a personal PS2 disc image once, and play using a keyboard or controller. The browser would validate the image, prepare the data locally, and keep saves between visits. Later visits could start from **Play** while the browser retains the data. A storage warning and save export would protect progress if the browser clears site data. The disc must never be uploaded.

All game logic, rendering, audio and storage would run on the player's device. A static web server would supply the application. No streaming, installed helper, or running copy on the developer's PC would be required. The initial technical target is a desktop Chromium browser and the US disc revision SCUS-97124. Mobile, other revisions and wider browser support would need separate validation.

The [ISC license](../LICENSE) covers the software it licenses. [OpenGOAL's FAQ](https://www.opengoal.dev/docs/faq/) requires each player to provide a copy. Review redistribution rights for every public artifact, including game-derived code and data. Keep the current disc image, extracted files and compiled game archives private.

## First decision point — can the game resume correctly?

The [compiler](../goalc/emitter/InstructionSet.h) emits x86 or ARM64 instructions. The [Jak 1 linker](../game/kernel/jak1/klink.cpp) relocates objects and calls their entry points. The [scheduler](../goal_src/jak1/kernel/gkernel.gc) saves live registers and stack frames when a game process suspends. [WebAssembly protects its call stack](https://webassembly.org/docs/security/), so the current implementation cannot simply copy it.

The checkout contains 1,845 literal `(suspend)` matches across 188 Jak 1 source files, including movement and boss logic. This is a text count, not a runtime frequency. Solve suspension centrally.

**Completed feasibility checks**

1. Keep the existing compiler on the build machine. Take its intermediate representation [before native register allocation](../goalc/compiler/Compiler.cpp#L493). Compile a small subset to Wasm with explicit resumable frames in linear memory and a table of callable functions. Keep the existing native targets intact.
2. Exercise the recursive suspension case from [kernel-test.gc](../test/goalc/source_templates/kernel/kernel-test.gc) inside a browser. First prove that two processes can alternate, suspend inside recursion, retain local values and exit independently. A handwritten imitation of the expected output does not count.
3. Use [Jak1KernelTest.Basic](../test/goalc/test_goal_kernel.cpp#L74) as the reference. Require the same event order, arguments, alignment and count ending at 54 over 100 fresh runs. Then test state changes, vector preservation and exception unwinding with `StateAndXmm` and `ThrowXmm`. Record missing operations, memory growth and time per update. If the time limit expires before parity, report the first failing case and revise the estimate.

An ARM64 interpreter would preserve a guest stack but would add another execution engine and require separate performance validation. Prefer to test the compiler route first. An instruction count or a successful shader demo cannot establish game speed.

## From that test to a playable level

| Work | Evidence required to advance |
| --- | --- |
| Boot and loading | Resolve GOAL symbols and C++ calls without executable data pages. Load kernel, engine and game data in order. Verify reload and tear-down. Omit desktop debugging and Discord services. |
| Disc import | Use a worker to validate one supported image and derive the required game data locally. Separate native code from assets in mixed archives such as [TRA.DGO](../goal_src/jak1/dgos/tra.gd). Test interrupted imports, insufficient storage, wrong revision and a second launch without reimport. |
| Rendering | Try WebGL 2 first. Convert the required desktop shaders, replace [one-dimensional textures](../game/graphics/opengl_renderer/background/TFragment.cpp#L348) with single-row textures and test the existing single-draw fallback. Compare terrain, characters, shadows and water with the same native camera position. |
| Timing, sound and input | Keep blocking work off the browser UI thread. Feed the [48 kHz mixer](../game/sound/989snd/player.cpp#L97) to an AudioWorklet and preserve its 240 Hz updates while muted. Test a controller, keyboard, simultaneous presses and tab focus loss. Verify audio after resuming. |
| First playable | Start a new game, reach Geyser Rock, move, jump, attack, collect an item, die, respawn and reach Sandover Village. Save, reload the page and resume. Repeat from a fresh profile. Check that no game data left the device. |

Measure frame times, long pauses, peak memory, audio dropouts, startup time and input response on named hardware. Compare game speed against native over the same route. Use 60 frames per second as a proposed desktop target, with a 16.7 ms frame budget. Verify a second, lower-spec computer before promising public compatibility.

## Size and effort

The local build at `aedbc3166` has 347 files across `out/jak1/iso` and `out/jak1/fr3`, totaling 1,553.4 MiB. Excluding five alternate voice banks leaves 723.1 MiB by arithmetic alone. Neither number is a measured web download or a tested minimum. Read assets on demand and check [browser storage quota](https://developer.mozilla.org/en-US/docs/Web/API/File_System_API/Origin_private_file_system) before importing. A threaded build also needs [cross-origin isolation headers](https://emscripten.org/docs/porting/pthreads.html).

The first playable area remains a months-scale estimate with low confidence until engine loading and a rendered frame work. A complete game would then need coverage of every level, cutscene, boss, vehicle, ending and save path. The completed startup checks do not establish a release date. No browser game, public release or installation is part of this scope.
