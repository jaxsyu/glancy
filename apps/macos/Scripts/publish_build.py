"""Publish the record first so the signed app is the last replacement."""
import ctypes
import os
from pathlib import Path
import sys

RENAME_SWAP, RENAME_EXCL = 2, 4
renamex = ctypes.CDLL(None, use_errno=True).renamex_np


def move(source, target, swap):
    if renamex(os.fsencode(source), os.fsencode(target), RENAME_SWAP if swap else RENAME_EXCL):
        error = ctypes.get_errno()
        raise OSError(error, os.strerror(error), str(target))


def publish(app, dest, info):
    staged = app.parent / info.name
    had_record, had_app = info.exists(), dest.exists()
    if info.is_symlink() or (had_record and not info.is_file()):
        raise ValueError(f"Unexpected build record: {info}")
    if dest.is_symlink() or (had_app and not dest.is_dir()):
        raise ValueError(f"Unexpected application: {dest}")
    # Keep the workdir if interrupted or if restoring the old record fails.
    marker = app.parent / ".publishing"
    marker.touch(exist_ok=False)
    try:
        move(staged, info, had_record)
    except OSError:
        marker.unlink()
        raise
    try:
        move(app, dest, had_app)
    except OSError:
        move(info, staged, had_record)
        marker.unlink()
        raise


if __name__ == "__main__":
    publish(*map(Path, sys.argv[1:]))
