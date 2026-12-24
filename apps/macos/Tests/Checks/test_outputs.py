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
        self.results = clean.OUT / "tests"
        self.addCleanup(override.stop)

    def test_repeat_and_lock(self):
        with clean.result_dir("hot") as folder:
            (folder / "raw.jsonl").write_text("old")
            with self.assertRaises(SystemExit), clean.locked():
                self.fail("concurrent owner")
        latest = self.results / "hot" / "raw.jsonl"
        with clean.result_dir("hot") as second:
            self.assertEqual(folder, second)
            self.assertEqual(list(second.iterdir()), [])
            self.assertEqual(latest.read_text(), "old")
            (second / "raw.jsonl").write_text("new")
        self.assertEqual(latest.read_text(), "new")
        self.assertFalse(second.exists())

    def test_initialization_failure(self):
        with clean.result_dir("hot") as folder:
            (folder / "raw.jsonl").write_text("old")
        for empty_log in [False, True]:
            with self.assertRaises(FileNotFoundError), clean.result_dir("hot") as temp:
                if empty_log:
                    (temp / "app.log").touch()
                raise FileNotFoundError("fixtures")
            self.assertEqual((self.results / "hot/raw.jsonl").read_text(), "old")
            self.assertEqual(set(p.name for p in self.results.iterdir()), {".lock", "hot"})

    def test_failed_runs_are_bounded_and_retryable(self):
        with clean.result_dir("hot") as folder:
            (folder / "raw.jsonl").write_text("old")
        for evidence in ["first", "second"]:
            with self.assertRaises(SystemExit), clean.result_dir("hot") as temp:
                (temp / "app.log").write_text(evidence)
                raise SystemExit(1)
            self.assertEqual((self.results / "hot/raw.jsonl").read_text(), "old")
            self.assertEqual((self.results / "hot.failed/app.log").read_text(), evidence)
            self.assertEqual(set(p.name for p in self.results.iterdir()), {".lock", "hot", "hot.failed"})
        with clean.result_dir("hot") as folder:
            (folder / "raw.jsonl").write_text("retry")
        self.assertEqual((self.results / "hot/raw.jsonl").read_text(), "retry")
        self.assertEqual((self.results / "hot.failed/app.log").read_text(), "second")

    def test_preserve_failures_and_changes(self):
        with self.assertRaises(RuntimeError), clean.result_dir("saves") as folder:
            raw = folder / "raw.jsonl"
            raw.write_text("failure")
            raise RuntimeError
        folder = self.results / "saves.failed"
        raw = folder / "raw.jsonl"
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

    def test_syntax_sample_is_scoped_and_protected(self):
        name = "语法高亮.md"
        with clean.result_dir("syntax") as temp:
            (temp / name).write_text("first")
        with clean.result_dir("syntax") as temp:
            (temp / name).write_text("second")
        sample = self.results / "syntax" / name
        self.assertEqual(sample.read_text(), "second")
        sample.write_text("edited")
        self.assertFalse(clean.clear(sample.parent, True))
        with self.assertRaises(SystemExit), clean.result_dir("syntax"):
            self.fail("overwrote edited sample")
        other = self.results / "hot"
        other.mkdir()
        (other / name).write_text("other")
        self.assertIsNone(clean.inventory(other))

    def test_mermaid_samples_stay_in_group(self):
        names = ("Mermaid 综合测试.md", "Mermaid 边界测试.md")
        with clean.result_dir("mermaid") as temp:
            for name in names:
                (temp / name).write_text("fixture")
        folder = self.results / "mermaid"
        self.assertEqual(set(clean.verified(folder, "passed")), set(names))
        (folder / names[1]).write_text("edited")
        self.assertFalse(clean.clear(folder, True))
        other = self.results / "syntax"
        other.mkdir()
        (other / names[1]).write_text("other")
        self.assertIsNone(clean.inventory(other))

    def test_legacy_empty_failure(self):
        with clean.locked() as root:
            legacy = root / "hot"
            legacy.mkdir()
            (legacy / clean.MARK).write_text('{"status":"failed","files":{}}')
        with clean.result_dir("hot") as temp:
            (temp / "raw.jsonl").write_text("retry")
        self.assertEqual(set(p.name for p in root.iterdir()), {".lock", "hot"})

    def test_publish_error_restores_previous(self):
        with clean.result_dir("hot") as temp:
            (temp / "raw.jsonl").write_text("old")
        rename = Path.rename

        def fail_publish(source, destination):
            if source == temp:
                raise OSError("publish failed")
            return rename(source, destination)

        with patch.object(Path, "rename", fail_publish), self.assertRaises(OSError):
            with clean.result_dir("hot") as temp:
                (temp / "raw.jsonl").write_text("new")
        self.assertEqual((self.results / "hot/raw.jsonl").read_text(), "old")
        self.assertEqual((temp / "raw.jsonl").read_text(), "new")

    def test_no_escape(self):
        document = self.root / "README.md"
        document.write_text("keep")
        with clean.result_dir("pdf") as folder:
            raw = folder / "raw.jsonl"
            raw.write_text("keep")
        folder = self.results / "pdf"
        raw = folder / "raw.jsonl"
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
