"""Exercise the test output lifecycle entirely in a temporary project."""
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import clean


class OutputTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        override = patch.object(clean, "OUT", self.root / "out")
        override.start()
        self.addCleanup(override.stop)

    def test_repeat_and_lock(self):
        with clean.result_dir("hot") as folder:
            (folder / "raw.jsonl").write_text("old")
            with self.assertRaises(SystemExit), clean.locked():
                self.fail("concurrent owner")
        with clean.result_dir("hot") as second:
            self.assertEqual(folder, second)
            self.assertEqual(list(second.iterdir()), [])

    def test_preserve_failures_and_changes(self):
        with self.assertRaises(RuntimeError), clean.result_dir("saves") as folder:
            raw = folder / "raw.jsonl"
            raw.write_text("failure")
            raise RuntimeError
        self.assertFalse(clean.clear(folder, True))
        self.assertTrue(clean.clear(folder, False, True))
        self.assertEqual(raw.read_text(), "failure")
        raw.write_text("edited")
        self.assertFalse(clean.clear(folder, True, True))
        raw.write_text("failure")
        extra = folder / "notes.md"
        extra.touch()
        self.assertFalse(clean.clear(folder, True, True))
        extra.unlink()
        self.assertTrue(clean.clear(folder, True, True))
        self.assertFalse(folder.exists())

    def test_no_escape(self):
        document = self.root / "README.md"
        document.write_text("keep")
        with clean.result_dir("pdf") as folder:
            raw = folder / "raw.jsonl"
            raw.write_text("keep")
        raw.unlink()
        raw.symlink_to(document)
        self.assertFalse(clean.clear(folder, True))
        self.assertTrue(raw.is_symlink())
        (folder.parent / "hot").symlink_to(folder)
        with self.assertRaises(SystemExit), clean.result_dir("hot"):
            self.fail("linked output")
        with self.assertRaises(ValueError), clean.result_dir("../Sources"):
            self.fail("non-whitelisted group")
        self.assertEqual(document.read_text(), "keep")


if __name__ == "__main__":
    unittest.main()
