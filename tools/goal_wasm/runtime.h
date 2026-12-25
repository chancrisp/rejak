#pragma once
// Single-threaded, bounded Jak 1 kernel subset for compiler tests only.
// Frame state lives in Wasm memory. No host callbacks, native code pages or OS threads.
#include <stdint.h>

#include "format.h"

#define EXPORT(name) __attribute__((export_name(#name)))
#define CHECK(x)        \
  do {                  \
    if (!(x))           \
      __builtin_trap(); \
  } while (0)
#define ADDRESS(x) ((uint32_t)(uintptr_t)(x))

enum {
  FORMAT = 1,
  GET_PROCESS,
  ACTIVATE,
  DEACTIVATE,
  SET_TO_RUN,
  SUSPEND,
  NAME_EQUAL,
  ENTER_STATE,
  INITIALIZE,
  FIRST_FUNCTION,
#ifdef GOAL_OBJECT_BOOT
  // Kernel driver plus one continuation per slot of the 4 KiB dead pool.
  MAX_PROCESSES = 5,
#else
  MAX_PROCESSES = 8,
#endif
  MAX_DEPTH = 16,
  MAX_ARGS = 8
};

typedef unsigned __int128 Word;
typedef union {
  float real;
  uint32_t bits;
} Float;

typedef struct {
  Word r[REG_COUNT];
  _Alignas(16) uint64_t stack[STACK_SLOTS];
  unsigned function, pc, result;
} Frame;

// Only fields accessed by the test IR are present. Offsets are relative to a GOAL
// basic object pointer (four bytes past the type word). See gkernel-h.gc and gstate.gc.
typedef struct {
  uint32_t type;
  uint32_t fields[19];
} Object;
enum {
  NAME = 0,
  MASK = 4 / 4,
  BROTHER = 12 / 4,
  CHILD = 16 / 4,
  SELF = 24 / 4,
  METHOD_ACTIVATE = 52 / 4,
  METHOD_DEACTIVATE = 56 / 4,
  METHOD_GET = 72 / 4,
  MAIN_THREAD = 40 / 4,
  TOP_THREAD = 44 / 4,
  NEXT_STATE = 72 / 4,
  SUSPEND_HOOK = 12 / 4,
  STACK_TOP = 28 / 4,
  STACK_SIZE = 32 / 4,
  EXIT = 8 / 4,
  CODE = 12 / 4,
  ENTER = 24 / 4
};

typedef struct {
  Object process;
  uint32_t thread[9];
  uint32_t pp, state, pending;
  unsigned depth, initializing, yielded, active;
  Word result;
  uint64_t args[MAX_ARGS];
  Frame frames[MAX_DEPTH];
} Process;

static Process pool[MAX_PROCESSES];
static uint32_t methods[19];
static Object dead_pool, active_pool;
static unsigned allocated, high_water, suspensions, unwinds, transitions, budget, started;
static unsigned name_checks;
static uint32_t false_symbol, true_symbol;
static void (*const functions[])(Process*, Frame*);
static void drive(Process* p);

static inline void consume(void) {
  CHECK(budget > 0);
  --budget;
}

static inline float as_float(Word v) {
  return (Float){.bits = (uint32_t)v}.real;
}

static inline uint64_t divide32(int32_t a, int32_t b) {
  // Match the native x86 idiv trap, including GOAL's deliberate (break).
  CHECK(b && !(a == INT32_MIN && b == -1));
  return (uint64_t)(a / b);
}

static inline uint32_t as_bits(float f) {
  return (Float){.real = f}.bits;
}

// Accesses may be unaligned. Each call site supplies a compile-time width.
static inline Word load(uint32_t address, unsigned size, int sign) {
  Word v = 0;
  CHECK(address && size <= sizeof(v));
  __builtin_memcpy(&v, (void*)(uintptr_t)address, size);
  if (sign && size < 8) {
    unsigned shift = 64 - size * 8;
    return (uint64_t)((int64_t)((uint64_t)v << shift) >> shift);
  }
  return v;
}

static inline void store(uint32_t address, unsigned size, Word value) {
  CHECK(address && size <= sizeof(value));
  __builtin_memcpy((void*)(uintptr_t)address, &value, size);
}

static Process* lookup(uint32_t ref) {
  for (unsigned i = 0; i < allocated; ++i) {
    Process* p = &pool[i];
    if (ref == ADDRESS(p->process.fields) || ref == ADDRESS(p->thread))
      return p;
  }
  __builtin_trap();
}

static void push(Process* p, unsigned fn, unsigned result, const uint64_t* args, unsigned n) {
  CHECK(p->depth < MAX_DEPTH && fn >= FIRST_FUNCTION && fn < FIRST_FUNCTION + FN_COUNT);
  CHECK(n <= MAX_ARGS);
  Frame* f = &p->frames[p->depth++];
  if (p->depth > high_water)
    high_water = p->depth;
  f->function = fn;
  f->pc = 0;
  f->result = result;
  for (unsigned i = 0; i < n; ++i)
    f->r[i] = args[i];
}

// Packed calls go directly to a GOAL frame. The scalar host-service ABI
// cannot accept vector arguments, so push rejects non-function targets.
static inline void push_packed(Process* p,
                               unsigned fn,
                               unsigned dest,
                               const Word* args,
                               unsigned n) {
  CHECK(n <= MAX_ARGS);
  push(p, fn, dest, 0, 0);
  for (unsigned i = 0; i < n; ++i)
    p->frames[p->depth - 1].r[i] = args[i];
}

static void finish(Process* p, Word value) {
  CHECK(p->depth);
  unsigned dest = p->frames[--p->depth].result;
  if (!p->depth)
    p->result = value;
  else if (dest != REG_COUNT)
    p->frames[p->depth - 1].r[dest] = value;
}

static void set_args(Process* p, const uint64_t* args, unsigned n) {
  CHECK(n <= MAX_ARGS);
  for (unsigned i = 0; i < MAX_ARGS; ++i)
    p->args[i] = i < n ? args[i] : 0;
}

static void exit_handler(Process* p) {
  if (!p->state)
    return;
  uint32_t fn = ((uint32_t*)(uintptr_t)p->state)[EXIT];
  if (fn != false_symbol)
    push(p, fn, REG_COUNT, 0, 0);
}

// State entry replaces the continuation. Stack the handlers in reverse execution order.
static void enter(Process* p) {
  uint32_t state = p->pending;
  uint32_t* fields = (uint32_t*)(uintptr_t)state;
  p->pending = 0;
  p->depth = 0;
  ++transitions;
  push(p, fields[CODE], 0, p->args, MAX_ARGS);
  if (fields[ENTER] != false_symbol)
    push(p, fields[ENTER], REG_COUNT, p->args, MAX_ARGS);
  exit_handler(p);
  p->state = state;
}

static void invoke(Process* p,
                   Frame* f,
                   unsigned fn,
                   unsigned dest,
                   const uint64_t* a,
                   unsigned n) {
  consume();
  uint64_t result = 0;
  switch (fn) {
    case FORMAT:
      CHECK(n >= 2 && a[0] && a[1]);
      goal_format((const char*)(uintptr_t)a[1], a + 2, n - 2);
      break;
    case GET_PROCESS: {
      CHECK(n == 3 && allocated < MAX_PROCESSES && a[0] == ADDRESS(dead_pool.fields));
      Process* child = &pool[allocated++];
      child->process.type = ADDRESS(methods);
      child->thread[STACK_SIZE] = a[2];
      child->thread[SUSPEND_HOOK] = SUSPEND;
      child->process.fields[MAIN_THREAD] = ADDRESS(child->thread);
      child->process.fields[TOP_THREAD] = ADDRESS(child->thread);
      child->pp = ADDRESS(child->process.fields);
      result = child->pp;
      break;
    }
    case ACTIVATE: {
      CHECK(n == 4);
      Process* child = lookup(a[0]);
      CHECK(a[1] == ADDRESS(active_pool.fields) && !child->active);
      child->process.fields[NAME] = a[2];
      child->process.fields[CHILD] = false_symbol;
      child->process.fields[SELF] = child->pp;
      child->process.fields[BROTHER] = active_pool.fields[CHILD];
      active_pool.fields[CHILD] = ADDRESS(&child->process.fields[SELF]);
      child->thread[STACK_TOP] = a[3];
      child->active = 1;
      result = a[0];
      break;
    }
    case SET_TO_RUN: {
      CHECK(n >= 2);
      Process* child = lookup(a[0]);
      CHECK(child->active && child != p);
      child->depth = 0;
      push(child, a[1], 0, a + 2, n - 2);
      break;
    }
    case INITIALIZE: {
      CHECK(n >= 2);
      Process* child = lookup(a[0]);
      CHECK(child->active && child != p && !child->depth);
      child->initializing = 1;
      push(child, a[1], 0, a + 2, n - 2);
      drive(child);
      CHECK(!child->yielded);
      child->initializing = 0;
      result = child->result;
      break;
    }
    case DEACTIVATE:
      CHECK(n == 1 && lookup(a[0]) == p);
      if (p->initializing)
        ++unwinds;
      p->depth = 0;
      p->result = false_symbol;
      exit_handler(p);
      p->state = 0;
      return;
    case SUSPEND:
      CHECK(p->active && !p->initializing);
      ++suspensions;
      p->yielded = 1;
      p->pp = ADDRESS(p->process.fields);
      break;
    case NAME_EQUAL:
      // The probe only uses interned symbol names. String names require gstring.
      CHECK(n == 2);
      ++name_checks;
      result = a[0] == a[1] ? true_symbol : false_symbol;
      break;
    case ENTER_STATE: {
      Process* target = lookup(p->pp);
      CHECK(target->active);
      target->pending = target->process.fields[NEXT_STATE];
      CHECK(target->pending && target->pending != false_symbol);
      set_args(target, a, n);
      if (target != p)
        break;  // transition at the target's next update
      if (p->initializing) {
        ++unwinds;
        p->depth = 0;
      } else {
        enter(p);
      }
      return;
    }
    default:
      push(p, fn, dest, a, n);
      return;
  }
  f->r[dest] = result;
}

static void drive(Process* p) {
  p->yielded = 0;
  if (p->pending)
    enter(p);
  while (p->depth && !p->yielded) {
    Frame* f = &p->frames[p->depth - 1];
    functions[f->function - FIRST_FUNCTION](p, f);
  }
  if (p->active && !p->depth && !p->pending) {
    uint32_t* link = &active_pool.fields[CHILD];
    while (*link != ADDRESS(&p->process.fields[SELF])) {
      CHECK(*link != false_symbol);
      consume();
      uint32_t ref = *(uint32_t*)(uintptr_t)*link;
      link = &lookup(ref)->process.fields[BROTHER];
    }
    *link = p->process.fields[BROTHER];
    p->active = 0;
  }
}

// Each instance runs one case. Later processes run first, matching the active list.
EXPORT(step) unsigned step(void) {
  CHECK(started);
  budget = 100000;
  unsigned active = 0;
  for (unsigned i = allocated; i-- > 1;) {
    if (pool[i].active)
      drive(&pool[i]);
  }
  for (unsigned i = 1; i < allocated; ++i)
    active += pool[i].active;
  CHECK((active == 0) == (active_pool.fields[CHILD] == false_symbol));
  return active;
}

EXPORT(output) const char* get_output(void) {
  return output;
}
EXPORT(length) unsigned get_length(void) {
  return output_len;
}
EXPORT(max_depth) unsigned get_depth(void) {
  return high_water;
}
EXPORT(suspensions) unsigned get_yields(void) {
  return suspensions;
}
EXPORT(unwinds) unsigned get_unwinds(void) {
  return unwinds;
}
EXPORT(transitions) unsigned get_transitions(void) {
  return transitions;
}
EXPORT(name_checks) unsigned get_name_checks(void) {
  return name_checks;
}
