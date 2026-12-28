#!/usr/bin/env python3
"""
Builds and packages ALL native Iran VPN deliverables into /home/antigravity/OmniTunnel/release-final/:
  1. IranVPN-Android.apk          (single universal APK copied from verified release build)
  2. IranVPN-Windows-Setup.exe    (NSIS MUI2 installer: x64 + x86 + ARM64 -> C:\\Program Files\\IranVPN\\)
  3. IranVPN-Linux.deb            (Debian package -> /opt/iranvpn/, .desktop launcher, zero terminal)
  4. IranVPN-macOS.zip            (Iran VPN.app bundle with Mach-O Universal 2 launcher arm64+x64)
  5. SHA256SUMS.txt
"""
import hashlib
import os
import shutil
import stat
import struct
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path("/home/antigravity/OmniTunnel")
PROJ = ROOT / "desktop-avalonia"
ASSETS = PROJ / "Assets"
BINS = ROOT / ".cache-engines" / "desktop" / "bins"
STAGE = ROOT / ".stage-native"
OUT = ROOT / "release-final"

TARGETS = [
    ("win-x64", "sing-box-windows-amd64.exe", "sing-box.exe"),
    ("win-x86", "sing-box-windows-386.exe", "sing-box.exe"),
    ("win-arm64", "sing-box-windows-arm64.exe", "sing-box.exe"),
    ("linux-x64", "sing-box-linux-amd64", "sing-box"),
    ("osx-arm64", "sing-box-darwin-arm64", "sing-box"),
    ("osx-x64", "sing-box-darwin-amd64", "sing-box"),
]


def run(cmd, cwd=None, env=None):
    print("+", " ".join(str(c) for c in cmd), flush=True)
    subprocess.check_call([str(c) for c in cmd], cwd=cwd, env=env)


def publish_all():
    STAGE.mkdir(parents=True, exist_ok=True)
    cache_desk = ROOT / ".cache-engines" / "desktop"
    ovpn_msis = {
        "win-x64": ROOT / ".cache-engines" / "openvpn" / "OpenVPN-2.7.10-I001-amd64.msi",
        "win-x86": ROOT / ".cache-engines" / "openvpn" / "OpenVPN-2.7.10-I001-x86.msi",
        "win-arm64": ROOT / ".cache-engines" / "openvpn" / "OpenVPN-2.7.10-I001-arm64.msi",
    }
    for rid, sb_src, sb_dst in TARGETS:
        dest = STAGE / rid
        if dest.exists():
            shutil.rmtree(dest)
        run([
            "dotnet", "publish", str(PROJ / "IranVPN.csproj"),
            "-c", "Release", "-r", rid,
            "--self-contained", "true",
            "-p:DebugType=None", "-p:DebugSymbols=false",
            "--nologo", "-v", "minimal",
            "-o", str(dest),
        ])
        core_dir = dest / "core"
        core_dir.mkdir(parents=True, exist_ok=True)
        dst_bin = core_dir / sb_dst
        shutil.copy2(BINS / sb_src, dst_bin)
        if not rid.startswith("win-"):
            os.chmod(dst_bin, 0o755)
            main_bin = dest / "IranVPN"
            if main_bin.exists():
                os.chmod(main_bin, 0o755)
        else:
            # Bundle complete offline Windows engines directly into core/
            ovpn_src = cache_desk / "ovpn" / rid
            if ovpn_src.exists():
                shutil.copytree(ovpn_src, core_dir / "openvpn", dirs_exist_ok=True)
            # Bundle official Microsoft-signed TAP-Windows6 9.27.0 driver + devcon.exe (NO msiexec 1603!)
            tap_arch_map = {"win-x64": "amd64", "win-x86": "i386", "win-arm64": "arm64"}
            tap_src = cache_desk / "tap6-raw" / "dist.win10" / tap_arch_map[rid]
            if tap_src.exists():
                shutil.copytree(tap_src, core_dir / "openvpn" / "tap-windows6", dirs_exist_ok=True)
            xray_src = cache_desk / "xray" / rid
            if xray_src.exists():
                shutil.copytree(xray_src, core_dir / "xray", dirs_exist_ok=True)
            # OpenConnect: native win-x64 on x64 & ARM64 (emulated), win-x86 (v1.5.3) on x86
            oc_rid = "win-x86" if rid == "win-x86" else "win-x64"
            oc_src = cache_desk / "openconnect" / oc_rid
            if oc_src.exists():
                shutil.copytree(oc_src, core_dir / "openconnect", dirs_exist_ok=True)

        # Ensure clean writable data/ dir exists (no stale test vault)
        data_dir = dest / "data"
        data_dir.mkdir(parents=True, exist_ok=True)
        print(f"Published {rid} -> {dest}", flush=True)


def build_windows_installer():
    ovpn_dir = ROOT / ".cache-engines" / "openvpn"
    out_exe = OUT / "IranVPN-Windows-Setup.exe"
    if out_exe.exists():
        out_exe.unlink()
    run([
        "makensis",
        f"-DOUT_FILE={out_exe}",
        f"-DICON_FILE={ASSETS / 'IranVPN.ico'}",
        f"-DSTAGE_X64={STAGE / 'win-x64'}",
        f"-DSTAGE_X86={STAGE / 'win-x86'}",
        f"-DSTAGE_ARM64={STAGE / 'win-arm64'}",
        f"-DOVPN_MSI_X64={ovpn_dir / 'OpenVPN-2.7.10-I001-amd64.msi'}",
        f"-DOVPN_MSI_X86={ovpn_dir / 'OpenVPN-2.7.10-I001-x86.msi'}",
        f"-DOVPN_MSI_ARM64={ovpn_dir / 'OpenVPN-2.7.10-I001-arm64.msi'}",
        str(ROOT / "scripts" / "installer.nsi"),
    ])
    print(f"Built {out_exe} ({out_exe.stat().st_size:,} bytes)", flush=True)


def build_linux_deb():
    pkg = STAGE / "deb-pkg"
    if pkg.exists():
        shutil.rmtree(pkg)
    opt = pkg / "opt" / "iranvpn"
    usr_bin = pkg / "usr" / "bin"
    apps = pkg / "usr" / "share" / "applications"
    icons = pkg / "usr" / "share" / "icons" / "hicolor" / "256x256" / "apps"
    debian = pkg / "DEBIAN"
    for d in (opt, usr_bin, apps, icons, debian):
        d.mkdir(parents=True, exist_ok=True)

    shutil.copytree(STAGE / "linux-x64", opt, dirs_exist_ok=True)
    os.chmod(opt / "IranVPN", 0o755)
    os.chmod(opt / "core" / "sing-box", 0o755)

    launcher = usr_bin / "iranvpn"
    launcher.write_text("#!/bin/sh\nexec /opt/iranvpn/IranVPN \"$@\"\n", encoding="utf-8")
    os.chmod(launcher, 0o755)

    shutil.copy2(ASSETS / "IranVPN.png", icons / "iranvpn.png")
    (apps / "iranvpn.desktop").write_text(
        "[Desktop Entry]\n"
        "Version=1.0\n"
        "Type=Application\n"
        "Name=Iran VPN\n"
        "Comment=Iran VPN - Multi-protocol VPN & Speed Test (In Memory of Iran's Fallen - 18 & 19 Dey)\n"
        "Exec=/opt/iranvpn/IranVPN\n"
        "Icon=iranvpn\n"
        "Terminal=false\n"
        "Categories=Network;Security;\n"
        "StartupWMClass=IranVPN\n",
        encoding="utf-8",
    )

    installed_kb = sum(f.stat().st_size for f in opt.rglob("*") if f.is_file()) // 1024
    (debian / "control").write_text(
        "Package: iranvpn\n"
        "Version: 1.0.4\n"
        "Section: net\n"
        "Priority: optional\n"
        "Architecture: amd64\n"
        f"Installed-Size: {installed_kb}\n"
        "Depends: libc6, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6\n"
        "Recommends: openvpn, openconnect\n"
        "Maintainer: Amirali Jebelli <https://github.com/amraliiu88>\n"
        "Description: Iran VPN native desktop client\n"
        " Free open-source multi-protocol VPN (sing-box 1.14.11 + OpenVPN + OpenConnect\n"
        " + native OS VPN) and resilient Speed Test client. In Memory of Iran's Fallen (18 & 19 Dey).\n",
        encoding="utf-8",
    )
    postinst = debian / "postinst"
    postinst.write_text(
        "#!/bin/sh\n"
        "set -e\n"
        "chmod 755 /opt/iranvpn/IranVPN /opt/iranvpn/core/sing-box /usr/bin/iranvpn || true\n"
        "mkdir -p /opt/iranvpn/data && chmod 777 /opt/iranvpn/data || true\n"
        "if command -v update-desktop-database >/dev/null 2>&1; then update-desktop-database -q || true; fi\n"
        "if command -v gtk-update-icon-cache >/dev/null 2>&1; then gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true; fi\n"
        "exit 0\n",
        encoding="utf-8",
    )
    os.chmod(postinst, 0o755)

    out_deb = OUT / "IranVPN-Linux.deb"
    if out_deb.exists():
        out_deb.unlink()
    run(["dpkg-deb", "--root-owner-group", "-Zxz", "--build", str(pkg), str(out_deb)])
    print(f"Built {out_deb} ({out_deb.stat().st_size:,} bytes)", flush=True)


def pack_macho_universal(x64_path: Path, arm64_path: Path, out_path: Path):
    """Packs two Mach-O 64-bit binaries into a standard Apple Universal 2 fat binary."""
    b_x64 = x64_path.read_bytes()
    b_arm = arm64_path.read_bytes()
    align = 14  # 2^14 = 16384 byte page alignment (required on Apple Silicon)
    page = 1 << align

    off1 = page
    off2 = ((off1 + len(b_x64) + page - 1) // page) * page

    # fat_header: magic(0xCAFEBABE), nfat_arch(2)
    header = struct.pack(">II", 0xCAFEBABE, 2)
    # fat_arch: cputype, cpusubtype, offset, size, align
    # x86_64: 0x01000007, 3
    arch1 = struct.pack(">IIIII", 0x01000007, 3, off1, len(b_x64), align)
    # arm64:  0x0100000C, 0
    arch2 = struct.pack(">IIIII", 0x0100000C, 0, off2, len(b_arm), align)

    buf = bytearray(off2 + len(b_arm))
    buf[0:len(header)] = header
    p = len(header)
    buf[p:p + len(arch1)] = arch1
    p += len(arch1)
    buf[p:p + len(arch2)] = arch2
    buf[off1:off1 + len(b_x64)] = b_x64
    buf[off2:off2 + len(b_arm)] = b_arm
    out_path.write_bytes(buf)
    os.chmod(out_path, 0o755)


def build_macos_zip():
    app = STAGE / "Iran VPN.app"
    if app.exists():
        shutil.rmtree(app)
    contents = app / "Contents"
    macos = contents / "MacOS"
    res = contents / "Resources"
    for d in (macos, res):
        d.mkdir(parents=True, exist_ok=True)

    # Cross-compile universal Mach-O launcher (no Terminal window!)
    env_arm = dict(os.environ, GOOS="darwin", GOARCH="arm64", CGO_ENABLED="0")
    env_x64 = dict(os.environ, GOOS="darwin", GOARCH="amd64", CGO_ENABLED="0")
    l_arm = STAGE / "launcher_arm64"
    l_x64 = STAGE / "launcher_x64"
    run(["go", "build", "-ldflags=-s -w", "-o", str(l_arm), str(ROOT / "scripts" / "mac_launcher.go")], env=env_arm)
    run(["go", "build", "-ldflags=-s -w", "-o", str(l_x64), str(ROOT / "scripts" / "mac_launcher.go")], env=env_x64)
    pack_macho_universal(l_x64, l_arm, macos / "IranVPN")

    # Copy both arm64 & x64 native Avalonia bundles inside Contents/MacOS/
    shutil.copytree(STAGE / "osx-arm64", macos / "arm64")
    shutil.copytree(STAGE / "osx-x64", macos / "x64")
    shutil.copy2(ASSETS / "IranVPN.icns", res / "IranVPN.icns")

    (contents / "Info.plist").write_text(
        '<?xml version="1.0" encoding="UTF-8"?>\n'
        '<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">\n'
        '<plist version="1.0">\n'
        '<dict>\n'
        '  <key>CFBundleName</key><string>Iran VPN</string>\n'
        '  <key>CFBundleDisplayName</key><string>Iran VPN</string>\n'
        '  <key>CFBundleIdentifier</key><string>org.omnitunnel.iranvpn</string>\n'
        '  <key>CFBundleVersion</key><string>1.0.4</string>\n'
        '  <key>CFBundleShortVersionString</key><string>1.0.4</string>\n'
        '  <key>CFBundlePackageType</key><string>APPL</string>\n'
        '  <key>CFBundleExecutable</key><string>IranVPN</string>\n'
        '  <key>CFBundleIconFile</key><string>IranVPN.icns</string>\n'
        '  <key>LSMinimumSystemVersion</key><string>12.0</string>\n'
        '  <key>NSHighResolutionCapable</key><true/>\n'
        '  <key>LSUIElement</key><false/>\n'
        '</dict>\n'
        '</plist>\n',
        encoding="utf-8",
    )

    out_zip = OUT / "IranVPN-macOS.zip"
    if out_zip.exists():
        out_zip.unlink()
    with zipfile.ZipFile(out_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for path in sorted(app.rglob("*")):
            arc = str(path.relative_to(STAGE))
            if path.is_dir():
                zi = zipfile.ZipInfo(arc + "/")
                zi.external_attr = (stat.S_IFDIR | 0o755) << 16
                zf.writestr(zi, b"")
            else:
                mode = os.stat(path).st_mode
                zi = zipfile.ZipInfo.from_file(path, arc)
                is_exec = (mode & 0o111) != 0 or path.name in ("IranVPN", "sing-box")
                zi.external_attr = (stat.S_IFREG | (0o755 if is_exec else 0o644)) << 16
                zi.compress_type = zipfile.ZIP_DEFLATED
                with open(path, "rb") as f:
                    zf.writestr(zi, f.read())
    print(f"Built {out_zip} ({out_zip.stat().st_size:,} bytes)", flush=True)


def copy_android_universal():
    src = ROOT / "release-apks" / "app-universal-release.apk"
    dst = OUT / "IranVPN-Android.apk"
    shutil.copy2(src, dst)
    print(f"Copied single universal APK -> {dst} ({dst.stat().st_size:,} bytes)", flush=True)


def write_checksums():
    lines = []
    for name in (
        "IranVPN-Android.apk",
        "IranVPN-Windows-Setup.exe",
        "IranVPN-Linux.deb",
        "IranVPN-macOS.zip",
    ):
        fp = OUT / name
        if fp.exists():
            h = hashlib.sha256()
            with open(fp, "rb") as f:
                while chunk := f.read(1024 * 1024):
                    h.update(chunk)
            lines.append(f"{h.hexdigest()}  {name}")
    # Include android-native-libs tarball if present
    libs = Path("/home/antigravity/AmirAliTV-VPN/android-native-libs-v1.0.0.tar.gz")
    if not libs.exists():
        for cand in ROOT.rglob("android-native-libs-v1.0.0.tar.gz"):
            libs = cand
            break
    if libs.exists():
        h = hashlib.sha256()
        with open(libs, "rb") as f:
            while chunk := f.read(1024 * 1024):
                h.update(chunk)
        lines.append(f"{h.hexdigest()}  {libs.name}")
    (OUT / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("SHA256SUMS.txt:\n" + "\n".join(lines), flush=True)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    mode = sys.argv[1] if len(sys.argv) > 1 else "all"
    if mode in ("all", "publish"):
        publish_all()
    if mode in ("all", "win"):
        build_windows_installer()
    if mode in ("all", "linux"):
        build_linux_deb()
    if mode in ("all", "mac"):
        build_macos_zip()
    if mode in ("all", "apk"):
        copy_android_universal()
    if mode in ("all", "sums"):
        write_checksums()


if __name__ == "__main__":
    main()
