"""Export native icons from the transparent mark and small artwork. Requires Pillow."""
import argparse
import io
from pathlib import Path
import struct

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
ART = ROOT / "assets" / "brand"


def frames():
    with Image.open(ART / "mark.png") as mark:
        if mark.mode != "RGBA" or mark.width != mark.height:
            raise ValueError("Expected a square, transparent Ringside master")
        for size in (16, 20, 24, 32, 40, 48, 64, 128, 256, 512, 1024):
            if size <= 48:
                # Use clean small artwork even at fractional display scales.
                source = next(n for n in (16, 32, 48) if n >= size)
                with Image.open(ART / f"favicon-{source}.png") as tiny:
                    image = tiny.convert("RGBA")
            else:
                image = mark
            png = io.BytesIO()
            image.resize((size, size), Image.Resampling.LANCZOS).save(png, "PNG")
            yield size, png.getvalue()


def windows(images):
    sizes = [s for s in images if s <= 256]
    directory = bytearray(struct.pack("<HHH", 0, 1, len(sizes)))
    offset = 6 + 16 * len(sizes)
    for size in sizes:
        length = len(images[size])
        # ICO encodes a width or height of 256 as zero.
        directory += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, length, offset)
        offset += length
    return bytes(directory) + b"".join(images[s] for s in sizes)


def macos(images):
    def chunk(code, data):
        return struct.pack(">4sI", code, 8 + len(data)) + data

    # PNG representations for 16, 32, 128, 256 and 512 points at 1x and 2x.
    sizes = {b"icp4": 16, b"icp5": 32, b"ic07": 128, b"ic08": 256, b"ic09": 512,
             b"ic11": 32, b"ic12": 64, b"ic13": 256, b"ic14": 512, b"ic10": 1024}
    return chunk(b"icns", b"".join(chunk(code, images[s]) for code, s in sizes.items()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ico", type=Path)
    parser.add_argument("--png", type=Path)
    args = parser.parse_args()
    images = dict(frames())
    if args.ico or args.png:
        (args.ico or ROOT / "assets/ringside.ico").write_bytes(windows(images))
        (args.png or ROOT / "assets/ringside.png").write_bytes(images[512])
    else:
        for folder in (ROOT / "assets", ROOT / "src/Ringside/Assets"):
            (folder / "ringside.ico").write_bytes(windows(images))
            (folder / "ringside.png").write_bytes(images[512])
        (ROOT / "assets/ringside.icns").write_bytes(macos(images))
