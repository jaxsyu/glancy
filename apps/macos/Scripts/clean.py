"""Manage only completed, unchanged Glancy test outputs."""
import argparse
from contextlib import contextmanager
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re

OUT = Path(__file__).resolve().parents[1] / "out"
GROUPS = ("functional", "startup", "stability", "idle", "all", "hot", "saves", "continuity", "pdf")
MARK = ".glancy-result"
OUTPUT = re.compile(
    r"raw\.jsonl|checkpoints\.jsonl|app\.log|long\.(md|pdf)(-\d+\.vmmap|\.heap|\.sample)|"
    r"(check-\d+|(form|action)-blocked|[\w.-]+-\d+-\d+)\.png"
)


@contextmanager
def locked():
    root = OUT / "tests"
    for directory in (OUT, root):
        if directory.is_symlink():
            raise SystemExit(f"拒绝符号链接 {directory}")
        directory.mkdir(exist_ok=True)
    fd = os.open(root / ".lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    try:
        try:
            fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            raise SystemExit("测试或清理正在运行")
        yield root
    finally:
        os.close(fd)


def inventory(folder):
    files = {}
    for path in folder.iterdir():
        if path.is_symlink() or not path.is_file():
            return None
        if path.name != MARK:
            if not OUTPUT.fullmatch(path.name):
                return None
            files[path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
    return files


def clear(folder, apply, include_failed=False):
    if folder.is_symlink() or not folder.is_dir():
        return False
    files = inventory(folder)
    marker = folder / MARK
    try:
        saved = json.loads(marker.read_text()) if files is not None else None
    except (OSError, ValueError):
        return False
    if saved != dict(status="passed", files=files):
        if not include_failed or saved != dict(status="failed", files=files):
            return False
    paths = [folder / name for name in files] + [marker]
    size = sum(p.stat().st_blocks * 512 for p in paths)
    print("清理" if apply else "预计清理", folder, f"{size / 1024:.1f} KiB")
    if apply:
        for path in paths:
            path.unlink()
        folder.rmdir()
    return True


@contextmanager
def result_dir(group):
    if group not in GROUPS:
        raise ValueError(group)
    with locked() as root:
        folder = root / group
        if folder.is_symlink() or (folder.exists() and not clear(folder, True)):
            raise SystemExit(f"保留失败或未识别的结果，请先检查 {folder}")
        folder.mkdir()
        status = "failed"
        try:
            yield folder
            status = "passed"
        finally:
            files = inventory(folder)
            if files is not None:
                with (folder / MARK).open("x") as marker:
                    json.dump(dict(status=status, files=files), marker)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="执行清理，默认仅预览")
    parser.add_argument("--group", choices=GROUPS, help="仅检查指定组")
    parser.add_argument("--include-failed", action="store_true", help="包含指定组已排查的失败结果")
    args = parser.parse_args()
    if args.include_failed and not args.group:
        parser.error("--include-failed 需要 --group")
    with locked() as root:
        for group in ([args.group] if args.group else GROUPS):
            folder = root / group
            if folder.is_symlink() or (folder.exists() and not clear(folder, args.apply, args.include_failed)):
                print("跳过失败或未识别的结果", folder)
