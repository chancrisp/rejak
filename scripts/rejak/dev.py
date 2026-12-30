"""Keep one ReJak build session open. No automatic rebuilds or network listener.

    python scripts/rejak/dev.py jak1
    python scripts/rejak/dev.py jak2 GAME DMI

A bare package name stages a build. Prefix with "use" to update the local game
after a successful build. A session accepts subsequent commands on stdin.
"""
from __future__ import annotations

import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import uuid

from build_cache import PackageIndex, busy_game, check_archive, checksum, exclusive, write_new

ROOT = Path(__file__).resolve().parents[2]
RELEASE = ROOT / 'out/build/Release'
GOALC = RELEASE / 'bin' / ('goalc.exe' if os.name == 'nt' else 'goalc')
GAMES = ('jak1', 'jak2', 'jak3')
WINDOW = getattr(subprocess, 'CREATE_NO_WINDOW', 0)
PRIORITY = getattr(subprocess, 'BELOW_NORMAL_PRIORITY_CLASS', 0)
PROMPT = 'GAME or level name   |   use GAME   |   native   |   trilogy   |   launcher   |   reset   |   quit'


def package(name):
    """Accept game package names only. Never forward input as GOAL or a shell command."""
    name = name.upper()
    if not re.fullmatch(r'[A-Z0-9_-]{1,48}(\.[CD]GO)?', name):
        raise ValueError(f'Invalid package name {name!r}')
    if '.' not in name:
        name += '.CGO' if name in ('KERNEL', 'ENGINE', 'GAME') else '.DGO'
    return name


def inside_project(path):
    if not path.is_relative_to(ROOT) or path.resolve() != path or path.is_symlink():
        raise ValueError(f'Expected a local project path, got {path}')


def workspace(title):
    # Only source inputs are linked. In particular, never junction out/iso:
    # a normal in-place DGO write can change other hard-linked copies.
    scratch = ROOT / 'out/rejak-dev' / title
    inside_project(scratch)
    scratch.mkdir(parents=True, exist_ok=True)
    for name in ('goal_src', 'goalc', 'game', 'assets', 'custom_assets', 'decompiler_out',
                 'decompiler', 'iso_data', 'test'):
        source, link = ROOT / name, scratch / name
        if not source.is_dir():
            continue
        if not os.path.lexists(link):
            if os.name == 'nt':
                import _winapi
                _winapi.CreateJunction(str(source), str(link))
            else:
                link.symlink_to(source, target_is_directory=True)
        if not link.is_dir() or not link.samefile(source):
            raise ValueError(f'Unexpected input directory {link}')
    for directory in ('obj', 'iso', 'fr3'):
        output = scratch / 'out' / title / directory
        inside_project(output)
        output.mkdir(parents=True, exist_ok=True)
    return scratch


def ready_for_update():
    busy = busy_game()
    if busy:
        raise RuntimeError(f'{busy} is running. Close it or finish the other build before using new files.')


def apply_outputs(pairs, original):
    """Validate all destinations and keep the previous version before replacing any files."""
    changes = []
    for src, dest in pairs:
        inside_project(src)
        inside_project(dest)
        if not src.is_file() or src.stat().st_size == 0 or not dest.is_file():
            raise ValueError(f'Complete the normal setup before updating {dest.name}')
        if src.suffix.upper() in ('.CGO', '.DGO'):
            check_archive(src)
        new, old = checksum(src), checksum(dest)
        if new == old:
            continue
        if original.get(dest) != old:
            raise ValueError(f'{dest.name} was changed by another build. Check it before retrying.')
        backup = ROOT / 'out/rejak-dev/before' / old / dest.relative_to(ROOT)
        inside_project(backup)
        backup.parent.mkdir(parents=True, exist_ok=True)
        if not backup.exists():
            with dest.open('rb') as data, backup.open('xb') as out:
                shutil.copyfileobj(data, out)
        if checksum(backup) != old:
            raise ValueError(f'Cannot verify the backup of {dest.name}')
        pending = dest.with_name(f'{dest.name}.{uuid.uuid4().hex}.ready')
        with src.open('rb') as data, pending.open('xb') as out:
            shutil.copyfileobj(data, out)
        if checksum(pending) != new or checksum(dest) != old:
            raise ValueError(f'Files changed during the build. Check {dest.name} before retrying.')
        changes.append((pending, dest, old))
    if changes:
        ready_for_update()
    for pending, dest, old in changes:
        if checksum(dest) != old:
            raise ValueError(f'{dest.name} changed before replacement. Its backup is in out/rejak-dev/before.')
        os.replace(pending, dest)
        print('Updated', dest.relative_to(ROOT))
    if not changes:
        print('Already current')


class Session:
    def __init__(self, game, interactive=False):
        self.game = game
        self.interactive = interactive
        self.compiler = None
        self.allow_reuse = True
        self.output = ROOT / 'out/rejak-dev' / game
        self.toolchain = None

    def close(self):
        proc, self.compiler = self.compiler, None
        if proc:
            proc.communicate()

    def start(self):
        if not GOALC.is_file():
            raise ValueError('Build the Release goalc target first.')
        root = workspace(self.game)
        args = [str(GOALC), '--game', self.game, '--proj-path', str(root), '--disable-ansi', '--build-stdin']
        disc = ROOT / f'out/rejak-{self.game}/disc' / self.game
        if (disc / 'DGO').is_dir():
            args.extend(['--iso-path', str(disc)])
        self.compiler = subprocess.Popen(args, cwd=root, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                         stderr=subprocess.STDOUT, creationflags=WINDOW | PRIORITY)

    def send(self, command):
        proc = self.compiler
        proc.stdin.write((command + '\n').encode('ascii'))
        proc.stdin.flush()
        lines = []
        for line in proc.stdout:
            lines.append(line)
            if line.startswith(b'[build-stdin] '):
                break
        log = self.output / 'last-build.log'
        inside_project(log)
        data = b''.join(lines)
        if not command.startswith(':inputs ') or not data.rstrip().endswith(b'[build-stdin] ok'):
            write_new(log, data)
        if not lines or lines[-1].strip() != b'[build-stdin] ok' or b'[error]' in data:
            self.close()
            tail = data[-1300:].decode('utf-8', errors='replace')
            raise RuntimeError(f'{tail}\nSee {log}')
        return data

    def compile(self, targets, pairs):
        for src, _ in pairs:
            inside_project(src)
            if src.exists() and src.stat().st_nlink != 1:
                raise ValueError(f'Expected an independent staging file at {src}')
        fresh = not self.compiler or self.compiler.poll() is not None
        command = ' '.join('iso/' + item for item in targets)
        if fresh:
            indexes = [PackageIndex(ROOT, self.output, GOALC, src) for src, _ in pairs]
            if not self.interactive:
                checked = {}
                if all(index.valid(checked) for index in indexes):
                    print(f'{self.game}    inputs and packages verified    {", ".join(targets)}')
                    return
            self.close()
            self.start()
            # Ask for each graph individually, but compile together. Each
            # package can then be reused on its own or in a different order.
            graphs = [index.graph_files(self.send(':inputs iso/' + index.output.name))
                      for index in indexes]
            initial = {}
            before = [index.inputs_digest(paths, initial) for index, paths in zip(indexes, graphs)]
            if self.allow_reuse and before[0] and (reuse := indexes[0].reusable(graphs[0], initial)):
                command = f':reuse {reuse} ' + command
        # Warm builds use the live make graph, without rehashing every source.
        data = self.send(command)
        built = sum(int(n) for n in re.findall(rb'Successfully built all (\d+) targets', data))
        if fresh:
            for src, _ in pairs:
                check_archive(src)
            final = {}
            for index, paths, digest in zip(indexes, graphs, before):
                index.save(paths, digest, final)
            self.allow_reuse = True
        restored = re.search(rb'\[restored\] (\d+)', data)
        detail = f'    {int(restored[1])} objects reused' if restored else ''
        print(f'{self.game}    {built} build steps{detail}    {", ".join(targets)}')

    def native(self, all_games):
        if not (RELEASE / 'build.ninja').exists():
            raise ValueError('Configure the Windows Release Ninja build first.')
        if self.toolchain is None:
            self.toolchain = developer_environment()
        target = 'ReJakTrilogy' if all_games else f'ReJak-{self.game}'
        with exclusive(ROOT / 'out/rejak-dev/native.lock'):
            run(['ninja', '-C', str(RELEASE), '-j2', target], self.toolchain)
        games = GAMES if all_games else (self.game,)
        for title in games:
            print((RELEASE / f'bin/ReJak-{title}.exe').relative_to(ROOT))

    def launcher(self):
        folder = self.output / 'launcher'
        obj = self.output / 'obj/launcher'
        inside_project(folder)
        inside_project(obj)
        project = ROOT / 'launcher/ReJak.Launcher.csproj'
        args = ['dotnet', 'build', str(project), '-c', 'Release', '--nologo', '-m:2', '-v:q',
                '-p:NuGetAudit=false', '-p:OutputPath=' + folder.as_posix() + '/',
                '-p:BaseIntermediateOutputPath=' + obj.as_posix() + '/']
        if self.game != 'jak1':
            args.append(f'-p:ReJakJak{self.game[-1]}Desktop=true')
        restored = obj / 'project.assets.json'
        restore_inputs = [project, ROOT / 'global.json']
        for directory in (project.parent, ROOT):
            restore_inputs += [directory / name for name in (
                'NuGet.config', 'Directory.Packages.props', 'Directory.Build.props', 'Directory.Build.targets')]
        if restored.is_file() and all(not p.exists() or p.stat().st_mtime_ns <= restored.stat().st_mtime_ns
                                      for p in restore_inputs):
            args.append('--no-restore')
        run(args)

    def request(self, words):
        change = words and words[0].lower() == 'use'
        if change:
            words = words[1:]
        command = words[0].lower() if words else 'game'
        if command in ('native', 'trilogy', 'launcher', 'reset') and len(words) > 1:
            raise ValueError('Run one build command at a time.')
        if command in ('reset', 'trilogy', 'native'):
            if change:
                raise ValueError('Use applies to game packages and the launcher. Native builds stay with their DLLs.')
            if command == 'reset':
                self.close()
                self.allow_reuse = False
            else:
                self.native(command == 'trilogy')
            return
        if command == 'launcher':
            suffix = '' if self.game == 'jak1' else '-' + self.game
            pairs = [(self.output / 'launcher' / name, ROOT / ('out/launcher' + suffix) / name)
                     for name in ('ReJak.Launcher.dll', 'ReJak.Launcher.pdb')]
        else:
            targets = list(dict.fromkeys(package(s) for s in words or ['GAME']))
            pairs = [(self.output / 'out' / self.game / 'iso' / n, ROOT / 'out' / self.game / 'iso' / n)
                     for n in targets]
        if change:
            ready_for_update()
            original = {}
            for _, dest in pairs:
                inside_project(dest)
                if not dest.is_file():
                    raise ValueError(f'Complete the normal setup before updating {dest.name}')
                original[dest] = checksum(dest)
        if command == 'launcher':
            self.launcher()
        else:
            self.compile(targets, pairs)
        if change:
            apply_outputs(pairs, original)
        else:
            for src, _ in pairs:
                print(src.relative_to(ROOT))


def run(command, env=None):
    subprocess.run(command, cwd=ROOT, env=env, check=True, creationflags=WINDOW | PRIORITY)


def developer_environment():
    if os.name != 'nt':
        raise ValueError('The desktop runtime uses the Windows Ninja configuration.')
    if shutil.which('cl.exe') and os.environ.get('INCLUDE') and os.environ.get('LIB'):
        return os.environ.copy()
    # Use the tools already selected in this checkout. Do not search for
    # or install another compiler. Keep SDK variables in this process only.
    cache = (RELEASE / 'CMakeCache.txt').read_text(encoding='utf8')
    compiler = re.search(r'^CMAKE_CXX_COMPILER:FILEPATH=(.+)$', cache, re.M)
    if compiler:
        for parent in Path(compiler[1]).parents:
            dev = parent / 'Common7/Tools/VsDevCmd.bat'
            if dev.is_file():
                env = os.environ.copy()
                env['REJAK_VS_TOOLS'] = str(dev)
                # Some editor consoles inherit a minimal Windows environment.
                system = Path(env['SYSTEMROOT'])
                env.setdefault('COMSPEC', str(system / 'System32/cmd.exe'))
                env.setdefault('PROGRAMFILES(X86)', str(system.parent / 'Program Files (x86)'))
                env.setdefault('PROGRAMFILES', str(system.parent / 'Program Files'))
                env.setdefault('PROGRAMDATA', str(system.parent / 'ProgramData'))
                installer = Path(env['PROGRAMFILES(X86)']) / 'Microsoft Visual Studio/Installer'
                if (installer / 'vswhere.exe').is_file():
                    env['PATH'] = str(installer) + os.pathsep + env['PATH']
                helper = 'cmd.exe /d /s /c "call "%REJAK_VS_TOOLS%" -no_logo -arch=amd64 -host_arch=amd64 >nul && set"'
                output = subprocess.check_output(helper, executable=env['COMSPEC'], env=env,
                                                 text=True, errors='replace', creationflags=WINDOW)
                for row in output.splitlines():
                    key, _, value = row.partition('=')
                    if key.upper() in ('INCLUDE', 'LIB', 'LIBPATH', 'PATH', 'WINDOWSSDKDIR', 'VCINSTALLDIR',
                                      'VCTOOLSINSTALLDIR', 'VCTOOLSVERSION', 'WINDOWSSDKVERSION'):
                        env[key.upper()] = value
                if not env.get('INCLUDE') or not env.get('LIB'):
                    raise ValueError('The selected developer environment is missing Windows SDK paths.')
                return env
    raise ValueError('Use the x64 Developer PowerShell for this build.')


def main():
    cli = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    cli.add_argument('game', choices=GAMES)
    cli.add_argument('command', nargs='*', help=PROMPT)
    args = cli.parse_args()
    lock = ROOT / 'out/rejak-dev' / (args.game + '.lock')
    try:
        inside_project(lock)
        with exclusive(lock):
            return serve(args)
    except (OSError, RuntimeError, ValueError) as error:
        print(error, file=sys.stderr)
        return 1


def serve(args):
    interactive = not args.command
    session = Session(args.game, interactive)
    if interactive:
        print(PROMPT)
    try:
        while True:
            words = input(f'{args.game}> ').split() if interactive else args.command
            if words and words[0].lower() in ('quit', 'exit'):
                break
            start = time.perf_counter()
            try:
                session.request(words)
            except (OSError, ValueError, RuntimeError, subprocess.CalledProcessError) as error:
                session.close()
                print(error, file=sys.stderr)
                if not interactive:
                    return 1
                continue
            print(f'{time.perf_counter() - start:.3f} s', flush=True)
            if not interactive:
                break
    except EOFError:
        pass
    except KeyboardInterrupt:
        return 130
    finally:
        session.close()
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
