#pragma once
// Bounded wasm32 linker for OpenGOAL v3 objects stored in a DGO/CGO archive.
// Follows game/kernel/jak1/klink.cpp with the main, debug and top-level segments all loaded.
// It places and patches bytes only. The x86-64 instructions in a segment never run.
// Requires a little-endian 32-bit target. No libc, heap, globals or host imports.
#include <stdint.h>

_Static_assert(sizeof(void*) == 4, "linker.h patches 32-bit addresses");

enum {
  GOAL_LINK_OK = 0,
  GOAL_LINK_BAD_ARGUMENT,  // null, wrapping or overlapping buffers
  GOAL_LINK_BAD_ARCHIVE,   // DGO header, object count, length, padding or name
  GOAL_LINK_NOT_FOUND,     // no object has the requested name
  GOAL_LINK_DUPLICATE,     // more than one object has the requested name
  GOAL_LINK_BAD_OBJECT,    // unsupported object header or inconsistent segment tables
  GOAL_LINK_BAD_TABLE,     // truncated link table, bad name, count or trailing data
  GOAL_LINK_UNSUPPORTED,   // link tag outside the x86-64 v3 set, including ARM64 tags
  GOAL_LINK_BAD_OFFSET,    // overlapping patches or an out-of-segment address
  GOAL_LINK_NO_SPACE,      // segments do not fit in the arena
  GOAL_LINK_UNRESOLVED,    // resolver returned 0
};

enum {
  GOAL_LINK_SYMBOL = 1,
  GOAL_LINK_TYPE = 2,
  GOAL_LINK_DISTANCE_64 = 3,
  GOAL_LINK_DISTANCE_32 = 4,
  GOAL_LINK_POINTER = 5,
};

enum { GOAL_MAIN = 0, GOAL_DEBUG = 1, GOAL_TOP_LEVEL = 2 };

// Segments are indexed main, debug, top-level. An empty segment has a null address.
// patches[kind] counts patched sites by GOAL_LINK_* kind. patches[0] is unused.
typedef struct {
  uint8_t* segment[3];
  uint32_t size[3];
  uint32_t patches[6];
} GoalObject;

// Returns an absolute Wasm address, or 0 on failure. The name is NUL-terminated and
// points into the archive. methods is the link table's method count, or 0 for symbols.
typedef uint32_t (*GoalResolve)(const char* name, unsigned kind, unsigned methods);

static uint32_t goal_link_read(const uint8_t* p) {
  return p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 | (uint32_t)p[3] << 24;
}

static void goal_link_write(uint8_t* p, uint32_t value) {
  for (unsigned i = 0; i < 4; i++)
    p[i] = (uint8_t)(value >> (8 * i));
}

// Length of a nonempty printable name terminated within limit bytes, or 0 if malformed.
static uint32_t goal_link_name(const uint8_t* p, uint32_t limit) {
  uint32_t n = 0;
  while (n < limit && p[n] > ' ' && p[n] < 0x7f)
    n++;
  return n < limit && !p[n] ? n : 0;
}

// A zero-padded 60-byte name in an archive or object header.
static int goal_link_fixed_name(const uint8_t* p) {
  uint32_t n = goal_link_name(p, 60);
  if (!n)
    return 0;
  for (; n < 60; n++)
    if (p[n])
      return 0;
  return 1;
}

static int goal_link_find(const uint8_t* archive,
                          uint32_t len,
                          const char* name,
                          const uint8_t** object,
                          uint32_t* object_size) {
  if (len < 64 || !goal_link_fixed_name(archive + 4))
    return GOAL_LINK_BAD_ARCHIVE;
  uint32_t count = goal_link_read(archive), position = 64, matches = 0;
  // Each object consumes at least 64 bytes, so len bounds this loop for any count.
  for (uint32_t i = 0; i < count; i++) {
    if (len - position < 64)
      return GOAL_LINK_BAD_ARCHIVE;
    const uint8_t* header = archive + position;
    uint32_t size = goal_link_read(header);
    position += 64;
    if (!goal_link_fixed_name(header + 4) || size > len - position)
      return GOAL_LINK_BAD_ARCHIVE;
    uint32_t match = 0;
    while (match < 60 && header[4 + match] == (uint8_t)name[match] && name[match])
      match++;
    if (match < 60 && header[4 + match] == (uint8_t)name[match]) {
      *object = archive + position;
      *object_size = size;
      matches++;
    }
    position += size;
    while (position & 15)
      if (position >= len || archive[position++])
        return GOAL_LINK_BAD_ARCHIVE;
  }
  if (position != len)
    return GOAL_LINK_BAD_ARCHIVE;
  return !matches ? GOAL_LINK_NOT_FOUND : matches > 1 ? GOAL_LINK_DUPLICATE : GOAL_LINK_OK;
}

// Use the as-yet empty destination as a byte map during validation. Reject
// partial overlaps as well as repeated offsets, before resolving any names.
static int goal_link_claim(uint8_t* data, uint32_t size, uint32_t site, unsigned width) {
  if (size < width || site > size - width)
    return 0;
  if (!data)
    return 1;
  for (unsigned i = 0; i < width; i++) {
    if (data[site + i])
      return 0;
    data[site + i] = 1;
  }
  return 1;
}

// Validates one segment's table when resolve is null. Otherwise applies it.
static int goal_link_table(GoalObject* out,
                           unsigned segment,
                           const uint8_t* table,
                           uint32_t size,
                           uint32_t s7,
                           GoalResolve resolve) {
  uint8_t* data = out->segment[segment];
  uint8_t* marks = resolve ? 0 : data;
  uint32_t data_size = out->size[segment], at = 0;
  if (!data_size)
    return size == 1 && !table[0] ? GOAL_LINK_OK : GOAL_LINK_BAD_TABLE;
  if (!resolve)
    for (uint32_t i = 0; i < data_size; i++)
      data[i] = 0;
  while (at < size) {
    unsigned kind = table[at++];
    if (!kind)
      return at == size ? GOAL_LINK_OK : GOAL_LINK_BAD_TABLE;

    if (kind == GOAL_LINK_SYMBOL || kind == GOAL_LINK_TYPE) {
      // The native linker holds names in a 256-byte buffer, including the terminator.
      uint32_t left = size - at;
      const char* name = (const char*)table + at;
      uint32_t length = goal_link_name(table + at, left < 256 ? left : 256);
      if (!length)
        return GOAL_LINK_BAD_TABLE;
      at += length + 1;
      unsigned methods = 0;
      if (kind == GOAL_LINK_TYPE) {
        if (at == size)
          return GOAL_LINK_BAD_TABLE;
        methods = table[at++];
      }
      if (size - at < 4)
        return GOAL_LINK_BAD_TABLE;
      uint32_t count = goal_link_read(table + at);
      at += 4;
      if (count > (size - at) / 4)
        return GOAL_LINK_BAD_TABLE;
      uint32_t address = 0;
      if (resolve && !(address = resolve(name, kind, methods)))
        return GOAL_LINK_UNRESOLVED;
      for (uint32_t i = 0; i < count; i++, at += 4) {
        uint32_t site = goal_link_read(table + at);
        if (!goal_link_claim(marks, data_size, site, 4))
          return GOAL_LINK_BAD_OFFSET;
        if (resolve) {
          // A symbol site holding -1 wants the address. Any other value wants the s7 offset.
          int absolute = kind == GOAL_LINK_TYPE || goal_link_read(data + site) == UINT32_MAX;
          goal_link_write(data + site, absolute ? address : address - s7);
          out->patches[kind]++;
        }
      }
    } else if (kind == GOAL_LINK_DISTANCE_64 || kind == GOAL_LINK_DISTANCE_32) {
      if (size - at < 13)
        return GOAL_LINK_BAD_TABLE;
      unsigned target = table[at];
      uint32_t from = goal_link_read(table + at + 1);
      uint32_t to = goal_link_read(table + at + 5);
      uint32_t site = goal_link_read(table + at + 9);
      uint32_t width = kind == GOAL_LINK_DISTANCE_64 ? 8 : 4;
      at += 13;
      // from is the next instruction, so it may equal the segment's end.
      if (target > 2 || (out->size[target] && to >= out->size[target]) || from > data_size ||
          !goal_link_claim(marks, data_size, site, width))
        return GOAL_LINK_BAD_OFFSET;
      if (resolve) {
        // Jak 1 resolves an absent segment to GOAL null, independent of the
        // requested offset. Never perform pointer arithmetic on a null base.
        uint32_t destination =
            out->size[target] ? (uint32_t)(uintptr_t)(out->segment[target] + to) : 0;
        uint32_t distance = destination - (uint32_t)(uintptr_t)(data + from);
        goal_link_write(data + site, distance);
        if (width == 8)
          goal_link_write(data + site + 4, distance >> 31 ? UINT32_MAX : 0);
        out->patches[kind]++;
      }
    } else if (kind == GOAL_LINK_POINTER) {
      if (size - at < 8)
        return GOAL_LINK_BAD_TABLE;
      uint32_t site = goal_link_read(table + at);
      uint32_t to = goal_link_read(table + at + 4);
      at += 8;
      if (to >= data_size || !goal_link_claim(marks, data_size, site, 4))
        return GOAL_LINK_BAD_OFFSET;
      if (resolve) {
        goal_link_write(data + site, (uint32_t)(uintptr_t)(data + to));
        out->patches[kind]++;
      }
    } else {
      return GOAL_LINK_UNSUPPORTED;
    }
  }
  return GOAL_LINK_BAD_TABLE;  // no end marker
}

// Link one already bounded raw object. The caller supplies disjoint storage,
// validates the input extent and clears the descriptor before and after failure.
static int goal_link_payload(GoalObject* out,
                             const uint8_t* object,
                             uint32_t object_size,
                             uint8_t* arena,
                             uint32_t capacity,
                             uint32_t s7,
                             GoalResolve resolve) {
  uint64_t arena_start = (uintptr_t)arena, arena_end = arena_start + capacity;
  int status;
  // "GOAL", u16 major and minor, u32 version, u32 segment count, then {offset, size} pairs
  // for three link tables and three code segments, then the u32 offset of the code.
  if (object_size < 68 || goal_link_read(object) != 0x4c414f47 ||
      (goal_link_read(object + 4) & 0xffff) != 1 || goal_link_read(object + 8) != 3 ||
      goal_link_read(object + 12) != 3)
    return GOAL_LINK_BAD_OBJECT;
  uint32_t code = goal_link_read(object + 64);
  if (code < 68 || code > object_size)
    return GOAL_LINK_BAD_OBJECT;

  // ObjectGenerator packs both areas top-level first with no gaps. Link offsets count from
  // the byte after the magic word.
  uint32_t link_at = 68, code_at = code;
  const uint8_t *table[3], *source[3];
  uint32_t table_size[3];
  for (int i = 2; i >= 0; i--) {
    const uint8_t* link_info = object + 16 + 8 * i;
    const uint8_t* code_info = object + 40 + 8 * i;
    table_size[i] = goal_link_read(link_info + 4);
    out->size[i] = goal_link_read(code_info + 4);
    if (goal_link_read(link_info) != link_at - 4 || table_size[i] > code - link_at ||
        goal_link_read(code_info) != code_at - code || out->size[i] > object_size - code_at)
      return GOAL_LINK_BAD_OBJECT;
    table[i] = object + link_at;
    source[i] = object + code_at;
    link_at += table_size[i];
    code_at += out->size[i];
  }
  if (link_at != code || code_at != object_size)
    return GOAL_LINK_BAD_OBJECT;

  // kmalloc aligns to 16 bytes, which GOAL's tagged pointers and vector data rely on.
  uint64_t next = arena_start;
  for (unsigned i = 0; i < 3; i++) {
    if (!out->size[i])
      continue;
    next = (next + 15) & ~(uint64_t)15;
    if (next + out->size[i] > arena_end)
      return GOAL_LINK_NO_SPACE;
    out->segment[i] = (uint8_t*)(uintptr_t)next;
    next += out->size[i];
  }
  for (unsigned i = 0; i < 3; i++)
    if ((status = goal_link_table(out, i, table[i], table_size[i], s7, 0)))
      return status;
  for (unsigned i = 0; i < 3; i++)
    for (uint32_t j = 0; j < out->size[i]; j++)
      out->segment[i][j] = source[i][j];
  for (unsigned i = 0; i < 3; i++)
    if ((status = goal_link_table(out, i, table[i], table_size[i], s7, resolve)))
      return status;
  return GOAL_LINK_OK;
}

static int goal_link_object(GoalObject* out,
                            const uint8_t* archive,
                            uint32_t len,
                            const char* name,
                            uint8_t* arena,
                            uint32_t capacity,
                            uint32_t s7,
                            GoalResolve resolve) {
  uint64_t archive_start = (uintptr_t)archive, archive_end = archive_start + len;
  uint64_t arena_start = (uintptr_t)arena, arena_end = arena_start + capacity;
  if (!archive || !name || !arena || !s7 || !resolve || archive_end > UINT32_MAX ||
      arena_end > UINT32_MAX || (archive_start < arena_end && arena_start < archive_end))
    return GOAL_LINK_BAD_ARGUMENT;

  const uint8_t* object = 0;
  uint32_t object_size = 0;
  int status = goal_link_find(archive, len, name, &object, &object_size);
  if (status)
    return status;

  return goal_link_payload(out, object, object_size, arena, capacity, s7, resolve);
}

static void goal_link_clear(GoalObject* out) {
  for (unsigned i = 0; i < 3; i++) {
    out->segment[i] = 0;
    out->size[i] = 0;
  }
  for (unsigned i = 0; i < 6; i++)
    out->patches[i] = 0;
}

// Links the named object into arena. Returns GOAL_LINK_OK or a nonzero GOAL_LINK_* error.
// Invalid/aliased output buffers are never touched. Other errors clear out and
// leave arena contents unspecified. The resolver must not mutate the input.
// Segments stay where they are placed, so arena must outlive the object.
static int goal_link(GoalObject* out,
                     const uint8_t* archive,
                     uint32_t len,
                     const char* name,
                     uint8_t* arena,
                     uint32_t capacity,
                     uint32_t s7,
                     GoalResolve resolve) {
  uint64_t begin = (uintptr_t)out, end = begin + sizeof(*out);
  uint64_t input = (uintptr_t)archive, storage = (uintptr_t)arena;
  if (!out || end > UINT32_MAX || (input < end && begin < input + len) ||
      (storage < end && begin < storage + capacity))
    return GOAL_LINK_BAD_ARGUMENT;
  goal_link_clear(out);
  int status = goal_link_object(out, archive, len, name, arena, capacity, s7, resolve);
  if (status)
    goal_link_clear(out);
  return status;
}
