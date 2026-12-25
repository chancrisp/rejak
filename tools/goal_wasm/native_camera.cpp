// Optional Windows x86-64 reference for the Wasm camera tests. Only run on
// trusted local OpenGOAL compiler output. Never reads a player-selected file.
// The native runtime's disk boot, listener, audio and display stay disabled.
#include <cstdio>
#include <fstream>

#include "common/goal_constants.h"
#include "common/util/FileUtil.h"

#include "game/kernel/common/fileio.h"
#include "game/kernel/common/kboot.h"
#include "game/kernel/common/kdgo.h"
#include "game/kernel/common/kdsnetm.h"
#include "game/kernel/common/klink.h"
#include "game/kernel/common/klisten.h"
#include "game/kernel/common/kmachine.h"
#include "game/kernel/common/kmalloc.h"
#include "game/kernel/common/kprint.h"
#include "game/kernel/common/kscheme.h"
#include "game/kernel/common/memory_layout.h"
#include "game/kernel/jak1/kboot.h"
#include "game/kernel/jak1/kdgo.h"
#include "game/kernel/jak1/klink.h"
#include "game/kernel/jak1/klisten.h"
#include "game/kernel/jak1/kmachine.h"
#include "game/kernel/jak1/kscheme.h"
#include "game/runtime.h"

#include "third-party/mman/mman.h"

int main() {
  if (!file_util::setup_project_path(fs::current_path(), true))
    return 2;
  // The same native GOAL memory and kernel setup as ee_runner, without I/O,
  // a listener thread, the graphics backend or the game loop.
  g_ee_main_mem = (u8*)mmap(nullptr, EE_MAIN_MEM_SIZE, PROT_EXEC | PROT_READ | PROT_WRITE,
                            MAP_ANONYMOUS | MAP_PRIVATE, -1, 0);
  if (g_ee_main_mem == (u8*)-1)
    return 3;
  g_ee_main_mem_exec = g_ee_main_mem;
  fileio_init_globals();
  jak1::kboot_init_globals();
  kboot_init_globals_common();
  kdgo_init_globals();
  jak1::kdgo_init_globals();
  kdsnetm_init_globals_common();
  klink_init_globals();
  kmachine_init_globals_common();
  jak1::kscheme_init_globals();
  kmalloc_init_globals_common();
  klisten_init_globals();
  jak1::klisten_init_globals();
  kprint_init_globals_common();
  const char* args[] = {"", "-fakeiso", "-debug", "-nokernel", "-nosound"};
  jak1::InitParms(5, args);
  init_crc();
  kinitheap(kglobalheap, Ptr<u8>(HEAP_START), GLOBAL_HEAP_END - HEAP_START);
  kinitheap(kdebugheap, Ptr<u8>(DEBUG_HEAP_START),
            EE_MAIN_MEM_SIZE - DEBUG_HEAP_SPACE_FOR_STACK - DEBUG_HEAP_START);
  init_output();
  if (MasterUseKernel || DiskBoot || jak1::InitHeapAndSymbol())
    return 4;
  // Stop at the camera. The explicit list limits native execution to this
  // revision's locally compiled kernel and engine startup dependencies.
  const char* units[] = {
      "gcommon",      "gstring-h",     "gkernel-h",       "gkernel",          "pskernel",
      "gstring",      "dgo-h",         "gstate",          "types-h",          "vu1-macros",
      "math",         "vector-h",      "gravity-h",       "bounding-box-h",   "matrix-h",
      "quaternion-h", "euler-h",       "transform-h",     "geometry-h",       "trigonometry-h",
      "transformq-h", "bounding-box",  "matrix",          "transform",        "quaternion",
      "euler",        "geometry",      "trigonometry",    "gsound-h",         "timer-h",
      "timer",        "vif-h",         "dma-h",           "video-h",          "vu1-user-h",
      "dma",          "dma-buffer",    "dma-bucket",      "dma-disasm",       "pc-cheats",
      "pckernel-h",   "pckernel-impl", "pc-debug-common", "pc-debug-methods", "pad",
      "gs",           "display-h",     "vector",          "file-io",          "loader-h",
      "texture-h",    "level-h",       "math-camera-h",   "math-camera"};
  ++*EnableMethodSet;
  for (auto name : units) {
    std::ifstream input(std::string("out/jak1/obj/") + name + ".o",
                        std::ios::binary | std::ios::ate);
    if (!input)
      return 5;
    int size = static_cast<int>(input.tellg());
    if (size <= 0 || size > 131072)
      return 6;
    input.seekg(0);
    auto mem = kmalloc(kglobalheap, size, KMALLOC_ALIGN_64, name);
    if (!mem.offset || !input.read(reinterpret_cast<char*>(mem.c()), size))
      return 7;
    jak1::link_and_exec(mem, name, size, kglobalheap, LINK_FLAG_EXECUTE, true);
  }
  --*EnableMethodSet;
  auto value = [](const char* name) { return jak1::intern_from_c(name)->value; };
  u32 camera = value("*math-camera*"), fog = value("*math-camera-fog-correction*");
  if (!camera || !fog || camera > EE_MAIN_MEM_SIZE - 1056 || fog > EE_MAIN_MEM_SIZE - 8)
    return 8;
  if (value("*pc-settings*") != s7.offset)
    return 9;
  auto capture = [&](const char* name) {
    // 264 four-byte camera fields (excluding its type tag), then two fog fields.
    printf("camera-sample %s", name);
    for (int i = 0; i < 1056; i += 4)
      printf(" %08x", *Ptr<u32>(camera + i));
    for (int i = 0; i < 8; i += 4)
      printf(" %08x", *Ptr<u32>(fog + i));
    puts("");
  };
  capture("boot");
  auto update = [&](const char* name, bool wide) {
    auto ret = call_goal(
        Ptr<Function>(value("update-math-camera")), camera, jak1::intern_from_c("ntsc").offset,
        jak1::intern_from_c(wide ? "aspect16x9" : "aspect4x3").offset, s7.offset, g_ee_main_mem);
    if ((u32)ret != camera)
      return false;
    capture(name);
    return true;
  };
  // cam-update.gc normally supplies the FOV correction later. Feed both
  // test implementations the same inputs without starting that system.
  *Ptr<float>(camera + 1052) = 1.f;
  if (!update("normal", false) || !update("wide", true))
    return 10;
  *Ptr<float>(camera + 8) = 8192.f;
  *Ptr<float>(camera + 1052) = 0.00008583069f * 8192.f;
  return update("zoom", false) ? 0 : 11;
}
