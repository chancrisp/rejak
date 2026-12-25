// Shared by Node and the offline report. Only a caller-selected Blob can supply
// bytes. A read always goes through the same seek, stage and read as GOAL.
function levelCheck(condition, message) {
  if (!condition) throw new Error("TRA.DGO: " + message);
}

function levelStream(e, blob) {
  const size = e.file_length(), capacity = e.file_capacity();
  levelCheck(size === blob.size, "wrong stream length");
  const input = new Uint8Array(e.memory.buffer, e.file_ptr(), capacity);
  const output = new Uint8Array(e.memory.buffer, e.file_data(), capacity);
  function stage(start, data) {
    const length = data.length;
    levelCheck(e.file_seek(start, 0) === start, "seek failed");
    input.set(data);
    levelCheck(e.file_stage(start, length) === 0 && e.file_read(length) === length, "read failed");
  }
  async function read(start, end) {
    const length = end - start;
    levelCheck(Number.isInteger(start) && Number.isInteger(end) && start >= 0 &&
      length > 0 && length <= capacity && end <= size, "invalid read range");
    const data = new Uint8Array(await blob.slice(start, end).arrayBuffer());
    levelCheck(data.length === length, "short read at byte " + start);
    stage(start, data);
    return output.slice(0, length).buffer;
  }
  return {size, capacity, read, stage, slice: (start, end) => ({arrayBuffer: () => read(start, end)})};
}

function levelWords(bytes) {
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  return at => view.getUint32(at, true);
}

// OpenGOAL's three v3 segments are packed top-level first. Check the layout
// without linking any of the level's native code into the running kernel.
export function checkLevelCode(first, size) {
  levelCheck(first.length >= 68, "short code header");
  const word = levelWords(first);
  levelCheck(word(0) === 0x4c414f47 && word(4) === 1 && word(8) === 3 && word(12) === 3,
    "invalid code header");
  let link = 68, code = word(64);
  for (let s = 2; s >= 0; s--) {
    levelCheck(word(16 + 8 * s) + 4 === link && word(40 + 8 * s) + word(64) === code,
      "invalid segment offset");
    link += word(20 + 8 * s);
    code += word(44 + 8 * s);
  }
  levelCheck(link === word(64) && code === size, "invalid segment lengths");
}

// Only project file-info and the selected map dependencies. This is the v2
// link block inside a v4 object (game/kernel/jak1/klink.cpp, jak1_work_v2).
// The rest of the payload stays unlinked. No filename-based type inference.
export function levelAssetKind(first, links, size, tail = null) {
  levelCheck(first.length >= 24 && links.length >= 14, "short asset header");
  const header = levelWords(first), table = levelWords(links);
  const length = header(12);
  levelCheck(header(0) === 0xffffffff && header(4) === links.length && header(8) === 4 &&
    16 + length + links.length === size && table(0) === 0xffffffff &&
    table(4) === links.length && table(8) === 2, "invalid asset header");
  const data = first.subarray(16, 16 + length);
  const word = levelWords(data);
  levelCheck(data.length >= 32, "short asset data");
  const info = word(4);
  levelCheck((info & 15) === 4 && info >= 20 && info + 28 <= data.length, "invalid file-info offset");
  const filename = word(info + 4);
  levelCheck((filename & 15) === 4 && filename >= info + 32 && filename + 5 <= data.length,
    "invalid filename offset");
  const sites = new Map([[0, null], [info - 4, null], [info, null], [filename - 4, null]]);
  const symbols = new Map();
  const pointers = new Set([4, info + 4]);
  // bsp-h.gc: the final object has a page list and a self visibility record.
  if (tail) {
    levelCheck(data.length >= 84 && tail.length <= length, "short map header");
    const vis = word(80);
    levelCheck(vis >= length - tail.length + 4 && vis + 48 <= length, "invalid visibility offset");
    pointers.add(60);
    pointers.add(80);
    pointers.add(vis + 28);
    sites.set(vis - 4, null);
    symbols.set(72, "training");
    symbols.set(76, "tra");
    symbols.set(vis, "training-vis");
    symbols.set(vis + 4, "training-vis");
  }
  checkAssetLinks(links, {length, pointers, sites, symbols, data, tail});
  const kind = ["bsp-header", "art-group", "texture-page"].indexOf(sites.get(0));
  levelCheck(kind >= 0 && sites.get(info) === sites.get(0) && sites.get(info - 4) === "file-info" &&
    sites.get(filename - 4) === "string", "inconsistent asset type");
  if (tail) levelCheck(kind === 0 && sites.get(word(80) - 4) === "level-vis-info", "wrong map type");
  return kind;
}

function checkAssetLinks(links, {length, pointers, sites, symbols, data, tail}) {
  const missing = new Set(pointers);
  const namedSites = new Set([...sites.keys(), ...symbols.keys()]);
  const word = levelWords(data), tailWord = tail && levelWords(tail);
  let i = 12, at = 0, fixing = false;
  // Counts alternate between skipping and relocating words. 255 continues
  // a run, with a zero continuation when the length is a multiple of 255.
  while (links[i]) {
    const n = links[i++], end = at + 4 * n;
    levelCheck(end <= length, "pointer run outside data");
    if (fixing) {
      for (const p of missing) if (p >= at && p < end) missing.delete(p);
      for (const p of namedSites) levelCheck(p < at || p >= end, "overlapping pointer and type");
    }
    at = end;
    if (n !== 255) fixing = !fixing;
    else if (links[i] === 0) {
      i++;
      fixing = !fixing;
    }
  }
  levelCheck(links[i++] === 0 && !missing.size, "missing metadata pointer");

  while (links[i]) {
    const tag = links[i];
    const isType = (tag & 128) !== 0;
    if (isType || tag <= 9) i++;
    const end = links.indexOf(0, i);
    levelCheck(end > i && end - i <= 255, "invalid relocation name");
    const name = String.fromCharCode(...links.subarray(i, end));
    i = end + 1;
    let site = 0;
    do {
      // The low two bits encode the number of additional little-endian
      // bytes. A zero first delta is legal and denotes the root type.
      const width = (links[i] & 3) + 1;
      levelCheck(i + width < links.length, "truncated relocation");
      let delta = links[i] & 0xfc;
      for (let j = 1; j < width; j++) delta += links[i + j] * 256 ** j;
      i += width;
      site += delta;
      levelCheck(site + 4 <= length && !pointers.has(site), "invalid relocation site");
      if (namedSites.has(site)) {
        const raw = site < data.length ? word(site) : tailWord(site - (length - tail.length));
        levelCheck(raw === 0xffffffff && isType === sites.has(site), "invalid metadata type");
        if (isType) {
          levelCheck(!sites.get(site), "duplicate type");
          sites.set(site, name);
        } else {
          levelCheck(symbols.get(site) === name, "unexpected map symbol");
          symbols.delete(site);
        }
      }
    } while (links[i]);
    i++;
  }
  levelCheck(i < links.length && links.subarray(i).every(b => b === 0), "invalid link padding");
  levelCheck(!symbols.size, "missing map symbol");
}

// Training keeps these tables near the end of the BSP data segment. Offsets
// in the object are relative to its data, never addresses in Wasm memory.
export function checkTrainingMap(first, tail, pages) {
  levelCheck(first.length >= 100 && levelWords(first)(12) >= tail.length, "short map header");
  const header = levelWords(first.subarray(16)), word = levelWords(tail);
  const base = levelWords(first)(12) - tail.length;
  const ids = header(60) - base, count = header(64);
  levelCheck(count === pages.size && ids >= 0 && !(ids & 3) && ids + 4 * count <= tail.length,
    "invalid texture page list");
  const missing = new Set(pages);
  for (let i = 0; i < count; i++) {
    // texture-h.gc defines texture-id.page as the top twelve bits.
    levelCheck(missing.delete(word(ids + 4 * i) >>> 20), "unresolved texture page");
  }
  const vis = header(80) - base;
  levelCheck(vis >= 4 && (vis & 15) === 4 && vis + 48 <= tail.length, "invalid visibility header");
  const leaves = word(vis + 16), visBytes = word(vis + 20);
  const dictionary = word(vis + 28) - base, dictionarySize = word(vis + 24);
  levelCheck(leaves && dictionary >= vis + 48 + 4 * leaves && dictionarySize &&
    dictionary + dictionarySize <= tail.length, "invalid visibility dictionary");
  // Multiple leaves may share the same compressed string. They need not
  // appear in increasing order, but each must point inside the declared file.
  for (let i = 0; i < leaves; i++) {
    levelCheck(word(vis + 48 + i * 4) < visBytes, "invalid visibility string offset");
  }
  return {vis, leaves, visBytes, dictionarySize};
}

async function readLevelPayload(stream, entry, expected, isMap) {
  const window = stream.capacity;
  const {name, size, offset} = entry;
  levelCheck(name === expected.name && size === expected.size, "unexpected entry " + name);
  levelCheck(expected.links <= Math.min(size, window) && expected.chunks.length === Math.ceil(size / window),
    "invalid build manifest");
  const linkStart = size - expected.links;
  levelCheck(!isMap || linkStart >= window + 16, "short map data");
  const trailer = new Uint8Array(expected.links + (isMap ? window : 0));
  const trailerStart = size - trailer.length;
  const links = trailer.subarray(trailer.length - expected.links);
  const tail = isMap ? trailer.subarray(0, window) : null;
  // Read back to front so the embedded link table is available while the
  // first chunk is still the current Wasm read result. Each byte is read once.
  for (let j = expected.chunks.length - 1; j >= 0; j--) {
    const start = j * window, end = Math.min(size, start + window);
    const bytes = new Uint8Array(await stream.read(offset + start, offset + end));
    const hash = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
    const hex = Array.from(hash, b => b.toString(16).padStart(2, "0")).join("");
    levelCheck(hex === expected.chunks[j], name + " differs from this build at chunk " + j);
    if (end > trailerStart) {
      const from = Math.max(start, trailerStart);
      trailer.set(bytes.subarray(from - start), from - trailerStart);
    }
    if (!j) return {bytes, links, tail, tailOffset: offset + trailerStart};
  }
}

function checkLevelEntry(e, stream, entry, payload, pages) {
  const {bytes, links, tail, tailOffset} = payload;
  const {size, name} = entry;
  if (!links.length) {
    checkLevelCode(bytes, size);
    return {kind: "code"};
  }
  const kind = levelAssetKind(bytes, links, size, tail);
  levelCheck(e.file_check_version(kind) === 1, "GOAL rejected " + name);
  if (kind === 2) {
    const page = levelWords(bytes)(16 + 12);
    levelCheck(page < 4096 && !pages.has(page), "invalid texture page ID");
    pages.add(page);
  }
  if (tail) {
    const {vis, leaves, visBytes, dictionarySize} = checkTrainingMap(bytes, tail, pages);
    // Reuse already verified bytes. No second read of the selected file.
    stream.stage(tailOffset, tail);
    levelCheck(e.file_vis_size(vis) === 52 + dictionarySize, "GOAL visibility size mismatch");
    return {kind: "bsp", leaves, visBytes};
  }
  return {kind: ["bsp", "art", "textures"][kind]};
}

export async function verifyTraining(e, blob, manifest, readIndex) {
  levelCheck(blob && typeof blob.slice === "function" && Number.isInteger(blob.size) &&
    blob.size >= 64 && blob.size <= 0x7fffffff, "invalid file");
  levelCheck(globalThis.crypto?.subtle, "open the local report in a secure context");
  levelCheck(e.file_capacity() === manifest.window && e.file_open(blob.size), "stream unavailable");
  try {
    const stream = levelStream(e, blob);
    const {entries} = await readIndex(stream, "TRA.DGO");
    levelCheck(entries.length === manifest.entries.length, "wrong entry count");
    const counts = {code: 0, textures: 0, art: 0, bsp: 0};
    const pages = new Set();
    let visibility;
    for (const [i, entry] of entries.entries()) {
      const payload = await readLevelPayload(stream, entry, manifest.entries[i], i === entries.length - 1);
      const {kind, ...info} = checkLevelEntry(e, stream, entry, payload, pages);
      counts[kind]++;
      if (kind === "bsp") visibility = info;
    }
    levelCheck(counts.code === 2 && counts.textures === 5 && counts.art === 11 && counts.bsp === 1,
      "unexpected training assets");
    return {...counts, ...visibility, bytes: stream.size, entries: entries.length};
  } finally {
    levelCheck(e.file_close() === 0, "close failed");
  }
}
