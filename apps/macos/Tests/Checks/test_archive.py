"""Check Apple tool output handling without a live app or a saved archive."""
from contextlib import redirect_stdout
from io import StringIO
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
import check_archive


class ArchiveTests(unittest.TestCase):
    @patch("check_archive.tool")
    def test_extension_samples_both_preview_and_reader(self, tool):
        nm = ("0000000100001234 t _$s13GlancyPreview08MarkdownB0O\n"
              "0000000100004321 T _$s10ReaderCore15ReadingDocumentV\n")
        preview = "read (in GlancyPreview) (Sources/Preview/MarkdownPreview.swift:8)"
        reader = "init (in GlancyPreview) (Sources/ReaderCore/Document.swift:12)"
        tool.side_effect = [nm, preview, reader]
        with redirect_stdout(StringIO()) as output:
            check_archive.symbolicate(Path("GlancyPreview"), Path("DWARF/GlancyPreview"))
        self.assertIn("Sources/Preview/MarkdownPreview.swift:8", output.getvalue())
        self.assertIn("Sources/ReaderCore/Document.swift:12", output.getvalue())

    @patch("check_archive.tool")
    def test_preview_engine_includes_service_and_math_source(self, tool):
        binary = Path("GlancyPreviewEngine")
        dwarf = Path("DWARF/GlancyPreviewEngine")
        nm = "0000000100001000 T _main\n0000000100002000 t _$s19GlancyPreviewEngine7typesetABC\n"
        service = "main (in GlancyPreviewEngine) (Sources/PreviewEngine/main.swift:8)"
        math = "typeset (in GlancyPreviewEngine) (Sources/Math/Typeset.swift:12)"
        with redirect_stdout(StringIO()) as output:
            tool.side_effect = [nm, service, math]
            check_archive.symbolicate(binary, dwarf)
            tool.side_effect = [nm, service, service]
            with self.assertRaisesRegex(ValueError, "Sources/Math/"):
                check_archive.symbolicate(binary, dwarf)
        self.assertIn("Sources/Math/Typeset.swift:12", output.getvalue())

    @patch("check_archive.tool")
    def test_symbols_after_the_first_batch(self, tool):
        # A module can have many early thunks or specializations emitted
        # by the host. Only a function in the actual module is evidence.
        nm = "0000000100001000 t _$s13GlancyPreview08MarkdownB0O\n"
        nm += "".join(f"{0x100002000 + i * 256:016x} T _$s10ReaderCoreSymbol{i}\n" for i in range(65))
        preview = "read (in GlancyPreview) (Sources/Preview/MarkdownPreview.swift:8)"
        reader = "init (in GlancyPreview) (Sources/ReaderCore/Document.swift:12)"
        tool.side_effect = [nm, preview, preview, reader]
        with redirect_stdout(StringIO()) as output:
            check_archive.symbolicate(Path("GlancyPreview"), Path("DWARF/GlancyPreview"))
        self.assertIn("GlancyPreview 0x100006000 init (Sources/ReaderCore/Document.swift:12)", output.getvalue())

    @patch("check_archive.tool")
    def test_exactly_one_arm64_uuid(self, tool):
        identifier = "12345678-1234-1234-1234-123456789ABC"
        path = Path("中文 路径/Glancy")
        row = f"UUID: {identifier} (arm64) {path}\n"
        tool.return_value = row
        self.assertEqual(check_archive.uuid(path), identifier)
        for invalid in ("", row.replace("arm64", "x86_64"), row * 2):
            tool.return_value = invalid
            with self.assertRaisesRegex(ValueError, "one arm64 UUID"):
                check_archive.uuid(path)

    @patch("check_archive.tool")
    def test_real_function_and_nonzero_line_in_correct_source(self, tool):
        binary = Path("GlancyMath")
        dwarf = Path("DWARF/GlancyMath")
        nm = "0000000100001234 T _main\n"
        row = "main (in GlancyMath) (/private/project (copy)/Sources/Math/main.swift:12)"
        zero = row.replace(":12", ":0")
        for invalid in ("0x100001234", zero, row.replace("Math/", "Diagram/"),
                        row.replace("GlancyMath", "Glancy"), row.replace("main ", "0x100001234 ")):
            tool.side_effect = [nm, invalid]
            with self.assertRaisesRegex(ValueError, "source line"):
                check_archive.symbolicate(binary, dwarf)
        tool.side_effect = [nm, zero + "\n" + row]
        with redirect_stdout(StringIO()) as output:
            check_archive.symbolicate(binary, dwarf)
        self.assertEqual(output.getvalue().strip(), "GlancyMath 0x100001238 main (Sources/Math/main.swift:12)")
