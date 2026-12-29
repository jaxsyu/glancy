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
parser.add_argument("--keychain", action="store_true", help="also test relaunch, rebuild and lock in a temporary keychain")
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
app = "GlancyBench" if args.bench else "Glancy"
identifier = plistlib.loads((root / f"out/{app}.app/Contents/Info.plist").read_bytes())["CFBundleIdentifier"]
flags = ["-D", "GLANCY_BENCH"] if args.bench else []
with locked() as tests, tempfile.TemporaryDirectory(prefix="history-", dir=tests) as tmp:
    binary = Path(tmp) / "HistoryChecks"
    sources = root / "Sources/Glancy"
    service = str(uuid.uuid4())
    compile_checks = [
        "swiftc", *flags, "-target", f"{platform.machine()}-apple-macosx13.0", "-O",
        "-whole-module-optimization", "-module-cache-path", ".build/modules",
        "-I", ".build/release", "-I", ".build/swift-cmark/src/include",
        "-L", ".build/release", "-lReader", sources / "L10n.swift",
        sources / "PDFReader.swift", sources / "PDFStaticCopy.swift", sources / "PDFHighlights.swift",
        *sorted(sources.glob("ReadingHistory*.swift")), *sorted((root / "Tests/HistoryChecks").glob("*.swift")),
    ]

    def build(output):
        subprocess.run([*compile_checks, "-module-name", output.name, "-o", output], cwd=root, check=True)
        subprocess.run(["codesign", "--force", "--sign", "-", "--identifier",
                        "org.glancy.history-check." + service, output], check=True)

    build(binary)
    subprocess.run([binary, tmp, identifier], check=True)
    if args.keychain:
        rebuilt = Path(tmp) / "RebuiltChecks"
        build(rebuilt)
        password = uuid.uuid4().hex.encode()

        def run(action):
            executable = rebuilt if action == "rebuilt" else binary
            subprocess.run([executable, tmp, action, service], input=password, check=True, timeout=20)

        try:
            for action in ("create", "read", "rebuilt", "locked", "read"):
                run(action)
        finally:
            run("delete")
