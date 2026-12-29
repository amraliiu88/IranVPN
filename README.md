<div align="center">

<img src="docs/brand-icons/iran_vpn_512.png" alt="Iran VPN Logo" width="128" />

# Iran VPN (ایران وی‌پی‌ان)

**Free, open-source, native multi-protocol VPN & resilient Speed Test client for Android, Windows, Linux, and macOS.**  
*In Memory of Iran's Fallen — 18 & 19 Dey (به یاد جاویدنامان وطن)*

**Created by [Amirali Jebelli](https://github.com/amraliiu88)**

> **Pre-release `v2.0.0` Notice:** Download buttons below point directly to the **`v2.0.0` Pre-release** (clean-slate `desktop-v2/` rewrite + re-signed Android `v2.0.0`). `v1.0.3` remains marked `Latest` until real Windows 10/11, macOS, and physical Android device testing is confirmed. See **[docs/TEST_REPORT_V2.md](docs/TEST_REPORT_V2.md)** for exact verified results and untested items.

<br/>

<!-- Direct-Download Buttons (v2.0.0 Pre-release CDN — zero redirect, zero Drive links) -->
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.1.0-android/IranVPN-Android.apk">
  <img src="https://img.shields.io/badge/Android-v2.1.0_Universal_APK-3DDC84?style=for-the-badge&logo=android&logoColor=white" alt="Download Android APK" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Windows-x64-Setup.exe">
  <img src="https://img.shields.io/badge/Windows_x64-v2.0.0_Setup-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Windows x64 Installer" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Linux-amd64.deb">
  <img src="https://img.shields.io/badge/Linux_amd64-v2.0.0_DEB-FCC624?style=for-the-badge&logo=linux&logoColor=black" alt="Download Linux DEB" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-macOS-arm64.dmg">
  <img src="https://img.shields.io/badge/macOS_Apple_Silicon-v2.0.0_DMG-000000?style=for-the-badge&logo=apple&logoColor=white" alt="Download macOS ARM64 DMG" height="44" />
</a>

<sub>Pure single-architecture native installers (zero `msiexec 1603`, zero CMD/terminal/browser UI). Other architectures listed in the table below.</sub>

</div>

---

## All Pre-release Downloads (Android `v2.1.0` · Desktop `v2.0.0`)

| Platform & Arch | Direct Download | Notes |
| --- | --- | --- |
| **Android (Universal, API 24+)** | [`IranVPN-Android.apk`](https://github.com/amraliiu88/IranVPN/releases/download/v2.1.0-android/IranVPN-Android.apk) | `arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86` · `v1+v2+v3` signed (`versionCode=4`, **Android 7.0–16**, `179 MB`) |
| **Android (`arm64-v8a`, API 24+)** | [`IranVPN-Android-arm64-v8a.apk`](https://github.com/amraliiu88/IranVPN/releases/download/v2.1.0-android/IranVPN-Android-arm64-v8a.apk) | Modern 64-bit phones · `v1+v2+v3` signed (**Android 7.0–16**, `61 MB`) |
| **Android (`armeabi-v7a`, API 24+)** | [`IranVPN-Android-armeabi-v7a.apk`](https://github.com/amraliiu88/IranVPN/releases/download/v2.1.0-android/IranVPN-Android-armeabi-v7a.apk) | Older 32-bit phones · `v1+v2+v3` signed (**Android 7.0–16**, `47 MB`) |
| **Windows `x64` (most PCs)** | [`IranVPN-Windows-x64-Setup.exe`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Windows-x64-Setup.exe) | Pure `PE32+ x86-64` NSIS installer (zero `msiexec`, offline engines + `Wintun 0.14.1` + optional `TAP/DCO`) |
| **Windows `ARM64`** | [`IranVPN-Windows-ARM64-Setup.exe`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Windows-ARM64-Setup.exe) | Pure `Aarch64` (`openconnect.exe` optional fallback runs via Win11 x64 emulation) |
| **Windows `x86` (32-bit OS only)** | [`IranVPN-Windows-x86-Setup.exe`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Windows-x86-Setup.exe) | Pure `PE32 Intel 80386`; blocks running on 64-bit Windows |
| **Linux `amd64`** | [`IranVPN-Linux-amd64.deb`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Linux-amd64.deb) | Debian/Ubuntu `x86_64` · upgrades cleanly from `1.0.4` |
| **Linux `arm64`** | [`IranVPN-Linux-arm64.deb`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-Linux-arm64.deb) | Debian/Ubuntu `aarch64` |
| **macOS Apple Silicon (`arm64`)** | [`IranVPN-macOS-arm64.dmg`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-macOS-arm64.dmg) | ISO9660/RockRidge/Joliet `.dmg` (preserves full DLL names & `/Applications` symlink) |
| **macOS Intel (`x64`)** | [`IranVPN-macOS-x64.dmg`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/IranVPN-macOS-x64.dmg) | Intel `x86_64` `.dmg` |
| **Checksums** | [`SHA256SUMS-android-v2.1.0.txt`](https://github.com/amraliiu88/IranVPN/releases/download/v2.1.0-android/SHA256SUMS-android-v2.1.0.txt) · [`SHA256SUMS-v2.txt`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/SHA256SUMS-v2.txt) | SHA-256 checksums for Android `v2.1.0` and Desktop `v2.0.0` |

---

## English Overview

**Iran VPN `v2.0.0`** introduces a clean-slate modular desktop rewrite in **`desktop-v2/`** (`IranVPN.Core`, `IranVPN.Platform`, `IranVPN.Engines`, `IranVPN.App`, `IranVPN.Tests`), built with **.NET + Avalonia 11.2.5**, preserving the **OLED `#000000` frosted-matte Liquid Glass** UI, **English (default)** and **Persian (RTL)**, **AES-256-GCM** encrypted local vault with `.bak` recovery, zero telemetry, and a resilient multi-provider **in-app Speed Test**.

### Why `v1.0.3` Previously Showed `msiexec 1603` — Fixed in `v2.0.0`
- Earlier `README.md` buttons pointed to `releases/latest/download/IranVPN-Windows-Setup.exe`, which still served **`v1.0.3`** (with the broken `IsWow64Process2` + `msiexec 1603` installer).
- **`v2.0.0` eliminates `msiexec` completely**, separates Windows into **pure single-architecture installers (`x64`, `ARM64`, `x86`)**, bundles **`Wintun 0.14.1`**, and switches **OpenVPN (TCP/UDP)**, **Cisco AnyConnect / OpenConnect**, and **WireGuard** to default to **`sing-box 1.14.11` built-in endpoints** (no TAP/DCO/Homebrew required for default connections!).
- Optional native **OpenVPN `2.7.10`**, **TAP-Windows6 `9.27.0`**, **ovpn-dco `2.8.15.0`**, and **OpenConnect `v9.12`** remain bundled inside Windows installers via direct `pnputil.exe` deployment.
- **Xray-core `v26.12.22`** (now bundled on Windows, Linux, **and** macOS!) is updated to Xray 26.x's flat outbound `settings` schema.
- Real QR encode/decode added on desktop via `ZXing.Net` + `SkiaSharp`.

### Protocol Support & Honest Limits
- **Bundled `sing-box 1.14.11` (all platforms):** `VLESS` (`REALITY`/`XTLS`/`XHTTP`), `VMess`, `Trojan`, `Shadowsocks`, `Hysteria v1`, `Hysteria 2`, `TUIC v5`, `OpenVPN` (TCP/UDP), `Cisco AnyConnect / OpenConnect`, `WireGuard`, `SSH Tunnel`, `SOCKS4/4a`, `SOCKS5`, `HTTP/HTTPS Proxy`.
- **Bundled `Xray-core v26.12.22` (all platforms):** Alternative engine for `VLESS`, `VMess`, `Trojan`, `Shadowsocks`.
- **Native OS VPN:** `L2TP/IPsec`, `L2TP`, `SSTP`, `IKEv2/IPsec`, `PPTP` (legacy warning) via Windows RAS, Linux `nmcli`, and macOS `scutil --nc` / `.mobileconfig` (`PPTP` removed in macOS 10.12+; `SSTP` not built into macOS).
- **Transparent limits:** `ShadowsocksR (SSR)` is unsupported (abandoned since 2017); `Telegram MTProto` is Telegram-only (`tg://proxy`, NOT a system VPN); `NPV Tunnel` imports open `NPVO1`/`NPVT1` only (rejects encrypted `npvs1:`).
- **Android `v2.1.0` (`minSdk = 24`, Android 7.0–16):** `libhev-socks5-tunnel.so` is now compiled directly from MIT upstream source with **`APP_PLATFORM=android-24` and `16 KB` page alignment (`0x4000`)** across all 4 ABIs (`OpenConnect` requires Android 8.0+ / 64-bit; native `IKEv2` requires Android 11+). All 3 APKs are signed with **`v1 + v2 + v3`** using the exact same permanent keystore as prior builds (`versionCode=4`). See **[docs/ANDROID_TEST_REPORT_V2.1.md](docs/ANDROID_TEST_REPORT_V2.1.md)**.
- See **[THIRD_PARTY_ENGINES.md](THIRD_PARTY_ENGINES.md)** for upstream versions, licenses, and SHA-256 digests, and **[docs/TEST_REPORT_V2.md](docs/TEST_REPORT_V2.md)** for desktop `v2.0.0` test results.

### Installation
- **Android (7.0+):** Open `IranVPN-Android-arm64-v8a.apk` (`61 MB`, modern 64-bit), `IranVPN-Android-armeabi-v7a.apk` (`47 MB`, older 32-bit), or `IranVPN-Android.apk` (`179 MB`, Universal) to install/upgrade cleanly without losing configs.
- **Windows:** Match your PC architecture (`IranVPN-Windows-x64-Setup.exe` for standard 64-bit PCs). Installs to `C:\Program Files\IranVPN\` with configs in `data\`, zero CMD windows, and writes `data\install-report.txt`. *(Unsigned installer: click "More info → Run anyway" if SmartScreen prompts.)*
- **Linux (Ubuntu/Debian):** `sudo apt install ./IranVPN-Linux-amd64.deb` (or `arm64`) — then launch **Iran VPN** from Applications.
- **macOS:** Open the matching `.dmg`, drag **`Iran VPN.app`** to `/Applications`, then run once: `xattr -dr com.apple.quarantine "/Applications/Iran VPN.app"` (not Apple-notarized).

### Build from Source
- **Android** (JDK 21, Gradle 8.8+, Android SDK 35): extract [`android-native-libs-v1.0.0.tar.gz`](https://github.com/amraliiu88/IranVPN/releases/download/v2.0.0/android-native-libs-v1.0.0.tar.gz) into repo root, then run `gradle :core-model:test :core-engine:testDebugUnitTest :app:assembleRelease`.
- **Desktop `v2.0.0` (`desktop-v2/`):** `dotnet test desktop-v2/tests/IranVPN.Tests/IranVPN.Tests.csproj` and `python3 desktop-v2/installer/package_v2_all.py all` (requires NSIS `makensis`, `dpkg-deb`, `xorriso`, and official upstream engines cached under `.cache-engines/desktop/`).

---

## معرفی فارسی

**نسخه آزمایشی پیش‌انتشار (`Pre-release`) `v2.0.0` ایران وی‌پی‌ان** شامل بازنویسی کامل و ماژولار دسکتاپ در پوشه **`desktop-v2/`** و بازسازی و امضای مجدد نسخه **اندروید `v2.0.0`** است.

> **توضیح مهم و صادقانه:** از آنجا که در محیط ساخت لینوکس، دستگاه واقعی ویندوز ۱۰/۱۱، مک و گوشی اندروید فیزیکی در دسترس نیست، نسخه `v2.0.0` به‌صورت **`Pre-release`** منتشر شده و تا تأیید روی دستگاه واقعی، نسخه `v1.0.3` به‌عنوان `Latest` باقی می‌ماند. جزئیات کامل تست‌های واقعی و موارد «آزمایش‌نشده» در **[docs/TEST_REPORT_V2.md](docs/TEST_REPORT_V2.md)** آمده است.

### علت باقی ماندن خطای `1603` در دفعات قبل و رفع ریشه‌ای در `v2.0.0`
- دکمه‌های قبلی `README.md` به `releases/latest/download/IranVPN-Windows-Setup.exe` اشاره می‌کردند که همچنان فایل قدیمی **`v1.0.3`** (دارای خطای `IsWow64Process2` و `msiexec 1603`) را دانلود می‌کرد.
- در **`v2.0.0`** اجرای `msiexec` **کاملاً حذف شد**، نصاب‌های ویندوز برای **`x64`، `ARM64` و `x86` کاملاً تفکیک و تک‌معماری** شدند، **`Wintun 0.14.1`** همراه نصاب قرار گرفت و **OpenVPN (TCP/UDP)، Cisco AnyConnect/OpenConnect و WireGuard** به‌طور پیش‌فرض از **endpointهای داخلی `sing-box 1.14.11`** استفاده می‌کنند (بدون نیاز به TAP/DCO یا نصب Homebrew!).
- **`Xray-core v26.12.22`** روی ویندوز، لینوکس **و** مک بسته‌بندی شده و با ساختار جدید `settings` مسطح نسخه ۲۶ هماهنگ است.
- رمزگذاری/خواندن واقعی QR در دسکتاپ با `ZXing.Net` + `SkiaSharp` اضافه شده است.
- **رفع ریشه‌ای `App not installed` در اندروید `v2.1.0` (`versionCode=4`):** باینری `libhev-socks5-tunnel.so` مستقیماً از سورس رسمی MIT با **`APP_PLATFORM=android-24`** و **تراز `16 KB` (`0x4000`)** برای هر ۴ معماری کامپایل شد و تمام ۱۰ ماژول اندروید به **`minSdk = 24` (اندروید ۷.۰ تا ۱۶)** کاهش یافتند. همچنین حجم APKها حدود **۳۴ مگابایت** کاهش یافت (`arm64-v8a`: `61 MB`، `armeabi-v7a`: `47 MB`، `Universal`: `179 MB`) و هر سه فایل با کلید دائمی پروژه (`ee9e2904a85f...`) و طرح‌های **`v1 + v2 + v3`** امضا شدند. گزارش کامل: [docs/ANDROID_TEST_REPORT_V2.1.md](docs/ANDROID_TEST_REPORT_V2.1.md).

### امکانات کلیدی حفظ‌شده
- تم تاریک **OLED `#000000` Liquid Glass مات**، زبان پیش‌فرض **انگلیسی** + **فارسی (RTL)**، صفحه ورود یادبود ۱۸ و ۱۹ دی (*به یاد جاویدنامان وطن*)
- **مدیریت یکپارچه ۱۶ خانواده پروتکل** (منوی همبرگری، `+`، اولویت Clipboard، Simple/Advanced Mode، سقف مصرف مستقل `GB`/`GiB`، Ping All، سلامت تونل)
- **تست سرعت مقاوم درون‌برنامه‌ای** حتی در قطعی VPN، رمزنگاری `AES-256-GCM` با بازیابی `.bak`، حذف رمز/کلید از لاگ و یادآوری شفاف محدودیت‌های حریم خصوصی (GPS، کوکی و اثر انگشت مرورگر).

---

## License
Licensed under **GPL-3.0-or-later**. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [THIRD_PARTY_ENGINES.md](THIRD_PARTY_ENGINES.md). Anyone is free to view, fork, modify, rebuild, and share this project.
