"""Inspect one signed Glancy bundle. Never run the app or any of its helpers."""
import argparse
import os
from pathlib import Path
import plistlib
import re
import subprocess
import sys

from build_version import read_info

HELPERS = ("GlancySyntax", "GlancyDiagram", "GlancyMath")
PREVIEW = "PlugIns/GlancyPreview.appex/Contents"
ENGINE = "XPCServices/GlancyPreviewEngine.xpc/Contents"
WEB_IMAGES = "XPCServices/GlancyPreviewWebImages.xpc/Contents"
ENGINE_FILES = ("Info.plist", "_CodeSignature/CodeResources", "MacOS/GlancyPreviewEngine",
                "Resources/mathFonts.bundle/latinmodern-math.otf", "Resources/mathFonts.bundle/latinmodern-math.plist")
WEB_IMAGE_FILES = ("Info.plist", "_CodeSignature/CodeResources", "MacOS/GlancyPreviewWebImages")
PREVIEW_FILES = ("Info.plist", "_CodeSignature/CodeResources", "MacOS/GlancyPreview",
                 "Resources/en.lproj/Localizable.strings", "Resources/zh-Hans.lproj/Localizable.strings",
                 *(f"{ENGINE}/{item}" for item in ENGINE_FILES),
                 *(f"{WEB_IMAGES}/{item}" for item in WEB_IMAGE_FILES))
EXECUTABLES = ("MacOS/Glancy", *(f"Helpers/{name}" for name in sorted(HELPERS)), f"{PREVIEW}/MacOS/GlancyPreview",
               f"{PREVIEW}/{ENGINE}/MacOS/GlancyPreviewEngine", f"{PREVIEW}/{WEB_IMAGES}/MacOS/GlancyPreviewWebImages")
RESOURCES = (
    "Glancy.icns",
    "en.lproj/Localizable.strings", "zh-Hans.lproj/Localizable.strings",
    "Glancy-LICENSE.txt", "LICENSE.txt", "NOTICE.txt", "COPYING", "SwiftMath-LICENSE.txt",
    "Prism-LICENSE.txt", "Mermaid-LICENSE.txt",
    "mathFonts.bundle/latinmodern-math.otf", "mathFonts.bundle/latinmodern-math.plist",
)


def tool(*args):
    result = subprocess.run(args, capture_output=True, text=True, errors="replace")
    if result.returncode:
        raise ValueError(f"{args[0]} {args[-1]}: {result.stderr.strip() or result.stdout.strip()}")
    return result.stderr if args[0] == "codesign" else result.stdout


def layout(app, bench=False):
    if app.suffix != ".app":
        raise ValueError(f"expected an .app directory: {app}")
    files = {"Info.plist", "_CodeSignature/CodeResources", "MacOS/Glancy"}
    files.update("Helpers/" + name for name in HELPERS)
    files.update("Resources/" + name for name in RESOURCES)
    if not bench:
        files.update(PREVIEW + "/" + name for name in PREVIEW_FILES)
    expected = {app / "Contents" / name for name in files}
    directories = {parent for f in expected for parent in f.parents if parent.is_relative_to(app)}
    allowed = expected | directories
    for directory in sorted(directories):
        if directory.is_symlink() or not directory.is_dir():
            raise ValueError(f"missing directory or unexpected symlink: {directory}")
        for item in directory.iterdir():
            if item.is_symlink() or item not in allowed:
                raise ValueError(f"unexpected entry or symlink: {item}")
    for item in sorted(expected):
        if not item.is_file() or not item.stat().st_size:
            raise ValueError(f"missing, empty or irregular file: {item}")
        if item.parent.name in ("Helpers", "MacOS") and not os.access(item, os.X_OK):
            raise ValueError(f"not executable: {item}")


def identity(plist, bench):
    info = read_info(plist)
    expected = {
        "CFBundleIdentifier": "org.glancy.reader.bench" if bench else "org.glancy.reader",
        "CFBundleName": "GlancyBench" if bench else "Glancy",
        "CFBundleIconFile": "Glancy.icns",
        "CFBundleDevelopmentRegion": "en",
        "CFBundleExecutable": "Glancy", "CFBundlePackageType": "APPL",
        "NSPrincipalClass": "NSApplication", "LSMinimumSystemVersion": "13.0",
    }
    for key, value in expected.items():
        if info.get(key) != value:
            raise ValueError(f"{plist}: expected {key} = {value}")
    for key in ("LSMinimumSystemVersionByArchitecture", "LSEnvironment"):
        if key in info:
            raise ValueError(f"{plist}: unexpected launch override {key}")
    if bench:
        for key in ("CFBundleDocumentTypes", "UTImportedTypeDeclarations", "UTExportedTypeDeclarations"):
            if key in info:
                raise ValueError(f"Bench declares {key}")
    else:
        documents = info.get("CFBundleDocumentTypes")
        if not isinstance(documents, list) or len(documents) != 2:
            raise ValueError("invalid Release CFBundleDocumentTypes")
        types = (["public.markdown", "net.daringfireball.markdown"], ["com.adobe.pdf"])
        for doc, identifiers in zip(documents, types):
            if (not isinstance(doc, dict) or doc.get("CFBundleTypeRole") != "Viewer"
                    or doc.get("LSHandlerRank") != "Alternate" or doc.get("LSItemContentTypes") != identifiers):
                raise ValueError(f"invalid Release document registration for {identifiers}")
        imports = info.get("UTImportedTypeDeclarations")
        if (documents[0].get("CFBundleTypeExtensions") != ["md", "markdown"]
                or not isinstance(imports, list) or len(imports) != 1 or not isinstance(imports[0], dict)
                or imports[0].get("UTTypeIdentifier") != "net.daringfireball.markdown"):
            raise ValueError("invalid Markdown registration")
    return info


def load_commands(output, minimum):
    """Read otool -l, including weak loads and runpaths even if unused."""
    libraries, paths, loaders, targets = [], [], [], []
    for block in re.split(r"^Load command [0-9]+$", output, flags=re.M)[1:]:
        cmd = re.search(r"^\s*cmd (\S+)", block, re.M)
        if not cmd:
            raise ValueError("malformed Mach-O load command")
        kind = cmd[1]
        if kind == "LC_BUILD_VERSION":
            platform = re.search(r"^\s*platform (\S+)", block, re.M)
            version = re.search(r"^\s*minos (\S+)", block, re.M)
            if not platform or platform[1].lower() not in ("1", "macos") or not version:
                raise ValueError("expected macOS LC_BUILD_VERSION")
            targets.append(version[1])
        elif kind == "LC_DYLD_ENVIRONMENT":
            raise ValueError("unexpected LC_DYLD_ENVIRONMENT")
        elif kind.endswith("_DYLIB") or kind in ("LC_RPATH", "LC_LOAD_DYLINKER"):
            field = re.search(r"^\s*(?:name|path) (.+) \(offset [0-9]+\)$", block, re.M)
            if not field:
                raise ValueError(f"missing path in {kind}")
            path = field[1]
            if kind == "LC_RPATH":
                if path != "/usr/lib/swift":
                    raise ValueError(f"unexpected RPATH: {path}")
                paths.append(path)
            elif kind == "LC_LOAD_DYLINKER":
                loaders.append(path)
            else:
                if not path.startswith(("/System/Library/Frameworks/", "/usr/lib/")) or ".." in Path(path).parts:
                    raise ValueError(f"unexpected {kind}: {path}")
                libraries.append(path)
    if targets != [minimum]:
        raise ValueError(f"expected macOS {minimum}, found minos {targets}")
    if loaders != ["/usr/lib/dyld"] or not libraries:
        raise ValueError(f"unexpected dynamic loader or missing libraries: {loaders}")
    return libraries, paths


def binary(path, minimum):
    arch = tool("lipo", "-archs", path).strip()
    if arch != "arm64":
        raise ValueError(f"{path}: expected arm64, found {arch}")
    try:
        libraries, paths = load_commands(tool("otool", "-l", path), minimum)
    except ValueError as error:
        raise ValueError(f"{path}: {error}") from error
    print(f"{path.name}: {arch} macOS {minimum}, {len(libraries)} system libraries, RPATH {paths}")


def isolation(executable, bench):
    # Require the probes in Bench as well as their absence in Release.
    symbols = tool("nm", executable)
    markers = tool("strings", executable)
    probes = (
        "ScrollProbe", "TrackpadProbe", "CGEventTapCreateForPid", "BenchImageProtocol",
        "Glancy5Probe", "CGWindowListCreateImage", "CGEventCreateScrollWheelEvent2",
        "ImageReadGate", "BenchRecentDocuments", "syntaxInspection", "diagramInspection",
        "mathInspection", "htmlInspection", "tableInspection", "trackedLines",
        "simulateContrast", "resizeSamples",
    )
    keychain = ("SecKeychainCopyDefault", "SecItemCopyMatching", "SecItemAdd")
    recents = ("noteNewRecentDocumentURL:", "clearRecentDocuments:", "reading.recentCleared", "reading.recentRemoved", "org.glancy.reader.recents")
    if bench:
        required, forbidden = probes, keychain
        present = ("GLANCY_BENCH_DIR", "GLANCY_SCROLL_DETAIL", "GLANCY_SCROLL_MARGIN", "GLANCY_SCROLL_READING")
        absent = recents
    else:
        required = keychain
        forbidden = probes + ("CGEventCreateMouseEvent", "geometryPreserved", "SecItemUpdate", "SecItemDelete")
        present = recents
        absent = ("GLANCY_BENCH", "GLANCY_TRACE", "GLANCY_SCROLL", "slow.png", "dummyimage.com", "deny-image")
    for text, needed, excluded in ((symbols, required, forbidden), (markers, present, absent)):
        for token in needed:
            if token not in text:
                raise ValueError(f"{executable}: missing {token}")
        for token in excluded:
            if token in text:
                raise ValueError(f"{executable}: unexpected {token}")


def preview_identity(plist, host):
    info = read_info(plist)
    expected = dict(CFBundleIdentifier="org.glancy.reader.preview", CFBundleExecutable="GlancyPreview",
                    CFBundleName="Glancy Preview", CFBundlePackageType="XPC!", CFBundleDevelopmentRegion="en",
                    NSExtension=dict(NSExtensionPointIdentifier="com.apple.quicklook.preview",
                                     NSExtensionPrincipalClass="GlancyPreviewController",
                                     NSExtensionAttributes=dict(
                                         QLSupportedContentTypes=["public.markdown", "net.daringfireball.markdown"],
                                         QLSupportsSearchableItems=False, QLIsDataBasedPreview=False)))
    for key in ("CFBundleShortVersionString", "CFBundleVersion", "LSMinimumSystemVersion"):
        expected[key] = host[key]
    if info != expected:
        raise ValueError(f"{plist}: unexpected Quick Look identity, version or registration")
    return info


def sandboxed(plugin, info):
    tool("codesign", "--verify", "--strict", plugin)
    signature = tool("codesign", "-dv", plugin).splitlines()
    if "Signature=adhoc" not in signature or "Identifier=" + info["CFBundleIdentifier"] not in signature:
        raise ValueError(f"{plugin}: invalid preview signature")
    raw = subprocess.check_output(["codesign", "-d", "--entitlements", "-", "--xml", plugin],
                                  stderr=subprocess.DEVNULL)
    expected = {"com.apple.security.app-sandbox": True}
    if info["CFBundleIdentifier"] == "org.glancy.reader.preview":
        expected["com.apple.security.temporary-exception.shared-preference.read-only"] = ["org.glancy.reader"]
        read = "com.apple.security.temporary-exception.files."
        expected[read + "home-relative-path.read-only"] = ["/"]
        expected[read + "absolute-path.read-only"] = ["/Users/Shared/", "/Volumes/", "/private/tmp/"]
    elif info["CFBundleIdentifier"] == "org.glancy.reader.preview.web-images":
        expected["com.apple.security.network.client"] = True
    if plistlib.loads(raw) != expected:
        raise ValueError(f"{plugin}: unexpected preview permissions")


def preview_service(root, host, name, identifier):
    service = read_info(root / "Info.plist")
    expected = dict(CFBundleExecutable=name, CFBundleIdentifier=identifier,
                    CFBundleName=name, CFBundlePackageType="XPC!",
                    XPCService=dict(ServiceType="Application", RunLoopType="NSRunLoop"))
    for key in ("CFBundleShortVersionString", "CFBundleVersion", "LSMinimumSystemVersion"):
        expected[key] = host[key]
    if service != expected:
        raise ValueError(f"{root}: unexpected service configuration")
    sandboxed(root.parent, service)
    worker = root / "MacOS" / name
    binary(worker, host["LSMinimumSystemVersion"])
    return worker


def check_preview(contents, host):
    root = contents / PREVIEW
    info = preview_identity(root / "Info.plist", host)
    sandboxed(root.parent, info)
    engine = root / ENGINE
    worker = preview_service(engine, host, "GlancyPreviewEngine", "org.glancy.reader.preview.render")
    web = preview_service(root / WEB_IMAGES, host, "GlancyPreviewWebImages", "org.glancy.reader.preview.web-images")
    for filename in ("latinmodern-math.otf", "latinmodern-math.plist"):
        relative = "Resources/mathFonts.bundle/" + filename
        if (engine / relative).read_bytes() != (contents / relative).read_bytes():
            raise ValueError(f"{engine}: unexpected font data")
    for language in ("en", "zh-Hans"):
        tool("plutil", "-lint", root / "Resources" / (language + ".lproj") / "Localizable.strings")
    executable = root / "MacOS/GlancyPreview"
    binary(executable, host["LSMinimumSystemVersion"])
    forbidden = ("GLANCY_BENCH", "Glancy5Probe", "org.glancy.reader.recents", "noteNewRecentDocumentURL:",
                 "SecItemCopyMatching", "NSWorkspace", "WKWebView", "CGEventCreateMouseEvent", "BenchImageProtocol",
                 "NSTask", "_posix_spawn", "GLANCY_PREVIEW_CHECKS")
    for path, required, excluded in (
        (executable, (), ("NSURLSession",)),
        (worker, ("JSContext", "MTTypesetter", "GlancyPreviewRendering", "_setitimer"), ("NSURLSession",)),
        (web, ("GlancyPreviewFetching", "NSURLSession"), ("JSContext", "MTTypesetter", "GlancyPreviewRendering")),
    ):
        symbols, markers = tool("nm", path), tool("strings", path)
        if path == executable:
            if "_NSExtensionMain" not in symbols or "GlancyPreviewController" not in markers:
                raise ValueError(f"{root}: missing preview entry point")
            for identifier in ("org.glancy.reader.preview.render", "org.glancy.reader.preview.web-images"):
                if identifier not in markers:
                    raise ValueError(f"{path}: missing {identifier}")
        for token in required:
            if token not in symbols and token not in markers:
                raise ValueError(f"{path}: missing {token}")
        for token in forbidden + excluded:
            if token in symbols or token in markers:
                raise ValueError(f"{path}: unexpected {token}")


def check(app, bench=False):
    app = app.absolute()
    layout(app, bench)
    contents = app / "Contents"
    plist = contents / "Info.plist"
    tool("plutil", "-lint", plist)
    info = identity(plist, bench)
    fonts = contents / "Resources/mathFonts.bundle"
    tool("plutil", "-lint", fonts / "latinmodern-math.plist")
    if not (fonts / "latinmodern-math.otf").read_bytes().startswith(b"OTTO"):
        raise ValueError("invalid Latin Modern Math OpenType font")
    tool("codesign", "--verify", "--strict", "--deep", "--verbose=2", app)
    host = contents / "MacOS/Glancy"
    for target in [app] + [contents / "Helpers" / name for name in HELPERS]:
        if target != app:
            tool("codesign", "--verify", "--strict", target)
        signature = tool("codesign", "-dv", target).splitlines()
        if "Signature=adhoc" not in signature:
            raise ValueError(f"{target}: expected ad hoc signature")
        if target == app and "Identifier=" + info["CFBundleIdentifier"] not in signature:
            raise ValueError(f"{target}: signing identifier mismatch")
        if target != app and not any(line.partition("-")[0] == "Identifier=" + target.name for line in signature):
            raise ValueError(f"{target}: helper signing identifier mismatch")
        binary(host if target == app else target, info["LSMinimumSystemVersion"])
    isolation(host, bench)
    if not bench:
        check_preview(contents, info)
    print(f"{app}: {info['CFBundleName']} {info['CFBundleShortVersionString']} ({info['CFBundleVersion']}) OK")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bench", action="store_true", help="expect GlancyBench instead of Release")
    parser.add_argument("app", type=Path)
    args = parser.parse_args()
    try:
        check(args.app, args.bench)
    except (OSError, ValueError) as error:
        sys.exit(f"Bundle verification failed: {error}")
