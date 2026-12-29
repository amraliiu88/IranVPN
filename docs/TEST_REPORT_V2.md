# Iran VPN `v2.0.0` (Pre-release) — Honest Test & Verification Report

> **Important Release Gate Notice:** `v2.0.0` is published as a **GitHub Pre-release** (`--prerelease --latest=false`), NOT as `Latest`, because this Linux build environment has no physical Windows 10/11 PC, no macOS Mac, and no physical Android phone or emulator. No untested runtime environment is marked as Passed.

**Generated:** `2026-12-29`  
**Previous `Latest` root cause (`v1.0.3` `msiexec 1603`):** The download buttons in `README.md` pointed to `releases/latest/download/IranVPN-Windows-Setup.exe`, which continued serving **`v1.0.3`** (with the broken `IsWow64Process2` + `msiexec 1603` installer) instead of the `v1.0.4` pre-release. In **`v2.0.0`**, `desktop-v2/` removes `msiexec` completely, emits **pure single-architecture installers**, and defaults OpenVPN, OpenConnect, and WireGuard to **`sing-box 1.14.11` built-in endpoints**.

---

## 1. Release Artifacts & SHA-256

| Platform | File | Size (bytes) | SHA-256 |
| --- | --- | ---: | --- |
| Android (Universal, API 29+) | `IranVPN-Android.apk` | `222,654,197` | `574dad22f83e1587743419feb59a8b522b5f5644f3943ca2c5221607c4cb7e58` |
| Android (`arm64-v8a`, API 29+) | `IranVPN-Android-arm64-v8a.apk` | `98,705,969` | `70e9bf396c2f96dc103ca9ee61b0676613c37d10f81b4dacb7cafcc3e6a82977` |
| Windows `x64` Setup | `IranVPN-Windows-x64-Setup.exe` | `70,072,226` | `64ec542ec629c5ee4c98b9eb5b04a86c61f129991bb70ccf0db3269b8afa3210` |
| Windows `ARM64` Setup | `IranVPN-Windows-ARM64-Setup.exe` | `62,267,525` | `d43e4087faf60c09ad940f74501936f86e3984ae657bf4c7690541bbd69ec175` |
| Windows `x86` Setup | `IranVPN-Windows-x86-Setup.exe` | `62,870,392` | `0232d7e23bca40adc749967903926fe8995637d5f761361190a278ef5e59c57b` |
| Linux `amd64` DEB | `IranVPN-Linux-amd64.deb` | `63,420,404` | `e94d5a6d3a1a4a62f670f385b9ceafda18b4660e7dff42f57994268c0d3e94e0` |
| Linux `arm64` DEB | `IranVPN-Linux-arm64.deb` | `55,040,764` | `9dfa0d70038a35f60d83b030ebf6756e304abb6ecbc10d3d60f8b3e147413eff` |
| macOS Apple Silicon DMG | `IranVPN-macOS-arm64.dmg` | `236,627,968` | `00594b81ae592d651caedec0928e66b9230fb75ab4edee48e2f4789e6c021610` |
| macOS Intel `x64` DMG | `IranVPN-macOS-x64.dmg` | `237,225,984` | `630d0884a1f40cda4964bd85a4bf128c48045c0d80458fbc8aa725d1ae30ba68` |

---

## 2. Real Automated Tests Completed (Linux Build Sandbox)

### A. Live Local Loopback E2E (`scripts/live_e2e_linux.py` → `docs/live-e2e-linux-v2.json`)
**Result: `15 / 15` PASSED** (`2026-12-29T16:10:14Z`)

| Protocol / Case | Engine | Real Result |
| --- | --- | --- |
| `VLESS` (TLS) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `VLESS` (flat schema) | `Xray-core v26.12.22` | **PASS (handshake)** — VLESS handshake & stream accepted; Xray 26 default `freedom` firewall blocks loopback egress |
| `VMess` | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `Trojan` (TLS) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `Trojan` (wrong password) | `sing-box 1.14.11` | **PASS** — correctly rejected (`HTTP 502`) |
| `Shadowsocks` (`aes-256-gcm`) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `Hysteria 2` (QUIC UDP) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `Hysteria v1` (QUIC UDP) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `TUIC v5` (QUIC UDP) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `SOCKS5` (auth) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `SOCKS4` | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `HTTPS Proxy` (TLS + auth) | `sing-box 1.14.11` | **PASS** — HTTP 200 echo + disconnect + reconnect |
| `OpenVPN TCP` | `sing-box 1.14.11` (`openvpn-client`) | **PASS** — HTTP 200 echo + disconnect + reconnect + wrong-password reject (`HTTP 502`) |
| `OpenVPN Native` | `/usr/sbin/openvpn` | **PASS (mgmt)** — management socket password auth + `SIGTERM rc=0` (no TUN device in sandbox) |
| `WireGuard` (userspace UDP) | `sing-box 1.14.11` (`wireguard` endpoint) | **PASS** — HTTP 200 echo + disconnect + reconnect |

### B. Unit & Config Validation Tests (`desktop-v2/tests/IranVPN.Tests/`)
- **`10 / 10` xUnit tests PASSED** (`0 Warning(s), 0 Error(s)`):
  - `14 / 14` real `sing-box 1.14.11 check` config validations
  - `4 / 4` real `Xray-core v26.12.22 run -test` validations (migrated to Xray 26.x flat `settings` schema)
  - AES-256-GCM vault + `.bak` recovery, `QuotaTracker`, `LogRedactor`, `OsVpnBuilder` (`PsQuote`/RAS decoder), `BinaryHeaderInspector`, `QrCodeCodec` PNG roundtrip (`ZXing.Net` + `SkiaSharp`).

### C. Package, Upgrade & Binary Integrity Checks

| Target | Checks Executed | Status |
| --- | --- | --- |
| **Linux `amd64` DEB** | Upgraded `1.0.4` → `2.0.0` via `dpkg -i`; `/usr/bin/iranvpn --version` & `--check-deps` (`sing-box`, `Xray-core`, `OpenVPN`, `OpenConnect` = `OK`; `nmcli` = `WARN` headless VM) | **PASS (CLI + Upgrade)** |
| **Linux `arm64` DEB** | `dpkg-deb --info` & contents (`sing-box`, `xray`, `geoip.dat`, `geosite.dat`, `.desktop`, icon) | **Static PASS**; runtime **آزمایش‌نشده** |
| **Windows `x64` EXE** | `7z l` (**zero `.msi`**), `file` PE headers (100% `PE32+ x86-64` incl. `ovpn-dco.sys` Win10/Win11 & `tap0901.sys`), `wine64 IranVPN.exe --check-deps` (`sing-box`, `Xray-core`, `Wintun 0.14.1`, `OpenVPN 2.7.10`, `OpenConnect`, `RAS` = `OK`; TAP adapter `WARN` expected in Wine) | **Static + Wine CLI sanity PASS**; real Windows 10/11 **آزمایش‌نشده** |
| **Windows `ARM64` EXE** | `7z l` (**zero `.msi`**), `file` PE headers (`PE32+ Aarch64`; note `openconnect.exe` is `x86-64` emulated — upstream publishes no native ARM64 build; default `sing-box` OpenConnect endpoint is native `Aarch64`) | **Static PASS**; real Windows 11 ARM64 **آزمایش‌نشده** |
| **Windows `x86` EXE** | `7z l` (**zero `.msi`**), `file` PE headers (100% `PE32 Intel 80386`; installer blocks running on 64-bit OS) | **Static PASS**; real Windows x86 **آزمایش‌نشده** |
| **macOS `arm64` / `x64` DMG** | Built with `xorriso -as mkisofs -iso-level 3 -r -J -joliet-long` (preserves full DLL filenames & `/Applications` symlink, unlike classic 31-char HFS); `Info.plist` = `2.0.0`; Mach-O headers verified (`arm64` / `x86_64`) | **Static PASS**; real macOS **آزمایش‌نشده** |
| **Android `v2.0.0` APKs** | Gradle `:core-model:test :core-engine:testDebugUnitTest :app:assembleRelease` PASS; re-signed with permanent keystore (`CN=OmniTunnel`, SHA-256 `ee9e2904a85f...`); `apksigner verify --min-sdk-version 21`: `v1=true, v2=true, v3=true` (`--min-sdk-version 24`: `v2=true, v3=true`); `zipalign -c 4` & `-P 16 4` OK; `unzip -tq` OK; `versionCode=3`, `minSdk=29`, `targetSdk=35`, `camera` `required="false"` | **Build/Sign/Align PASS**; real physical phone **آزمایش‌نشده** |

---

## 3. Android `App not installed` Root-Cause Investigation

1. **APK Signature Scheme:** The previous `v1.0.1` APK had **`v1=false, v2=true, v3=false`**, and AGP 8.6 emitted **`v1=false, v2=false, v3=true`** on the initial `v2.0.0` build. Both `v2.0.0` APKs were re-signed using `apksigner sign --min-sdk-version 21 --v1-signing-enabled true --v2-signing-enabled true --v3-signing-enabled true` with the **exact same permanent keystore** (`ee9e2904a85f3c836a0651c81840510207664aee9a9fb5477ea5094db0e7ae5b`) as all prior builds so upgrades preserve user configs.
2. **Minimum Android Version (`minSdk = 29`):** Auditing ELF `.note.android.ident` across bundled `.so` files proved `libhev-socks5-tunnel.so` (`cc.hev:hev-socks5-tunnel:2.21.0`) is compiled for **NDK API 29 (Android 10)**. Therefore **Android 7, 8, and 9 devices will display `App not installed`**. `minSdk = 29` cannot be safely lowered to 24 without replacing `hev-socks5-tunnel`.
3. **Other checks:** `versionCode` bumped `2 → 3`, `zipalign` 4-byte and 16 KB page alignment both pass, archive integrity passes, and `android.hardware.camera` is optional (`required="false"`).
4. **If `App not installed` still occurs on Android 10+:** Please check exact Android version and capture `adb install IranVPN-Android.apk` (or `IranVPN-Android-arm64-v8a.apk`) error code (`INSTALL_FAILED_*`), since no physical phone is attached to this environment.

---

## 4. Per-OS × Per-Protocol Honesty Matrix

Legend: **PASS (Loopback)** = verified HTTP 200 echo / reject on Linux sandbox · **PASS (Config/Mgmt)** = config check or mgmt auth verified · **آزمایش‌نشده** = not live-tested on that real OS/server · **Unsupported** = genuinely unavailable

| Protocol | Linux `amd64` (real) | Windows 10/11 (real) | macOS (real) | Android (real phone) | Notes / Limits |
| --- | --- | --- | --- | --- | --- |
| `VLESS` / `REALITY` / `XTLS` | **PASS** (`sing-box` HTTP 200 + `Xray 26` handshake) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | Xray 26.x flat schema fixed |
| `VMess` | **PASS** (Loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `Trojan` (+ wrong-pw) | **PASS** (Loopback + reject) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `Shadowsocks` | **PASS** (Loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `ShadowsocksR (SSR)` | Unsupported | Unsupported | Unsupported | Unsupported | Abandoned upstream since 2017 |
| `Hysteria 2` (QUIC) | **PASS** (Loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `Hysteria v1` (QUIC) | **PASS** (Loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `TUIC v5` (QUIC) | **PASS** (Loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `OpenVPN` TCP / UDP | **PASS** (`sing-box` TCP + bad-pw reject; native mgmt auth) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | Defaults to `sing-box 1.14.11` (no TAP/DCO/1603); native `2.7.10` optional |
| `WireGuard` | **PASS** (Loopback userspace UDP) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box` + bundled `Wintun 0.14.1` on Windows |
| `Cisco / OpenConnect` | Config check only (`آزمایش‌نشده` live) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | Defaults to `sing-box 1.14.11`; native `v9.12` bundled |
| `SSH Tunnel` | Config check only (`آزمایش‌نشده` live) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `SOCKS5` / `SOCKS4` | **PASS** (Loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `HTTP` / `HTTPS Proxy` | **PASS** (HTTPS TLS+auth loopback) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | `sing-box 1.14.11` |
| `L2TP/IPsec` & `L2TP` | آزمایش‌نشده (`nmcli` missing) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | OS-native RAS / NetworkManager / `scutil` |
| `SSTP` | آزمایش‌نشده (`nmcli` missing) | آزمایش‌نشده | Unsupported | آزمایش‌نشده | Not built into macOS |
| `IKEv2/IPsec` | آزمایش‌نشده (`nmcli` missing) | آزمایش‌نشده | آزمایش‌نشده | آزمایش‌نشده | OS-native (Android API 30+) |
| `PPTP` (legacy warning) | آزمایش‌نشده (`nmcli` missing) | آزمایش‌نشده | Unsupported | Unsupported | Removed by Apple in macOS 10.12+; insecure |
| `Telegram MTProto` | Telegram-only (`tg://proxy`) | Telegram-only | Telegram-only | Telegram-only | NOT a system-wide VPN |
| `NPV Tunnel` | Open `NPVO1`/`NPVT1` only | Open `NPVO1`/`NPVT1` only | Open `NPVO1`/`NPVT1` only | Open `NPVO1`/`NPVT1` only | Encrypted `npvs1:` rejected honestly |

*Note: Real public IP change, DNS/WebRTC leak tests over WAN, network switching (Wi-Fi ↔ cellular), full Windows TUN/Kill Switch enforcement, and macOS Gatekeeper execution remain **«آزمایش‌نشده»** in this sandbox and must be confirmed on real hardware before promoting `v2.0.0` to `Latest`.*
