"""Resolve local links and check file identity. No launches or network."""
from pathlib import Path
import subprocess
import tempfile

from clean import locked

root = Path(__file__).resolve().parents[1]
sources = root / "Sources/Glancy"
with locked() as tests, tempfile.TemporaryDirectory(prefix="attachment-", dir=tests) as temp:
    binary = Path(temp) / "AttachmentChecks"
    subprocess.run(["swiftc", "-module-cache-path", ".build/modules", "-I", ".build/release",
                    "-I", ".build/swift-cmark/src/include", "-L", ".build/release", "-lReader",
                    *[sources / (name + ".swift") for name in
                      ("LocalAttachment", "ExternalApplication", "LocalImage", "ImageThumbnail", "LocalFile", "L10n", "ReadingPreferences")],
                    "Tests/AttachmentChecks/main.swift", "-o", binary], check=True, cwd=root)
    subprocess.run([binary, temp, root.parents[1]], check=True)
