"""Packs Ringside.app (built on Windows) into a tar.gz that keeps Unix file modes.

Windows file systems drop the executable bit, so every Mach-O file is marked 0755 here,
everything else 0644 and every folder 0755 (readable by all users, the ITMS-90255 lesson).
Also writes a sha256 manifest of every file for the Mac signing brief.

With an arch (arm64 or x64), every Mach-O file must contain code for that CPU, either thin or
as a slice of a universal file, or nothing is written. That keeps an Intel stage from shipping
Apple silicon code under its name, and the other way round.

Usage: python -I make-mac-stage.py <path/to/Ringside.app> <out.tar.gz> <manifest.txt> [arm64|x64]
"""
import hashlib
import os
import struct
import sys
import tarfile

MACHO = {b"\xcf\xfa\xed\xfe", b"\xfe\xed\xfa\xcf", b"\xca\xfe\xba\xbe", b"\xce\xfa\xed\xfe"}
CPU_TYPES = {"arm64": 0x0100000C, "x64": 0x01000007}
CPU_NAMES = {0x0100000C: "arm64", 0x01000007: "x86_64", 7: "i386", 12: "arm"}


def is_macho(path):
    with open(path, "rb") as f:
        return f.read(4) in MACHO


def cpu_types(path):
    """The CPU types in a Mach-O file's header: one for a thin file, one per slice for a universal one."""
    with open(path, "rb") as f:
        head = f.read(8)
        magic = head[:4]
        if magic in (b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe"):   # thin, little-endian
            return [struct.unpack("<i", head[4:8])[0]]
        if magic in (b"\xfe\xed\xfa\xcf", b"\xfe\xed\xfa\xce"):   # thin, big-endian
            return [struct.unpack(">i", head[4:8])[0]]
        if magic == b"\xca\xfe\xba\xbe":                          # universal: big-endian fat header
            count = struct.unpack(">I", head[4:8])[0]
            return [struct.unpack(">i", f.read(20)[:4])[0] for _ in range(count)]
    return []


def describe(types):
    return "+".join(CPU_NAMES.get(t, hex(t)) for t in types) or "unknown"


def main(app, out, manifest, arch=None):
    app = os.path.abspath(app)
    base = os.path.dirname(app)
    if arch is not None and arch not in CPU_TYPES:
        sys.exit(f"unknown arch {arch!r}; use one of {', '.join(CPU_TYPES)}")

    # Check every Mach-O file before writing anything.
    wrong = []
    for root, _, files in os.walk(app):
        for name in files:
            path = os.path.join(root, name)
            if arch is not None and is_macho(path) and CPU_TYPES[arch] not in cpu_types(path):
                wrong.append(f"{os.path.relpath(path, base)} ({describe(cpu_types(path))})")
    if wrong:
        sys.exit(f"Mach-O files without {arch} code:\n  " + "\n  ".join(wrong))

    lines = []
    with tarfile.open(out, "w:gz", format=tarfile.PAX_FORMAT) as tar:
        for root, dirs, files in os.walk(app):
            dirs.sort()
            rel_root = os.path.relpath(root, base).replace(os.sep, "/")
            info = tarfile.TarInfo(rel_root)
            info.type = tarfile.DIRTYPE
            info.mode = 0o755
            tar.addfile(info)
            for name in sorted(files):
                path = os.path.join(root, name)
                rel = f"{rel_root}/{name}"
                macho = is_macho(path)
                info = tar.gettarinfo(path, rel)
                info.mode = 0o755 if macho else 0o644
                info.uid = info.gid = 0
                info.uname = info.gname = ""
                with open(path, "rb") as f:
                    tar.addfile(info, f)
                with open(path, "rb") as f:
                    digest = hashlib.sha256(f.read()).hexdigest()
                lines.append(f"{digest}  {'macho' if macho else 'file '}  {rel}")
    with open(manifest, "w", encoding="utf-8", newline="\n") as m:
        m.write("\n".join(lines) + "\n")
    main_exe = os.path.join(app, "Contents", "MacOS", "Ringside")
    cpu = describe(cpu_types(main_exe)) if os.path.exists(main_exe) else "missing"
    print(f"{len(lines)} files, {sum(1 for l in lines if ' macho ' in l)} Mach-O, "
          f"main executable {cpu} -> {out}")


if __name__ == "__main__":
    if len(sys.argv) not in (4, 5):
        sys.exit(__doc__)
    main(*sys.argv[1:5])
