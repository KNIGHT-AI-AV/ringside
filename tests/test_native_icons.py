"""Check the generated and packaged icons with the same Pillow dependency as make-icon.py."""
import io
from pathlib import Path
import runpy
import unittest

from PIL import Image


ROOT = Path(__file__).resolve().parents[1]


class NativeIcons(unittest.TestCase):
    def test_headers_share_the_transparent_symbol_and_keep_light_lettering(self):
        assets = ROOT / "src/Ringside/Assets"
        generate = runpy.run_path(str(ROOT / "tools/make-icon.py"))["light_header"]
        with Image.open(assets / "lockup-horizontal-dark.png") as dark, \
                Image.open(assets / "lockup-horizontal-light.png") as light:
            expected = generate(dark, light)
            self.assertEqual(dark.size, light.size)
            self.assertEqual(expected.tobytes(), light.tobytes())
            slot = (0, 0, 432, 480)
            self.assertEqual(light.crop(slot).tobytes(), dark.crop(slot).tobytes())
            wordmark = (432, 0, 1600, 480)
            self.assertEqual(expected.crop(wordmark).tobytes(), light.crop(wordmark).tobytes())

    def check_frame(self, image):
        alpha = image.convert("RGBA").getchannel("A")
        width, height = image.size
        self.assertEqual(width, height)
        for x in (0, width - 1):
            for y in (0, height - 1):
                self.assertEqual(alpha.getpixel((x, y)), 0, f"Opaque corner in {width}px icon")
        self.assertGreater(alpha.getextrema()[1], 240, "Missing icon artwork")

    def test_generator_keeps_transparent_corners_at_every_size(self):
        generator = runpy.run_path(str(ROOT / "tools/make-icon.py"))
        for size, png in generator["frames"]():
            with self.subTest(size=size), Image.open(io.BytesIO(png)) as frame:
                self.check_frame(frame)

    def test_native_files_keep_transparent_corners(self):
        assets = ROOT / "assets"
        for name in ("ringside.ico", "ringside.png"):
            self.assertEqual((assets / name).read_bytes(), (ROOT / "src/Ringside/Assets" / name).read_bytes())
        with Image.open(assets / "ringside.png") as png:
            self.check_frame(png)
        with Image.open(assets / "ringside.ico") as ico:
            for size in ico.ico.sizes():
                with self.subTest(ico=size):
                    self.check_frame(ico.ico.getimage(size))
        with Image.open(assets / "ringside.icns") as icns:
            for size in icns.icns.itersizes():
                with self.subTest(icns=size):
                    self.check_frame(icns.icns.getimage(size))


if __name__ == "__main__":
    unittest.main()
