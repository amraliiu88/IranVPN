<div align="center">

<img src="docs/brand-icons/iran_vpn_512.png" alt="Iran VPN Logo" width="128" />

# Iran VPN (ایران وی‌پی‌ان)

**Free, open-source, native multi-protocol VPN & resilient Speed Test client for Android, Windows, Linux, and macOS.**  
*In Memory of Iran's Fallen — 18 & 19 Dey (به یاد جاویدنامان وطن)*

**Created by [Amirali Jebelli](https://github.com/amraliiu88)**

<br/>

<!-- Direct-Download Buttons (downloads straight from GitHub Releases CDN with zero redirect or extra page!) -->
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-Android.apk">
  <img src="https://img.shields.io/badge/Android-Download_APK-3DDC84?style=for-the-badge&logo=android&logoColor=white" alt="Download Android APK" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-Windows-Setup.exe">
  <img src="https://img.shields.io/badge/Windows-Download_Setup-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Download Windows Installer" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-Linux.deb">
  <img src="https://img.shields.io/badge/Linux-Download_DEB-FCC624?style=for-the-badge&logo=linux&logoColor=black" alt="Download Linux DEB" height="44" />
</a>
&nbsp;
<a href="https://github.com/amraliiu88/IranVPN/releases/latest/download/IranVPN-macOS.zip">
  <img src="https://img.shields.io/badge/macOS-Download_App-000000?style=for-the-badge&logo=apple&logoColor=white" alt="Download macOS App" height="44" />
</a>

<sub>Each button triggers a direct download — 1 universal file per operating system, native GUI windows everywhere (no terminal, no browser UI).</sub>

</div>

---

## English Overview

**Iran VPN** is a standalone, free, open-source native VPN client with an **OLED `#000000` frosted-matte Liquid Glass** UI, **English (default)** and **Persian (RTL)** languages, **AES-256-GCM** encrypted local vault, zero telemetry, and a resilient multi-provider **in-app Speed Test** that works even when the VPN is disconnected.

### Single Installable File Per Platform
| Platform | Direct File | Details & Architectures |
| --- | --- | --- |
| **Android** | `IranVPN-Android.apk` | **One universal APK** (`arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86`, Android 10+) |
| **Windows** | `IranVPN-Windows-Setup.exe` | **Real graphical NSIS installer** (x64 + x86 + ARM64 native auto-detect). Installs to `C:\Program Files\IranVPN\`, stores configs inside `C:\Program Files\IranVPN\data\`, adds Desktop + Start Menu shortcuts & Uninstaller, pinnable to Taskbar. **Zero CMD window, zero browser.** |
| **Linux** | `IranVPN-Linux.deb` | **Native Debian/Ubuntu package** (`amd64`). Installs to `/opt/iranvpn/`, adds Application launcher icon & `/usr/bin/iranvpn`, pinnable to dock. **Zero terminal window, zero browser.** |
| **macOS** | `IranVPN-macOS.zip` | **Native `Iran VPN.app` bundle** with Mach-O Universal 2 launcher (**Apple Silicon `arm64` + Intel `x86_64`**), native `.icns` icon, pinnable to Dock. **Zero Terminal window, zero browser.** |

### Key Features
- **Native Desktop GUI (`desktop-avalonia/`):** Built with **.NET 10 + Avalonia 11** (`WinExe` subsystem on Windows, native X11/Skia on Linux, native Cocoa/Skia on macOS) with **multi-engine native backends** (all hidden, zero CMD/terminal windows):
  - **`sing-box 1.14.11` (bundled on all OSes):** VLESS (`REALITY`, `XTLS`, `WS`, `gRPC`, `HTTPUpgrade`), VMess, Trojan, Shadowsocks, Hysteria 2, TUIC v5, WireGuard, SSH Tunnel, SOCKS5, HTTP Proxy.
  - **`OpenVPN 2.7.10` (`OpenVpnEngine`):** Completely bundled offline on Windows inside `core\openvpn\` (`openvpn.exe`, OpenSSL 3.6.5 DLLs, `legacy.dll`, `tapctl.exe`, `ovpn-dco 2.8.15.0`, and official Microsoft-signed **`TAP-Windows6 9.27.0`** driver + `devcon.exe` matching the true OS architecture via NSIS `${IsNativeARM64}`/`${IsNativeAMD64}`). Installs drivers directly with `pnputil.exe` (eliminating `msiexec` error `1603`) + 3-tier adapter creation (`tapctl` → `devcon`) and one-click **Settings → Repair Dependencies** — also verifies PE architectures via `ReadPeArch()` against OS architecture and checks Windows Registry (`HKLM\SOFTWARE\OpenVPN`). Uses system `openvpn` on Linux (`Recommends: openvpn`) & Homebrew on macOS.
  - **`Xray-core v26.12.22` (bundled offline on Windows):** `xray.exe` + `geoip.dat` + `geosite.dat` verified against upstream `.dgst` SHA-256; ready alongside `sing-box 1.14.11`.
  - **Native OS VPN (`OsVpnEngine`):** `L2TP/IPsec`, `L2TP`, `SSTP`, `IKEv2/IPsec`, and `PPTP` run natively on Windows 10/11 (`Add-VpnConnection` + `rasdial`), Linux (`nmcli` with matching NetworkManager plugin), and macOS (`scutil --nc` for L2TP/IKEv2; Apple removed PPTP from macOS 10.12+).
  - **`Cisco OpenConnect v9.12` (`OpenConnectEngine`):** Bundled offline on Windows (`openconnect.exe` + GnuTLS/Wintun DLLs + `vpnc-script-win.js`) with password sent strictly via `--passwd-on-stdin` / single-use zeroed file (zero argv/log exposure). See [THIRD_PARTY_ENGINES.md](THIRD_PARTY_ENGINES.md) for all versions, licenses & hashes.
  - **Transparent legacy handling:** `MTProto` launches directly in native Telegram (`tg://proxy`, Telegram-only); `ShadowsocksR (SSR)` is honestly marked unsupported (abandoned upstream since 2017); encrypted `npvs1:` containers are rejected honestly.
- **Android Native Engines:** Integrates `sing-box`, Xray-core `v26.12.22`, `wireguard-android`, `ics-openvpn`, `OpenConnect`, `IKEv2/IPsec` (API 30+), and `SSTP`.
- **Unified Configs Tab & Clipboard-First Import:** Exact 16-family picker (`☰` left manage-all menu, `+` right add button), auto-detect URI / Base64 / JSON / `.conf` / `.ovpn` / `t.me/proxy` / `t.me/socks` / HTTPS subscriptions (`Subscription-Userinfo`), duplicate detection, Simple vs Advanced edit, and Revert.
- **Complete Protocol Credential Forms:** All 19 protocols ask for required credentials (`Server`, `Username`, `Password` with Show/Hide, `IPsec PSK`, `UUID`, keys, `Secret`) directly in **Simple Mode**, keep sensible defaults (`Port`, `MTU`, `DNS`, `Transport`, `TLS`, `SNI`) inside **Advanced Mode**, and automatically prompt for missing credentials when importing `.ovpn` (`auth-user-pass`) or OS-VPN URIs (`l2tp://`, `sstp://`, `ikev2://`, `openconnect://`, `pptp://`, `ssh://`).
- **Responsive Widescreen & Tablet UI:** Desktop adapts automatically across compact (`< 720px` floating bottom bar), wide (`720–1219px` left sidebar rail + 2-col dashboard & 2-col configs), and ultrawide (`>= 1220px` 3-col configs). Android adapts automatically to tablets, foldables, and landscape (`>= 600dp` 2-col Home + adaptive Configs grid).
- **Per-Profile Data Usage Limit:** Independent local `GB`/`GiB` quota, warning threshold, auto-stop (with Kill Switch hold), manual reset, strictly separate from server-reported subscription quota.
- **Resilient In-App Speed Test:** Auto-cascades `M-Lab NDT7` (with explicit consent) → `Cloudflare Edge HTTPS` → `CacheFly Anycast CDN` → `OVH Proof`. Works on any internet connection including when VPN is off, and routes strictly through the active VPN tunnel when connected. No proprietary commercial Ookla SDK is used.
- **Privacy & Security:** AES-256-GCM encryption (Android Keystore on Android), log redaction stripping secrets/UUIDs/passwords, `0600` temp auth files securely zeroed on disconnect, strict TLS verification by default, IPv6/DNS leak protection & Kill Switch hold. *Note: A VPN does not hide GPS, location permissions, cookies, or browser fingerprinting.*

### Installation
- **Android:** Open `IranVPN-Android.apk` and install (universal build works on all Android phones/tablets/emulators).
- **Windows:** Run `IranVPN-Windows-Setup.exe` (Admin UAC prompt for `Program Files`, writable `data\` ACL, true OS architecture detection, and direct offline `pnputil.exe` install of Microsoft-signed `TAP-Windows6 9.27.0` + `ovpn-dco 2.8.15.0` drivers). Pin **Iran VPN** to Taskbar/Start Menu from its shortcut. *(Unsigned installer: click "More info → Run anyway" on SmartScreen if prompted.)*
- **Linux (Ubuntu/Debian):** `sudo apt install ./IranVPN-Linux.deb` (also pulls recommended `openvpn` and `openconnect`) — then launch **Iran VPN** from your Applications menu!
- **macOS:** Unzip `IranVPN-macOS.zip`, move **`Iran VPN.app`** to `/Applications`, then run once: `xattr -dr com.apple.quarantine "/Applications/Iran VPN.app"` (since it is not Apple-notarized), and open it from Applications/Dock. *(For OpenVPN/OpenConnect on macOS: `brew install openvpn openconnect`.)*

### Build from Source
- **Android** (JDK 21, Gradle 8.8+, Android SDK 35): download [`android-native-libs-v1.0.0.tar.gz`](https://github.com/amraliiu88/IranVPN/releases/latest/download/android-native-libs-v1.0.0.tar.gz) and extract it into the repo root, then run `gradle :core-model:test :core-engine:testDebugUnitTest :app:assembleRelease`. Checksums: [`SHA256SUMS.txt`](https://github.com/amraliiu88/IranVPN/releases/latest/download/SHA256SUMS.txt).
- **Desktop Native Installers** (.NET 10 SDK, Go 1.22+, NSIS `makensis`, `dpkg-deb`, Python 3, `sing-box 1.14.11` binaries in `.cache-engines/desktop/bins/`): `python3 scripts/package_desktop_native.py all`

---

## معرفی فارسی

**ایران وی‌پی‌ان (Iran VPN)** یک کلاینت رایگان، مستقل و متن‌باز **کاملاً بومی (Native GUI)** برای **اندروید، ویندوز، لینوکس و مک** است. دیگر **هیچ پنجره CMD، ترمینال یا مرورگری باز نمی‌شود** و هر سیستم‌عامل یک فایل نصب مستقیم و کامل دارد:

| سیستم‌عامل | فایل دانلود مستقیم | توضیحات |
| --- | --- | --- |
| **اندروید** | `IranVPN-Android.apk` | **فقط یک APK یونیورسال** سازگار با تمام معماری‌های اندروید (`arm64-v8a`، `armeabi-v7a`، `x86_64`، `x86`) |
| **ویندوز** | `IranVPN-Windows-Setup.exe` | **نصاب گرافیکی واقعی (NSIS)** برای `x64`، `x86` و `ARM64`؛ نصب در `C:\Program Files\IranVPN\`، ذخیره کانفیگ‌ها در پوشه داخلی `data\`، میانبر دسکتاپ و منوی استارت، قابلیت Pin به Taskbar و حذف‌کننده (Uninstaller) |
| **لینوکس** | `IranVPN-Linux.deb` | **پکیج نصبی `.deb`**؛ نصب در `/opt/iranvpn/` همراه با آیکون برنامه در منوی Applications و قابلیت Pin به داک |
| **مک** | `IranVPN-macOS.zip` | **اپ بومی `Iran VPN.app`** (باینری Universal 2 برای Apple Silicon و Intel)، آیکون `.icns` و اجرای مستقیم بدون ترمینال |

### ویژگی‌های اصلی
- طراحی **OLED `#000000` Liquid Glass مات** (بدون تداخل متن‌ها)، زبان پیش‌فرض **انگلیسی** و پشتیبانی کامل از **فارسی (RTL)** در تنظیمات.
- **صفحه ورود یادبود ۱۸ و ۱۹ دی** (*به یاد جاویدنامان وطن*) که فقط هنگام اجرای کامل برنامه نمایش داده می‌شود.
- **مدیریت یکپارچه ۱۶ خانواده پروتکل** (منوی همبرگری سمت چپ، دکمه `+` سمت راست، اولویت **Clipboard**، حالت ساده و پیشرفته `Advanced Mode`، **سقف مصرف مستقل `GB`/`GiB`** و تست پینگ گروهی + سلامت تونل).
- **اتصال واقعی تمام پروتکل‌ها در دسکتاپ (`v1.0.4` Pre-release):** علاوه بر ۱۰ پروتکل **`sing-box 1.14.11`** (`VLESS`, `VMess`, `Trojan`, `Shadowsocks`, `Hysteria 2`, `TUIC`, `WireGuard`, `SSH`, `SOCKS5`, `HTTP Proxy`) و **`Xray-core v26.12.22`**، **موتور رسمی `OpenVPN 2.7.10`** (بسته‌بندی کامل آفلاین همراه درایورهای امضاشده مایکروسافت **`TAP-Windows6 9.27.0`** و **`ovpn-dco 2.8.15.0`** با نصب مستقیم `pnputil.exe` بدون خطای `msiexec 1603`، تشخیص دقیق معماری واقعی سیستم‌عامل با `${IsNativeARM64}`/`${IsNativeAMD64}` و اعتبارسنجی هدر PE در برنامه)، **اتصال بومی `L2TP/IPsec`، `SSTP`، `IKEv2` و `PPTP`** (روی ویندوز با RAS داخلی، روی لینوکس با `nmcli`، روی مک با `scutil` برای L2TP/IKEv2)، **`Cisco OpenConnect`** (ارسال رمز فقط از `stdin`) و بازشدن مستقیم **`MTProto`** در تلگرام ارائه می‌شوند. *(نکته صادقانه: `SSR` منسوخ از ۲۰۱۷ و `PPTP` حذف‌شده از مک `10.12+` به‌صورت شفاف گزارش می‌شوند.)*
- **فرم کامل فیلدهای ضروری:** تمام ۱۹ پروتکل در حالت ساده **نام سرور، نام کاربری، رمز عبور (با نمایش/مخفی)، کلید PSK، UUID و کلیدها** را دریافت می‌کنند و تنظیمات پیش‌فرض (`Port`، `MTU`، `DNS`، `Transport`، `TLS`) در `Advanced Mode` قرار می‌گیرند. ایمپورت `.ovpn` دارای `auth-user-pass` و لینک‌های OS-VPN نیز فوراً اطلاعات ناقص را درخواست می‌کند.
- **رابط واکنش‌گرا برای مانیتورهای عریض و تبلت:** دسکتاپ در صفحات عریض با **منوی کناری (Sidebar Rail)**، چیدمان دوستونه و شبکه ۲/۳ ستونه کل صفحه را پر می‌کند؛ اندروید نیز روی تبلت و حالت افقی دوستونه و شبکه‌ای می‌شود.
- **تست سرعت مقاوم درون‌برنامه‌ای** (`M-Lab NDT7` با رضایت کاربر → `Cloudflare Edge HTTPS` → `CacheFly CDN` → `OVH Proof`) که حتی در قطعی VPN هم کار می‌کند.
- **امنیت:** رمزنگاری `AES-256-GCM`، حذف رمز و کلید از لاگ‌ها، عدم ارسال تله‌متری و یادآوری شفاف محدودیت‌های حریم خصوصی (GPS، کوکی و اثر انگشت مرورگر).

---

## License
Licensed under **GPL-3.0-or-later** (aligned with bundled `sing-box` binaries). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for all open-source component licenses. Anyone is free to view, fork, modify, rebuild, and share this project.
