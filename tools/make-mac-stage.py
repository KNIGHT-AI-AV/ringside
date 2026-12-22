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

THIN = {b"\xcf\xfa\xed\xfe": ("<", 32), b"\xfe\xed\xfa\xcf": (">", 32),
        b"\xce\xfa\xed\xfe": ("<", 28), b"\xfe\xed\xfa\xce": (">", 28)}
FAT = {b"\xca\xfe\xba\xbe": ">5I", b"\xbe\xba\xfe\xca": "<5I",
       b"\xca\xfe\xba\xbf": ">IIQQII", b"\xbf\xba\xfe\xca": "<IIQQII"}
MACHO = THIN.keys() | FAT.keys()
CPU_TYPES = {"arm64": 0x0100000C, "x64": 0x01000007}
CPU_NAMES = {0x0100000C: "arm64", 0x01000007: "x86_64", 7: "i386", 12: "arm"}


def is_macho(path):
    with open(path, "rb") as f:
        return f.read(4) in MACHO


def thin_cpu(f, offset, length, executable):
    f.seek(offset)
    header = f.read(32)
    magic = header[:4]
    if magic not in THIN:
        raise ValueError("missing Mach-O header")
    order, size = THIN[magic]
    if length < size:
        raise ValueError("truncated Mach-O header")
    cpu, _, kind, commands, command_bytes = struct.unpack_from(order + "5I", header, 4)
    if command_bytes > length - size or commands * 8 > command_bytes:
        raise ValueError("invalid Mach-O load command bounds")
    if (cpu in CPU_TYPES.values() and (size != 32 or order != "<" or not commands)):
        raise ValueError("expected a little-endian 64-bit Mach-O image")
    cursor = offset + size
    end = cursor + command_bytes
    for _ in range(commands):
        f.seek(cursor)
        _, span = struct.unpack(order + "II", f.read(8))
        if span < 8 or span % (8 if size == 32 else 4) or cursor + span > end:
            raise ValueError("invalid Mach-O load command size")
        cursor += span
    if cursor != end:
        raise ValueError("invalid Mach-O load command count")
    if executable and (kind != 2 or cpu not in CPU_TYPES.values()):
        raise ValueError("expected a 64-bit Mach-O executable")
    return cpu


def cpu_types(path, executable=False):
    """Check each slice rather than trusting the architecture advertised by a fat header."""
    with open(path, "rb") as f:
        length = os.fstat(f.fileno()).st_size
        head = f.read(8)
        magic = head[:4]
        if magic not in FAT:
            return [thin_cpu(f, 0, length, executable)]
        if len(head) < 8:
            raise ValueError("truncated universal header")
        fmt = FAT[magic]
        count = struct.unpack(fmt[0] + "I", head[4:])[0]
        size = struct.calcsize(fmt)
        end = 8 + count * size
        if not count or end > length:
            raise ValueError("invalid universal header")
        types = []
        ranges = []
        for index in range(count):
            f.seek(8 + index * size)
            cpu, _, offset, span, *_ = struct.unpack(fmt, f.read(size))
            if offset < end or offset + span > length or thin_cpu(f, offset, span, executable) != cpu:
                raise ValueError("invalid universal slice or CPU mismatch")
            if any(start < offset + span and offset < stop for start, stop in ranges):
                raise ValueError("overlapping universal slices")
            ranges.append((offset, offset + span))
            types.append(cpu)
        return types


def describe(types):
    return "+".join(CPU_NAMES.get(t, hex(t)) for t in types) or "unknown"


def main(app, out, manifest, arch=None):
    app = os.path.abspath(app)
    base = os.path.dirname(app)
    if arch is not None and arch not in CPU_TYPES:
        sys.exit(f"unknown arch {arch!r}; use one of {', '.join(CPU_TYPES)}")

    # Check every Mach-O file before writing anything.
    main_exe = os.path.join(app, "Contents", "MacOS", "Ringside")
    def reject_links(path):
        if os.path.islink(path) or getattr(os.path, "isjunction", lambda _: False)(path):
            sys.exit(f"Linked bundle entry {os.path.relpath(path, base)}")

    for path in (app, os.path.join(app, "Contents"), os.path.dirname(main_exe), main_exe):
        reject_links(path)
    if not os.path.isfile(main_exe):
        sys.exit("Missing main executable Contents/MacOS/Ringside")
    wrong = []
    path = main_exe
    try:
        main_types = cpu_types(main_exe, executable=True)
        for root, dirs, files in os.walk(app):
            for name in dirs + files:
                reject_links(os.path.join(root, name))
            for name in files:
                path = os.path.join(root, name)
                if not is_macho(path):
                    if name.lower().endswith(".dylib"):
                        raise ValueError("missing Mach-O library header")
                    continue
                types = main_types if path == main_exe else cpu_types(path)
                if arch and CPU_TYPES[arch] not in types:
                    wrong.append(f"{os.path.relpath(path, base)} ({describe(types)})")
    except (ValueError, OSError, struct.error) as error:
        sys.exit(f"Invalid Mac stage {os.path.relpath(path, base)}: {error}")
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
    cpu = describe(main_types)
    print(f"{len(lines)} files, {sum(1 for l in lines if ' macho ' in l)} Mach-O, "
          f"main executable {cpu} -> {out}")


if __name__ == "__main__":
    if len(sys.argv) not in (4, 5):
        sys.exit(__doc__)
    main(*sys.argv[1:5])
