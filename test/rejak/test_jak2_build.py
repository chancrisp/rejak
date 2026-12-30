"""Fast cache checks for the Jak II build driver. No game data or tools required."""

import importlib.util
import json
import unittest
from pathlib import Path
from unittest.mock import Mock, patch


script = Path(__file__).resolve().parents[2] / "scripts/rejak/Build-Jak2-Game.py"
spec = importlib.util.spec_from_file_location("jak2_build", script)
build = importlib.util.module_from_spec(spec)
spec.loader.exec_module(build)


class BuildCacheTests(unittest.TestCase):
    def setUp(self):
        self.src = {"menu.gc": (88, 1_000_000_000), "game.gp": (21, 500),
                    "compiler.dll": (720, 300), "kernel-defs.gc": (16, 200)}
        self.dst = {"menu.o": (320, 1_000_001_000), "GAME.CGO": (1024, 1_000_002_000)}
        self.cache = Mock()
        pending = self.cache.with_suffix.return_value
        with patch.object(build.os, "replace") as replace:
            build.remember(self.cache, self.src, self.dst)
            replace.assert_called_once_with(pending, self.cache)
        self.cache.read_text.return_value = pending.write_text.call_args.args[0]

    def recover(self, src=None, dst=None):
        return build.recover(self.cache, self.src if src is None else src,
                             self.dst if dst is None else dst, Path("obj"))

    def test_same_second_save_needs_an_edit(self):
        self.assertEqual(self.recover(), self.src)
        edited = dict(self.src, **{"menu.gc": (88, 1_000_003_000)})
        with patch.object(build.os.path, "isfile", return_value=True), \
                patch.object(build.os, "stat", return_value=Mock(st_mtime_ns=1_000_001_000)):
            previous = self.recover(src=edited)
            self.assertEqual(previous, self.src)
            self.assertNotEqual(edited, previous)
            edited["menu.gc"] = (88, 1_000_000_500)
            self.assertIsNone(self.recover(src=edited))

    def test_external_output_changes_require_fresh_build(self):
        for dst in ({}, {"menu.o": self.dst["menu.o"]},
                    {**self.dst, "other.o": (5, 6)},
                    {**self.dst, "GAME.CGO": (1024, 1_000_002_001)}):
            self.assertIsNone(self.recover(dst=dst))

    def test_new_files_bootstrap_tool_or_backdated_source_require_fresh_build(self):
        for name in ("new.gc", "kernel-defs.gc", "game.gp", "compiler.dll"):
            self.assertIsNone(self.recover(src={**self.src, name: (99, 1_000_004_000)}))
        self.assertIsNone(self.recover(src={**self.src, "menu.gc": (88, 900)}))
        self.assertIsNone(self.recover(src={k: v for k, v in self.src.items() if k != "menu.gc"}))

    def test_unreadable_or_modified_cache_is_a_miss(self):
        snapshot = json.loads(self.cache.read_text.return_value)
        snapshot["sources"]["menu.gc"][1] += 1
        for data in (json.dumps(snapshot), "", '{"digest":', "0" * 64, "null", "{}"):
            self.cache.read_text.return_value = data
            self.assertIsNone(self.recover())
        self.cache.read_text.side_effect = FileNotFoundError
        self.assertIsNone(self.recover())


if __name__ == "__main__":
    unittest.main()
