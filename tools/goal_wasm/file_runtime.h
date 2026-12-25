#pragma once
// One read-only local file. JS supplies only the requested range, so a large
// level need not be copied into Wasm. File bytes never become executable code.
// FileStream offsets are relative to a basic pointer (kernel/common/kernel_types.h).
enum { FS_FLAGS = 0, FS_MODE = 4, FS_NAME = 8, FS_HANDLE = 12, FS_LENGTH_METHOD = 4 };
enum { FILE_WINDOW = 65536 };

static struct {
  uint32_t stream, size, position, offset, length;
  unsigned open, opening, result_size;
} mounted;
static _Alignas(16) uint8_t file_input[FILE_WINDOW], file_result[FILE_WINDOW];
static _Alignas(16) struct {
  uint32_t tag, length;
  char data[16];
} mount_name = {0, 5, "local"};

static uint64_t call_linked(uint32_t address, const uint64_t* args, unsigned n);

static void file_reset(void) {
  mounted.stream = mounted.size = mounted.position = mounted.offset = mounted.length = 0;
  mounted.open = mounted.opening = mounted.result_size = 0;
}

static void file_bind(void) {
  mount_name.tag = VALUE(SYM_STRING);
  VALUE(SYM_FILE_STREAM_OPEN) = FS_OPEN;
  VALUE(SYM_FILE_STREAM_CLOSE) = FS_CLOSE;
  VALUE(SYM_FILE_STREAM_LENGTH) = FS_LENGTH;
  VALUE(SYM_FILE_STREAM_SEEK) = FS_SEEK;
  VALUE(SYM_FILE_STREAM_READ) = FS_READ;
}

// Shared by compiled GOAL calls and the narrow verifier exports. Never accept
// a JS-provided destination address or issue filesystem calls from Wasm.
static int32_t file_service(unsigned fn, const uint64_t* a, unsigned n) {
  CHECK(n > 0 && a[0] >= 4 && a[0] <= UINT32_MAX);
  uint32_t stream = a[0];
  if (fn == FS_OPEN) {
    CHECK(n == 3 && mounted.opening && !mounted.open && a[1] == ADDRESS(&mount_name.length) &&
          a[2] == SYMBOL(SYM_READ) && load(stream - 4, 4, 0) == VALUE(SYM_FILE_STREAM));
    mounted.stream = stream;
    mounted.open = 1;
    mounted.position = mounted.offset = mounted.length = 0;
    store(stream + FS_FLAGS, 4, 0);
    store(stream + FS_MODE, 4, a[2]);
    store(stream + FS_NAME, 4, a[1]);
    store(stream + FS_HANDLE, 4, 1);
    return stream;
  }
  CHECK(mounted.open && stream == mounted.stream);
  if (fn == FS_CLOSE) {
    CHECK(n == 1);
    // Invalidate the browser window even when the stream had a sticky error.
    mounted.open = mounted.length = mounted.result_size = 0;
    store(stream + FS_FLAGS, 4, 0);
    store(stream + FS_HANDLE, 4, UINT32_MAX);
    return stream;
  }
  if (fn == FS_READ)
    mounted.result_size = 0;
  uint32_t flags = load(stream + FS_FLAGS, 4, 0);
  if (flags & 1)
    return fn == FS_LENGTH ? 0 : -1;
  if (fn == FS_LENGTH) {
    CHECK(n == 1);
    mounted.position = 0;  // klength seeks to the end and then to the start.
    return mounted.size;
  }
  if (fn == FS_SEEK) {
    CHECK(n == 3);
    int64_t base = a[2] == 0 ? 0 : a[2] == 1 ? mounted.position : mounted.size;
    int64_t next = base + (int32_t)a[1];
    if (a[2] > 2 || next < 0 || next > INT32_MAX) {
      store(stream + FS_FLAGS, 4, flags | 1);
      return -1;
    }
    mounted.position = (uint32_t)next;
    return (int32_t)next;
  }
  CHECK(fn == FS_READ && n == 3 && a[1] == ADDRESS(file_result));
  if (a[2] > FILE_WINDOW)
    return -1;
  if (!a[2] || mounted.position >= mounted.size)
    return 0;
  uint32_t count = mounted.size - mounted.position;
  if (count > a[2])
    count = (uint32_t)a[2];
  // An absent window is retryable. Never advance on missing or short data.
  uint32_t index = mounted.position - mounted.offset;
  if (index > mounted.length || count > mounted.length - index)
    return -1;
  for (uint32_t i = 0; i < count; ++i)
    file_result[i] = file_input[index + i];
  mounted.position += count;
  mounted.result_size = count;
  return (int32_t)count;
}

EXPORT(file_ptr) uint8_t* file_ptr(void) {
  return file_input;
}
EXPORT(file_data) const uint8_t* file_data(void) {
  return file_result;
}
EXPORT(file_capacity) unsigned file_capacity(void) {
  return FILE_WINDOW;
}

EXPORT(file_open) uint32_t file_open(uint32_t length) {
  if (!ready || KERNEL_COUNT + engine_loaded <= UNIT_FILE_IO || mounted.open || length > INT32_MAX)
    return 0;
  ready = 0;
  mounted.opening = 1;
  mounted.size = length;
  uint64_t args[] = {SYMBOL(SYM_GLOBAL), VALUE(SYM_FILE_STREAM), ADDRESS(&mount_name.length),
                     SYMBOL(SYM_READ)};
  if (!mounted.stream) {
    // Construct a tagged file-stream using the real file-io.gc constructor.
    uint32_t stream = call_linked(TYPE(SYM_FILE_STREAM).methods[0], args, 4);
    CHECK(stream && stream == mounted.stream);
  } else {
    // Reuse the one record. Reopening a new selection must not leak heap space.
    args[1] = mounted.stream;
    file_service(VALUE(SYM_FILE_STREAM_OPEN), args + 1, 3);
  }
  mounted.opening = 0;
  ready = 1;
  return mounted.stream;
}

EXPORT(file_length) int32_t file_length(void) {
  if (!ready || !mounted.open)
    return -1;
  uint32_t method = TYPE(SYM_FILE_STREAM).methods[FS_LENGTH_METHOD];
  if (method != FS_LENGTH)
    return -1;
  uint64_t stream = mounted.stream;
  return file_service(method, &stream, 1);
}

EXPORT(file_seek) int32_t file_seek(int32_t offset, unsigned origin) {
  uint64_t args[] = {mounted.stream, (uint64_t)offset, origin};
  return ready && mounted.open ? file_service(VALUE(SYM_FILE_STREAM_SEEK), args, 3) : -1;
}

EXPORT(file_stage) int file_stage(uint32_t offset, uint32_t size) {
  mounted.length = mounted.result_size = 0;
  if (!ready || !mounted.open || size > FILE_WINDOW || offset > mounted.size ||
      size > mounted.size - offset)
    return -1;
  mounted.offset = offset;
  mounted.length = size;
  return 0;
}

EXPORT(file_read) int32_t file_read(uint32_t count) {
  uint64_t args[] = {mounted.stream, ADDRESS(file_result), count};
  return ready && mounted.open ? file_service(VALUE(SYM_FILE_STREAM_READ), args, 3) : -1;
}

EXPORT(file_close) int file_close(void) {
  if (!ready || !mounted.open)
    return -1;
  uint64_t stream = mounted.stream;
  file_service(VALUE(SYM_FILE_STREAM_CLOSE), &stream, 1);
  return 0;
}

// The compiled level-h method reads only the dictionary length (relative
// offset 24) and the installed type size. It never follows unlinked pointers.
EXPORT(file_vis_size) int file_vis_size(unsigned at) {
  if (!ready || !mounted.open || KERNEL_COUNT + engine_loaded <= UNIT_LEVEL_H ||
      mounted.result_size < 52 || (at & 15) != 4 || at > mounted.result_size - 48 ||
      goal_link_read(file_result + at - 4) != UINT32_MAX ||
      goal_link_read(file_result + at + 24) > FILE_WINDOW)
    return -1;
  uint64_t info = ADDRESS(file_result + at);
  ready = 0;
  uint32_t size = call_linked(TYPE(SYM_LEVEL_VIS_INFO).methods[5], &info, 1);
  ready = 1;
  return (int32_t)size;
}

// Project only the fields consumed by file-info-correct-version?. The browser
// checks the v4 link records for the root, file-info, filename and kind first.
// All offsets here are relative to the v4 data segment, never host addresses.
EXPORT(file_check_version) int file_check_version(unsigned kind) {
  static const unsigned types[] = {SYM_BSP_HEADER, SYM_ART_GROUP, SYM_TEXTURE_PAGE};
  if (!ready || !mounted.open || kind >= 3 || mounted.result_size < 24 ||
      KERNEL_COUNT + engine_loaded <= UNIT_TEXTURE_H)
    return -1;
  if (goal_link_read(file_result) != UINT32_MAX || goal_link_read(file_result + 8) != 4)
    return -1;
  const uint8_t* data = file_result + 16;
  uint32_t length = goal_link_read(file_result + 12);
  if (length > mounted.result_size - 16)
    length = mounted.result_size - 16;
  uint32_t at = goal_link_read(data + 4);
  if (length < 32 || goal_link_read(data) != UINT32_MAX || at < 20 || at > length - 28 ||
      (at & 15) != 4 || goal_link_read(data + at - 4) != UINT32_MAX ||
      goal_link_read(data + at) != UINT32_MAX)
    return -1;
  uint32_t name = goal_link_read(data + at + 4);
  if (name < at + 32 || name > length - 5 || (name & 15) != 4 ||
      goal_link_read(data + name - 4) != UINT32_MAX)
    return -1;
  uint32_t size = goal_link_read(data + name);
  if (!size || size >= sizeof(asset_name.data) || size > length - name - 5 || data[name + 4 + size])
    return -1;
  asset_name.tag = VALUE(SYM_STRING);
  asset_name.length = size;
  for (unsigned i = 0; i < size; ++i) {
    if (data[name + 4 + i] < 32 || data[name + 4 + i] > 126)
      return -1;
    asset_name.data[i] = data[name + 4 + i];
  }
  asset_name.data[size] = 0;

  // The BSP and art definitions occur later in GAME.CGO. Forward references
  // need only the interned type name, with no fabricated methods or fields.
  unsigned type = types[kind];
  if (!TYPE(type).count) {
    type_slots[type].tag = VALUE(SYM_TYPE);
    TYPE(type).symbol = SYMBOL(type);
  }
  _Alignas(16) uint32_t info[] = {VALUE(SYM_FILE_INFO),
                                  ADDRESS(&TYPE(type)),
                                  ADDRESS(&asset_name.length),
                                  goal_link_read(data + at + 8),
                                  goal_link_read(data + at + 12),
                                  false_symbol,
                                  false_symbol,
                                  false_symbol};
  uint64_t args[] = {ADDRESS(info + 1), kind, 0};
  // Leave room for GOAL's filename and version diagnostic even on repeated errors.
  if (sizeof(output) - output_len < sizeof(asset_name.data) + 128)
    return -1;
  ready = 0;
  uint32_t result = call_linked(VALUE(SYM_FILE_INFO_CORRECT_VERSION_X3F_), args, 3);
  ready = 1;
  CHECK(result == true_symbol || result == false_symbol);
  return result == true_symbol;
}
