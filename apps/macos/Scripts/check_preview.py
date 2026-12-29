"""Check the extension's native layout and file boundary without registering a bundle."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile

from clean import locked

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--render", action="store_true", help="also render light and dark test views on a Mac desktop")
args = parser.parse_args()
with locked() as tests, tempfile.TemporaryDirectory(prefix="preview-", dir=tests) as tmp:
    binary = Path(tmp) / "PreviewChecks"
    # The command-line test bundle otherwise draws raw localization keys.
    shutil.copyfile(root / "Preview/zh-Hans.lproj/Localizable.strings", Path(tmp) / "Localizable.strings")
    subprocess.run(["swiftc", "-O", "-whole-module-optimization", "-module-cache-path", ".build/modules",
                    "-I", ".build/release", "-I", ".build/swift-cmark/src/include",
                    "-L", ".build/release", "-lReader", "Sources/Glancy/LocalFile.swift",
                    "Sources/Glancy/MarkdownBase.swift", "Sources/Glancy/ImageThumbnail.swift",
                    *sorted((root / "Sources/Preview").glob("*.swift")),
                    "Tests/PreviewChecks/main.swift", "-o", binary], check=True, cwd=root)
    command = [binary, Path(tmp).resolve()]
    if args.render:
        output = tests / "preview"
        if output.is_symlink():
            raise SystemExit("unexpected preview output symlink")
        output.mkdir(exist_ok=True)
        command.append(output.resolve())
    subprocess.run(command, check=True, cwd=root, timeout=40)
