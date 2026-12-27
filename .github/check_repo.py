"""Check tracked documents and scripts from the repository root."""
import hashlib
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import unquote, urlsplit

root = Path.cwd()
files = set(subprocess.check_output(["git", "ls-files", "-z"]).decode().split("\0")[:-1])
errors = []
for name in (
    "README.md", "LICENSE", "AGENTS.md", "CHANGELOG.md", "docs/prd/README.md",
    "docs/prd/v1.0.md", "docs/Glancy_架构设计.md", "docs/TECH_DEBT.md",
    ".github/workflows/ci.yml", "apps/macos/Info.plist", "apps/macos/Scripts/build.sh",
    "apps/macos/Tests/Checks/main.swift", "apps/macos/Tests/PDFChecks/main.swift",
    "apps/macos/Tests/Checks/test_outputs.py",
):
    if name not in files or not Path(name).is_file() or not Path(name).stat().st_size:
        errors.append(f"{name}: missing or empty required file")

# Pin the standard MIT terms without maintaining a second copy or fixing line wraps.
if Path("LICENSE").is_file():
    license_text = Path("LICENSE").read_bytes()
    header = b"MIT License\n\nCopyright (c) 2026 Yu (jaxsyu)\n\n"
    if not license_text.startswith(header):
        errors.append("LICENSE: unexpected MIT title or copyright line")
    terms = b" ".join(license_text[len(header):].split())
    if hashlib.sha256(terms).hexdigest() != "fe2a9817987f862eaced948f0468c7f51d2fedfc48c5c505b246a49a3870e9a5":
        errors.append("LICENSE: expected standard MIT terms (https://opensource.org/license/mit)")


def prose(path):
    # Exclude fenced examples and inline code such as the PRD's sample PDF link.
    fence = None
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        marker = line.lstrip()[:3]
        if marker in ("```", "~~~"):
            if fence is None:
                fence = marker
            elif marker == fence:
                fence = None
        elif fence is None:
            yield number, re.sub(r"`[^`]*`", "", line)


def anchors(path):
    for _, line in prose(path):
        heading = re.match(r"^#{1,6}\s+(.+)", line)
        if heading:
            yield re.sub(r"[^\w -]", "", heading[1].strip().lower()).replace(" ", "-")


# T02 checks the same absent photo once in prose and once in a table cell.
missing_photo_examples = {
    "docs/design/samples/排版测试.md": r"!\[[^]]+\]\(<\./图件 样本/缺失照片\.png>\)",
    "docs/design/samples/表格综合测试.md": r"\| [^|]+ \| !\[备用底片\]\(<图件 样本/缺失照片\.png>\) \| [^|]+ \|",
}
missing_photo_count = dict.fromkeys(missing_photo_examples, 0)
for name in sorted(files):
    path = Path(name)
    if path.suffix == ".sh":
        subprocess.run(["bash", "-n", name], check=True)
    elif path.suffix == ".py":
        compile(path.read_bytes(), name, "exec")
    elif path.suffix == ".md":
        for number, line in prose(path):
            for link in re.findall(r"\]\(([^)]+)\)", line):
                url = urlsplit(link[1:-1] if link.startswith("<") and link.endswith(">") else link)
                if url.scheme or url.netloc:
                    continue
                raw = unquote(url.path)
                base = root if raw.startswith("/") else path.parent
                target = (base / raw.lstrip("/") if raw else path).resolve()
                if root not in target.parents and target != root:
                    errors.append(f"{name}:{number}: outside repository: {link}")
                    continue
                rel = str(target.relative_to(root))
                if (name in missing_photo_examples and rel == "docs/design/samples/图件 样本/缺失照片.png"
                        and re.fullmatch(missing_photo_examples[name], line)):
                    missing_photo_count[name] += 1
                    if target.exists() or rel in files:
                        errors.append(f"{name}:{number}: sample photo must stay missing: {link}")
                    continue
                if not target.exists() or (rel not in files and rel != "." and
                                           not any(f.startswith(rel + "/") for f in files)):
                    errors.append(f"{name}:{number}: missing target: {link}")
                elif url.fragment and target.suffix == ".md" and unquote(url.fragment) not in anchors(target):
                    errors.append(f"{name}:{number}: missing heading: {link}")

for sample, count in missing_photo_count.items():
    if sample in files and count != 1:
        errors.append(f"{sample}: expected one missing photo example with alt text")
if errors:
    sys.exit("\n".join(errors))
print("Required files, Markdown links and script syntax OK")
