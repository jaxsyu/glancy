"""Exercise the Release recent-file format and migration with an isolated, in-memory registry."""
from pathlib import Path
import shutil
import subprocess
import tempfile

from clean import locked

root = Path(__file__).resolve().parents[1]
with locked() as tests, tempfile.TemporaryDirectory(prefix="recent-", dir=tests) as tmp:
    binary = Path(tmp) / "RecentChecks"
    # Same-file extension for the private restore lifecycle. Keep the production
    # source verbatim and leave all stand-ins out of both application targets.
    controller = Path(tmp) / "RecentDocuments.swift"
    controller.write_bytes((root / "Sources/Glancy/RecentDocuments.swift").read_bytes() + b"\n" +
                           (root / "Tests/RecentChecks/Migration.swift").read_bytes())
    subprocess.run(["swiftc", "-O", "-module-cache-path", ".build/modules",
                    "Sources/Glancy/LocalFile.swift", "Sources/Glancy/RecentFile.swift",
                    controller, "Tests/RecentChecks/main.swift",
                    "-o", binary], cwd=root, check=True)
    # Keep the signing identifier fixed. A different signed flag gives the
    # two isolated executables different code identities without a second build.
    previous = Path(tmp) / "EarlierChecks"
    shutil.copy2(binary, previous)
    sign = ["codesign", "--force", "--sign", "-", "--identifier", "org.glancy.recent-check"]
    subprocess.run([*sign, "--options", "runtime", previous], check=True)
    subprocess.run([*sign, binary], check=True)
    subprocess.run([previous, tmp, "--save-owner"], check=True, timeout=10)
    subprocess.run([binary, tmp], check=True, timeout=30)
