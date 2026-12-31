#!/usr/bin/env python3
"""
Iran VPN v2.0.0 Clean-Slate Desktop Packager
Produces 7 pure native installers in /home/antigravity/OmniTunnel/release-v2/:
  - IranVPN-Windows-x64-Setup.exe     (pure x64 + sing-box 1.14.11 + Xray 26.12.22 + Wintun 0.14.1 + OpenVPN 2.7.10 + TAP/DCO + OpenConnect)
  - IranVPN-Windows-ARM64-Setup.exe   (pure ARM64 + optional emulated OpenConnect)
  - IranVPN-Windows-x86-Setup.exe     (pure x86; blocks running on 64-bit Windows)
  - IranVPN-Linux-amd64.deb           (Debian/Ubuntu amd64 + sing-box + Xray)
  - IranVPN-Linux-arm64.deb           (Debian/Ubuntu arm64 + sing-box + Xray)
  - IranVPN-macOS-arm64.dmg           (Apple Silicon ISO9660/RockRidge/Joliet DMG + sing-box + Xray)
  - IranVPN-macOS-x64.dmg             (Intel x86_64 ISO9660/RockRidge/Joliet DMG + sing-box + Xray)
"""
import os
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path("/home/antigravity/AmirAliTV-VPN/GitHub-Source/desktop-v2")
APP_PROJ = ROOT / "src" / "IranVPN.App" / "IranVPN.App.csproj"
ASSETS = ROOT / "src" / "IranVPN.App" / "Assets"
CACHE = Path("/home/antigravity/OmniTunnel/.cache-engines/desktop")
STAGE = Path("/home/antigravity/OmniTunnel/.stage-v2.2.3")
OUT = Path("/home/antigravity/OmniTunnel/release-v2.2.3")
VER = "2.2.3"

TARGETS = [
    # (rid, singbox_bin, sb_out, xray_dir_name, os_family)
    ("win-x64", "sing-box-windows-amd64.exe", "sing-box.exe", "win-x64", "win"),
    ("win-arm64", "sing-box-windows-arm64.exe", "sing-box.exe", "win-arm64", "win"),
    ("win-x86", "sing-box-windows-386.exe", "sing-box.exe", "win-x86", "win"),
    ("linux-x64", "sing-box-linux-amd64", "sing-box", "linux-amd64", "linux"),
    ("linux-arm64", "sing-box-linux-arm64", "sing-box", "linux-arm64", "linux"),
    ("osx-arm64", "sing-box-darwin-arm64", "sing-box", "osx-arm64", "mac"),
    ("osx-x64", "sing-box-darwin-amd64", "sing-box", "osx-x64", "mac"),
]


def run(cmd, cwd=None):
    print("+", " ".join(str(c) for c in cmd), flush=True)
    subprocess.check_call([str(c) for c in cmd], cwd=cwd)


def publish_targets(filter_os=None):
    STAGE.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    for rid, sb_src, sb_dst, xr_dir, os_fam in TARGETS:
        if filter_os and os_fam != filter_os:
            continue
        dest = STAGE / rid
        if dest.exists():
            shutil.rmtree(dest)
        run([
            "dotnet", "publish", str(APP_PROJ),
            "-c", "Release", "-r", rid,
            "--self-contained", "true",
            "-p:DebugType=None", "-p:DebugSymbols=false",
            "--nologo", "-v", "minimal",
            "-o", str(dest),
        ])
        core = dest / "core"
        core.mkdir(parents=True, exist_ok=True)
        shutil.copy2(CACHE / "bins" / sb_src, core / sb_dst)
        if os_fam != "win":
            os.chmod(core / sb_dst, 0o755)
            main_bin = dest / "IranVPN"
            if main_bin.exists():
                os.chmod(main_bin, 0o755)

        # Bundle Xray-core v26.12.22 on ALL 3 OSes!
        xr_src = CACHE / "xray" / xr_dir
        if xr_src.exists():
            shutil.copytree(xr_src, core / "xray", dirs_exist_ok=True)
            xr_bin = core / "xray" / ("xray.exe" if os_fam == "win" else "xray")
            if xr_bin.exists() and os_fam != "win":
                os.chmod(xr_bin, 0o755)

        if os_fam == "win":
            # Signed Wintun 0.14.1 matching exact Windows arch!
            wt_arch = {"win-x64": "amd64", "win-arm64": "arm64", "win-x86": "x86"}[rid]
            wt_dll = CACHE / "wintun" / "raw" / "wintun" / "bin" / wt_arch / "wintun.dll"
            shutil.copy2(wt_dll, core / "wintun.dll")
            # Optional native OpenVPN 2.7.10 + OpenSSL + legacy.dll + tapctl + ovpn-dco + signed TAP-Windows6 9.27.0
            ovpn_src = CACHE / "ovpn" / rid
            if ovpn_src.exists():
                shutil.copytree(ovpn_src, core / "openvpn", dirs_exist_ok=True)
            tap_arch = {"win-x64": "amd64", "win-arm64": "arm64", "win-x86": "i386"}[rid]
            tap_src = CACHE / "tap6-raw" / "dist.win10" / tap_arch
            if tap_src.exists():
                shutil.copytree(tap_src, core / "openvpn" / "tap-windows6", dirs_exist_ok=True)
            # Optional native OpenConnect (x64 emulated on ARM64)
            oc_rid = "win-x86" if rid == "win-x86" else "win-x64"
            oc_src = CACHE / "openconnect" / oc_rid
            if oc_src.exists():
                shutil.copytree(oc_src, core / "openconnect", dirs_exist_ok=True)

        (dest / "data").mkdir(parents=True, exist_ok=True)
        print(f"Staged {rid} -> {dest}", flush=True)


def build_windows_installers():
    nsi = ROOT / "installer" / "windows" / "iranvpn-single-arch.nsi"
    for arch, label, stage_name, out_name in [
        ("x64", "x64", "win-x64", "IranVPN-Windows-x64-Setup.exe"),
        ("arm64", "ARM64", "win-arm64", "IranVPN-Windows-ARM64-Setup.exe"),
        ("x86", "x86", "win-x86", "IranVPN-Windows-x86-Setup.exe"),
    ]:
        out_exe = OUT / out_name
        if out_exe.exists():
            out_exe.unlink()
        run([
            "makensis",
            f"-DTARGET_ARCH={arch}",
            f"-DARCH_LABEL={label}",
            f"-DOUT_FILE={out_exe}",
            f"-DICON_FILE={ASSETS / 'IranVPN.ico'}",
            f"-DSTAGE_DIR={STAGE / stage_name}",
            str(nsi),
        ])
        print(f"Built {out_exe} ({out_exe.stat().st_size:,} bytes)", flush=True)


def build_linux_debs():
    for rid, deb_arch in [("linux-x64", "amd64"), ("linux-arm64", "arm64")]:
        pkg = STAGE / f"deb-{deb_arch}"
        if pkg.exists():
            shutil.rmtree(pkg)
        opt = pkg / "opt" / "iranvpn"
        usr_bin = pkg / "usr" / "bin"
        apps = pkg / "usr" / "share" / "applications"
        icons = pkg / "usr" / "share" / "icons" / "hicolor" / "256x256" / "apps"
        debian = pkg / "DEBIAN"
        for d in (opt, usr_bin, apps, icons, debian):
            d.mkdir(parents=True, exist_ok=True)

        shutil.copytree(STAGE / rid, opt, dirs_exist_ok=True)
        os.chmod(opt / "IranVPN", 0o755)
        os.chmod(opt / "core" / "sing-box", 0o755)
        if (opt / "core" / "xray" / "xray").exists():
            os.chmod(opt / "core" / "xray" / "xray", 0o755)

        launcher = usr_bin / "iranvpn"
        launcher.write_text("#!/bin/sh\nexec /opt/iranvpn/IranVPN \"$@\"\n", encoding="utf-8")
        os.chmod(launcher, 0o755)

        shutil.copy2(ASSETS / "IranVPN.png", icons / "iranvpn.png")
        (apps / "iranvpn.desktop").write_text(
            "[Desktop Entry]\n"
            "Version=2.0\n"
            "Type=Application\n"
            "Name=Iran VPN\n"
            "Comment=Iran VPN v2.2.3 - Multi-protocol VPN & Speed Test (In Memory of Iran's Fallen - 18 & 19 Dey)\n"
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
            f"Version: {VER}\n"
            "Section: net\n"
            "Priority: optional\n"
            f"Architecture: {deb_arch}\n"
            f"Installed-Size: {installed_kb}\n"
            "Depends: libc6, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6\n"
            "Recommends: openvpn, openconnect, network-manager-l2tp, network-manager-sstp, network-manager-strongswan\n"
            "Maintainer: Amirali Jebelli <https://github.com/amraliiu88>\n"
            "Description: Iran VPN v2.2.3 native desktop client\n"
            " Complete offline multi-protocol VPN (sing-box 1.14.11 incl. built-in OpenVPN,\n"
            " OpenConnect, WireGuard + Xray-core v26.12.22 + OS VPN) and Speed Test.\n",
            encoding="utf-8",
        )
        postinst = debian / "postinst"
        postinst.write_text(
            "#!/bin/sh\n"
            "set -e\n"
            "chmod 755 /opt/iranvpn/IranVPN /opt/iranvpn/core/sing-box /usr/bin/iranvpn || true\n"
            "chmod 755 /opt/iranvpn/core/xray/xray 2>/dev/null || true\n"
            "mkdir -p /opt/iranvpn/data && chmod 777 /opt/iranvpn/data || true\n"
            "if command -v update-desktop-database >/dev/null 2>&1; then update-desktop-database -q || true; fi\n"
            "if command -v gtk-update-icon-cache >/dev/null 2>&1; then gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true; fi\n"
            "exit 0\n",
            encoding="utf-8",
        )
        os.chmod(postinst, 0o755)
        out_deb = OUT / f"IranVPN-Linux-{deb_arch}.deb"
        if out_deb.exists():
            out_deb.unlink()
        run(["dpkg-deb", "--root-owner-group", "-Zxz", "--build", str(pkg), str(out_deb)])
        print(f"Built {out_deb} ({out_deb.stat().st_size:,} bytes)", flush=True)


def build_macos_dmgs():
    for rid, arch_label in [("osx-arm64", "arm64"), ("osx-x64", "x64")]:
        dmg_root = STAGE / f"dmg-{arch_label}"
        if dmg_root.exists():
            shutil.rmtree(dmg_root)
        app = dmg_root / "Iran VPN.app"
        contents = app / "Contents"
        macos = contents / "MacOS"
        res = contents / "Resources"
        for d in (macos, res):
            d.mkdir(parents=True, exist_ok=True)

        shutil.copytree(STAGE / rid, macos, dirs_exist_ok=True)
        os.chmod(macos / "IranVPN", 0o755)
        os.chmod(macos / "core" / "sing-box", 0o755)
        if (macos / "core" / "xray" / "xray").exists():
            os.chmod(macos / "core" / "xray" / "xray", 0o755)
        shutil.copy2(ASSETS / "IranVPN.icns", res / "IranVPN.icns")

        (contents / "Info.plist").write_text(
            '<?xml version="1.0" encoding="UTF-8"?>\n'
            '<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">\n'
            '<plist version="1.0"><dict>\n'
            '  <key>CFBundleName</key><string>Iran VPN</string>\n'
            '  <key>CFBundleDisplayName</key><string>Iran VPN</string>\n'
            '  <key>CFBundleIdentifier</key><string>org.omnitunnel.iranvpn</string>\n'
            f'  <key>CFBundleVersion</key><string>{VER}</string>\n'
            f'  <key>CFBundleShortVersionString</key><string>{VER}</string>\n'
            '  <key>CFBundleExecutable</key><string>IranVPN</string>\n'
            '  <key>CFBundleIconFile</key><string>IranVPN</string>\n'
            '  <key>CFBundlePackageType</key><string>APPL</string>\n'
            '  <key>LSMinimumSystemVersion</key><string>12.0</string>\n'
            '  <key>NSHighResolutionCapable</key><true/>\n'
            '</dict></plist>\n',
            encoding="utf-8",
        )
        # Standard Applications drag-install symlink inside DMG!
        os.symlink("/Applications", dmg_root / "Applications")
        (dmg_root / "README-INSTALL.txt").write_text(
            f"Iran VPN v{VER} ({arch_label}) — macOS Installation\n"
            "1. Drag 'Iran VPN.app' into Applications.\n"
            "2. Because this app is unsigned (no Apple Developer certificate), run once in Terminal:\n"
            "   xattr -dr com.apple.quarantine \"/Applications/Iran VPN.app\"\n"
            "3. Launch Iran VPN from Applications or Dock.\n"
            "Includes sing-box 1.14.11 (VLESS/VMess/Trojan/SS/Hy1/Hy2/TUIC/WG/OpenVPN/OpenConnect/SSH/SOCKS/HTTP)\n"
            "and Xray-core v26.12.22 natively — NO Homebrew required for OpenVPN/OpenConnect!\n",
            encoding="utf-8",
        )

        out_dmg = OUT / f"IranVPN-macOS-{arch_label}.dmg"
        if out_dmg.exists():
            out_dmg.unlink()
        # ISO9660 + RockRidge + Joliet preserves full 255-char filenames, /Applications symlink & 0755 bits!
        run([
            "xorriso", "-as", "mkisofs",
            "-V", f"Iran VPN {arch_label}",
            "-iso-level", "3",
            "-r", "-J", "-joliet-long",
            "-o", str(out_dmg),
            str(dmg_root),
        ])
        print(f"Built {out_dmg} ({out_dmg.stat().st_size:,} bytes)", flush=True)


if __name__ == "__main__":
    cmds = sys.argv[1:] or ["all"]
    if "all" in cmds:
        publish_targets()
        build_linux_debs()
        build_macos_dmgs()
        build_windows_installers()
    else:
        for c in cmds:
            if c == "publish":
                publish_targets()
            elif c == "win":
                build_windows_installers()
            elif c == "linux":
                build_linux_debs()
            elif c == "mac":
                build_macos_dmgs()
