"""Offline Mac staging checks. Run python -I tests/test_mac_stage.py."""
import hashlib
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ARM, INTEL = 0x0100000C, 0x01000007


def thin(cpu, kind=2):
    # 64-bit header plus a single LC_MAIN. No runnable code or signing material.
    return struct.pack("<8I2I2Q", 0xFEEDFACF, cpu, 0, kind, 1, 24, 0, 0, 0x80000028, 24, 0, 0)


def fat(second=INTEL):
    a, b = thin(ARM), thin(second)
    return (struct.pack(">II", 0xCAFEBABE, 2) +
            struct.pack(">5I", ARM, 0, 48, len(a), 0) +
            struct.pack(">5I", INTEL, 0, 48 + len(a), len(b), 0) + a + b)


class MacStage(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.app = self.root / "Ringside.app"
        self.exe = self.app / "Contents/MacOS/Ringside"
        self.exe.parent.mkdir(parents=True)
        self.archive = self.root / "stage.tar.gz"
        self.manifest = self.root / "manifest.txt"

    def stage(self, arch):
        return subprocess.run([sys.executable, "-I", ROOT / "tools/make-mac-stage.py", self.app,
                               self.archive, self.manifest, arch], capture_output=True, text=True)

    def test_thin_and_universal(self):
        for arch, data in (("arm64", thin(ARM)), ("x64", thin(INTEL)), ("arm64", fat()), ("x64", fat())):
            with self.subTest(arch=arch, size=len(data)):
                self.exe.write_bytes(data)
                result = self.stage(arch)
                self.assertEqual(0, result.returncode, result.stderr)
                with tarfile.open(self.archive) as tar:
                    entry = tar.getmember("Ringside.app/Contents/MacOS/Ringside")
                    self.assertEqual(0o755, entry.mode)
                    self.assertEqual(data, tar.extractfile(entry).read())
                self.assertIn(hashlib.sha256(data).hexdigest(), self.manifest.read_text())

    def test_invalid_main_does_not_emit_outputs(self):
        for label, data in (("missing", None), ("text", b"not a binary"), ("truncated", thin(ARM)[:8]),
                            ("dylib", thin(ARM, 6)), ("wrong cpu", thin(INTEL)),
                            ("truncated fat", fat()[:-1]), ("false slice", fat(ARM))):
            with self.subTest(label=label):
                self.archive.unlink(missing_ok=True)
                self.manifest.unlink(missing_ok=True)
                if data is not None:
                    self.exe.write_bytes(data)
                result = self.stage("arm64")
                self.assertNotEqual(0, result.returncode)
                self.assertNotIn("Traceback", result.stderr)
                self.assertFalse(self.archive.exists())
                self.assertFalse(self.manifest.exists())

    def test_bad_library_or_arch_is_rejected_before_any_output(self):
        self.exe.write_bytes(thin(INTEL))
        lib = self.exe.parent / "other.dylib"
        valid = thin(INTEL, 6)
        for arch, data in (("x64", b"wrong format"), ("x64", valid[:36] + bytes(20)),
                           ("x64", struct.pack("<I", 0xFEEDFACE) + valid[4:]), ("unknown", valid)):
            with self.subTest(arch=arch, header=data[:4]):
                lib.write_bytes(data)
                self.assertNotEqual(0, self.stage(arch).returncode)
                self.assertFalse(self.archive.exists())
                self.assertFalse(self.manifest.exists())

    def test_linked_bundle_entry_is_rejected(self):
        self.exe.write_bytes(thin(INTEL))
        try:
            (self.exe.parent / "linked").symlink_to(self.exe)
        except OSError:
            self.skipTest("Creating test links is unavailable")
        self.assertNotEqual(0, self.stage("x64").returncode)
        self.assertFalse(self.archive.exists())
        self.assertFalse(self.manifest.exists())

    def test_wrong_library_preserves_existing_outputs(self):
        self.exe.write_bytes(thin(INTEL))
        (self.exe.parent / "helper.dylib").write_bytes(thin(ARM, 6))
        for path in (self.archive, self.manifest):
            path.write_bytes(b"previous")
        self.assertNotEqual(0, self.stage("x64").returncode)
        for path in (self.archive, self.manifest):
            self.assertEqual(b"previous", path.read_bytes())

    @unittest.skipUnless(shutil.which("pwsh") and shutil.which("python"), "requires pwsh and python")
    def test_single_arch_build_preserves_the_other_stage(self):
        # Run the real mac build path with a synthetic publish step, in a disposable project.
        for source in ("build.ps1", "tools/make-mac-stage.py", "packaging/macos/Info.plist", "assets/ringside.icns"):
            (self.root / source).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / source, self.root / source)
        (self.root / "osx-arm64").write_bytes(thin(ARM))
        (self.root / "osx-x64").write_bytes(thin(INTEL))
        shim = self.root / "publish.ps1"
        shim.write_text("""
$rid = $args[[array]::IndexOf($args, '-r') + 1]
$dest = $args[[array]::IndexOf($args, '-o') + 1]
New-Item -Type Directory -Force (Join-Path $dest 'claude-plugin') | Out-Null
Copy-Item -LiteralPath $rid -Destination (Join-Path $dest 'Ringside')
exit 0
""")
        stage = self.root / "artifacts/mac"
        for arch in ("arm64", "x64"):
            with self.subTest(arch=arch):
                sibling = "Ringside.app" if arch == "x64" else "osx-x64/Ringside.app"
                marker = stage / sibling / "other-cpu"
                marker.parent.mkdir(parents=True, exist_ok=True)
                marker.write_text("keep")
                other = "arm64" if arch == "x64" else "x64"
                archive = stage / f"Ringside-2.3.0-osx-{other}-unsigned.tar.gz"
                manifest = stage / ("MANIFEST-2.3.0.txt" if other == "arm64" else "MANIFEST-2.3.0-osx-x64.txt")
                for path in (archive, manifest):
                    path.write_bytes(b"keep")
                result = subprocess.run(["pwsh", "-NoProfile", "-File", self.root / "build.ps1", "-Target", "mac",
                                         "-MacArch", arch, "-Dotnet", shim, "-Version", "2.3.0", "-SkipTests"],
                                        cwd=self.root, capture_output=True, text=True)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertTrue((stage / f"Ringside-2.3.0-osx-{arch}-unsigned.tar.gz").exists())
                self.assertTrue(marker.exists(), "sibling CPU bundle was removed")
                for path in (archive, manifest):
                    self.assertEqual(b"keep", path.read_bytes())


if __name__ == "__main__":
    unittest.main()
