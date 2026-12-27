"""Exercise Darwin's real file and directory exchanges without compiling or opening an app."""
from contextlib import ExitStack
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import clean
if sys.platform == "darwin":
    from publish_build import move, publish


@unittest.skipUnless(sys.platform == "darwin", "requires renamex_np")
class PublicationTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        root = stack.enter_context(clean.locked())
        folder = stack.enter_context(tempfile.TemporaryDirectory(prefix="publish-", dir=root))
        self.dest = Path(folder) / "Glancy.app"
        self.info = self.dest.with_suffix(".build-info")
        self.app = self.dest.parent / "stage" / self.dest.name
        self.app.mkdir(parents=True)
        (self.app / "version").write_text("new")
        self.staged = self.app.parent / self.info.name
        self.staged.write_text("new")

    def previous(self):
        self.dest.mkdir()
        (self.dest / "version").write_text("old")
        self.info.write_text("old")

    def test_archive_destination_is_exclusive_even_if_empty_or_linked(self):
        self.dest.mkdir()
        with self.assertRaises(FileExistsError):
            move(self.app, self.dest, False)
        self.assertFalse(list(self.dest.iterdir()))
        self.dest.rmdir()
        self.dest.symlink_to("missing")
        with self.assertRaises(FileExistsError):
            move(self.app, self.dest, False)
        self.assertTrue(self.dest.is_symlink())
        self.dest.unlink()
        move(self.app, self.dest, False)
        self.assertEqual((self.dest / "version").read_text(), "new")
        self.assertFalse(self.app.exists())

    def test_existing_pair_is_replaced_together(self):
        self.previous()
        publish(self.app, self.dest, self.info)
        self.assertEqual((self.dest / "version").read_text(), "new")
        self.assertEqual(self.info.read_text(), "new")
        self.assertEqual((self.app / "version").read_text(), "old")
        self.assertEqual(self.staged.read_text(), "old")

    def test_directory_and_dangling_link_at_record_path_are_preserved(self):
        self.info.mkdir()
        (self.info / "keep").touch()
        with self.assertRaises(ValueError):
            publish(self.app, self.dest, self.info)
        self.assertFalse(self.dest.exists())
        self.assertTrue((self.info / "keep").is_file())
        self.info.rename(self.info.parent / "saved")
        self.info.symlink_to("missing")
        with self.assertRaises(ValueError):
            publish(self.app, self.dest, self.info)
        self.assertTrue(self.info.is_symlink())
        self.assertFalse(self.dest.exists())

    def test_record_move_failure_leaves_previous_pair(self):
        self.previous()
        self.staged.unlink()
        with self.assertRaises(FileNotFoundError):
            publish(self.app, self.dest, self.info)
        self.assertEqual((self.dest / "version").read_text(), "old")
        self.assertEqual(self.info.read_text(), "old")

    def test_app_move_failure_rolls_back_first_and_existing_record(self):
        # The missing source makes the second rename fail after the record was installed.
        self.app.rename(self.app.parent / "held")
        with self.assertRaises(FileNotFoundError):
            publish(self.app, self.dest, self.info)
        self.assertFalse(self.dest.exists())
        self.assertFalse(self.info.exists())
        self.assertEqual(self.staged.read_text(), "new")
        self.previous()
        with self.assertRaises(FileNotFoundError):
            publish(self.app, self.dest, self.info)
        self.assertEqual((self.dest / "version").read_text(), "old")
        self.assertEqual(self.info.read_text(), "old")
        self.assertEqual(self.staged.read_text(), "new")


if __name__ == "__main__":
    unittest.main()
