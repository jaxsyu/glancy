"""Package one trusted local Glancy archive for internal macOS testing. Never launch it."""
import argparse
import hashlib
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import zipfile

import check_archive
import check_bundle

SCRIPTS = Path(__file__).resolve().parent
DIST = SCRIPTS.parent / "out/dist"


def manifest(app):
    """Use exact ZIP names, including directories, and all Unix mode bits."""
    entries = {}
    for path in (app, *app.rglob("*")):
        mode = path.lstat().st_mode
        name = path.relative_to(app.parent).as_posix()
        if stat.S_ISDIR(mode):
            entries[name + "/"] = (mode, 0, None)
        elif stat.S_ISREG(mode):
            data = path.read_bytes()
            entries[name] = (mode, len(data), hashlib.sha256(data).hexdigest())
        else:
            raise ValueError(f"unexpected file type: {name}")
    return entries


def check_zip(path, expected):
    remaining = expected.copy()
    with zipfile.ZipFile(path) as bundle:
        if bundle.comment:
            raise ValueError("unexpected ZIP comment")
        for item in bundle.infolist():
            # Compare before any path normalization, including NUL truncation.
            name = item.orig_filename
            if name not in remaining:
                raise ValueError(f"unexpected or duplicate ZIP entry: {name!r}")
            mode, size, digest = remaining.pop(name)
            if item.extra or item.comment or item.create_system != 3 or item.external_attr >> 16 != mode:
                raise ValueError(f"unexpected ZIP metadata, type or permissions: {name}")
            if item.file_size != size:
                raise ValueError(f"ZIP size mismatch: {name}")
            data = bundle.read(item)  # Also checks the local header name and CRC.
            if digest and hashlib.sha256(data).hexdigest() != digest:
                raise ValueError(f"ZIP content mismatch: {name}")
    if remaining:
        raise ValueError(f"missing ZIP entries: {sorted(remaining)}")


def check_extracted(folder, expected):
    app = folder / "Glancy.app"
    if list(folder.iterdir()) != [app]:
        raise ValueError("expected only Glancy.app at extraction root")
    check_bundle.check(app)
    actual = manifest(app)
    for name in expected.keys() | actual.keys():
        if actual.get(name) != expected.get(name):
            raise ValueError(f"extracted path, permissions or content mismatch: {name}")


def script_revision():
    git = ("git", "-C", SCRIPTS)
    inputs = (Path(__file__).name, "check_archive.py", "check_bundle.py", "build_version.py", "publish_build.py")
    if check_bundle.tool(*git, "status", "--porcelain", "--", *inputs):
        raise ValueError("commit packaging script changes before packaging")
    revision = check_bundle.tool(*git, "log", "-1", "--format=%H", "--", inputs[0]).strip()
    if not revision:
        raise ValueError("missing packaging script commit")
    return revision, check_bundle.tool(*git, "rev-parse", "HEAD").strip()


def package(archive):
    from publish_build import move

    info = check_archive.verify(archive)
    app = archive / "Glancy.app"
    attributes = check_bundle.tool("/usr/bin/xattr", "-r", "-s", app).splitlines()
    if any(line.rsplit(": ", 1)[-1] == "com.apple.quarantine" for line in attributes):
        raise ValueError("source has quarantine metadata; leave it intact")
    lines = (archive / "Glancy.build-info").read_text().splitlines()
    source = next(line.split(": ", 1)[1] for line in lines if line.startswith("Git commit: "))
    arch = next(line.split(": ", 1)[1] for line in lines if line.startswith("Architecture: "))
    if source == "unknown" or not arch.isalnum():
        raise ValueError("expected a recorded source commit and architecture")
    version, build = info["CFBundleShortVersionString"], info["CFBundleVersion"]
    stem = f"Glancy-{version}-macOS-{arch}-build{build}"
    dest = DIST / ("internal-" + stem)
    if DIST.parent.is_symlink() or DIST.is_symlink():
        raise ValueError(f"unexpected output symlink: {DIST}")
    if dest.is_symlink() or dest.exists():
        raise FileExistsError(f"distribution already exists: {dest}")
    revision, head = script_revision()
    expected = manifest(app)
    signed = lines[-len(check_bundle.EXECUTABLES):]
    for row in signed:
        digest, name = row.split("  ", 1)
        if expected[f"Glancy.app/Contents/{name}"][2] != digest:
            raise ValueError(f"signed executable changed: {name}")

    DIST.mkdir(mode=0o700, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".package-", dir=DIST) as temp:
        work = Path(temp)
        stage = work / "internal"
        stage.mkdir(mode=0o700)
        path = stage / (stem + ".zip")
        # -X omits local UID/GID fields. Do not inherit ZIPOPT or DITTONORSRC.
        env = {"PATH": "/usr/bin:/bin"}
        subprocess.run(["/usr/bin/zip", "-q", "-X", "-r", "-y", path, app.name],
                       cwd=archive, env=env, check=True)
        check_zip(path, expected)
        with tempfile.TemporaryDirectory(prefix="解压 回验 ", dir=work) as extracted:
            subprocess.run(["/usr/bin/ditto", "-x", "-k", "--qtn", path, extracted], env=env, check=True)
            check_extracted(Path(extracted), expected)
        if manifest(app) != expected:
            raise ValueError("source bundle changed during packaging")

        checksum = f"{hashlib.sha256(path.read_bytes()).hexdigest()}  {path.name}\n"
        (stage / (path.name + ".sha256")).write_text(checksum, encoding="ascii")
        receipt = (f"Internal verification only\nSource commit: {source}\nPackaging script commit: {revision}\n"
                   f"Packaging HEAD: {head}\nZIP bytes: {path.stat().st_size}\nSHA-256: {checksum}"
                   f"Verified {len(expected)} entries, file contents, permissions and signatures\n"
                   + "\n".join(signed) + "\n")
        (stage / "verification.txt").write_text(receipt, encoding="utf-8")
        move(stage, dest, False)  # RENAME_EXCL also protects against a late collision.
    print(receipt, end="")
    print(dest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path, help="private archive directory, not an .app")
    args = parser.parse_args()
    try:
        package(args.archive.absolute())
    except (OSError, ValueError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        sys.exit(f"ZIP packaging failed: {error}")
