"""Synthetic nominal-resolution composites, no AppKit window."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Scripts"))
from live_resize import reading_ink, station_matches, station_template


def image(width, size, *positions):
    pixels = bytearray([255]) * (width * 160 * 4)
    for x, y in positions:
        for i in range(1, size):
            for j in (0, size, 2 * size):
                pixels[4 * ((y + i) * width + x + j + i % 2) + 1] = 60
    return pixels


class ReadingInkTests(unittest.TestCase):
    def test_docked_outline_and_visible_table_cannot_mask_blank_text(self):
        rows = [("heading", 2, 8), ("paragraph", 12, 16), ("paragraph", 16, 21), ("table", 28, 60)]
        for scale in (1, 2):
            width, height = 100 * scale, 60 * scale
            gray = bytearray([255]) * (width * height)

            def mark(x, y):
                pos = y * scale * width + x * scale
                gray[pos:pos + 4] = bytes(4)

            def check(lines=rows, **kwargs):
                return reading_ink(gray, (width, height), (35, 10, 50, 45), lines, scale=scale, **kwargs)

            for y in range(60):
                mark(10, y)  # Outline
                mark(95, y)  # Scroller
            for y in (3, 20, 42):  # Toolbar, whitespace, visible table
                mark(45, y)
            self.assertEqual(check(), (False, dict(heading=0, paragraph=0, table=4)))
            mark(40, 13)
            self.assertFalse(check()[0])
            mark(40, 28)
            self.assertEqual(check(), (False, dict(heading=4, paragraph=4, table=4)))
            self.assertIsNone(check(ambiguous=True)[0])
            mark(40, 23)
            self.assertTrue(check()[0])
            self.assertTrue(check(rows + [("paragraph", 44, 52)])[0])
            self.assertIsNone(check(ambiguous=True)[0])
            self.assertIsNone(check(rows[:-1])[0])
            self.assertIsNone(reading_ink(gray, (width, height), (70, 10, 45, 45),
                                          rows, scale=scale)[0])
            offset = 42 * scale * width + 45 * scale
            gray[offset:offset + 4] = bytes([255]) * 4
            self.assertEqual(check(), (False, dict(heading=4, paragraph=8, table=0)))


class StationInkTests(unittest.TestCase):
    def setUp(self):
        frame = dict(pixels=[300, 160], clip=280, column=180)
        self.marker = station_template(image(300, 18, (50, 36)), frame, 35.8, 18, 3)

    def test_follows_ink_in_actual_image_after_reflow(self):
        self.assertEqual(station_matches(image(240, 18, (20, 98)), 240, self.marker), [98])
        frame = dict(pixels=[240, 160], clip=240, column=200)
        data = image(240, 12, (20, 30))
        small = station_template(data, frame, 30, 12, 3)
        self.assertEqual(station_matches(data, 240, small), [30])

    def test_missing_clipped_and_ambiguous(self):
        self.assertEqual(station_matches(image(220, 18), 220, self.marker), [])
        clipped = image(220, 18, (20, 70))
        clipped[4 * (71 * 220 + 57) + 1] = 255
        self.assertEqual(station_matches(clipped, 220, self.marker), [])
        repeated = image(220, 18, (20, 34), (20, 104))
        self.assertEqual(station_matches(repeated, 220, self.marker), [34, 104])

    def test_blank_and_partial_templates_are_not_matches(self):
        frame = dict(pixels=[300, 160], clip=280, column=180)
        blank = image(300, 18)
        for top in (12, 150):
            marker = station_template(blank, frame, top, 18, 3)
            self.assertEqual(station_matches(blank, 300, marker), [])


if __name__ == "__main__":
    unittest.main()
