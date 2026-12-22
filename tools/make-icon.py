"""Export native icons and the light app header from approved artwork. Requires Pillow."""
import argparse
import io
from pathlib import Path
import struct

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
ART = ROOT / "assets" / "brand"
APP = ROOT / "src/Ringside/Assets"


def light_header(dark, light):
    # Both lockups leave a transparent gutter between the symbol and lettering.
    # Copy the full symbol slot, including alpha, to avoid a second dark tile.
    split = 432
    for image in (dark, light):
        if image.mode != "RGBA" or image.size != (1600, 480) or \
                image.getchannel("A").crop((split - 1, 0, split + 1, 480)).getbbox():
            raise ValueError("Expected matching header artwork with a clear gutter")
    header = light.copy()
    header.paste(dark.crop((0, 0, split, dark.height)), (0, 0))
    return header


def frames():
    with Image.open(ART / "mark.png") as mark:
        if mark.mode != "RGBA" or mark.width != mark.height:
            raise ValueError("Expected a square, transparent Ringside master")
        for size in (16, 20, 24, 32, 40, 48, 64, 128, 256, 512, 1024):
            # The web favicons include a square backdrop, even at 16 px.
            # Paint the same transparent outline at every native scale.
            png = io.BytesIO()
            mark.resize((size, size), Image.Resampling.LANCZOS).save(png, "PNG")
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
        for folder in (ROOT / "assets", APP):
            (folder / "ringside.ico").write_bytes(windows(images))
            (folder / "ringside.png").write_bytes(images[512])
        (ROOT / "assets/ringside.icns").write_bytes(macos(images))
        path = APP / "lockup-horizontal-light.png"
        with Image.open(APP / "lockup-horizontal-dark.png") as dark, Image.open(path) as light:
            header = light_header(dark, light)
        header.save(path)
