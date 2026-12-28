#!/usr/bin/env python3
"""
Builds the three single-file universal Iran VPN Desktop deliverables:
  1. release-desktop/IranVPN-Windows.exe  (PE32 x86 universal: x86 + x64 WOW64 + ARM64 WOW64; embeds 386/amd64/arm64 sing-box cores)
  2. release-desktop/IranVPN-Linux        (Self-extracting POSIX sh bundle: x86_64 + arm64 + i386 static binaries)
  3. release-desktop/IranVPN-macOS        (Genuine Mach-O Universal 2 Fat Binary: x86_64 + arm64)
"""
import hashlib
import os
import struct
import subprocess
import sys
import gzip
from pathlib import Path

ROOT = Path("/home/antigravity/OmniTunnel")
DESKTOP = ROOT / "desktop"
OUT = ROOT / "release-desktop"
STAGE = ROOT / ".cache-engines" / "desktop-build"
GO = "/usr/local/go/bin/go"


def go_build(goos: str, goarch: str, dest: Path, extra_ldflags: str = ""):
    env = os.environ.copy()
    env["CGO_ENABLED"] = "0"
    env["GOOS"] = goos
    env["GOARCH"] = goarch
    ldflags = "-s -w" + (" " + extra_ldflags if extra_ldflags else "")
    cmd = [GO, "build", "-trimpath", f"-ldflags={ldflags}", "-o", str(dest), "."]
    print(f"[build] {goos}/{goarch} -> {dest.name}", flush=True)
    subprocess.check_call(cmd, cwd=DESKTOP, env=env)
    print(f"[done]  {dest.name} ({dest.stat().st_size:,} bytes)", flush=True)


def make_macho_universal(out_path: Path, slices: list[tuple[int, int, Path]]):
    """Creates a standard big-endian Mach-O Universal Fat Binary (FAT_MAGIC = 0xcafebabe) with 2^14 (16KB) alignment."""
    ALIGN_BITS = 14
    ALIGN = 1 << ALIGN_BITS  # 16384 required for arm64 Apple Silicon
    header_size = 8 + 20 * len(slices)
    offset = (header_size + ALIGN - 1) // ALIGN * ALIGN

    arch_entries = []
    slice_data = []
    for cputype, cpusubtype, path in slices:
        data = path.read_bytes()
        arch_entries.append((cputype, cpusubtype, offset, len(data), ALIGN_BITS))
        slice_data.append((offset, data))
        offset = ((offset + len(data)) + ALIGN - 1) // ALIGN * ALIGN

    with open(out_path, "wb") as f:
        f.write(struct.pack(">II", 0xCAFEBABE, len(slices)))
        for cputype, cpusubtype, off, size, align in arch_entries:
            f.write(struct.pack(">IIIII", cputype, cpusubtype, off, size, align))
        for off, data in slice_data:
            cur = f.tell()
            if cur < off:
                f.write(b"\x00" * (off - cur))
            f.write(data)
    out_path.chmod(0o755)
    print(f"[done]  {out_path.name} Universal Mach-O ({out_path.stat().st_size:,} bytes)", flush=True)


def make_linux_bundle(out_path: Path, bins: dict[str, Path]):
    """Creates ONE single executable POSIX sh file selecting amd64 / arm64 / 386 statically at runtime."""
    # Order payloads sequentially and store exact byte offsets + lengths + sha256 tag
    payloads = []
    h = hashlib.sha256()
    for arch in ("amd64", "arm64", "386"):
        gz_data = gzip.compress(bins[arch].read_bytes(), compresslevel=9)
        h.update(gz_data)
        payloads.append((arch, gz_data))
    bundle_id = h.hexdigest()[:12]

    # Calculate placeholder line numbers/offsets safely using base-header marker + byte offsets via tail -c +N | head -c M
    meta = {}
    cursor = 1
    for arch, data in payloads:
        meta[arch] = (cursor, len(data))
        cursor += len(data)

    header = f"""#!/bin/sh
# Iran VPN Desktop for Linux - Universal Single-File Bundle (x86_64 + arm64 + i386)
# Auto-detects CPU architecture and caches the native static binary locally (zero root required).
set -eu
BUNDLE_ID="{bundle_id}"
M="$(uname -m)"
case "$M" in
  x86_64|amd64) ARCH="amd64"; OFF={meta["amd64"][0]}; LEN={meta["amd64"][1]} ;;
  aarch64|arm64) ARCH="arm64"; OFF={meta["arm64"][0]}; LEN={meta["arm64"][1]} ;;
  i386|i486|i586|i686|x86) ARCH="386"; OFF={meta["386"][0]}; LEN={meta["386"][1]} ;;
  *) echo "Unsupported Linux architecture: $M" >&2; exit 1 ;;
esac
CACHE_DIR="${{XDG_CACHE_HOME:-$HOME/.cache}}/iran-vpn/bin/$BUNDLE_ID"
BIN="$CACHE_DIR/IranVPN-linux-$ARCH"
if [ ! -x "$BIN" ]; then
  mkdir -p "$CACHE_DIR"
  MARKER_LINE="$(grep -anm1 '^__IRANVPN_PAYLOAD__$' "$0" | cut -d: -f1)"
  SKIP="$(head -n "$MARKER_LINE" "$0" | wc -c)"
  TMP="$BIN.tmp.$$"
  tail -c +$((SKIP + OFF)) "$0" | head -c "$LEN" | gzip -dc > "$TMP"
  chmod 0755 "$TMP"
  mv "$TMP" "$BIN"
fi
exec "$BIN" "$@"
__IRANVPN_PAYLOAD__
""".encode("ascii")

    with open(out_path, "wb") as f:
        f.write(header)
        for _, data in payloads:
            f.write(data)
    out_path.chmod(0o755)
    print(f"[done]  {out_path.name} Universal Linux Bundle ({out_path.stat().st_size:,} bytes)", flush=True)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    STAGE.mkdir(parents=True, exist_ok=True)

    # 1. Single universal Windows PE32 x86 executable (runs natively on x86, x64 WOW64, AND ARM64 WOW64; embeds all 3 native sing-box cores!)
    win_exe = OUT / "IranVPN-Windows.exe"
    go_build("windows", "386", win_exe)

    # 2. Single universal Linux bundle (amd64 + arm64 + 386 static Go binaries)
    lin_bins = {}
    for arch in ("amd64", "arm64", "386"):
        dest = STAGE / f"IranVPN-linux-{arch}"
        go_build("linux", arch, dest)
        lin_bins[arch] = dest
    make_linux_bundle(OUT / "IranVPN-Linux", lin_bins)

    # 3. Single genuine macOS Universal 2 Mach-O Fat Binary (x86_64 + arm64)
    mac_amd = STAGE / "IranVPN-darwin-amd64"
    mac_arm = STAGE / "IranVPN-darwin-arm64"
    go_build("darwin", "amd64", mac_amd)
    go_build("darwin", "arm64", mac_arm)
    # CPU_TYPE_X86_64 = 0x01000007, subtype 3 (CPU_SUBTYPE_X86_64_ALL)
    # CPU_TYPE_ARM64  = 0x0100000c, subtype 0 (CPU_SUBTYPE_ARM64_ALL)
    make_macho_universal(
        OUT / "IranVPN-macOS",
        [
            (0x01000007, 3, mac_amd),
            (0x0100000C, 0, mac_arm),
        ],
    )

    # Checksums
    sums = []
    for name in ("IranVPN-Windows.exe", "IranVPN-Linux", "IranVPN-macOS"):
        p = OUT / name
        digest = hashlib.sha256(p.read_bytes()).hexdigest()
        sums.append(f"{digest}  {name}")
    (OUT / "SHA256SUMS.txt").write_text("\n".join(sums) + "\n", encoding="utf-8")
    print("\n".join(sums), flush=True)


if __name__ == "__main__":
    main()
