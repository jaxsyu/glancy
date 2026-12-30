"""Verify a private Glancy archive using only its signed app, record and dSYMs."""
import argparse
import hashlib
from pathlib import Path
import re
import sys

from build_version import check_record, read_info
from check_bundle import EXECUTABLES, check, tool


def uuid(path):
    output = tool("xcrun", "dwarfdump", "--uuid", path).strip()
    match = re.fullmatch(r"UUID: ([0-9A-Fa-f-]{36}) \(arm64\) .+", output)
    if not match:
        raise ValueError(f"{path}: expected one arm64 UUID, got {output!r}")
    return match[1]


def symbolicate(binary, dwarf):
    # Sample real instructions, including past the prologue (often line zero).
    # Check each static library in the host, not just its application code.
    targets = {
        "Sources/Glancy/": "_$s6Glancy",
        "Sources/ReaderCore/": "_$s10ReaderCore",
        "Sources/Markdown/": "_$s8Markdown",
        "swift-cmark/": "_cmark_",
    } if binary.name == "Glancy" else {f"Sources/{binary.name.removeprefix('Glancy')}/": "_main"}
    if binary.name == "GlancyPreview":
        targets = {"Sources/Preview/": "_$s13GlancyPreview", "Sources/ReaderCore/": "_$s10ReaderCore"}
    if binary.name == "GlancyPreviewEngine":
        targets = {"Sources/PreviewEngine/": "_main", "Sources/Math/": "_$s19GlancyPreviewEngine7typeset"}
    symbols = re.findall(r"^([0-9a-fA-F]+) [tT] (\S+)", tool("nm", "-n", binary), re.M)
    for label, prefix in targets.items():
        starts = [int(addr, 16) for addr, name in symbols if name.startswith(prefix)]
        if not starts:
            raise ValueError(f"{binary}: missing {label} sample symbol")
        # Limit each atos invocation, not the search. Newer linkers can put
        # more than one batch of generated thunks before the first source line.
        for start in range(0, len(starts), 64):
            addresses = [hex(pc + offset) for pc in starts[start:start + 64] for offset in (0, 4, 16, 32, 64, 96)]
            rows = tool("xcrun", "atos", "-arch", "arm64", "-o", dwarf, "-fullPath", *addresses).splitlines()
            for address, row in zip(addresses, rows):
                function, sep, source = row.partition(f" (in {binary.name}) (")
                if (sep and function and not function.startswith("0x")
                        and label in source and re.search(r"\.(swift|c):[1-9][0-9]*\)$", source)):
                    print(binary.name, address, function, "(" + source[source.rindex(label):])
                    break
            else:
                continue
            break
        else:
            raise ValueError(f"{dwarf}: no {label} function with a source line")


def verify(folder):
    app = folder / "Glancy.app"
    contents = app / "Contents"
    if folder.is_symlink():
        raise ValueError(f"unexpected archive symlink: {folder}")
    expected = {"Glancy.app", "Glancy.build-info", *(Path(p).name + ".dSYM" for p in EXECUTABLES)}
    for entry in folder.iterdir():
        if entry.name not in expected:
            raise ValueError(f"unexpected archive entry: {entry}")
    check(app)
    info = read_info(contents / "Info.plist")
    fields = {k: info[k] for k in ("CFBundleShortVersionString", "CFBundleVersion")}
    fields.update({"Architecture": "arm64", "Deployment target": info["LSMinimumSystemVersion"]})
    lines = check_record(folder / "Glancy.build-info", "Glancy", fields)
    for key in ("macOS SDK: ", "SDK build: ", "Swift flags: ", "C flags: "):
        if not any(line.startswith(key) and line[len(key):].strip() for line in lines):
            raise ValueError(f"Glancy.build-info: missing {key}")
    for file in contents.rglob("*"):
        if file.is_file():
            data = file.read_bytes()
            if any(p in data for p in (b"/Users/", b"/var/folders/", b"/.build/", b"/Library/Developer/",
                                       b"/Applications/Xcode", b"/private/tmp/")):
                raise ValueError(f"{file}: unexpected development path")
    identifiers, hashes = [], []
    for path in EXECUTABLES:
        binary = contents / path
        dsym = folder / (binary.name + ".dSYM")
        dwarf = dsym / "Contents/Resources/DWARF" / binary.name
        if (dsym.is_symlink() or not dwarf.is_file() or not (dsym / "Contents/Info.plist").is_file()
                or any(p.is_symlink() for p in dsym.rglob("*"))):
            raise ValueError(f"{dwarf}: missing or invalid dSYM")
        identifier = uuid(binary)
        if uuid(dwarf) != identifier:
            raise ValueError(f"{binary.name}: dSYM UUID mismatch, expected {identifier}")
        if "sectname __debug_line" not in tool("otool", "-l", dwarf):
            raise ValueError(f"{dwarf}: dSYM has no line table")
        identifiers.append(f"UUID: {identifier} (arm64) {path}")
        hashes.append(f"{hashlib.sha256(binary.read_bytes()).hexdigest()}  {path}")
        print(identifiers[-1])
        symbolicate(binary, dwarf)
    if [line for line in lines if line.startswith("UUID:")] != identifiers or lines[-len(EXECUTABLES):] != hashes:
        raise ValueError("Glancy.build-info: UUID or signed executable SHA-256 mismatch")
    return info


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("--publish", type=Path, help="install the verified staging directory exclusively")
    args = parser.parse_args()
    try:
        info = verify(args.archive)
        if args.publish:
            from datetime import datetime, timezone
            from publish_build import move

            stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")
            dest = args.publish / f"Glancy-{info['CFBundleShortVersionString']}-{info['CFBundleVersion']}-{stamp}"
            if args.publish.is_symlink() or args.publish.parent.is_symlink():
                raise ValueError(f"unexpected link in {args.publish}")
            args.publish.mkdir(mode=0o700, exist_ok=True)
            move(args.archive, dest, False)
            print(dest)
    except (OSError, ValueError) as error:
        sys.exit(f"Archive verification failed: {error}")
