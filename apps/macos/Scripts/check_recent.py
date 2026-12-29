"""Exercise the Release recent-file format with a disposable directory and no AppKit."""
from pathlib import Path
import subprocess
import tempfile

from clean import locked

root = Path(__file__).resolve().parents[1]
with locked() as tests, tempfile.TemporaryDirectory(prefix="recent-", dir=tests) as tmp:
    binary = Path(tmp) / "RecentChecks"
    subprocess.run(["swiftc", "-O", "-module-cache-path", ".build/modules",
                    "Sources/Glancy/RecentFile.swift", "Tests/RecentChecks/main.swift",
                    "-o", binary], cwd=root, check=True)
    subprocess.run([binary, tmp], check=True)
