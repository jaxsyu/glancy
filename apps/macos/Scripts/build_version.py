"""Read the two string fields shared by Glancy, GlancyBench and their records."""
from pathlib import Path
import plistlib
import re
import sys
from xml.parsers.expat import ExpatError


class PlistDict(dict):
    # plistlib normally keeps the last occurrence, hiding accidental duplicates.
    def __setitem__(self, key, value):
        if key in self:
            raise ValueError(f"duplicate key {key}")
        super().__setitem__(key, value)


def read_info(path):
    try:
        with path.open("rb") as stream:
            info = plistlib.load(stream, dict_type=PlistDict)
    except (plistlib.InvalidFileException, ExpatError, ValueError) as error:
        raise ValueError(f"{path}: invalid property list ({error})") from error
    for key, pattern, expected in (
        ("CFBundleShortVersionString", r"[0-9]+\.[0-9]+\.[0-9]+", "three dot-separated numbers"),
        ("CFBundleVersion", r"[1-9][0-9]*", "a positive integer without leading zeros"),
    ):
        if not isinstance(info, dict) or key not in info:
            raise ValueError(f"{path}: missing {key}")
        if not isinstance(info[key], str) or not re.fullmatch(pattern, info[key]):
            raise ValueError(f"{path}: {key} must be a string containing {expected}")
    return info


def version(path):
    info = read_info(path)
    return {key: info[key] for key in ("CFBundleShortVersionString", "CFBundleVersion")}


def check_release(root, products=None, records=None):
    source = version(root / "Info.plist")
    for name in ("Glancy", "GlancyBench"):
        plist = (products or root / "out") / f"{name}.app/Contents/Info.plist"
        if version(plist) != source:
            raise ValueError(f"{plist}: version or build number differs from Info.plist")
        record = (records or root / ".build/release") / f"{name}.build-info"
        check_record(record, name, source)


def check_record(record, name, source):
    if record.is_symlink() or not record.is_file():
        raise ValueError(f"{record}: missing or invalid build record")
    lines = record.read_text().splitlines()
    for key, value in {"Product": name, **source}.items():
        if [line for line in lines if line.startswith(key + ":")] != [f"{key}: {value}"]:
            raise ValueError(f"{record}: expected exactly one '{key}: {value}'")
    commits = [line for line in lines if line.startswith("Git commit:")]
    if len(commits) != 1 or not re.fullmatch(r"Git commit: (unknown|[0-9a-f]{40}|[0-9a-f]{64})", commits[0]):
        raise ValueError(f"{record}: missing, duplicate or invalid Git commit")
    return lines


if __name__ == "__main__":
    try:
        if sys.argv[1] == "--check":
            check_release(Path.cwd(), *map(Path, sys.argv[2:]))
        else:
            for key, value in version(Path(sys.argv[1])).items():
                print(f"{key}: {value}")
    except (ValueError, OSError) as error:
        sys.exit(f"Version check failed: {error}")
