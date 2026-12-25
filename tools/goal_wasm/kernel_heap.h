#pragma once

// Freestanding global and debug heaps for the Jak 1 kernel startup probe. No libc, no imports, no
// memory growth: both heaps are fixed ranges of the module's own linear memory. Included by a
// single translation unit.
//
// Follows the bottom allocation path of kmalloc (game/kernel/common/kmalloc.cpp) with
// KMALLOC_MEMSET, reached through alloc_from_heap and alloc_heap_object in
// game/kernel/jak1/kscheme.cpp. As in the native kernel, the start of each allocation is aligned
// but the heap's current pointer is not rounded up afterwards, there is no free, and a failed
// allocation returns 0 and leaves the heap unchanged. Zero-size requests also fail, since
// alloc_from_heap asserts on them.

#include <stdint.h>

enum {
  KERNEL_GLOBAL_HEAP_SIZE = 5 * 1024 * 1024,
  KERNEL_DEBUG_HEAP_SIZE = 2 * 1024 * 1024,
  KERNEL_HEAP_ALIGN = 16,
  KERNEL_BASIC_OFFSET = 4,
};

#define KERNEL_HEAP_FN __attribute__((unused)) static

static _Alignas(KERNEL_HEAP_ALIGN) uint8_t kernel_global_heap[KERNEL_GLOBAL_HEAP_SIZE];
static _Alignas(KERNEL_HEAP_ALIGN) uint8_t kernel_debug_heap[KERNEL_DEBUG_HEAP_SIZE];
_Static_assert(sizeof(void*) == 4, "GOAL heap pointers require wasm32");
_Static_assert(KERNEL_HEAP_ALIGN == 16 && KERNEL_GLOBAL_HEAP_SIZE % 16 == 0 &&
                   KERNEL_DEBUG_HEAP_SIZE % 16 == 0 && KERNEL_GLOBAL_HEAP_SIZE <= UINT32_MAX - 15 &&
                   KERNEL_DEBUG_HEAP_SIZE <= UINT32_MAX - 15,
               "aligned allocations and tail clearing must fit each heap");

// Layout of kheapinfo (game/kernel/common/kmalloc.h). GOAL reads these directly.
typedef struct {
  uint32_t base, top, current, top_base;
} KernelHeap;
static KernelHeap kernel_heaps[2];

// Heap selector for everything below: 0 is global, 1 is debug. Anything else is invalid and gives
// 0.
KERNEL_HEAP_FN uint32_t kernel_heap_base(unsigned debug) {
  return debug > 1 ? 0 : (uint32_t)(uintptr_t)(debug ? kernel_debug_heap : kernel_global_heap);
}

// One past the last usable byte.
KERNEL_HEAP_FN uint32_t kernel_heap_top(unsigned debug) {
  return debug > 1
             ? 0
             : kernel_heap_base(debug) + (debug ? KERNEL_DEBUG_HEAP_SIZE : KERNEL_GLOBAL_HEAP_SIZE);
}

// Bytes from the base to the current pointer, including padding between allocations.
KERNEL_HEAP_FN uint32_t kernel_heap_used(unsigned debug) {
  return debug > 1 ? 0 : kernel_heaps[debug].current - kernel_heaps[debug].base;
}

static void kernel_clear(uint32_t address, uint32_t bytes) {
  // Include tail padding. Volatile avoids a libc memset import.
  typedef uint64_t __attribute__((may_alias)) HeapWord;
  volatile HeapWord* word = (volatile HeapWord*)(uintptr_t)address;
  for (uint32_t i = 0; i < ((bytes + 15u) & ~15u) / sizeof(HeapWord); ++i)
    word[i] = 0;
}

// Invalidate old objects even if the following boot fails before allocating.
KERNEL_HEAP_FN void kernel_heap_reset(void) {
  for (unsigned i = 0; i < 2; ++i) {
    uint32_t base = kernel_heap_base(i), top = kernel_heap_top(i);
    uint32_t used = kernel_heap_used(i);
    if (used <= top - base)
      kernel_clear(base, used);
    kernel_heaps[i] = (KernelHeap){base, top, base, top};
  }
}

// Returns the absolute 16-byte aligned address of zeroed memory, or 0.
KERNEL_HEAP_FN uint32_t kernel_alloc(unsigned debug, uint32_t bytes) {
  if (debug > 1 || !bytes)
    return 0;
  const uint32_t base = kernel_heap_base(debug);
  const uint32_t capacity = kernel_heap_top(debug) - base;
  KernelHeap* heap = &kernel_heaps[debug];
  if (!heap->base)
    *heap = (KernelHeap){base, base + capacity, base, base + capacity};
  const uint32_t used = heap->current - base;
  if (used > capacity || heap->base != base || heap->top != base + capacity)
    return 0;
  const uint32_t start = (used + KERNEL_HEAP_ALIGN - 1) & ~(KERNEL_HEAP_ALIGN - 1u);
  if (bytes > capacity - start)
    return 0;
  heap->current = base + start + bytes;
  kernel_clear(base + start, bytes);
  return base + start;
}

// Allocates a basic of size bytes, including its type tag. Returns the tagged address (raw + 4), or
// 0 without allocating if the type is null or the tag does not fit.
KERNEL_HEAP_FN uint32_t kernel_new(unsigned debug, uint32_t type, uint32_t size) {
  if (!type || size < KERNEL_BASIC_OFFSET)
    return 0;
  const uint32_t raw = kernel_alloc(debug, size);
  if (!raw)
    return 0;
  typedef uint32_t __attribute__((may_alias)) Tag;
  *(Tag*)(uintptr_t)raw = type;
  return raw + KERNEL_BASIC_OFFSET;
}

#undef KERNEL_HEAP_FN
