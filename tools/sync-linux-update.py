"""Synchronize an unsigned, full-only Linux stage after pad-appimage.py, before publication."""
import argparse
from copy import copy
import hashlib
import json
from pathlib import Path
import re
import shutil
import struct
import tempfile
import xml.etree.ElementTree as ET
import zipfile

MEMBER = "lib/app/Ringside.AppImage"
CHUNK = 256 * 1024


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path, algorithm="sha256"):
    h = hashlib.new(algorithm)
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(CHUNK), b""):
            h.update(chunk)
    return h.hexdigest()


def padded_size(path):
    with path.open("rb") as stream:
        header = stream.read(64)
        require(header[:6] == b"\x7fELF\x02\x01" and header[8:11] == b"AI\x02", "Expected ELF64 type 2")
        stride, count = struct.unpack_from("<HH", header, 58)
        offset = struct.unpack_from("<Q", header, 40)[0] + stride * count
        stream.seek(offset)
        sb = stream.read(96)
        require(sb[:4] == b"hsqs" and len(sb) == 96, "Missing SquashFS")
        used = struct.unpack_from("<Q", sb, 40)[0]
        length = offset + ((used + 4095) // 4096) * 4096
        require(used >= 96 and length == path.stat().st_size, "Standalone file is not correctly padded")
        stream.seek(offset + used)
        require(not any(stream.read()), "Nonzero trailing data")
        return offset + used, length


def compare(archive, image, length):
    with archive.open(MEMBER) as embedded, image.open("rb") as standalone:
        require(archive.getinfo(MEMBER).file_size == length, "Unexpected embedded size")
        for chunk in iter(lambda: embedded.read(CHUNK), b""):
            require(chunk == standalone.read(len(chunk)), "Embedded AppImage differs before padding")


def synchronize(root, version, refresh_sums):
    require(re.fullmatch(r"\d+\.\d+\.\d+", version), "Expected numeric version")
    package = root / f"Ringside-{version}-linux-full.nupkg"
    image = root / "Ringside.AppImage"
    modern, legacy = root / "releases.linux.json", root / "RELEASES-linux"
    sums = root / "SHA256SUMS.txt"
    index = json.loads((root / "assets.linux.json").read_bytes())
    require(index == [{"RelativeFileName": package.name, "Type": "Full"},
                      {"RelativeFileName": image.name, "Type": "Portable"}], "Expected full and portable assets only")
    require(list(root.glob("*-linux-*.nupkg")) == [package], "Use a clean single-version Linux stage")
    feed = json.loads(modern.read_bytes())
    entry, = feed["Assets"]
    require((entry["PackageId"], entry["Version"], entry["Type"], entry["FileName"]) ==
            ("Ringside", version, "Full", package.name), "Wrong Linux feed entry")
    old = digest(package, "sha1").upper(), digest(package).upper(), package.stat().st_size
    require((entry["SHA1"], entry["SHA256"], entry["Size"]) == old, "Stale feed checksums")
    line = legacy.read_bytes().decode("utf-8-sig")
    require(line.rstrip("\r\n") == f"{old[0]} {package.name} {old[2]}", "Unexpected RELEASES-linux")
    files = sorted((p for p in root.iterdir() if p.is_file() and p != sums), key=lambda p: p.name.lower())
    if refresh_sums:
        expected = {p.name: digest(p) for p in files}
        require(sorted(sums.read_text("ascii").splitlines()) ==
                sorted(f"{value}  {key}" for key, value in expected.items()), "Unexpected stage checksums")

    used, padded = padded_size(image)
    with tempfile.TemporaryDirectory(dir=root) as temp:
        temp = Path(temp)
        updated = temp / package.name
        with zipfile.ZipFile(package) as src:
            require(sorted(src.namelist()) == sorted(["[Content_Types].xml", "_rels/.rels", "Ringside.nuspec", MEMBER]),
                    "Unexpected, signed or duplicate entries")
            meta = ET.fromstring(src.read("Ringside.nuspec")).find("{*}metadata")
            require([meta.findtext("{*}" + key) for key in ("id", "version", "channel", "rid")] ==
                    ["Ringside", version, "linux", "linux-x64"], "Wrong package identity")
            size = src.getinfo(MEMBER).file_size
            require(size in (used, padded), "Unexpected payload length")
            compare(src, image, size)
            if size == padded:
                print("Already synchronized")
                return
            with zipfile.ZipFile(updated, "w") as dst:
                dst.comment = src.comment
                for info in src.infolist():
                    with (image.open("rb") if info.filename == MEMBER else src.open(info)) as data:
                        with dst.open(copy(info), "w") as out:
                            shutil.copyfileobj(data, out, CHUNK)
                    dst.getinfo(info.filename).external_attr = info.external_attr
            with zipfile.ZipFile(updated) as check:
                compare(check, image, padded)
                for name in src.namelist():
                    if name != MEMBER:
                        require(check.read(name) == src.read(name), "Metadata changed")

        entry.update(SHA1=digest(updated, "sha1").upper(), SHA256=digest(updated).upper(), Size=updated.stat().st_size)
        (temp / modern.name).write_bytes(json.dumps(feed, ensure_ascii=False, separators=(",", ":")).encode())
        line = line.replace(old[0], entry["SHA1"], 1).replace(" " + str(old[2]), " " + str(entry["Size"]), 1)
        (temp / legacy.name).write_bytes(line.encode("utf-8-sig"))
        changes = [package, modern, legacy]
        if refresh_sums:
            for p in changes:
                expected[p.name] = digest(temp / p.name)
            (temp / sums.name).write_bytes("".join(f"{expected[p.name]}  {p.name}\r\n" for p in files).encode("ascii"))
            changes.append(sums)
        # Only run against an unpublished disposable stage. Cross-file replacement is not atomic.
        for dest in changes:
            (temp / dest.name).replace(dest)
        print("Synchronized", package.name, entry["SHA256"], entry["Size"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("version")
    parser.add_argument("--refresh-sums", action="store_true",
                        help="Verify and update an existing stage checksum list. Otherwise build.ps1 creates it next.")
    args = parser.parse_args()
    synchronize(args.directory.resolve(), args.version, args.refresh_sums)
