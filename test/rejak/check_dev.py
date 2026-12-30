"""Focused checks for ReJak's private Windows build workflow. No game or save access."""
from contextlib import redirect_stdout
from io import StringIO
import os
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'scripts/rejak'))
import dev
from build_cache import PackageIndex, check_archive, checksum, exclusive


def archive(payload=b'first', name=b'GAME.CGO'):
    header = struct.pack('<I60s', 1, name)
    return header + struct.pack('<I60s', len(payload), b'test') + payload.ljust((len(payload) + 15) & ~15, b'\0')


class BuildChecks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        scratch = ROOT / 'out/rejak-dev/checks'
        dev.inside_project(scratch)
        scratch.mkdir(parents=True, exist_ok=True)
        cls.root = Path(tempfile.mkdtemp(dir=scratch))

    def test_targets(self):
        self.assertEqual(dev.package('game'), 'GAME.CGO')
        self.assertEqual(dev.package('dmi'), 'DMI.DGO')
        for token in ('../evil', 'game.cgo")', ':quit', 'game dmi', '', r'a\b', 'a.o', 'c:temp'):
            with self.assertRaises(ValueError):
                dev.package(token)

    @unittest.skipUnless(dev.GOALC.is_file(), 'Requires the local Release GOAL compiler')
    def test_level_dependencies(self):
        # Building all maps in order can hide a missing definition. Query each
        # map's own inputs without compiling any game content.
        checks = {
            'jak2': [('FOR', 'bot-h', 'sig-h'), ('STA', 'ctywide-tasks', 'stadium-scenes')],
            'jak3': [('WCB', 'enemy-h', 'dm-flyer'),
                     ('DESBATTL', 'vehicle-manager', 'mh-flyer'),
                     ('DESBATTL', 'race-manager', 'wvehicle-race'),
                     ('DESBATTL', 'wasall-tasks', 'scorpion-gun'),
                     ('LCTYBLOW', 'ctywide-part', 'blow-tower-part'),
                     ('LCTYBLOW', 'bombbot', 'cty-blow-tower'),
                     ('LFORM', 'vehicle-h', 'dp-bipedal'),
                     ('LFORM', 'krimson-wall', 'bombbot')],
        }
        for game, edges in checks.items():
            session = dev.Session(game)
            with exclusive(session.output.with_suffix('.lock')):
                try:
                    session.start()
                    for level, dependency, consumer in edges:
                        with self.subTest(game=game, level=level, dependency=dependency):
                            graph = session.send(':inputs iso/' + dev.package(level))
                            units = [Path(line[7:].partition('\t')[0]).stem
                                     for line in graph.decode().splitlines() if line.startswith('[unit] ')]
                            self.assertIn(dependency, units)
                            self.assertIn(consumer, units)
                            self.assertLess(units.index(dependency), units.index(consumer))
                finally:
                    session.close()

    def test_ownership(self):
        path = self.root / 'jak1.lock'
        with exclusive(path):
            with self.assertRaises(RuntimeError):
                with exclusive(path):
                    self.fail('Two writers acquired the same project')
        with exclusive(path):
            pass

    def test_read_only_hit(self):
        root = self.root
        (root / 'goal_src').mkdir()
        source = root / 'goal_src/test.gc'
        source.write_bytes(b'one')
        exe = root / 'goalc.exe'
        exe.write_bytes(b'first tool')
        product = root / 'A.DGO'
        product.write_bytes(b'first result')
        index = PackageIndex(root, root, exe, product)
        paths = ['goal_src/test.gc']
        digest = index.inputs_digest(paths)
        index.save(paths, digest)
        self.assertTrue(index.valid())
        stamp = source.stat().st_mtime_ns
        source.write_bytes(b'two')
        os.utime(source, ns=(stamp, stamp))
        self.assertFalse(index.valid(), 'Backdated content was reused')
        with self.assertRaises(RuntimeError):
            index.save(paths, digest)
        source.write_bytes(b'one')
        product.write_bytes(b'bad')
        self.assertFalse(index.valid())
        product.write_bytes(b'first result')
        exe.write_bytes(b'new tool')
        self.assertFalse(index.valid())
        index.path.write_bytes(b'{')
        self.assertFalse(index.valid())

    def test_staging(self):
        root = self.root
        a, b = root / 'a/GAME.CGO', root / 'b/GAME.CGO'
        a.parent.mkdir()
        b.parent.mkdir()
        a.write_bytes(archive(b'next'))
        b.write_bytes(archive())
        other = root / 'shared.CGO'
        os.link(b, other)
        original = {b: checksum(b)}
        with patch.object(dev, 'ROOT', root), patch.object(dev, 'busy_game', return_value=None):
            with self.assertRaises(ValueError):
                dev.apply_outputs([(a, b)], {b: 'not the original'})
            self.assertEqual(b.read_bytes(), archive())
            dev.apply_outputs([(a, b)], original)
            self.assertEqual(other.read_bytes(), archive())
            self.assertEqual(b.read_bytes(), archive(b'next'))
            backup = root / 'out/rejak-dev/before' / original[b] / 'b/GAME.CGO'
            self.assertEqual(backup.read_bytes(), archive())
            a.write_bytes(archive(b'broken')[:-1])
            with self.assertRaises(ValueError):
                dev.apply_outputs([(a, b)], {b: checksum(b)})
            self.assertEqual(b.read_bytes(), archive(b'next'))
        for bad in (b'', archive()[:-20], archive() + b'extra', b'\xff' * 64):
            a.write_bytes(bad)
            with self.assertRaises(ValueError):
                check_archive(a)

    def test_shared_script(self):
        root = self.root / 'shared'
        (root / 'goal_src/jak3').mkdir(parents=True)
        (root / 'goal_src/common').mkdir()
        src = root / 'goal_src/common/last-seed.gc'
        src.write_bytes(b'sun')
        compiler = root / 'goalc.exe'
        compiler.write_bytes(b'tool')
        out = root / 'GAME.CGO'
        out.write_bytes(archive())
        index = PackageIndex(root, root, compiler, out)
        graph = b'[input] goal_src/jak3/../common/last-seed.gc\r\n'
        paths = index.graph_files(graph + b'[input] goal_src/common/last-seed.gc\n')
        self.assertEqual(paths, ['goal_src/common/last-seed.gc'])
        index.save(paths, index.inputs_digest(paths))
        self.assertTrue(index.valid())
        src.write_bytes(b'rain')
        self.assertFalse(index.valid())
        self.assertFalse(index.graph_files(graph + b'[uncached] iso/TEMX.DGO'))
        self.assertFalse(index.graph_files(b'[input] goal_src/jak3/../../outside.gc'))
        self.assertIsNone(index.inputs_digest(['goal_src/../outside.gc']))

    def test_packages_reusable_in_any_order(self):
        root = self.root / 'group'
        src = root / 'goal_src'
        src.mkdir(parents=True)
        for name in ('common', 'game', 'drill'):
            (src / (name + '.gc')).write_bytes(name.encode())
        exe = root / 'goalc.exe'
        exe.write_bytes(b'tool')
        with patch.object(dev, 'ROOT', root), patch.object(dev, 'GOALC', exe), redirect_stdout(StringIO()):
            session = dev.Session('jak2')
            iso = session.output / 'out/jak2/iso'
            iso.mkdir(parents=True)
            game, drill = iso / 'GAME.CGO', iso / 'DMI.DGO'
            game.write_bytes(archive())
            drill.write_bytes(archive(name=b'DMI.DGO'))
            common = b'[input] goal_src/common.gc\n'
            replies = {
                ':inputs iso/GAME.CGO': common + b'[input] goal_src/game.gc\n',
                ':inputs iso/DMI.DGO': common + b'[input] goal_src/drill.gc\n',
                'iso/GAME.CGO iso/DMI.DGO': b'Successfully built all 2 targets',
            }
            with patch.object(session, 'start') as start, patch.object(session, 'send', side_effect=replies.__getitem__):
                session.request(['GAME', 'DMI'])
                start.assert_called_once()
            with patch.object(dev.Session, 'start', side_effect=AssertionError('Unnecessary compile')):
                for targets in (['GAME'], ['DMI'], ['DMI', 'GAME'], ['GAME', 'DMI']):
                    dev.Session('jak2').request(targets)
                stamp = (src / 'drill.gc').stat().st_mtime_ns
                (src / 'drill.gc').write_bytes(b'other')
                os.utime(src / 'drill.gc', ns=(stamp, stamp))
                dev.Session('jak2').request(['GAME'])
            a = PackageIndex(root, session.output, exe, game)
            b = PackageIndex(root, session.output, exe, drill)
            self.assertFalse(b.valid())
            (src / 'drill.gc').write_bytes(b'drill')
            self.assertTrue(b.valid())
            game.write_bytes(archive(b'unexpected'))
            self.assertFalse(a.valid())
            self.assertTrue(b.valid())
            game.write_bytes(archive())
            (src / 'common.gc').write_bytes(b'changed')
            self.assertFalse(a.valid())
            self.assertFalse(b.valid())

    def test_busy_before_compile(self):
        with patch.object(dev, 'busy_game', return_value='ReJak.exe'), patch.object(dev.Session, 'compile') as compile_game:
            with self.assertRaisesRegex(RuntimeError, 'ReJak.exe'):
                dev.Session('jak1').request(['use', 'GAME'])
            compile_game.assert_not_called()

    def test_restore_stops_at_first_changed_unit(self):
        root = self.root / 'reuse'
        scratch = root / 'jak2'
        obj = scratch / 'out/jak2/obj'
        obj.mkdir(parents=True)
        src = root / 'goal_src'
        src.mkdir()
        exe = root / 'goalc.exe'
        exe.write_bytes(b'compiler')
        output = scratch / 'GAME.CGO'
        output.write_bytes(archive())
        (src / 'setup.gc').write_bytes(b'bootstrap')
        (src / 'game.gp').write_bytes(b'recipe')
        graph = ('[input] goal_src/setup.gc\n[bootstrap] goal_src/setup.gc\n'
                 '[input] goal_src/game.gp\n')
        for name in ('lib', 'world', 'chapter'):
            (src / (name + '.gc')).write_bytes(name.encode())
            (obj / (name + '.o')).write_bytes(name.upper().encode())
            graph += (f'[input] goal_src/{name}.gc\n'
                      f'[unit] goal_src/{name}.gc\tout/jak2/obj/{name}.o\n')
        index = PackageIndex(root, scratch, exe, output)
        paths = index.graph_files(graph.encode())
        index.save(paths, index.inputs_digest(paths))

        def reuse():
            hashes = {}
            index.inputs_digest(paths, hashes)
            return index.reusable(paths, hashes)

        self.assertEqual(reuse(), 3)
        (src / 'chapter.gc').write_bytes(b'edit')
        self.assertEqual(reuse(), 2)
        (obj / 'world.o').write_bytes(b'unexpected')
        self.assertEqual(reuse(), 1)
        (obj / 'world.o').write_bytes(b'WORLD')
        for path in (src / 'game.gp', src / 'setup.gc', exe, output):
            old = path.read_bytes()
            path.write_bytes(b'changed')
            self.assertEqual(reuse(), 0, path)
            path.write_bytes(old)
        self.assertEqual(reuse(), 2)
        index.graph_files(graph.replace('out/jak2/obj/', 'out/jak1/obj/').encode())
        self.assertEqual(reuse(), 0)


if __name__ == '__main__':
    unittest.main()
