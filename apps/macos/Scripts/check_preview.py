"""Check the native preview and its signed private services without installing an extension."""
import argparse
import json
from pathlib import Path
import plistlib
import shutil
import subprocess
import tempfile

from check_bundle import ENGINE, PREVIEW, WEB_IMAGES, check
from clean import locked
from syntax import CASES

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--render", action="store_true", help="also render light and dark test views on a Mac desktop")
parser.add_argument("--idle", action="store_true", help="check idle renderer retirement and relaunch (about 25 seconds)")
args = parser.parse_args()
app = root / "out/Glancy.app"
check(app)
with locked() as tests, tempfile.TemporaryDirectory(prefix="preview-", dir=tests) as tmp:
    # A disposable host exercises the signed services using offline fixtures.
    # It declares no document types, extension or recent items.
    folder = Path(tmp).resolve()
    contents = folder / "PreviewChecks.app/Contents"
    binary = contents / "MacOS/PreviewChecks"
    binary.parent.mkdir(parents=True)
    (contents / "Resources").mkdir()
    (contents / "Info.plist").write_bytes(plistlib.dumps(dict(
        CFBundleExecutable=binary.name, CFBundlePackageType="APPL",
        CFBundleIdentifier="org.glancy.preview.checks", LSUIElement=True)))
    shutil.copyfile(root / "Preview/zh-Hans.lproj/Localizable.strings", contents / "Resources/Localizable.strings")
    for component in (ENGINE, WEB_IMAGES):
        service = (app / "Contents" / PREVIEW / component).parent
        shutil.copytree(service, contents / "XPCServices" / service.name)
    shared = (root / "Preview/Sources.txt").read_text().split()
    subprocess.run(["swiftc", "-O", "-whole-module-optimization", "-module-cache-path", ".build/modules",
                    "-D", "GLANCY_PREVIEW", "-I", ".build/release", "-I", ".build/swift-cmark/src/include",
                    "-L", ".build/release", "-lReader", "Sources/PreviewEngine/Interface.swift",
                    "Sources/PreviewWebImages/WebImagesInterface.swift",
                    *(root / "Sources/Glancy" / (name + ".swift") for name in shared),
                    *sorted((root / "Sources/Preview").glob("*.swift")),
                    "Tests/PreviewChecks/main.swift", "-o", binary], check=True, cwd=root)
    subprocess.run(["codesign", "--force", "--sign", "-", contents.parent], check=True)
    subprocess.run(["codesign", "--verify", "--strict", "--deep", contents.parent], check=True)
    (folder / "syntax.json").write_text(json.dumps(CASES))
    samples = root.parents[1] / "docs/design/samples"
    for name in ("Mermaid 综合测试.md", "数学公式综合测试.md", "HTML 综合测试.md", "表格综合测试.md"):
        shutil.copyfile(samples / name, folder / name)
    command = [binary, folder]
    if args.render:
        output = tests / "preview"
        if output.is_symlink():
            raise SystemExit("unexpected preview output symlink")
        output.mkdir(exist_ok=True)
        command.append(output.resolve())
    if args.idle:
        command.append("--idle")
    subprocess.run(command, check=True, cwd=root, timeout=95 if args.idle else 60)
