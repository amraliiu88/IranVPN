<div align="center">

<img src="docs/landing/iran-vpn-memorial.png" alt="نقشه نئونی ایران؛ بماند به یادگار، به نام جاویدنامان وطن" width="580" />

<img src="docs/landing/iranvpn-hero.svg" width="100%" alt="Iran VPN — one client, multiple protocols. Concept illustration of the home screen with a blue and teal gradient." />

**Free, open-source VPN & Speed Test client for Android, Windows, Linux, and macOS.**  
*In memory of Iran's fallen — به یاد جاویدنامان وطن 🇮🇷*

Created by [Amirali Jebelli](https://github.com/amraliiu88)

## Download | دانلود ایران VPN

<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.2.5/IranVPN-Windows-x64-Setup.exe"><img src="docs/landing/download-windows.svg" width="360" alt="Download Windows x64 v2.2.5 Setup" /></a>
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.2.5/IranVPN-Android-Universal.apk"><img src="docs/landing/download-android.svg" width="360" alt="Download Android v2.2.5 · Universal · Emulator-tested" /></a>
<br />
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.2.5/IranVPN-Linux-amd64.deb"><img src="docs/landing/download-linux.svg" width="360" alt="Download Linux amd64 v2.2.5 DEB" /></a>
<a href="https://github.com/amraliiu88/IranVPN/releases/download/v2.2.5/IranVPN-macOS-arm64.dmg"><img src="docs/landing/download-macos.svg" width="360" alt="Download macOS Apple Silicon v2.2.5 DMG" /></a>

<sub>نسخهٔ دسکتاپ ۲.۲.۵ برای دانلود ارائه شده است؛ ویندوز روی دستگاه واقعی تأیید شده و Linux/macOS آزمون‌های بومی محدود را گذرانده‌اند. نسخهٔ اندروید ۲.۲.۵ روی گوشی واقعی توسط سازنده تأیید شده است (نوع دقیق APK مشخص نیست)؛ فایل Universal آزمون نصب در شبیه‌سازهای API 24 و 35 را گذرانده است. برای حفظ کانفیگ‌ها نسخهٔ سالم نصب‌شده را حذف نکنید.</sub>

<sub>Desktop v2.2.5 is the current download; Windows was owner-tested, and Linux/macOS passed limited native smoke tests. Android v2.2.5 was owner-confirmed on a physical phone (exact APK variant unspecified); the Universal APK passed installation tests on API 24 and 35 emulators. Preserve working installations and configurations; do not uninstall to downgrade.</sub>

[GitHub Releases · بایگانی نسخه‌ها، معماری‌های دیگر و هش فایل‌ها](https://github.com/amraliiu88/IranVPN/releases)

</div>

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
- **Android (7.0+):** The v2.2.5 Universal APK from the Android button above passed installation tests on API 24 and 35 emulators. The owner confirmed v2.2.5 on a physical phone; exact APK variant unspecified. Keep an existing working version and its configurations; Android may reject a downgrade.
- **Windows:** Match your PC architecture (`IranVPN-Windows-x64-Setup.exe` for standard 64-bit PCs). Installs to `C:\Program Files\IranVPN\` with configs in `data\`, zero CMD windows, and writes `data\install-report.txt`. *(The installer is not OS-code-signed. Verify its SHA-256 from Releases and use normal Windows security confirmation; do not disable or bypass protections.)*
- **Linux (Ubuntu/Debian):** `sudo apt install ./IranVPN-Linux-amd64.deb` (or `arm64`) — then launch **Iran VPN** from Applications.
- **macOS:** Open the matching `.dmg`, drag **`Iran VPN.app`** to `/Applications`, and follow the normal macOS installation and security prompts. Notarization is not verified; check the SHA-256 from Releases and do not disable or bypass Gatekeeper.

### Build from Source
- **Android** (JDK 21, Gradle 8.8+, Android SDK 35): extract `android-native-libs-v1.0.0.tar.gz` (available in the v2.0.0 release archive) into repo root, then run `gradle :core-model:test :core-engine:testDebugUnitTest :app:assembleRelease`.
- **Desktop `v2.0.0` (`desktop-v2/`):** `dotnet test desktop-v2/tests/IranVPN.Tests/IranVPN.Tests.csproj` and `python3 desktop-v2/installer/package_v2_all.py all` (requires NSIS `makensis`, `dpkg-deb`, `xorriso`, and official upstream engines cached under `.cache-engines/desktop/`).

---

## معرفی فارسی

برای دانلود، از چهار دکمهٔ مشخص بالای صفحه استفاده کنید. نسخه‌های فعلی در وضعیت Pre-release هستند؛ ویندوز ۲.۲.۵ روی دستگاه واقعی تأیید شده و Linux/macOS آزمون‌های بومی محدود را گذرانده‌اند. نسخهٔ اندروید ۲.۲.۵ روی گوشی واقعی توسط سازنده تأیید شده است (نوع دقیق APK مشخص نیست) و فایل Universal آزمون نصب در شبیه‌سازهای API 24 و 35 را گذرانده است. نسخه‌های دیگر در بخش Releases نگهداری می‌شوند.

> **محدودیت‌های پروتکل:** اتصال NPV روی Android هنوز به‌طور کامل تأیید نشده و فایل‌های قفل‌شده یا رمزگذاری‌شده NPV پشتیبانی نمی‌شوند. نسخهٔ ۲.۲.۲ برای اصلاح ورود کانفیگ‌های باز NPV منتشر شد. سوابق فنی بازنویسی ۲.۰.۰ ([گزارش دسکتاپ](docs/TEST_REPORT_V2.md)) و اندروید ۲.۱.۰ ([گزارش اندروید](docs/ANDROID_TEST_REPORT_V2.1.md)) برای مراجعه حفظ شده‌اند.

### علت باقی ماندن خطای `1603` در دفعات قبل و رفع ریشه‌ای در `v2.0.0`
- دکمه‌های قبلی `README.md` به `releases/latest/download/IranVPN-Windows-Setup.exe` اشاره می‌کردند که همچنان فایل قدیمی **`v1.0.3`** (دارای خطای `IsWow64Process2` و `msiexec 1603`) را دانلود می‌کرد.
- در **`v2.0.0`** اجرای `msiexec` **کاملاً حذف شد**، نصاب‌های ویندوز برای **`x64`، `ARM64` و `x86` کاملاً تفکیک و تک‌معماری** شدند، **`Wintun 0.14.1`** همراه نصاب قرار گرفت و **OpenVPN (TCP/UDP)، Cisco AnyConnect/OpenConnect و WireGuard** به‌طور پیش‌فرض از **endpointهای داخلی `sing-box 1.14.11`** استفاده می‌کنند (بدون نیاز به TAP/DCO یا نصب Homebrew!).
- **`Xray-core v26.12.22`** روی ویندوز، لینوکس **و** مک بسته‌بندی شده و با ساختار جدید `settings` مسطح نسخه ۲۶ هماهنگ است.
- رمزگذاری/خواندن واقعی QR در دسکتاپ با `ZXing.Net` + `SkiaSharp` اضافه شده است.
- **بهبود سازگاری نصب در اندروید `v2.1.0` (`versionCode=4`):** باینری `libhev-socks5-tunnel.so` مستقیماً از سورس رسمی MIT با **`APP_PLATFORM=android-24`** و **تراز `16 KB` (`0x4000`)** برای هر ۴ معماری کامپایل شد و تمام ۱۰ ماژول اندروید به **`minSdk = 24` (اندروید ۷.۰ تا ۱۶)** کاهش یافتند. همچنین حجم APKها حدود **۳۴ مگابایت** کاهش یافت (`arm64-v8a`: `61 MB`، `armeabi-v7a`: `47 MB`، `Universal`: `179 MB`) و هر سه فایل با کلید دائمی پروژه (`ee9e2904a85f...`) و طرح‌های **`v1 + v2 + v3`** امضا شدند. گزارش کامل: [docs/ANDROID_TEST_REPORT_V2.1.md](docs/ANDROID_TEST_REPORT_V2.1.md).

### امکانات کلیدی حفظ‌شده
- تم تاریک **OLED `#000000` Liquid Glass مات**، زبان پیش‌فرض **انگلیسی** + **فارسی (RTL)**، صفحه ورود یادبود ۱۸ و ۱۹ دی (*به یاد جاویدنامان وطن*)
- **مدیریت یکپارچه ۱۶ خانواده پروتکل** (منوی همبرگری، `+`، اولویت Clipboard، Simple/Advanced Mode، سقف مصرف مستقل `GB`/`GiB`، Ping All، سلامت تونل)
- **تست سرعت مقاوم درون‌برنامه‌ای** حتی در قطعی VPN، رمزنگاری `AES-256-GCM` با بازیابی `.bak`، حذف رمز/کلید از لاگ و یادآوری شفاف محدودیت‌های حریم خصوصی (GPS، کوکی و اثر انگشت مرورگر).

---

## License
Licensed under **GPL-3.0-or-later**. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [THIRD_PARTY_ENGINES.md](THIRD_PARTY_ENGINES.md). Anyone is free to view, fork, modify, rebuild, and share this project.
