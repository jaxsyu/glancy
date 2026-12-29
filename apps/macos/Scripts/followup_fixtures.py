"""Synthetic PDFs for passive reading, navigation, text and permissions."""
from pathlib import Path
import subprocess
import sys
import zlib

from bench import ROOT


def stream(data, attributes=b""):
    return (b"<< " + attributes + b" /Length %d >>\nstream\n" % len(data)
            + data + b"\nendstream")


def raster(scale=1):
    # A deliberately image-only line reading SCAN 314. No hidden text or OCR.
    glyphs = {
        "S": "1111 1000 1111 0001 1111", "C": "1111 1000 1000 1000 1111",
        "A": "0110 1001 1111 1001 1001", "N": "1001 1101 1011 1001 1001",
        " ": "0000 0000 0000 0000 0000", "3": "1111 0001 0111 0001 1111",
        "1": "0010 0110 0010 0010 0111", "4": "1001 1001 1111 0001 0001",
    }
    pixels = bytes(16 if bit == "1" else 243 for row in range(5) for _ in range(scale) for char in "SCAN 314"
                   for bit in glyphs[char].split()[row] + "0" for _ in range(scale))
    size = b"/Width %d /Height %d" % (40 * scale, 5 * scale)
    return stream(zlib.compress(pixels), b"/Type /XObject /Subtype /Image " + size +
                  b" /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode")


def pdf(kind):
    catalog = b""
    mapping = b""
    annotations = b""
    images = b""
    extra = []
    page = (b"BT /F1 24 Tf 60 688 Td (Glancy - Reading sample) Tj "
            b"0 -68 Td (Budget 72846) Tj ET")
    if kind == "mixed":
        images = b"/XObject << /Scan 6 0 R >>"
        page += b"\nq 240 0 0 30 60 520 cm /Scan Do Q"
        extra = [raster()]
    elif kind in ("highlight", "highlight-action", "highlight-additional"):
        annotations = b"/Annots [6 0 R]"
        action = b"<< /S /Named /N /FirstPage >>"
        entry = {"highlight-action": b"/A " + action,
                 "highlight-additional": b"/AA << /U " + action + b" >>"}.get(kind, b"")
        extra = [b"<< /Type /Annot /Subtype /Highlight /Rect [57 614 219 642] "
                 b"/QuadPoints [57 642 219 642 57 614 219 614] /C [1 1 0] /F 4 " + entry + b">>"]
    elif kind.startswith("form"):
        catalog = (b"/AcroForm << /Fields [6 0 R] /DR << /Font << /F1 4 0 R >> >> "
                   b"/DA (/F1 12 Tf 0 g) /NeedAppearances true >>")
        annotations = b"/Annots [6 0 R]"
        extra = [b"<< /Type /Annot /Subtype /Widget /FT /Tx /T (Amount) /V (6400) "
                 b"/Rect [60 490 260 520] /P 3 0 R /F 4 >>"]
        if kind == "form-orphan":
            catalog = b""
        elif kind == "form-wrong-page":
            extra[0] = extra[0].replace(b"/P 3", b"/P 2")
        elif kind == "form-unsafe":
            extra[0] = extra[0].replace(b"/FT", b"/AA << /K << /S /JavaScript /JS () >> >> /FT")
        elif kind == "form-hidden":
            extra[0] = extra[0].replace(b"/F 4", b"/F 2")
        elif kind == "form-missing":
            annotations = b""
        elif kind == "form-appearance":
            extra[0] = extra[0].replace(b"/FT", b"/AP << >> /FT")
        elif kind == "form-narrow":
            extra[0] = extra[0].replace(b"260 520", b"62 520")
        elif kind == "form-xfa":
            catalog = catalog.replace(b"/Fields", b"/XFA [] /Fields")
        elif kind == "form-other":
            extra[0] = extra[0].replace(b"6400", b"Value 951")
        elif kind.startswith("form-cjk"):
            value = {"form-cjk": "预算金额", "form-cjk-mixed": "研发部 Q4 预算 6400 元",
                     "form-cjk-overflow": "采购计划" * 8, "form-cjk-control": "预算\n金额",
                     "form-cjk-missing": "预算\u0378", "form-cjk-bidi": "预算\u202e123"}[kind]
            encoded = b"<FEFF" + value.encode("utf-16-be").hex().encode() + b">"
            extra[0] = extra[0].replace(b"(6400)", encoded)
        elif kind.startswith("form-static"):
            catalog = catalog.replace(b"/NeedAppearances true", b"")
            extra[0] = extra[0].replace(b"/FT", b"/AP << /N 7 0 R >> /FT")
            appearance = (b"/Type /XObject /Subtype /Form /BBox [0 0 200 30] "
                          b"/Resources << /Font << /Helv 4 0 R >> >>")
            ink = (b"/Tx BMC q 0 0 200 30 re W n BT /Helv 14 Tf 0.1 0.3 0.6 rg "
                   b"1 0 0 1 84 10 Tm (6400) Tj ET Q EMC")
            if kind == "form-static-left":
                ink = b"q BT /Helv 12 Tf 0 g 3 11 Td (6400) Tj ET Q"
            elif kind == "form-static-wrong":
                ink = ink.replace(b"(6400)", b"(9400)")
            elif kind == "form-static-clip":
                ink = ink.replace(b"200 30 re", b"90 30 re")
            elif kind == "form-static-matrix":
                appearance += b" /Matrix [1 0 0 1 2 3]"
            elif kind == "form-static-action":
                extra[0] = extra[0].replace(b"/FT", b"/A << /S /Launch >> /FT")
            elif kind == "form-static-extra":
                ink += b" /X1 Do"
            elif kind == "form-static-compressed":
                ink = zlib.compress(ink)
                appearance += b" /Filter /FlateDecode"
            extra.append(stream(ink, appearance))
    elif kind.startswith("action"):
        catalog = b"/OpenAction << /S /Named /N /FirstPage >>"
        if kind == "action-fit":
            catalog = b"/OpenAction [3 0 R /Fit]"
        elif kind == "action-goto":
            catalog = b"/OpenAction << /S /GoTo /D [3 0 R /Fit] >>"
        elif kind == "action-wrong":
            catalog = b"/OpenAction [2 0 R /Fit]"
        elif kind == "action-remote":
            catalog = b"/OpenAction << /S /GoToR /D [0 /Fit] /F (remote.pdf) >>"
        elif kind == "action-chain":
            catalog = catalog.replace(b"/N /FirstPage", b"/N /FirstPage /Next << /S /Launch >>")
        elif kind == "action-unsafe":
            catalog = b"/OpenAction << /S /JavaScript /JS () >>"
        elif kind == "action-page":
            annotations = b"/AA << /O << /S /JavaScript /JS () >> >>"
        elif kind == "action-extra":
            catalog += b" /AA << /WC << /S /JavaScript /JS () >> >>"
        elif kind == "action-files":
            catalog += b" /Names << /EmbeddedFiles << /Names [] >> >>"
        elif kind == "action-script":
            catalog += b" /Names << /JavaScript << /Names [] >> >>"
    elif kind == "attachment":
        annotations = b"/Annots [<< /Subtype /FileAttachment /FS << /Type /Filespec /F (note.txt) >> >>]"
    elif kind == "unreadable":
        # Visible glyphs with only replacement characters in the Unicode map.
        mapping = b"/ToUnicode 6 0 R"
        page = b"BT /F1 24 Tf 60 620 Td (AAAAAAAAAAAA) Tj ET"
        extra = [stream(b"""/CIDInit /ProcSet findresource begin
12 dict begin begincmap
/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
/CMapName /Glancy def /CMapType 2 def
1 begincodespacerange <00> <FF> endcodespacerange
1 beginbfchar <41> <FFFD> endbfchar
endcmap CMapName currentdict /CMap defineresource pop end end""")]
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R " + catalog + b" >>",
        b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R "
        b"/Resources << /Font << /F1 4 0 R >> " + images + b" >> " + annotations + b" >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica " + mapping + b">>", stream(page), *extra,
    ]
    return assemble(objects)


def scanned(text_after=False):
    image = b"q 200 0 0 25 60 620 cm /Scan Do Q\nq 200 0 0 25 300 620 cm /Scan Do Q"
    text = b"BT /F1 24 Tf 60 620 Td (Budget 72846) Tj ET"
    return assemble([
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R "
        b"/Resources << /XObject << /Scan 7 0 R >> >> >>",
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 6 0 R "
        b"/Resources << /XObject << /Scan 7 0 R >> /Font << /F1 8 0 R >> >> >>",
        stream(image), stream(text if text_after else image), raster(scale=8),
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ])


def create_text_pdfs(folder):
    (folder / "scan.pdf").write_bytes(scanned())
    (folder / "scan-first.pdf").write_bytes(scanned(text_after=True))
    (folder / "unreadable.pdf").write_bytes(pdf("unreadable"))
    (folder / "damaged.pdf").write_bytes(pdf("text")[:64])
    (folder / "unknown.pdf").write_bytes(b"Not a PDF")
    subprocess.run(["swift", "-module-cache-path", str(ROOT / ".build/modules"),
                    str(ROOT / "Tests/PDFChecks/Permissions.swift"), str(folder.resolve())], check=True)


def bookmarks(short=False):
    count = 2 if short else 4
    kids = " ".join(f"{4 + i * 2} 0 R" for i in range(count))
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R /Outlines 12 0 R >>",
        f"<< /Type /Pages /Kids [{kids}] /Count {count} >>".encode(),
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ]
    for i in range(4):
        objects.append(f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 1200] /Contents {5 + i * 2} 0 R "
                       "/Resources << /Font << /F1 3 0 R >> >> >>".encode())
        lines = [f"BT /F1 20 Tf 50 {y} Td (Reading notes - Page {i+1} - Section {j}) Tj ET"
                 for j, y in enumerate(range(1120, 0, -100), 1)]
        objects.append(stream("\n".join(lines).encode()))
    if short:
        objects.extend([
            b"<< /Type /Outlines /First 13 0 R /Last 13 0 R /Count 1 >>",
            b"<< /Parent 12 0 R /Title (Revised) /Dest [4 0 R /Fit] >>",
        ])
    else:
        objects.extend([
            b"<< /Type /Outlines /First 13 0 R /Last 20 0 R /Count 9 >>",
            b"<< /Parent 12 0 R /Title (Part I) /First 14 0 R /Last 15 0 R /Count 3 "
            b"/Next 16 0 R /Dest [4 0 R /Fit] >>",
            b"<< /Parent 13 0 R /Title (Detail) /Next 15 0 R /Dest [6 0 R /XYZ 0 580 2] "
            b"/First 21 0 R /Last 21 0 R /Count 1 >>",
            b"<< /Parent 13 0 R /Title (Appendix) /Prev 14 0 R /A << /S /GoTo /D [10 0 R /FitH 720] "
            b"/Next << /S /Named /N /FirstPage >> >> >>",
            b"<< /Parent 12 0 R /Title (Missing) /Prev 13 0 R /Next 17 0 R >>",
            b"<< /Parent 12 0 R /Title (Website) /Prev 16 0 R /Next 18 0 R "
            b"/A << /S /URI /URI (https://example.invalid/) >> >>",
            b"<< /Parent 12 0 R /Title (Remote) /Prev 17 0 R /Next 19 0 R "
            b"/A << /S /GoToR /F (other.pdf) /D [0 /Fit] >> >>",
            b"<< /Parent 12 0 R /Title (Broken) /Prev 18 0 R /Next 20 0 R /Dest [99 0 R /Fit] >>",
            b"<< /Parent 12 0 R /Title (Bottom) /Prev 19 0 R /Dest [8 0 R /XYZ null 30 null] >>",
            b"<< /Parent 14 0 R /Title (Off page) /Dest [8 0 R /XYZ 0 -90 null] >>",
        ])
    return assemble(objects)


def sizes(anchor_pages=None):
    # Distinct corners and inset frames expose cropping and orientation errors.
    pages = anchor_pages or [(600, 900, 0), (1000, 460, 0), (480, 800, 90), (360, 540, 0), (720, 420, 270)]
    assert len(pages) == 5
    kids = " ".join(f"{4 + i * 2} 0 R" for i in range(len(pages)))
    objects = [
        b"<< /Type /Catalog /Pages 2 0 R /Outlines 14 0 R >>",
        f"<< /Type /Pages /Kids [{kids}] /Count {len(pages)} >>".encode(),
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ]
    for i, (w, h, rotation) in enumerate(pages):
        objects.append(f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Rotate {rotation} "
                       f"/Contents {5 + i * 2} 0 R /Resources << /Font << /F1 3 0 R >> >> >>".encode())
        content = (f"0.1 0.45 0.5 RG 3 w 6 6 {w-12} {h-12} re S\n"
                   f"0.9 0.3 0.1 rg 12 {h-36} 24 24 re f 0.1 0.3 0.7 rg {w-36} 12 24 24 re f\n"
                   f"0 g BT /F1 18 Tf 44 {h-60} Td (Sheet {i+1} - {w} x {h} - Rotation {rotation}) Tj ET\n")
        if anchor_pages:
            # Dense columns and a known marker remain identifiable when turned sideways.
            content += "".join(f"BT /F1 12 Tf {x} {y} Td (Column {x} - Reading at {y}) Tj ET\n"
                               for x in range(30, w-125, 158) for y in range(h-90, 24, -18))
            content += f"0.8 0.1 0.1 rg {w*.45-6} {h*.55-6} 12 12 re f\n"
        else:
            content += "\n".join(f"BT /F1 13 Tf 44 {y} Td (Reading the original page at line {j}) Tj ET"
                                 for j, y in enumerate(range(h-110, 40, -42), 1))
        objects.append(stream(content.encode()))
    objects.extend([
        b"<< /Type /Outlines /First 15 0 R /Last 15 0 R /Count 1 >>",
        b"<< /Parent 14 0 R /Title (Landscape) /Dest [6 0 R /Fit] >>",
    ])
    return assemble(objects)


def assemble(objects):
    output = b"%PDF-1.4\n"
    offsets = []
    for i, obj in enumerate(objects, 1):
        offsets.append(len(output))
        output += f"{i} 0 obj\n".encode() + obj + b"\nendobj\n"
    start = len(output)
    count = len(objects) + 1
    output += f"xref\n0 {count}\n0000000000 65535 f \n".encode()
    for offset in offsets:
        output += f"{offset:010d} 00000 n \n".encode()
    return output + f"trailer\n<< /Size {count} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n".encode()


def create_pdfs(folder):
    (folder / "sizes.pdf").write_bytes(sizes())
    (folder / "bookmarks.pdf").write_bytes(bookmarks())
    (folder / "short.pdf").write_bytes(bookmarks(short=True))
    for kind in ("text", "mixed", "highlight", "form", "action", "highlight-action", "highlight-additional",
                 "form-unsafe", "form-hidden", "form-missing", "form-appearance", "form-narrow", "form-xfa",
                 "form-other", "form-orphan", "form-wrong-page", "attachment", "action-fit", "action-goto",
                 "form-cjk", "form-cjk-mixed", "form-cjk-overflow", "form-cjk-control", "form-cjk-missing", "form-cjk-bidi",
                 "form-static", "form-static-left", "form-static-wrong", "form-static-clip", "form-static-matrix",
                 "form-static-action", "form-static-extra", "form-static-compressed",
                 "action-wrong", "action-remote", "action-unsafe", "action-chain", "action-page", "action-extra", "action-files", "action-script"):
        (folder / f"{kind}.pdf").write_bytes(pdf(kind))


def create(folder):
    create_pdfs(folder)
    source = (ROOT / "fixtures/sample.md").read_text().split("## 第1节")[0]
    tail = "\n".join(f"\nRow {i:02} · Reading after the table.\n" for i in range(1, 34))
    for name in ("foreground.md", "finder.markdown"):
        (folder / name).write_text(source + tail)
    (folder / "sample.png").write_bytes((ROOT / "fixtures/sample.png").read_bytes())
    (folder / "paste.txt").write_text("")


def search_pages():
    """Identical searchable ink positions on light, dark and coloured paper."""
    pages = [(b"1 1 1", b".09 .16 .23"), (b".08 .14 .21", b".96 .98 1"), (b".74 .89 .84", b".05 .21 .19")]
    objects = [b"<< /Type /Catalog /Pages 2 0 R >>", b"<< /Type /Pages /Kids [4 0 R 6 0 R 8 0 R] /Count 3 >>",
               b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    for number, (paper, ink) in enumerate(pages, 1):
        objects.append(b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 444] /Contents %d 0 R "
                       b"/Resources << /Font << /F1 3 0 R >> >> >>" % (2 * number + 3))
        objects.append(stream(paper + b" rg 0 0 612 444 re f " + ink + b" rg "
                              b"BT /F1 12 Tf 48 392 Td (NORTH BANK LIBRARY    /    0%d) Tj "
                              b"/F1 32 Tf 0 -76 Td (Night reading) Tj /F1 19 Tf "
                              b"0 -72 Td (Budget review for September) Tj "
                              b"0 -42 Td (Monthly budget       3,200) Tj "
                              b"0 -42 Td (Pilot period                3 months) Tj "
                              b"0 -42 Td (Total BUDGET         9,600) Tj ET" % number))
    return assemble(objects)


if __name__ == "__main__":
    base = Path(sys.argv[1])
    base.mkdir(parents=True, exist_ok=False)
    create(base)
    create_text_pdfs(base)
