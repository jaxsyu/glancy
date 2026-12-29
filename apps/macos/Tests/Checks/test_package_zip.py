"""Local ZIP checks on temporary synthetic files only. Never use a release archive."""
from contextlib import ExitStack
from pathlib import Path
import stat
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import clean
import package_zip as package


class PackageTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        tests = stack.enter_context(clean.locked())
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory(dir=tests)))
        self.app = self.root / "Glancy.app"
        self.app.mkdir()
        self.file = self.app / "fixture"
        self.file.write_bytes(b"original")
        self.file.chmod(0o755)
        self.expected = package.manifest(self.app)
        self.path = self.root / "fixture.zip"

    def make_zip(self, extra=None):
        with zipfile.ZipFile(self.path, "w") as bundle:
            bundle.write(self.app, self.app.name)
            bundle.write(self.file, "Glancy.app/fixture")
            if extra:
                bundle.writestr(extra, b"x")

    def test_hidden_extra_and_noncanonical_paths(self):
        self.make_zip()
        package.check_zip(self.path, self.expected)
        for name in (".DS_Store", "Glancy.app/.hidden", "Glancy.dSYM/file", "__MACOSX/._Glancy",
                     "/Glancy.app/fixture", "Glancy.app//fixture", "Glancy.app/../escape"):
            with self.subTest(entry=name):
                self.make_zip(name)
                with self.assertRaisesRegex(ValueError, "unexpected or duplicate"):
                    package.check_zip(self.path, self.expected)
        with self.assertWarns(UserWarning):
            self.make_zip("Glancy.app/fixture")
        with self.assertRaisesRegex(ValueError, "duplicate"):
            package.check_zip(self.path, self.expected)

    def test_corruption_and_same_length_replacement(self):
        self.make_zip()
        self.path.write_bytes(self.path.read_bytes().replace(b"original", b"replaced"))
        with self.assertRaises(zipfile.BadZipFile):
            package.check_zip(self.path, self.expected)
        self.file.write_bytes(b"replaced")
        self.make_zip()
        with self.assertRaisesRegex(ValueError, "content mismatch"):
            package.check_zip(self.path, self.expected)

    def test_missing_entry_executable_bit_and_symlink(self):
        with zipfile.ZipFile(self.path, "w") as bundle:
            bundle.write(self.app, self.app.name)
        with self.assertRaisesRegex(ValueError, "missing ZIP"):
            package.check_zip(self.path, self.expected)
        for mode in (stat.S_IFREG | 0o644, stat.S_IFLNK | 0o755):
            with zipfile.ZipFile(self.path, "w") as bundle:
                bundle.write(self.app, self.app.name)
                entry = zipfile.ZipInfo("Glancy.app/fixture")
                entry.external_attr = mode << 16
                bundle.writestr(entry, b"original")
            with self.assertRaisesRegex(ValueError, "type or permissions"):
                package.check_zip(self.path, self.expected)

    @unittest.skipUnless(sys.platform == "darwin", "requires ditto and renamex_np")
    def test_reject_app_and_preserve_existing_output_on_failure(self):
        dist = self.root / "dist"
        with self.assertRaisesRegex(ValueError, "unexpected archive entry"):
            package.package(self.app)
        # Simulate only the upstream archive check. Real unpacking and bundle
        # validation must reject the incomplete fixture and clean up its stage.
        info = {"CFBundleShortVersionString": "2.3.4", "CFBundleVersion": "56"}
        digest = self.expected["Glancy.app/fixture"][2]
        contents = self.app / "Contents"
        contents.mkdir()
        receipt = "Git commit: " + "a" * 40 + "\nArchitecture: arm64\n"
        for name in package.check_bundle.EXECUTABLES:
            binary = contents / name
            binary.parent.mkdir(parents=True, exist_ok=True)
            binary.write_bytes(self.file.read_bytes())
            receipt += f"{digest}  {name}\n"
        (self.root / "Glancy.build-info").write_text(receipt)
        previous = dist / "internal-Glancy-2.3.4-macOS-arm64-build56"
        previous.mkdir(parents=True)
        (previous / "keep").write_bytes(b"keep")
        with patch.object(package, "DIST", dist), \
                patch.object(package, "script_revision", return_value=("b" * 40, "c" * 40)), \
                patch.object(package.check_archive, "verify", return_value=info):
            with self.assertRaises(FileExistsError):
                package.package(self.root)
            previous = previous.rename(dist / "old")
            with self.assertRaisesRegex(ValueError, "unexpected entry"):
                package.package(self.root)
        self.assertEqual(list(dist.iterdir()), [previous])
        self.assertEqual((previous / "keep").read_bytes(), b"keep")
