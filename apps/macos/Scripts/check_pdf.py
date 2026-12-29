"""Compile and run the PDF protection matrix without desktop fixtures."""
from pathlib import Path
import subprocess
import tempfile

from followup_fixtures import ROOT, create_pdfs, create_text_pdfs

tests = ROOT / "out/tests"
tests.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix="pdf-", dir=tests) as tmp:
    binary = Path(tmp) / "PDFChecks"
    subprocess.run(["swiftc", "-O", "-whole-module-optimization", "-module-cache-path",
                    ".build/modules", "Sources/Glancy/L10n.swift",
                    "Sources/Glancy/PDFReader.swift", "Sources/Glancy/PDFStaticCopy.swift", "Sources/Glancy/PDFHighlights.swift",
                    "Tests/PDFChecks/main.swift", "-o", binary], cwd=ROOT, check=True)
    create_pdfs(Path(tmp))
    create_text_pdfs(Path(tmp))
    subprocess.run([binary, tmp], check=True)
