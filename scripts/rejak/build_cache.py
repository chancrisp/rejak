"""Small local build utilities shared by the interactive and one-shot ReJak tools."""
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import struct
import uuid


def checksum(file):
    with file.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def write_new(path, data):
    pending = path.with_name(f'{path.name}.{uuid.uuid4().hex}.tmp')
    with pending.open('xb') as stream:
        stream.write(data)
    os.replace(pending, path)


@contextmanager
def exclusive(path):
    """Hold the OS lock until the command exits, including after a crashed session."""
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open('a+b') as stream:
        try:
            if os.name == 'nt':
                import msvcrt
                stream.seek(0)
                msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as exc:
            raise RuntimeError(f'Build already in progress for {path.stem}. Close that session first.') from exc
        yield


def check_archive(path):
    """Check every member boundary, including padding, before promoting a package."""
    size = path.stat().st_size
    with path.open('rb') as stream:
        head = stream.read(64)
        name = head[4:64].split(b'\0', 1)[0].upper()
        count = int.from_bytes(head[:4], 'little')
        if len(head) != 64 or name != path.name.upper().encode('ascii') or not 0 < count <= (size - 64) // 64:
            raise ValueError(f'Invalid game package header in {path}')
        for _ in range(count):
            member = stream.read(64)
            if len(member) != 64 or member[4] == 0:
                raise ValueError(f'Invalid game package member in {path}')
            length, = struct.unpack_from('<I', member)
            stream.seek((length + 15) & ~15, os.SEEK_CUR)
        if stream.tell() != size:
            raise ValueError(f'Invalid game package length in {path}')


def busy_game():
    """One Windows process snapshot. Do not launch a shell or stop anything."""
    if os.name != 'nt':
        return None
    import ctypes as ct
    from ctypes import wintypes as wt

    class Entry(ct.Structure):
        _fields_ = [('size', wt.DWORD), ('usage', wt.DWORD), ('pid', wt.DWORD),
                    ('heap', ct.c_size_t), ('module', wt.DWORD), ('threads', wt.DWORD),
                    ('parent', wt.DWORD), ('priority', wt.LONG), ('flags', wt.DWORD),
                    ('name', wt.WCHAR * 260)]

    kernel = ct.WinDLL('kernel32', use_last_error=True)
    snapshot = kernel.CreateToolhelp32Snapshot
    snapshot.argtypes, snapshot.restype = [wt.DWORD, wt.DWORD], wt.HANDLE
    first, advance = kernel.Process32FirstW, kernel.Process32NextW
    for func in (first, advance):
        func.argtypes, func.restype = [wt.HANDLE, ct.POINTER(Entry)], wt.BOOL
    kernel.CloseHandle.argtypes = [wt.HANDLE]
    handle = snapshot(2, 0)  # TH32CS_SNAPPROCESS
    if handle == wt.HANDLE(-1).value:
        raise ct.WinError(ct.get_last_error())
    try:
        proc = Entry()
        proc.size = ct.sizeof(proc)
        ok = first(handle, ct.byref(proc))
        while ok:
            name = proc.name.lower()
            if name in ('gk.exe', 'rejak.exe', 'rejak.launcher.exe', 'ninja.exe', 'extractor.exe') or \
                    name in ('rejak-jak1.exe', 'rejak-jak2.exe', 'rejak-jak3.exe'):
                return proc.name
            ok = advance(handle, ct.byref(proc))
        if ct.get_last_error() != 18:  # ERROR_NO_MORE_FILES
            raise ct.WinError(ct.get_last_error())
    finally:
        kernel.CloseHandle(handle)
    return None


class PackageIndex:
    """One package and its own make graph, independent of other requested targets."""

    def __init__(self, root, scratch, exe, output):
        self.root, self.scratch, self.exe = root, scratch, exe
        self.output = output
        self.units = []
        self.fixed = []
        key = hashlib.sha256(output.name.encode()).hexdigest()[:20]
        self.path = scratch / f'{key}.inputs.json'

    def graph_files(self, graph):
        """Normalize shared GOAL sources before storing a portable input list."""
        self.units, self.fixed = [], []
        if b'[uncached]' in graph:
            return []
        bootstrap = set()
        units = []
        names = set()
        for line in graph.splitlines():
            if line.startswith(b'[bootstrap] '):
                bootstrap.add(Path(line[12:].decode('utf-8')).as_posix())
            if line.startswith(b'[unit] '):
                src, _, obj = line[7:].decode('utf-8').partition('\t')
                units.append((Path(os.path.normpath(src)).as_posix(), Path(obj)))
            if not line.startswith(b'[input] '):
                continue
            path = Path(line[8:].decode('utf-8'))
            if '..' in path.parts:
                # A game recipe may refer to ../common relative to its own
                # source directory. Don't discard the entire package cache
                # for that case, or trust a redirect outside the source tree.
                if path.anchor or path.parts[0] != 'goal_src':
                    return []
                normalized = Path(os.path.normpath(path))
                if normalized.parts[:1] != ('goal_src',) or '..' in normalized.parts:
                    return []
                full = self.root / path
                if full.resolve(strict=True) != self.root / normalized:
                    return []
                path = normalized
            names.add(path.as_posix())
        # Only objects reported by this compiler in this game's own private
        # directory can be reused. A missing or older protocol falls back to make.
        if bootstrap and bootstrap <= names and units and all(
                src in names and obj.parts[:3] == ('out', self.scratch.name, 'obj')
                and len(obj.parts) == 4 and obj.suffix == '.o' for src, obj in units):
            self.units = units
            self.fixed = sorted(bootstrap | (names - {src for src, _ in units}))
        return sorted(names)

    def inputs_digest(self, paths, hashes=None):
        if not paths:
            return None
        # A batch shares sources and the toolchain. The caller discards
        # the table between checks, including across a build.
        if hashes is None:
            hashes = {}
        digest = hashlib.sha256()
        # Recipes, bootstrap files, object sources and artwork come directly
        # from goalc. Never reimplement package membership with a filename glob.
        for name in paths:
            if not isinstance(name, str):
                return None
            path = Path(name)
            if path.is_absolute() or path.drive or '..' in path.parts or \
                    not path.parts or path.parts[0] not in ('goal_src', 'decompiler_out', 'custom_assets',
                                                           'game', 'iso_data'):
                return None
            source = self.root / path
            if source not in hashes:
                hashes[source] = hashlib.sha256(source.read_bytes()).digest()
            digest.update(name.encode('utf-8') + b'\0')
            digest.update(hashes[source])
        for tool in [self.exe, *sorted(self.exe.parent.glob('*.dll')), Path(__file__), Path(__file__).with_name('dev.py')]:
            if tool not in hashes:
                hashes[tool] = bytes.fromhex(checksum(tool))
            digest.update(tool.name.encode('utf-8') + b'\0')
            digest.update(hashes[tool])
        return digest.hexdigest()

    def products(self):
        return {self.output.name: checksum(self.output)}

    def object_hashes(self, hashes):
        for src, obj in self.units:
            target = self.scratch / obj
            if target not in hashes:
                if not target.is_file() or target.stat().st_nlink != 1 or target.is_symlink():
                    return
                hashes[target] = hashlib.sha256(target.read_bytes()).digest()
            names = (src + '\0' + obj.as_posix() + '\0').encode('utf-8')
            yield hashlib.sha256(names + hashes[self.root / src] + hashes[target]).hexdigest()

    def reusable(self, paths, hashes):
        """Reuse only a verified prefix in compiler order, stopping at the first edit."""
        if not self.units:
            return 0
        try:
            saved = json.loads(self.path.read_bytes())
            if (not isinstance(saved, dict) or saved.get('files') != paths or
                    not isinstance(saved.get('objects'), list) or
                    saved.get('fixed') != self.inputs_digest(self.fixed, hashes) or
                    saved.get('products') != self.products()):
                return 0
            count = 0
            for previous, current in zip(saved['objects'], self.object_hashes(hashes)):
                if previous != current:
                    break
                count += 1
            return count
        except (OSError, ValueError, TypeError, KeyError):
            return 0

    def valid(self, hashes=None):
        try:
            record = json.loads(self.path.read_bytes())
            return (isinstance(record, dict) and isinstance(record.get('files'), list)
                    and bool(record.get('digest')) and self.inputs_digest(record['files'], hashes) == record['digest']
                    and self.products() == record.get('products'))
        except (OSError, ValueError, TypeError):
            return False

    def save(self, paths, before, hashes=None):
        if before:
            if hashes is None:
                hashes = {}
            if before != self.inputs_digest(paths, hashes):
                raise RuntimeError('Build inputs changed while compiling. Request the build again.')
            record = {'files': paths, 'digest': before, 'products': self.products()}
            if self.units:
                record['fixed'] = self.inputs_digest(self.fixed, hashes)
                record['objects'] = list(self.object_hashes(hashes))
            write_new(self.path, json.dumps(record).encode())
