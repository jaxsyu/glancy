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
TIMED_GROUPS = ("scroll", "scroll-selected", "live-resize", "live-resize-selected")
GROUPS = ("window-size", "functional", "startup", "md-startup", "stability", "idle", "all", "hot", "saves", "continuity", "theme", "typography", "elements", "preferences", "keyboard", "pointer", "find", "recent", "workflow", "panel", "settings", "localization", "sidebar",
          "attachments", "relocation", *TIMED_GROUPS, "mixed-scroll", "tables", "decorations", "syntax", "mermaid", "math", "html", "feedback", "history", "history-input", "history-startup", "session", "session-events", "navigation", "links", "files", "images", "remote-images", "slow-images", "anchors", "pdf", "pdf-anchors")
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
            sample = path.name == "语法高亮.md" and folder.name in (
                ".syntax.pending", "syntax", "syntax.failed", ".syntax.previous", ".syntax.failed.previous")
            sample = sample or (path.name in ("Mermaid 综合测试.md", "Mermaid 边界测试.md") and folder.name in (
                ".mermaid.pending", "mermaid", "mermaid.failed", ".mermaid.previous", ".mermaid.failed.previous"))
            sample = sample or (path.name == "数学公式综合测试.md" and folder.name in (
                ".math.pending", "math", "math.failed", ".math.previous", ".math.failed.previous"))
            sample = sample or (path.name == "阅读位置测试.md" and folder.name in (
                ".history-input.pending", "history-input", "history-input.failed", ".history-input.previous",
                ".history-input.failed.previous"))
            if path.name == "validation.json":
                sample = any(folder.name in (g, g + ".failed", f".{g}.pending", f".{g}.previous", f".{g}.failed.previous")
                             for g in TIMED_GROUPS)
            if not sample and not OUTPUT.fullmatch(path.name):
                return None
            files[path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
    return files


def verified(folder, status):
    if folder.is_symlink() or not folder.is_dir():
        return None
    files = inventory(folder)
    if files is None:
        return None
    try:
        saved = json.loads((folder / MARK).read_text())
    except (OSError, ValueError):
        return None
    return files if saved == dict(status=status, files=files) else None


def reuse_receipt(folder):
    return folder.with_name(f".{folder.name}.reuse")


def reusable(folder):
    receipt = reuse_receipt(folder)
    return (not receipt.is_symlink() and receipt.is_file()
            and receipt.read_bytes() == hashlib.sha256((folder / MARK).read_bytes()).digest())


def revoke(folder):
    receipt = reuse_receipt(folder)
    if receipt.is_symlink() or receipt.exists():
        if not reusable(folder):
            raise SystemExit(f"保留未识别的复用凭据 {receipt}")
        receipt.unlink()


def clear(folder, apply, include_failed=False):
    files = verified(folder, "failed" if include_failed else "passed")
    if files is None:
        return False
    marker = folder / MARK
    paths = [folder / name for name in files] + [marker]
    size = sum(p.stat().st_blocks * 512 for p in paths)
    print("清理" if apply else "预计清理", folder, f"{size / 1024:.1f} KiB")
    if apply:
        if folder.name in TIMED_GROUPS and folder.name.endswith("-selected"):
            revoke(folder)
        for path in paths:
            path.unlink()
        folder.rmdir()
    return True


def has_evidence(files):
    empty = hashlib.sha256(b"").hexdigest()
    return any(digest != empty for digest in files.values())


def publish(pending, target, status):
    # Both renames stay on the same filesystem under the test lock.
    if target.is_symlink():
        raise SystemExit(f"拒绝符号链接 {target}")
    if not target.exists():
        pending.rename(target)
        return
    previous = target.with_name(f".{target.name}.previous")
    if previous.is_symlink() or previous.exists() or verified(target, status) is None:
        raise SystemExit(f"保留未识别的结果，请先检查 {target} 和 {previous}")
    target.rename(previous)
    try:
        pending.rename(target)
    except BaseException:
        previous.rename(target)
        raise
    if not clear(previous, True, status == "failed"):
        raise SystemExit(f"保留已变动的旧结果，请检查 {previous}")


@contextmanager
def result_dir(group):
    if group not in GROUPS:
        raise ValueError(group)
    with locked() as root:
        latest = root / group
        failure = root / f"{group}.failed"
        pending = root / f".{group}.pending"
        if latest.is_symlink() or failure.is_symlink():
            raise SystemExit("拒绝结果目录符号链接")
        if latest.exists() and verified(latest, "passed") is None:
            # Older versions stored failures in the success slot.
            legacy = verified(latest, "failed")
            if legacy is None or (has_evidence(legacy) and failure.exists()):
                raise SystemExit(f"保留未识别或冲突的结果，请检查 {latest}")
            if has_evidence(legacy):
                latest.rename(failure)
            else:
                clear(latest, True, include_failed=True)
        if failure.exists() and verified(failure, "failed") is None:
            raise SystemExit(f"保留已变动的失败证据，请检查 {failure}")
        # A new attempt consumes the previous success's eligibility, independently
        # of the lifetime of either archive. Only a published pass renews it.
        selected = group.endswith("-selected")
        if selected:
            revoke(latest)
        pending.mkdir(mode=0o700)
        status = "failed"
        try:
            yield pending
            status = "passed"
        finally:
            files = None if pending.is_symlink() else inventory(pending)
            if files is None:
                raise SystemExit(f"保留未识别的测试输出，请检查 {pending}")
            with (pending / MARK).open("x") as marker:
                json.dump(dict(status=status, files=files), marker)
            if not has_evidence(files):
                clear(pending, True, status == "failed")
            else:
                publish(pending, latest if status == "passed" else failure, status)
                if selected and status == "passed":
                    with reuse_receipt(latest).open("xb") as receipt:
                        receipt.write(hashlib.sha256((latest / MARK).read_bytes()).digest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="执行清理，默认仅预览")
    parser.add_argument("--group", choices=GROUPS, help="仅检查指定组")
    parser.add_argument("--include-failed", action="store_true", help="仅清理指定组已排查的失败结果")
    args = parser.parse_args()
    if args.include_failed and not args.group:
        parser.error("--include-failed 需要 --group")
    with locked() as root:
        for group in ([args.group] if args.group else GROUPS):
            folder = root / group
            if args.include_failed and verified(folder, "failed") is None:
                folder = root / f"{group}.failed"
            if folder.is_symlink() or (folder.exists() and not clear(folder, args.apply, args.include_failed)):
                print("跳过失败或未识别的结果", folder)
