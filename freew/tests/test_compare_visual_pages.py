import runpy
import tempfile
import unittest
from pathlib import Path

from PIL import Image, ImageDraw


compare = runpy.run_path(str(Path(__file__).with_name("compare-visual-pages.py")))


class VisualBandTests(unittest.TestCase):
    def test_pagination_requires_positive_integer_count(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "pagination.json"
            path.write_text('{"actualPageCount": 3}', encoding="utf-8")
            self.assertEqual(compare["read_page_count"](path), 3)
            for value in ("0", "true", '"3"'):
                path.write_text('{"actualPageCount": ' + value + '}', encoding="utf-8")
                with self.assertRaises(ValueError):
                    compare["read_page_count"](path)

    def test_bands_join_glyph_gaps_but_not_lines(self):
        image = Image.new("RGB", (100, 100), "white")
        draw = ImageDraw.Draw(image)
        draw.rectangle((10, 20, 40, 23), fill="black")
        draw.rectangle((10, 26, 40, 29), fill="black")
        draw.rectangle((10, 40, 40, 45), fill="black")
        self.assertEqual(compare["ink_bands"](image), [(20, 30), (40, 46)])

    def test_alignment_reports_shift_and_missing_bands(self):
        shifts, missing_ref, missing_actual = compare["band_displacements"](
            [(10, 16), (40, 46), (70, 76)], [(6, 12), (66, 72), (90, 96)])
        self.assertEqual(shifts, [-4, -4])
        self.assertEqual((missing_ref, missing_actual), (1, 1))

    def test_empty_alignment(self):
        self.assertEqual(compare["band_displacements"]([], []), ([], 0, 0))


if __name__ == "__main__":
    unittest.main()
