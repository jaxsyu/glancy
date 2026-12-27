"""Exercise version validation on private plist and build record copies."""
from contextlib import ExitStack
from pathlib import Path
import plistlib
import sys
import tempfile
import unittest

MACOS = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(MACOS / "Scripts"))
import build_version
import clean

SHORT = "CFBundleShortVersionString"
BUILD = "CFBundleVersion"


class BuildVersionTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        folder = stack.enter_context(clean.locked())
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory(dir=folder)))
        self.source = self.root / "Info.plist"
        self.source.write_bytes((MACOS / "Info.plist").read_bytes())
        self.fields = build_version.version(self.source)

    def test_missing_wrong_type_and_invalid_strings(self):
        for key, values in (
            (SHORT, [None, 1, "", "1.2", "1.2.3.4", "1.2.3-beta", "１.2.3", "1.2.3\n"]),
            (BUILD, [None, 1, True, "", "0", "01", "-1", "+1", "1.0", "１", " 1", "1\n"]),
        ):
            for value in values:
                with self.subTest(key=key, value=value):
                    fields = self.fields.copy()
                    if value is None:
                        del fields[key]
                    else:
                        fields[key] = value
                    self.source.write_bytes(plistlib.dumps(fields))
                    with self.assertRaisesRegex(ValueError, key):
                        build_version.version(self.source)

    def test_duplicate_key(self):
        data = plistlib.dumps(self.fields)
        extra = b"<key>CFBundleVersion</key><string>0</string>"
        self.source.write_bytes(data.replace(b"</dict>", extra + b"</dict>"))
        with self.assertRaisesRegex(ValueError, "duplicate key CFBundleVersion"):
            build_version.version(self.source)

    def test_bundle_and_record_must_match_source_and_product(self):
        release = self.root / ".build/release"
        release.mkdir(parents=True)
        for name in ("Glancy", "GlancyBench"):
            plist = self.root / "out" / f"{name}.app/Contents/Info.plist"
            plist.parent.mkdir(parents=True)
            plist.write_bytes(plistlib.dumps(self.fields))
            record = release / f"{name}.build-info"
            lines = "".join(f"{key}: {value}\n" for key, value in self.fields.items())
            record.write_text(f"Product: {name}\n{lines}Git commit: unknown\n")
        build_version.check_release(self.root)

        for name in ("Glancy", "GlancyBench"):
            plist = self.root / "out" / f"{name}.app/Contents/Info.plist"
            record = release / f"{name}.build-info"
            original = record.read_text()
            for key in self.fields:
                changed = {**self.fields, key: self.fields[key] + "1"}
                plist.write_bytes(plistlib.dumps(changed))
                with self.assertRaisesRegex(ValueError, name + r"\.app"):
                    build_version.check_release(self.root)
                plist.write_bytes(plistlib.dumps(self.fields))
            for key in ("Product", SHORT, BUILD, "Git commit"):
                line = next(s for s in original.splitlines(True) if s.startswith(key + ":"))
                for replacement in ("", line * 2, f"{key}: invalid\n"):
                    with self.subTest(name=name, key=key, replacement=replacement):
                        record.write_text(original.replace(line, replacement))
                        with self.assertRaisesRegex(ValueError, key):
                            build_version.check_release(self.root)
            record.write_text(original)


if __name__ == "__main__":
    unittest.main()
