// Bounded readers for uncompressed DGO and CGO archives.
// Embedded in the report beside run.mjs and startup.mjs, so it has no imports.
// It adds three top-level bindings there: scanDgo, readDgoIndex and readGamePrefix.

// Checks the archive header, every object header, all padding and the total length.
// Payloads are never read here. onCount(count, check) runs before the first object.
// onEntry(index, {name, offset, size}, check) runs as each header is accepted.
// Returns a read(start, length) that rejects short reads, for use on payloads.
async function scanDgo(blob, archive, onCount, onEntry) {
  const maxObjects = 4096;  // Limits header reads. GAME.CGO in the Jak 1 build has 346.
  const check = (ok, message) => {
    if (!ok) throw new Error(archive + ": " + message);
  };
  const read = async (start, length) => {
    const bytes = new Uint8Array(await blob.slice(start, start + length).arrayBuffer());
    check(bytes.length === length, "short read at byte " + start);
    return bytes;
  };
  const word = (bytes, at) => new DataView(bytes.buffer).getUint32(at, true);
  // A 60-byte name field: visible non-space ASCII, a terminator, then zeros.
  const fixedName = (bytes, at, label) => {
    const field = bytes.subarray(at, at + 60), length = field.indexOf(0);
    check(length > 0 && field.subarray(0, length).every(c => c > 32 && c < 127) &&
      field.subarray(length).every(c => !c), "invalid name for " + label);
    return String.fromCharCode(...field.subarray(0, length));
  };

  check(blob && typeof blob.slice === "function" && Number.isSafeInteger(blob.size) &&
    blob.size >= 0, "invalid archive blob");
  const total = blob.size;
  check(total >= 64, "truncated archive header");
  const header = await read(0, 64);
  const count = word(header, 0);
  check(fixedName(header, 4, "archive") === archive, "wrong archive name");
  check(count <= maxObjects, "too many objects: " + count);
  onCount(count, check);

  // Each header's position depends on the previous size. One read covers the
  // previous object's padding and the next header, never any payload.
  let position = 64, padding = 0;
  for (let i = 0; i < count; i++) {
    const label = "object " + i;
    check(position + padding + 64 <= total, "truncated header for " + label);
    const bytes = await read(position, padding + 64);
    check(bytes.subarray(0, padding).every(b => !b), "nonzero padding before " + label);
    const size = word(bytes, padding), name = fixedName(bytes, padding + 4, label);
    position += padding + 64;
    check(size > 0, "empty payload for " + name);
    check(size <= total - position, "truncated payload for " + name);
    onEntry(i, {name, offset: position, size}, check);
    position += size;
    padding = (16 - size % 16) % 16;
  }
  check(position + padding === total, "archive length does not match its objects");
  if (padding) check((await read(position, padding)).every(b => !b), "nonzero final padding");
  return read;
}

// Indexes an archive such as TRA.DGO without reading any payload.
//
// blob: a Blob, File or object with size and slice(start, end).arrayBuffer().
// expectedName: the exact name stored in the archive header.
// Returns {name, count, entries: [{name, offset, size}]} in archive order. offset is
// the absolute byte position of the raw payload. Names can repeat. Payload contents
// are unchecked, and a file can change later, so verify the bytes when loading them.
export async function readDgoIndex(blob, expectedName) {
  if (typeof expectedName !== "string" || !/^[!-~]{1,59}$/.test(expectedName)) {
    throw new Error("invalid expected archive name");
  }
  const entries = [];
  await scanDgo(blob, expectedName, () => {}, (index, entry) => entries.push(entry));
  return {name: expectedName, count: entries.length, entries};
}

// Reads the first objects of a GAME.CGO without loading the rest of the archive.
//
// blob: a Blob or File. expected: [{name, size}] in archive order, at least one.
// consume(index, bytes, name) is awaited per object. bytes owns its buffer.
// Every header and padding byte is checked first. Payload contents are not, and a
// file can change after that check, so the consumer must verify the exact bytes.
export async function readGamePrefix(blob, expected, consume) {
  const ensure = (ok, message) => {
    if (!ok) throw new Error("GAME.CGO: " + message);
  };
  ensure(typeof consume === "function", "missing payload consumer");
  ensure(Array.isArray(expected) && expected.length > 0 && expected.length <= 4096,
    "invalid expected object list");
  const wanted = Array.from(expected, item => ({name: item?.name, size: item?.size}));
  ensure(wanted.every(({name, size}) => typeof name === "string" && /^[!-~]{1,59}$/.test(name) &&
    Number.isInteger(size) && size > 0 && size <= 0xffffffff), "invalid expected object list");

  const offsets = [];
  let count = 0, next = null;
  const read = await scanDgo(blob, "GAME.CGO", (found, check) => {
    count = found;
    check(count >= wanted.length, "expected at least " + wanted.length + " objects, found " + count);
  }, (i, {name, offset, size}, check) => {
    if (i < wanted.length) {
      check(name === wanted[i].name, "object " + i + " is " + name + ", expected " + wanted[i].name);
      check(size === wanted[i].size, name + " has " + size + " bytes, expected " + wanted[i].size);
      offsets.push(offset);
    } else if (i === wanted.length) {
      next = name;
    }
  });

  for (const [i, {name, size}] of wanted.entries()) {
    await consume(i, await read(offsets[i], size), name);
  }
  return {count, loaded: wanted.length, next};
}
