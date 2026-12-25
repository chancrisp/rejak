// Test-only relocation driver. Give external symbols and types distinct slots
// without implying that the objects or their dependencies can be executed.
#include "linker.h"

#define EXPORT(name) __attribute__((export_name(#name)))
static _Alignas(16) uint8_t input[131072], storage[32768];
static const char* interned[1024];
static unsigned kinds[1024], used;
static GoalObject object;

EXPORT(input) uint8_t* get_input(void) {
  return input;
}
EXPORT(result) GoalObject* get_result(void) {
  return &object;
}
EXPORT(base) uint32_t get_base(void) {
  return (uintptr_t)interned;
}

static uint32_t intern(const char* name, unsigned kind, unsigned methods) {
  (void)methods;
  for (unsigned i = 0; i < used; i++) {
    if (kinds[i] != kind)
      continue;
    unsigned j = 0;
    while (name[j] && name[j] == interned[i][j])
      j++;
    if (name[j] == interned[i][j])
      return (uintptr_t)&interned[i];
  }
  if (used >= sizeof(interned) / sizeof(interned[0]))
    return 0;
  interned[used] = name;
  kinds[used] = kind;
  return (uintptr_t)&interned[used++];
}

// The public C interface must reject an aliased result before zeroing it.
EXPORT(alias) int alias(unsigned len, unsigned use_input) {
  GoalObject* alias_out = (GoalObject*)(void*)(use_input ? input : storage);
  return goal_link(alias_out, input, len, "dgo-h", storage, sizeof(storage), get_base(), intern);
}

// Name points at the 60-byte field in the requested object's DGO header.
EXPORT(link) int link(unsigned len, unsigned name) {
  if (len > sizeof(input) || len < 60 || name > len - 60 || !goal_link_name(input + name, 60))
    return GOAL_LINK_BAD_ARGUMENT;
  used = 0;
  return goal_link(&object, input, len, (const char*)input + name, storage, sizeof(storage),
                   get_base(), intern);
}
