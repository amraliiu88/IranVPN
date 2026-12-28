<div align="center">

<img src="docs/brand-icons/iran_vpn_512.png" alt="Iran VPN Logo" width="128" />

# Iran VPN (ایران وی‌پی‌ان)

**Free, open-source, multi-protocol VPN & resilient Speed Test client for Android, Windows, Linux, and macOS.**  
*In Memory of Iran's Fallen — 18 & 19 Dey (به یاد جاویدنامان وطن)*

**Created by [Amirali Jebelli](https://github.com/amraliiu88)**

<br/>

<!-- Direct-Download Buttons (downloads immediately on click with zero extra page!) -->
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/app-universal-release.apk">
  <img src="https://img.shields.io/badge/Android-Download_APK-3DDC84?style=for-the-badge&logo=android&logoColor=white" alt="Download Android APK" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-Windows.exe">
  <img src="https://img.shields.io/badge/Windows-Download_EXE-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Windows EXE" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-Linux">
  <img src="https://img.shields.io/badge/Linux-Download_App-FCC624?style=for-the-badge&logo=linux&logoColor=black" alt="Download Linux App" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-macOS">
  <img src="https://img.shields.io/badge/macOS-Download_Universal-000000?style=for-the-badge&logo=apple&logoColor=white" alt="Download macOS App" height="44" />
</a>

<sub>Each button triggers a direct file download for all supported CPU architectures.</sub>

</div>

---

## English Overview

**Iran VPN** is a standalone, free, open-source VPN client built with a frosted-matte **OLED `#000000` Liquid Glass** UI, **English (default)** and **Persian (RTL)** languages, **AES-256-GCM** encrypted local config storage, zero telemetry, and a resilient multi-provider **in-app Speed Test** that works even when the VPN is disconnected.

### Single-File Downloads
| Platform | Direct File | Architectures |
| --- | --- | --- |
| **Android** | `app-universal-release.apk` (also per-ABI APKs in Releases) | `arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86` (Android 10+) |
| **Windows** | `IranVPN-Windows.exe` | **x86 + x64 + ARM64** (single PE32 launcher; selects native `sing-box` arch via `IsWow64Process2`) |
| **Linux** | `IranVPN-Linux` | **x86_64 + arm64 + i386** (single POSIX self-extracting bundle) |
| **macOS** | `IranVPN-macOS` | **Apple Silicon (`arm64`) + Intel (`x86_64`)** (Mach-O Universal 2 Fat Binary) |

### Key Features
- **Protocols powered by `sing-box 1.14.11` (+ native Android engines):** VLESS (`REALITY`, `XTLS`, `WS`, `gRPC`, `HTTPUpgrade`), VMess, Trojan, Shadowsocks, Hysteria 2, TUIC v5, WireGuard, SSH Tunnel, SOCKS5, HTTP Proxy; Android also integrates Xray-core `v26.12.22`, `wireguard-android`, `ics-openvpn`, `OpenConnect`, `IKEv2/IPsec` (API 30+), and `SSTP`.
- **Transparent legacy handling:** MTProto (`tg://proxy` Telegram-only), security warnings for legacy `PPTP`/`L2TP`/`SSR`, open/unencrypted `NPVO1`/`NPVT1` import (encrypted `npvs1:` containers rejected honestly).
- **Unified Configs Tab & Clipboard-First Import:** Exact 16-family picker, auto-detect URI / Base64 / JSON / `.conf` / `.ovpn` / `t.me/proxy` / `t.me/socks` / HTTPS subscriptions (`Subscription-Userinfo`), duplicate detection, incomplete-field completion, Simple vs Advanced edit, and Revert.
- **Per-Profile Data Usage Limit:** Independent local `GB`/`GiB` quota, warning threshold, auto-stop (with Kill Switch hold), manual reset with confirmation, strictly separate from server-reported subscription quota.
- **Resilient In-App Speed Test:** Auto-cascades `M-Lab NDT7` (with explicit consent to M-Lab's open data policy) → `Cloudflare Edge HTTPS` → `CacheFly Anycast CDN` → `OVH Proof`. Works on any internet connection including when VPN is off, and routes strictly through the active VPN tunnel when connected. No proprietary commercial Ookla SDK is used.
- **Privacy & Security:** AES-256-GCM encryption (Android Keystore on Android), log redaction stripping secrets/UUIDs/passwords, strict TLS verification by default, IPv6/DNS leak protection & Kill Switch hold. *Note: A VPN does not hide GPS, location permissions, cookies, or browser fingerprinting.*

### Quick Start
- **Windows:** Double-click `IranVPN-Windows.exe` (Run as Administrator for full TUN mode; normal users get automatic System Proxy mode).
- **Linux:** `chmod +x IranVPN-Linux && ./IranVPN-Linux` (use `sudo` for full TUN mode).
- **macOS:** `chmod +x IranVPN-macOS && xattr -d com.apple.quarantine IranVPN-macOS && ./IranVPN-macOS`

### Build from Source
- **Android** (JDK 21, Gradle 8.8+, Android SDK 35): download and extract `android-native-libs-v1.0.0.tar.gz` from [Releases](https://github.com/amraliiu88/IranVPN/releases/latest) into the repo root (`tar -xzf android-native-libs-v1.0.0.tar.gz`), then run `gradle :core-model:test :core-engine:testDebugUnitTest :app:assembleRelease` *(never commit private `.jks` keystores!)*
- **Desktop** (Go 1.22+, Python 3, `sing-box 1.14.11` archives in `desktop/assets/*.gz`): `python3 scripts/build_desktop_all.py`

---

## معرفی فارسی

**ایران وی‌پی‌ان (Iran VPN)** یک کلاینت رایگان، مستقل و متن‌باز برای **اندروید، ویندوز، لینوکس و مک** است. با کلیک روی دکمه‌های رنگی بالا، فایل نصب مخصوص هر سیستم‌عامل به‌صورت **مستقیم** دانلود می‌شود.

### ویژگی‌های اصلی
- **یک فایل برای هر سیستم‌عامل دسکتاپ:**
  - ویندوز: `IranVPN-Windows.exe` (اجرا روی `x86`، `x64` و `ARM64`)
  - لینوکس: `IranVPN-Linux` (اجرا روی `x86_64`، `arm64` و `i386`)
  - مک: `IranVPN-macOS` (باینری Universal 2 برای Apple Silicon و Intel)
  - اندروید: `app-universal-release.apk` (و نسخه مخصوص هر معماری در بخش Releases)
- **طراحی OLED `#000000` Liquid Glass مات** با زبان پیش‌فرض **انگلیسی** و پشتیبانی کامل از **فارسی (RTL)** در تنظیمات.
- **صفحه ورود یادبود ۱۸ و ۱۹ دی** (*به یاد جاویدنامان وطن*) که فقط هنگام اجرای کامل برنامه نمایش داده می‌شود.
- **مدیریت یکپارچه ۱۶ خانواده پروتکل** با اولویت **کلیپ‌بورد**، ویرایش ساده و پیشرفته (`Advanced Mode`)، **سقف مصرف مستقل `GB`/`GiB`** و تست پینگ گروهی + تست سلامت واقعی تونل.
- **تست سرعت مقاوم درون‌برنامه‌ای** (`M-Lab NDT7` با رضایت کاربر → `Cloudflare Edge HTTPS` → `CacheFly CDN` → `OVH Proof`) که حتی در قطعی VPN و محدودیت API هم کار می‌کند.
- **امنیت:** رمزنگاری `AES-256-GCM`، حذف رمز و کلید از لاگ‌ها، عدم ارسال تله‌متری و یادآوری شفاف محدودیت‌های حریم خصوصی (GPS، کوکی و اثر انگشت مرورگر).

> **نکته اجرا در مک:** چون فایل بدون گواهی Apple Developer امضا شده، پس از دانلود دستور `chmod +x IranVPN-macOS && xattr -d com.apple.quarantine IranVPN-macOS && ./IranVPN-macOS` را اجرا کنید. در ویندوز و لینوکس نیز برای حالت TUN کامل با دسترسی Administrator / `sudo` اجرا کنید.

---

## License
Licensed under **GPL-3.0-or-later** (aligned with bundled `sing-box` binaries). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for all open-source component licenses. Anyone is free to view, fork, modify, rebuild, and share this project.
