"""Run the position store on synthetic records in a fresh, locked test directory."""
import argparse
from pathlib import Path
import platform
import plistlib
import subprocess
import tempfile
import uuid

from clean import locked

parser = argparse.ArgumentParser()
parser.add_argument("--bench", action="store_true", help="check the GlancyBench build and storage namespace")
parser.add_argument("--keychain", action="store_true", help="also create, reopen and remove a unique local test key")
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
app = "GlancyBench" if args.bench else "Glancy"
identifier = plistlib.loads((root / f"out/{app}.app/Contents/Info.plist").read_bytes())["CFBundleIdentifier"]
flags = ["-D", "GLANCY_BENCH"] if args.bench else []
with locked() as tests, tempfile.TemporaryDirectory(prefix="history-", dir=tests) as tmp:
    binary = Path(tmp) / "HistoryChecks"
    sources = root / "Sources/Glancy"
    subprocess.run(["swiftc", *flags, "-target", f"{platform.machine()}-apple-macosx13.0", "-O",
                    "-whole-module-optimization", "-module-cache-path", ".build/modules",
                    "-I", ".build/release", "-I", ".build/swift-cmark/src/include",
                    "-L", ".build/release", "-lReader", sources / "PDFReader.swift",
                    sources / "PDFHighlights.swift",
                    *sorted(sources.glob("ReadingHistory*.swift")),
                    *sorted((root / "Tests/HistoryChecks").glob("*.swift")), "-o", binary],
                   cwd=root, check=True)
    subprocess.run(["codesign", "--force", "--sign", "-", binary], check=True)
    subprocess.run([binary, tmp, identifier], check=True)
    if args.keychain:
        service = str(uuid.uuid4())
        try:
            for action in ("create", "read"):
                subprocess.run([binary, tmp, action, service], check=True, timeout=20)
        finally:
            subprocess.run([binary, tmp, "delete", service], check=True, timeout=20)
