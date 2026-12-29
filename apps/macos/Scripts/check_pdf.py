"""Compile and run the PDF protection matrix without desktop fixtures."""
from pathlib import Path
import subprocess
import tempfile

from bench import action_pdf
from clean import locked
from followup_fixtures import ROOT, create_pdfs, create_text_pdfs

with locked() as tests, tempfile.TemporaryDirectory(prefix="pdf-", dir=tests) as tmp:
    binary = Path(tmp) / "PDFChecks"
    subprocess.run(["swiftc", "-O", "-whole-module-optimization", "-module-cache-path",
                    ".build/modules", "Sources/Glancy/L10n.swift",
                    "Sources/Glancy/PDFReader.swift", "Sources/Glancy/PDFStaticCopy.swift", "Sources/Glancy/PDFHighlights.swift",
                    "Tests/PDFChecks/main.swift", "-o", binary], cwd=ROOT, check=True)
    (Path(tmp) / "action-empty.pdf").write_bytes(action_pdf())
    create_pdfs(Path(tmp))
    create_text_pdfs(Path(tmp))
    subprocess.run([binary, tmp], check=True)
