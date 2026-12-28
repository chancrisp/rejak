#pragma once
// Local, single-instance Jak 1 startup probe. Only byte-identical copies of
// compiler outputs can reach the Wasm function table. Native bytes are data.
#include "kernel_heap.h"
#include "linker.h"
static const char* goal_name(uint32_t address);
#define GOAL_FORMAT_NAME goal_name
#define GOAL_OBJECT_BOOT
#include "runtime.h"

enum {
  NEW_TYPE = 100,
  METHOD_SET,
  OBJECT_NEW,
  BASIC_NEW,
  STRUCTURE_NEW,
  MALLOC,
  PC_PROF,
  NOTHING,
  CPAD_OPEN,
  FS_OPEN,
  FS_CLOSE,
  FS_LENGTH,
  FS_SEEK,
  FS_READ,
  STANDARD_METHODS = 9,
  MAX_METHODS = 64  // pc-settings alone declares 51 slots.
};
enum { OBJECT_MISMATCH = 100, NO_BINDING, ENGINE_ORDER };

typedef struct {
  uint32_t symbol, parent;
  uint16_t size, padded, heap_base, count;
  uint32_t methods[MAX_METHODS];
} GoalType;
_Static_assert(__builtin_offsetof(GoalType, methods) == 16, "Jak 1 type layout");

typedef struct {
  unsigned unit, segment, offset, function;
} Binding;
static const Binding bindings[BINDING_COUNT];

typedef struct {
  const char* name;
  const uint8_t* expected;
  unsigned size;
  uint8_t* arena;
  unsigned capacity;
} Unit;
static const Unit units[UNIT_COUNT];

static uint8_t archive[131072];
#if ENGINE_CAPACITY
static uint8_t engine_input[ENGINE_CAPACITY];
#endif
static unsigned engine_loaded;
static GoalObject objects[UNIT_COUNT];
// Jak 1 symbols point to their value, with a type tag one word earlier.
// GOAL's symbol->string reads the same slot in a parallel table 128 KiB later.
typedef struct {
  uint32_t type, value;
} Symbol;
static _Alignas(8) struct {
  Symbol cells[131072 / sizeof(Symbol)];
  Symbol strings[SYMBOL_COUNT];
} symbols;
_Static_assert(sizeof(symbols.cells) >= SYMBOL_COUNT * sizeof(Symbol), "symbol table overflow");
#define VALUE(id) symbols.cells[id].value
#define SYMBOL(id) ADDRESS(&VALUE(id))
typedef struct {
  uint32_t tag;
  GoalType body;
  uint32_t padding[3];
} TypeSlot;
_Static_assert(sizeof(TypeSlot) % 16 == 0, "GOAL type alignment");
static _Alignas(16) TypeSlot type_slots[SYMBOL_COUNT];
#define TYPE(id) type_slots[id].body
static unsigned ready, state_count, linking_unit;
static _Alignas(8) uint32_t empty_fields[2];
static uint32_t empty_pair;
static uint32_t entry[2], file[4], states[2];
static unsigned visits, profile_events[3];
static uint32_t last_profile[3];

EXPORT(archive_ptr) uint8_t* archive_ptr(void) {
  return archive;
}
EXPORT(s7) uint32_t s7(void) {
  return SYMBOL(SYM__F);
}
EXPORT(segment) uint32_t segment(unsigned i) {
  return i < 3 ? ADDRESS(objects[UNIT_DGO_H].segment[i]) : 0;
}
EXPORT(segment_size) uint32_t segment_size(unsigned i) {
  return i < 3 ? objects[UNIT_DGO_H].size[i] : 0;
}
EXPORT(patches) uint32_t patches(unsigned kind) {
  return kind < 6 ? objects[UNIT_DGO_H].patches[kind] : 0;
}
EXPORT(unit_patches) uint32_t unit_patches(unsigned unit, unsigned kind) {
  return unit < UNIT_COUNT && kind < 6 ? objects[unit].patches[kind] : 0;
}

static unsigned symbol_id(const char* name) {
  for (unsigned i = 0; i < SYMBOL_COUNT; i++) {
    unsigned j = 0;
    while (names[i][j] && names[i][j] == name[j])
      j++;
    if (!names[i][j] && !name[j])
      return i;
  }
  return SYMBOL_COUNT;
}

#if ENGINE_CAPACITY
static _Alignas(16) struct {
  uint32_t tag, length;
  char data[256];
} asset_name;
#endif

static const char* goal_name(uint32_t address) {
#if ENGINE_CAPACITY
  if (address == ADDRESS(&asset_name.length))
    return asset_name.data;
#endif
  for (unsigned i = 0; i < SYMBOL_COUNT; i++) {
    if (address == SYMBOL(i) || address == ADDRESS(&TYPE(i)))
      return names[i];
  }
  __builtin_trap();
}

static uint32_t resolve_name(unsigned id, unsigned kind, unsigned unit) {
  if (id >= SYMBOL_COUNT)
    return 0;
  unsigned permission = allowed[unit][id];
  if (kind == GOAL_LINK_TYPE)
    return (permission >> 1) ? ADDRESS(&TYPE(id)) : 0;
  if (kind != GOAL_LINK_SYMBOL || !(permission & 1))
    return 0;
  return id == SYM__EMPTY_ ? empty_pair : SYMBOL(id);
}

EXPORT(lookup) uint32_t lookup_name(uint32_t ptr, unsigned kind) {
  uint32_t offset = ptr - ADDRESS(archive);
  if (offset >= sizeof(archive) || !goal_link_name(archive + offset, sizeof(archive) - offset))
    return 0;
  unsigned id = symbol_id((const char*)archive + offset);
  if (!ready)
    return resolve_name(id, kind, UNIT_DGO_H);
  // Host lookups can only discover names from already loaded units.
  for (unsigned i = 0; i < KERNEL_COUNT + engine_loaded; ++i) {
    uint32_t address = resolve_name(id, kind, i);
    if (address)
      return address;
  }
  return 0;
}

static uint32_t resolve(const char* name, unsigned kind, unsigned methods) {
  unsigned id = symbol_id(name);
  if (id >= SYMBOL_COUNT || (kind == GOAL_LINK_TYPE && methods != (allowed[linking_unit][id] >> 1)))
    return 0;
  return resolve_name(id, kind, linking_unit);
}

// The generated IR reads the patched displacement, not a second copy of the
// symbol, string or function value from the compiler.
static uint32_t* linked_symbol(const uint8_t* data, unsigned site) {
  uint32_t offset = goal_link_read(data + site);
  CHECK(offset < SYMBOL_COUNT * sizeof(Symbol) && offset % sizeof(Symbol) == 0);
  return &VALUE(offset / sizeof(Symbol));
}
static uint32_t linked_address(const uint8_t* data, unsigned base, unsigned site) {
  return ADDRESS(data + base) + goal_link_read(data + site);
}

static const Binding* find_binding(uint32_t address) {
  for (unsigned i = 0; i < BINDING_COUNT; i++) {
    const Binding* b = &bindings[i];
    const GoalObject* obj = &objects[b->unit];
    if (b->offset < 4 || b->offset >= obj->size[b->segment] || !obj->segment[b->segment])
      continue;
    const uint8_t* code = obj->segment[b->segment] + b->offset;
    if (ADDRESS(code) == address && goal_link_read(code - 4) == ADDRESS(&TYPE(SYM_FUNCTION)))
      return b;
  }
  return 0;
}

static uint32_t function_id(uint32_t address) {
  const Binding* b = find_binding(address);
  return b ? b->function : 0;  // A known address need not have executable Wasm.
}

static GoalType* define_type(unsigned id, uint32_t parent, uint64_t flags) {
  GoalType* type = &TYPE(id);
  type_slots[id].tag = ADDRESS(&TYPE(SYM_TYPE));
  VALUE(id) = ADDRESS(type);
  type->symbol = SYMBOL(id);
  type->parent = parent;
  type->size = flags;
  type->padded = (type->size + 15u) & ~15u;
  type->heap_base = flags >> 16;
  type->count = flags >> 32;
  CHECK(type->count >= STANDARD_METHODS && type->count <= MAX_METHODS);
  GoalType* base = (GoalType*)(uintptr_t)parent;
  for (unsigned i = 0; i < type->count; i++)
    type->methods[i] = base && i < base->count ? base->methods[i] : 0;
  return type;
}

// During KERNEL.CGO loading, kscheme's method-set! also updates descendants
// which still inherit the old method. Keep explicit overrides intact.
static void install_method(GoalType* type, unsigned index, uint32_t method) {
  CHECK(type && index < type->count && find_binding(method));
  uint32_t old = type->methods[index];
  type->methods[index] = method;
  if (!VALUE(SYM_GLOBAL_ENABLE_METHOD_SET))
    return;
  for (unsigned i = 0; i < SYMBOL_COUNT; ++i) {
    GoalType* sub = &TYPE(i);
    if (VALUE(i) != ADDRESS(sub) || index >= sub->count || sub->methods[index] != old)
      continue;
    for (GoalType* base = (GoalType*)(uintptr_t)sub->parent; base;
         base = (GoalType*)(uintptr_t)base->parent) {
      if (base == type) {
        sub->methods[index] = method;
        break;
      }
    }
  }
}

// Byte offsets from a tagged basic pointer (gkernel-h.gc). Keep these
// separate from the small scheduler fixture's word indices in runtime.h.
enum {
  CTX_CURRENT = 20,
  PROC_CHILD = 16,
  PROC_STATUS = 32,
  PROC_MAIN = 40,
  PROC_TOP = 44,
  PROC_HEAP_TOP = 80,
  PROC_HEAP_CUR = 84,
  THREAD_OWNER = 4,
  THREAD_PC = 20,
  THREAD_SP = 24,
  THREAD_TOP = 28,
  THREAD_CAPACITY = 32,
  THREAD_RREG = 36,
  SLOT_ACTIVATE = 9,
  SLOT_DEACTIVATE = 10,
  SLOT_GET_PROCESS = 14
};

// Portable boundary for the assembly in gkernel.gc. Each main thread owns
// stable Wasm frames while suspended. The thread PC identifies the saved
// continuation in linear memory, never a native return address.
static uint32_t threads[MAX_PROCESSES];

static Process* process_for_thread(uint32_t thread) {
  unsigned free_slot = 0;
  for (unsigned i = 1; i < MAX_PROCESSES; ++i) {
    if (threads[i] == thread)
      return &pool[i];
    if (!threads[i] && !free_slot)
      free_slot = i;
  }
  CHECK(free_slot);
  threads[free_slot] = thread;
  return &pool[free_slot];
}

static void release_process(Process* p) {
  CHECK(p != pool);
  threads[p - pool] = 0;
  p->pp = p->depth = p->yielded = 0;
}

static uint32_t continuation(Process* p) {
  CHECK(p->depth && p->frames[p->depth - 1].pc);
  return ADDRESS(&p->frames[p->depth - 1].pc);
}

static void suspend_thread(Process* p, Frame* f) {
  // GOAL's suspend macro sets pp to the top thread before calling its hook.
  uint32_t thread = p->pp;
  CHECK(p != pool && thread == threads[p - pool] && f->r[0] == 0);
  uint32_t proc = load(thread + THREAD_OWNER, 4, 0);
  CHECK(proc == load(VALUE(SYM_GLOBAL_KERNEL_CONTEXT) + CTX_CURRENT, 4, 0));
  finish(p, 0);                    // the caller already recorded its successor before the call
  uint32_t used = p->depth * 16u;  // same logical stack as the compiler's rsp alias
  CHECK(used <= load(thread + THREAD_CAPACITY, 4, 0));
  store(thread + THREAD_PC, 4, continuation(p));
  store(thread + THREAD_SP, 4, p->thread[STACK_TOP] - used);
  store(proc + PROC_STATUS, 4, SYMBOL(SYM_SUSPENDED));
  p->pp = 0;
  p->yielded = 1;
  ++suspensions;
}

static void resume_thread(Process* kernel, Frame* f) {
  uint32_t thread = f->r[0];
  CHECK(kernel == pool && thread >= 4 && load(thread - 4, 4, 0) == VALUE(SYM_CPU_THREAD));
  uint32_t proc = load(thread + THREAD_OWNER, 4, 0);
  CHECK(proc && proc == load(VALUE(SYM_GLOBAL_KERNEL_CONTEXT) + CTX_CURRENT, 4, 0));
  CHECK(load(proc + PROC_MAIN, 4, 0) == thread);
  Process* p = process_for_thread(thread);
  uint32_t pc = load(thread + THREAD_PC, 4, 0);
  uint32_t top = load(thread + THREAD_TOP, 4, 0);
  if (pc == VALUE(SYM_SET_TO_RUN_BOOTSTRAP)) {
    // set-to-run saves the entry and its six arguments in rreg[0..6].
    CHECK(load(thread + THREAD_SP, 4, 0) == top);
    uint64_t target = load(thread + THREAD_RREG, 8, 0);
    CHECK(target <= UINT32_MAX);
    unsigned fn = function_id(target);
    CHECK(fn);
    uint64_t args[6];
    for (unsigned i = 0; i < 6; ++i)
      args[i] = load(thread + THREAD_RREG + 8 + 8 * i, 8, 0);
    p->depth = 0;
    p->thread[STACK_TOP] = top;
    push(p, fn, 0, args, 6);
  } else {
    CHECK(p->yielded && pc == continuation(p) && p->thread[STACK_TOP] == top);
    CHECK(load(thread + THREAD_SP, 4, 0) == top - p->depth * 16u);
  }
  p->pp = proc;
  store(proc + PROC_TOP, 4, thread);
  store(proc + PROC_STATUS, 4, SYMBOL(SYM_RUNNING));
  drive(p);
  if (!p->yielded) {
    if (load(proc + PROC_STATUS, 4, 0) != SYMBOL(SYM_DEAD)) {
      // return-from-thread-dead calls the actual GOAL deactivate method.
      CHECK(load(proc - 4, 4, 0) == VALUE(SYM_PROCESS));
      uint64_t arg = proc;
      push(p, function_id(TYPE(SYM_PROCESS).methods[SLOT_DEACTIVATE]), 0, &arg, 1);
      drive(p);
    }
    CHECK(!p->depth && load(proc + PROC_STATUS, 4, 0) == SYMBOL(SYM_DEAD));
    release_process(p);
  }
  finish(kernel, 0);
}

static void return_to_kernel(Process* p, uint32_t target) {
  CHECK(p != pool && target && target == VALUE(SYM_RETURN_FROM_THREAD));
  CHECK(p->pp && load(p->pp + PROC_STATUS, 4, 0) == SYMBOL(SYM_DEAD));
  p->depth = 0;
}

#if ENGINE_CAPACITY
#include "file_runtime.h"
#endif

// Restricted kscheme.cpp services for the selected initializers and their methods.
static void object_invoke(Process* p,
                          Frame* f,
                          unsigned fn,
                          unsigned dest,
                          uint64_t* a,
                          unsigned n) {
  if (fn == FORMAT) {
    CHECK(n >= 2 && a[1] >= 4 && load(a[1] - 4, 4, 0) == ADDRESS(&TYPE(SYM_STRING)));
    // Native destination 0 prints to the console. Capture that diagnostic
    // in the same bounded output trace as destination #t.
    if (!a[0])
      a[0] = true_symbol;
    a[1] += 4;  // skip GOAL string length
    invoke(p, f, FORMAT, dest, a, n);
    return;
  }
  consume();
  if (fn == PC_PROF) {
    CHECK(n == 2 && a[1] < 3 && a[0] >= 4 && load(a[0] - 4, 4, 0) == VALUE(SYM_STRING));
    ++profile_events[a[1]];
    last_profile[a[1]] = a[0];
    f->r[dest] = 0;
    return;
  }
#if ENGINE_CAPACITY
  if (fn >= FS_OPEN && fn <= FS_READ) {
    f->r[dest] = (uint64_t)file_service(fn, a, n);
    return;
  }
  if (fn == CPAD_OPEN) {
    // CPadOpen (kernel/common/kmachine.cpp) and scePadPortOpen (sce/libpad.cpp).
    // This creates a port handle only. cpad-invalid! initializes the hardware
    // fields in GOAL. No connected device or button input is implied.
    enum { PAD_NUMBER = 32, PAD_FILE = 36, PAD_NEW = 76, PAD_STATE = 80 };
    CHECK(n == 2 && a[0] >= 4 && a[0] <= UINT32_MAX && a[1] < 4);
    uint32_t pad = a[0];
    CHECK(load(pad - 4, 4, 0) == VALUE(SYM_CPAD_INFO) && load(pad + PAD_NUMBER, 4, 0) == a[1]);
    if (!load(pad + PAD_FILE, 4, 0)) {
      store(pad + PAD_FILE, 4, a[1] + 1);
      store(pad + PAD_NEW, 4, 1);
      store(pad + PAD_STATE, 4, 0);
    }
    f->r[dest] = pad;
    return;
  }
#endif
  if (fn == MALLOC || fn == OBJECT_NEW || fn == BASIC_NEW || fn == STRUCTURE_NEW) {
    CHECK(n == (fn == OBJECT_NEW ? 3u : 2u));
    CHECK(a[0] == SYMBOL(SYM_GLOBAL) || a[0] == SYMBOL(SYM_DEBUG));
    unsigned debug = a[0] == SYMBOL(SYM_DEBUG);
    uint64_t size = a[n - 1];
    if (fn != MALLOC) {
      CHECK(a[1] >= ADDRESS(&TYPE(0)) && a[1] <= ADDRESS(&TYPE(SYMBOL_COUNT - 1)) &&
            (a[1] - ADDRESS(&TYPE(0))) % sizeof(TypeSlot) == 0);
      GoalType* type = (GoalType*)(uintptr_t)a[1];
      CHECK(type->count);
      if (fn != OBJECT_NEW)
        size = type->size;
    }
    CHECK(size <= UINT32_MAX);
    uint32_t addr = fn == MALLOC || fn == STRUCTURE_NEW ? kernel_alloc(debug, size)
                                                        : kernel_new(debug, a[1], size);
    CHECK(addr);
    f->r[dest] = addr;
    return;
  }
  if (fn == NEW_TYPE) {
    CHECK(n == 3);
    unsigned id = (a[0] - s7()) / sizeof(Symbol);
    CHECK(id < SYMBOL_COUNT && a[0] == SYMBOL(id));
    CHECK(!VALUE(id) || VALUE(id) == ADDRESS(&TYPE(id)));
    CHECK(a[1] >= ADDRESS(&TYPE(0)) && a[1] <= ADDRESS(&TYPE(SYMBOL_COUNT - 1)) &&
          (a[1] - ADDRESS(&TYPE(0))) % sizeof(TypeSlot) == 0);
    f->r[dest] = ADDRESS(define_type(id, a[1], a[2]));
  } else if (fn == METHOD_SET) {
    CHECK(n == 3);
    GoalType* type = (GoalType*)(uintptr_t)a[0];
    CHECK(a[1] < MAX_METHODS);
    install_method(type, a[1], a[2]);
    f->r[dest] = a[2];
  } else if (fn == NOTHING) {
    f->r[dest] = 0;
  } else {
    unsigned id = function_id(fn);
    CHECK(id);
    if (id == FIRST_FUNCTION + TREE_FUNCTION)
      ++visits;
    push(p, id, dest, a, n);
  }
}

static uint64_t call_linked(uint32_t address, const uint64_t* args, unsigned n) {
  unsigned fn = function_id(address);
  Process* root = &pool[0];
  CHECK(fn && !root->depth);
  budget = 100000;
  push(root, fn, 0, args, n);
  drive(root);
  CHECK(!root->depth && !root->yielded && root->result <= UINT64_MAX);
  return root->result;
}

static void reset_objects(void) {
  engine_loaded = ready = state_count = output_len = high_water = visits = 0;
  states[0] = states[1] = 0;
  kernel_heap_reset();
#if ENGINE_CAPACITY
  file_reset();
#endif
  pool[0].pp = pool[0].depth = pool[0].yielded = suspensions = 0;
  for (unsigned i = 1; i < MAX_PROCESSES; ++i)
    release_process(&pool[i]);
  empty_pair = ADDRESS(empty_fields) + 2;
  empty_fields[0] = empty_fields[1] = empty_pair;
  for (unsigned i = 0; i < 3; i++)
    profile_events[i] = last_profile[i] = 0;
  output[0] = 0;
  for (unsigned i = 0; i < SYMBOL_COUNT; i++) {
    VALUE(i) = symbols.cells[i].type = symbols.strings[i].value = 0;
    type_slots[i].tag = TYPE(i).count = 0;
  }
  for (unsigned i = 0; i < UNIT_COUNT; i++)
    goal_link_clear(&objects[i]);
}

static int link_unit(unsigned i, unsigned len) {
  if (len > sizeof(archive))
    return GOAL_LINK_BAD_ARGUMENT;
  const Unit* unit = &units[i];
  linking_unit = i;
  return goal_link(&objects[i], archive, len, unit->name, unit->arena, unit->capacity, s7(),
                   resolve);
}

EXPORT(link_object) int link_object(unsigned len) {
  reset_objects();
  return link_unit(UNIT_DGO_H, len);
}

static int matches(unsigned len, const char* name, const uint8_t* expected, unsigned size) {
  const uint8_t* payload = 0;
  uint32_t bytes = 0;
  if (goal_link_find(archive, len, name, &payload, &bytes) || bytes != size)
    return 0;
  for (unsigned i = 0; i < bytes; i++)
    if (payload[i] != expected[i])
      return 0;
  return 1;
}

static int initialize_objects(unsigned len) {
  reset_objects();
  for (unsigned i = 0; i < KERNEL_COUNT; i++) {
    int status = link_unit(i, len);
    if (status)
      return status;
    if (!matches(len, units[i].name, units[i].expected, units[i].size))
      return OBJECT_MISMATCH;
  }

  // Small bootstrap environment normally provided by the native kernel.
  const uint64_t flags = (uint64_t)STANDARD_METHODS << 32;
  false_symbol = s7();
  true_symbol = SYMBOL(SYM__T);
  VALUE(SYM__F) = false_symbol;
  VALUE(SYM__T) = true_symbol;
  VALUE(SYM_GLOBAL_LISTENER_FUNCTION) = false_symbol;
  VALUE(SYM_GLOBAL) = ADDRESS(&kernel_heaps[0]);
  VALUE(SYM_DEBUG) = ADDRESS(&kernel_heaps[1]);
  VALUE(SYM_MALLOC) = MALLOC;
  VALUE(SYM_PC_PROF) = PC_PROF;
#if ENGINE_CAPACITY
  VALUE(SYM_CPAD_OPEN) = CPAD_OPEN;
#endif
  VALUE(SYM_NOTHING) = NOTHING;
  VALUE(SYM_GLOBAL_DEBUG_SEGMENT) = true_symbol;
  // Fixed type sizes and method counts from Jak 1 kscheme.cpp. The GOAL
  // initializer for gkernel-h defines state and its parent protect-frame.
  define_type(SYM_OBJECT, 0, flags | 4)->methods[0] = OBJECT_NEW;
  define_type(SYM_STRUCTURE, VALUE(SYM_OBJECT), flags | 4)->methods[0] = STRUCTURE_NEW;
  define_type(SYM_BASIC, VALUE(SYM_STRUCTURE), flags | 4)->methods[0] = BASIC_NEW;
  define_type(SYM_TYPE, VALUE(SYM_BASIC), flags | 0x38)->methods[0] = NEW_TYPE;
  define_type(SYM_FUNCTION, VALUE(SYM_BASIC), flags | 4);
  define_type(SYM_STRING, VALUE(SYM_BASIC), flags | 8);
  define_type(SYM_SYMBOL, VALUE(SYM_BASIC), flags | 8);
#if ENGINE_CAPACITY
  define_type(SYM_FILE_STREAM, VALUE(SYM_BASIC), flags | 20);
  file_bind();
#endif
  for (unsigned i = 0; i < SYMBOL_COUNT; ++i) {
    symbols.cells[i].type = VALUE(SYM_SYMBOL);
    unsigned length = 0;
    while (names[i][length])
      ++length;
    uint32_t str = kernel_new(0, VALUE(SYM_STRING), 8 + length + 1);
    CHECK(str);
    store(str, 4, length);
    for (unsigned j = 0; j < length; ++j)
      store(str + 4 + j, 1, names[i][j]);
    symbols.strings[i].value = str;
  }
  define_type(SYM_NUMBER, VALUE(SYM_OBJECT), flags | 8);
  define_type(SYM_FLOAT, VALUE(SYM_NUMBER), flags | 4);
  define_type(SYM_INTEGER, VALUE(SYM_NUMBER), flags | 8);
  define_type(SYM_BINTEGER, VALUE(SYM_INTEGER), flags | 8);
  define_type(SYM_SINTEGER, VALUE(SYM_INTEGER), flags | 8);
  define_type(SYM_UINTGER, VALUE(SYM_INTEGER), flags | 8);
  static const unsigned signed_types[] = {SYM_INT8, SYM_INT16, SYM_INT32, SYM_INT64, SYM_INT128};
  static const unsigned unsigned_types[] = {SYM_UINT8, SYM_UINT16, SYM_UINT32, SYM_UINT64,
                                            SYM_UINT128};
  for (unsigned i = 0; i < 5; ++i) {
    define_type(signed_types[i], VALUE(SYM_SINTEGER), flags | (1u << i));
    define_type(unsigned_types[i], VALUE(SYM_UINTGER), flags | (1u << i));
  }
  define_type(SYM_ARRAY, VALUE(SYM_BASIC), flags | 16);
  define_type(SYM_PAIR, VALUE(SYM_OBJECT), flags | 8);
  define_type(SYM_PROCESS_TREE, VALUE(SYM_BASIC), (14ULL << 32) | 0x20);
  define_type(SYM_PROCESS, VALUE(SYM_PROCESS_TREE), (14ULL << 32) | 0x70);
  define_type(SYM_THREAD, VALUE(SYM_BASIC), (12ULL << 32) | 0x28);
  define_type(SYM_STACK_FRAME, VALUE(SYM_BASIC), flags | 12);
  VALUE(SYM_METHOD_SET_) = METHOD_SET;
  VALUE(SYM__FORMAT) = FORMAT;  // gcommon binds format to _format
  VALUE(SYM_GLOBAL_ENABLE_METHOD_SET) = 1;
  for (unsigned unit = 0; unit < KERNEL_COUNT; unit++) {
    uint32_t init = ADDRESS(objects[unit].segment[GOAL_TOP_LEVEL] + 4);
    if (!function_id(init))
      return NO_BINDING;
    call_linked(init, 0, 0);
  }
  VALUE(SYM_GLOBAL_ENABLE_METHOD_SET) = 0;
  ready = 1;
  return 0;
}

EXPORT(boot) int boot(unsigned len) {
  int status = initialize_objects(len);
  if (status)
    reset_objects();
  return status;
}

#if ENGINE_CAPACITY
EXPORT(engine_ptr) uint8_t* engine_ptr(void) {
  return engine_input;
}
EXPORT(engine_capacity) unsigned engine_capacity(void) {
  return sizeof(engine_input);
}
EXPORT(engine_limit) unsigned engine_limit(void) {
  return UNIT_COUNT - KERNEL_COUNT;
}
EXPORT(engine_count) unsigned engine_count(void) {
  return engine_loaded;
}

// The host streams only the next raw object. A validation error leaves the
// previous prefix intact. A trap during execution requires a full reboot.
EXPORT(engine_load) int engine_load(unsigned index, unsigned len) {
  if (!ready || index != engine_loaded || index >= engine_limit())
    return ENGINE_ORDER;
  unsigned id = KERNEL_COUNT + index;
  const Unit* unit = &units[id];
  if (len > sizeof(engine_input) || len != unit->size)
    return OBJECT_MISMATCH;
  for (unsigned i = 0; i < len; ++i)
    if (engine_input[i] != unit->expected[i])
      return OBJECT_MISMATCH;

  GoalObject* obj = &objects[id];
  goal_link_clear(obj);
  linking_unit = id;
  int status =
      goal_link_payload(obj, engine_input, len, unit->arena, unit->capacity, s7(), resolve);
  if (!status &&
      (obj->size[GOAL_TOP_LEVEL] <= 4 || !function_id(ADDRESS(obj->segment[GOAL_TOP_LEVEL] + 4))))
    status = NO_BINDING;
  if (status) {
    goal_link_clear(obj);
    return status;
  }
  ready = 0;
  ++VALUE(SYM_GLOBAL_ENABLE_METHOD_SET);
  call_linked(ADDRESS(obj->segment[GOAL_TOP_LEVEL] + 4), 0, 0);
  --VALUE(SYM_GLOBAL_ENABLE_METHOD_SET);
  ++engine_loaded;
  ready = 1;
  return 0;
}

// Only expose fixed signatures. Calls use the functions installed by math.gc.
EXPORT(engine_lerp) float engine_lerp(float start, float end, float amount) {
  CHECK(ready && engine_loaded + KERNEL_COUNT > UNIT_MATH);
  uint64_t args[] = {as_bits(start), as_bits(end), as_bits(amount)};
  return as_float(call_linked(VALUE(SYM_LERP), args, 3));
}
EXPORT(engine_seek) int32_t engine_seek(int32_t x, int32_t target, int32_t step) {
  CHECK(ready && engine_loaded + KERNEL_COUNT > UNIT_MATH);
  uint64_t args[] = {(uint64_t)x, (uint64_t)target, (uint64_t)step};
  return (int32_t)call_linked(VALUE(SYM_SEEKL), args, 3);
}
EXPORT(engine_next) uint32_t engine_next(void) {
  CHECK(ready && engine_loaded + KERNEL_COUNT > UNIT_MATH);
  uint64_t generator = VALUE(SYM_GLOBAL_RANDOM_GENERATOR);
  return call_linked(VALUE(SYM_RAND_UINT31_GEN), &generator, 1);
}

// Exercise the installed GOAL method's update routine on the existing camera.
// The initial FOV correction is zero until the later camera system supplies it.
EXPORT(camera_update) uint32_t camera_update(unsigned wide) {
  if (!ready || KERNEL_COUNT + engine_loaded <= UNIT_MATH_CAMERA || wide > 1)
    return 0;
  uint32_t camera = VALUE(SYM_GLOBAL_MATH_CAMERA);
  CHECK(camera && load(camera - 4, 4, 0) == VALUE(SYM_MATH_CAMERA));
  uint64_t args[] = {camera, SYMBOL(SYM_NTSC),
                     wide ? SYMBOL(SYM_ASPECT16X9) : SYMBOL(SYM_ASPECT4X3)};
  ready = 0;
  uint32_t result = call_linked(VALUE(SYM_UPDATE_MATH_CAMERA), args, 3);
  CHECK(result == camera);
  ready = 1;
  return result;
}

#endif

EXPORT(dispatch) int dispatch(void) {
  if (!ready)
    return NO_BINDING;
  ready = 0;  // A trap requires a clean reboot before any more calls.
  visits = 0;
  call_linked(VALUE(SYM_KERNEL_DISPATCHER), 0, 0);
  ready = 1;
  return 0;
}
EXPORT(visited) unsigned visited(void) {
  return visits;
}
EXPORT(events) unsigned events(unsigned kind) {
  return kind < 3 ? profile_events[kind] : 0;
}
EXPORT(last_event) unsigned last_event(unsigned kind) {
  return kind < 3 ? last_profile[kind] : 0;
}
EXPORT(heap_used) unsigned heap_used(unsigned debug) {
  return kernel_heap_used(debug);
}

// Only the verifier's two bounded entry points can be queued by the host.
static uint32_t queue_process(uint32_t function, uint32_t value) {
  if (!ready)
    return 0;
  uint32_t dead = VALUE(SYM_GLOBAL_4K_DEAD_POOL);
  if (load(dead + PROC_CHILD, 4, 0) == false_symbol)
    return 0;  // Do not enter the native debug-pool exhaustion break.
  ready = 0;
  uint64_t get[] = {dead, VALUE(SYM_PROCESS), 4096};
  uint32_t proc = call_linked(TYPE(SYM_DEAD_POOL).methods[SLOT_GET_PROCESS], get, 3);
  CHECK(proc && proc != false_symbol);
  uint64_t activate[] = {proc, VALUE(SYM_GLOBAL_DEFAULT_POOL), SYMBOL(SYM_CODE),
                         VALUE(SYM_GLOBAL_DRAM_STACK) + 32768};
  call_linked(TYPE(SYM_PROCESS).methods[SLOT_ACTIVATE], activate, 4);
  uint32_t scratch = load(proc + PROC_HEAP_CUR, 4, 0);
  CHECK(scratch && (uint64_t)scratch + 16 <= load(proc + PROC_HEAP_TOP, 4, 0));
  uint64_t run[] = {load(proc + PROC_MAIN, 4, 0), function, scratch, 4, value, 0, 0, 0};
  call_linked(VALUE(SYM_SET_TO_RUN), run, 8);
  ready = 1;
  return proc;
}

EXPORT(queue_work) uint32_t queue_work(uint32_t value) {
  return queue_process(VALUE(SYM_MEM_SET32_), value);
}

EXPORT(queue_loop) uint32_t queue_loop(void) {
  return queue_process(VALUE(SYM_LOOPING_CODE), 0);
}

// Stop a suspended verifier process through GOAL, then release its frames.
EXPORT(stop_loop) int stop_loop(uint32_t proc) {
  if (!ready)
    return NO_BINDING;
  for (unsigned i = 1; i < MAX_PROCESSES; ++i) {
    if (!threads[i] || !pool[i].yielded || load(threads[i] + THREAD_OWNER, 4, 0) != proc)
      continue;
    ready = 0;
    uint64_t arg = proc;
    call_linked(TYPE(SYM_PROCESS).methods[SLOT_DEACTIVATE], &arg, 1);
    CHECK(load(proc + PROC_STATUS, 4, 0) == SYMBOL(SYM_DEAD));
    release_process(&pool[i]);
    ready = 1;
    return 0;
  }
  return NO_BINDING;
}

// Only expose calls to the specific signatures exercised by the verifier.
EXPORT(identity) uint64_t identity(uint64_t value) {
  CHECK(ready);
  return call_linked(VALUE(SYM_IDENTITY), &value, 1);
}
EXPORT(ash) uint64_t ash(uint64_t value, uint64_t shift) {
  CHECK(ready);
  uint64_t args[] = {value, shift};
  return call_linked(VALUE(SYM_ASH), args, 2);
}
EXPORT(inspect) uint32_t inspect(unsigned which, uint32_t a, uint32_t b, uint32_t c) {
  if (!ready || which > 1)
    return 0;
  unsigned id = which ? SYM_DGO_FILE : SYM_DGO_ENTRY;
  if (which)
    file[0] = VALUE(id);
  uint32_t* fields = which ? file + 1 : entry;
  fields[0] = a;
  fields[1] = b;
  if (which)
    fields[2] = c;
  uint64_t arg = ADDRESS(fields);
  return call_linked(TYPE(id).methods[3], &arg, 1);
}

EXPORT(new_state) uint32_t new_state(void) {
  if (!ready || state_count >= 2)
    return 0;
  uint64_t args[] = {SYMBOL(SYM_GLOBAL),
                     VALUE(SYM_STATE),
                     SYMBOL(state_count ? SYM_DGO_FILE : SYM_DGO_ENTRY),
                     VALUE(SYM_LOOPING_CODE),
                     VALUE(SYM_INHERIT_STATE),
                     VALUE(SYM_ENTER_STATE),
                     false_symbol,
                     VALUE(SYM_SEND_EVENT_FUNCTION)};
  uint32_t state = call_linked(TYPE(SYM_STATE).methods[0], args, 8);
  states[state_count++] = state;
  return state;
}

EXPORT(inherit) uint32_t inherit(void) {
  if (!ready || state_count != 2)
    return 0;
  uint64_t args[] = {states[1], states[0]};
  return call_linked(VALUE(SYM_INHERIT_STATE), args, 2);
}

EXPORT(print_state) uint32_t print_state(void) {
  if (!ready || state_count != 2)
    return 0;
  uint64_t arg = states[1];
  return call_linked(TYPE(SYM_STATE).methods[2], &arg, 1);
}

EXPORT(callable) int callable(uint32_t address) {
  return ready && function_id(address) != 0;
}
