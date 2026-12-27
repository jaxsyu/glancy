"""Exercise the same preference parser without opening windows or writing defaults."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "Scripts"))
import clean


class WindowSizeTests(unittest.TestCase):
    def test_frame_preference(self):
        with clean.locked() as tests, tempfile.TemporaryDirectory(dir=tests) as tmp:
            main = Path(tmp) / "main.swift"
            main.write_text("""
import AppKit
let normal = NSSize(width: 860, height: 710)
let small = NSSize(width: 640, height: 540)
let large = NSSize(width: 3840, height: 2160)
let saved = ["width": 1600.5, "height": 900]
let invalid: [[String: Any]?] = [
    nil, [:], ["width": 500], ["height": 520], ["width": "980", "height": 420],
    ["width": 359, "height": 400], ["width": 560, "height": 319],
    ["width": Double.nan, "height": 520], ["width": 560, "height": Double.infinity],
    ["width": 1e20, "height": 420]
]
for value in invalid {
    precondition(ReadingPreferences.windowFrame(value, fitting: large) == normal)
}
precondition(ReadingPreferences.windowFrame(nil, fitting: small) == small)
precondition(ReadingPreferences.windowFrame(saved, fitting: small) == small)
precondition(ReadingPreferences.windowFrame(saved, fitting: large) == NSSize(width: 1600.5, height: 900))
precondition(ReadingPreferences.windowFrame(["width": 360, "height": 320], fitting: large)
             == ReadingPreferences.minimumFrame)
""")
            sources = ROOT / "Sources/Glancy"
            binary = Path(tmp) / "check"
            subprocess.run(["swiftc", "-module-cache-path", ROOT / ".build/modules", sources / "L10n.swift",
                            sources / "ReadingPreferences.swift", main, "-o", binary], check=True)
            subprocess.run([binary], check=True)
