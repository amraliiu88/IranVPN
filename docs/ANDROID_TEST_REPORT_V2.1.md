# Iran VPN Android `v2.1.0` (Pre-release) — Root-Cause Fix & Honest Test Report

> **Honesty & Release Gate Notice:** Published as a **GitHub Pre-release (`v2.1.0-android`, `--prerelease --latest=false`)**, keeping desktop **`v2.0.0`** Pre-release and **`v1.0.3`** `Latest` untouched. No physical Android phone or `/dev/kvm` hardware emulator is available in this Linux build environment, so **on-device installation, upgrade, and live cellular/Wi-Fi VPN tunnel tests remain «آزمایش‌نشده»** until confirmed on real hardware.

**Date:** `2026-12-29`  
**Package:** `org.omnitunnel.vpn` · **`versionCode = 4`** · **`versionName = "2.1.0"`** · **`minSdk = 24` (Android 7.0+)** · **`targetSdk = 35` (Android 15)**  
**Permanent Signing Key:** `CN=OmniTunnel` (RSA 4096, SHA-256 `ee9e2904a85f3c836a0651c81840510207664aee9a9fb5477ea5094db0e7ae5b`) — identical across `v1.0.0`, `v1.0.1`, `v2.0.0`, and `v2.1.0` so upgrades preserve all encrypted user configs.

---

## 1. Root Causes Found for `App Not Installed` & Fixes Applied

| # | Root Cause Found in Previous APKs | Fix in Android `v2.1.0` |
| --- | --- | --- |
| 1 | **`v1.0.0` / `v1.0.1` (and `v1.0.3` `Latest`) lacked JAR `v1` signature:** `apksigner verify --min-sdk-version 21` returned **`DOES NOT VERIFY: ERROR: Missing META-INF/MANIFEST.MF`**. | Re-signed all 3 APKs with **`apksigner sign --min-sdk-version 21 --v1-signing-enabled true --v2-signing-enabled true --v3-signing-enabled true`** (`v1=true, v2=true, v3=true` verified; `v2=true, v3=true` at API 24+). |
| 2 | **`minSdk = 29` blocked Android 7.0, 7.1, 8.0, 8.1, and 9.0:** Forced exclusively by prebuilt `cc.hev:hev-socks5-tunnel:2.21.0` AAR (`<uses-sdk android:minSdkVersion="29"/>`). | Installed official Android NDK `27.3.13750724` and **compiled `libhev-socks5-tunnel.so` directly from official MIT source (`heiher/hev-socks5-tunnel`)** with **`APP_PLATFORM=android-24`** and **`16 KB` page alignment (`0x4000`)** for all 4 ABIs (`arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86`). Lowered `minSdk` to **`24`** across all 10 Android modules. |
| 3 | **API 26–29 runtime crashes on Android 7.x:** `java.util.Base64` (`API 26+`), unguarded `NotificationChannel` (`API 26+`), `context.startForegroundService` (`API 26+`), `isAlwaysOn`/`isLockdownEnabled` (`API 29+`), and unguarded `System.loadLibrary("openconnect")` (`API 26`). | Added pure-Kotlin RFC 4648 **`Base64Compat`**, guarded all API 26+/29+/34+ calls, switched to `ContextCompat.startForegroundService`, and guarded `libopenconnect.so` load on API 26+. |
| 4 | **APK Size (34 MB bloat on Android 9+ uncompressed DEX):** At `minSdk = 29`, `classes*.dex` were stored uncompressed (`48 MB`). | With `minSdk = 24`, DEX compresses ~78%, shrinking Universal **`213 MB → 179 MB`**, `arm64-v8a` **`95 MB → 61 MB`**, and `armeabi-v7a` **`80 MB → 47 MB`** (fits inside Telegram's 50 MB limit!). |

---

## 2. Release Artifacts & SHA-256

| File | ABIs | Size (bytes) | SHA-256 |
| --- | --- | ---: | --- |
| `IranVPN-Android.apk` | Universal (`arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86`) | `187,641,645` (`179 MB`) | `6fa9b346c44feafbc0578e57759ed5fa14875d40d97d24b51e35e21317ec781a` |
| `IranVPN-Android-arm64-v8a.apk` | Modern 64-bit phones | `63,685,225` (`61 MB`) | `20450d6bce49f1126aa3c850c7f0abf613a235999d979bdbf07d43b2bf20c00f` |
| `IranVPN-Android-armeabi-v7a.apk` | Older 32-bit phones (Android 7/8/9) | `48,558,578` (`47 MB`) | `b8ee7aa06ff36fd32ff2d9fe6ac0642e6068f6e677303c234ca4773da2adfb16` |

---

## 3. Engine, Security, UI & Performance Improvements (`v2.1.0`)

- **Ephemeral Local SOCKS5 Auth (RFC 1929):** `sing-box`, `Xray-core`, and `SSH` local bridges now require per-session random credentials (`SecureRandom`), preventing other apps on the device from hijacking `127.0.0.1:<port>`.
- **Real Outbound Verification Before `Connected`:** `OmniTunnelVpnService` verifies real exit connectivity (`api.ipify.org` over the authenticated tunnel) before showing verified green `Connected`, and warns honestly if the probe fails instead of displaying fake success.
- **Wi-Fi ↔ Cellular Handoff Reconnect:** `ConnectivityManager.NetworkCallback` now tracks `networkHandle` changes and refreshes tunnel sockets seamlessly after a 1.2s debounce when switching networks.
- **IKEv2 Consent Flow Fixed:** `Ikev2OsEngine` (Android 11+) now emits `consentIntent` to `MainActivity` (`ActivityResultLauncher`) instead of stalling in a retry error loop.
- **Encrypted Vault `.bak` Recovery:** `EncryptedVaultStore` rotates `.bak` before atomic writes, recovers automatically from `.bak`, and preserves unreadable files as `.corrupt.<ts>` instead of wiping user configs.
- **OpenVPN Password-Only Auth:** `OpenVpnEngine` handles password-only configs cleanly.
- **Slow-CPU Startup & Low-RAM Tuning:** `waitForLocalPort` bumped `4.5s → 10s`; `hev-socks5-tunnel` tunes `task-stack-size`, `tcp-buffer-size`, `cache-size`, and `max-session-count` dynamically when `ActivityManager.isLowRamDevice` or RAM `<= 3.2 GB`.
- **UI & Responsiveness:** Dynamic orb scaling for small phones (`< 650dp` height) through tablets, lightweight rotating connecting arc on `HomeScreen` (respects `reduceMotion` & `matteLowPowerMode`), neutral pure-OLED `#000000` disconnected backdrop, centered tablet max-widths on `SpeedTestScreen` (`720dp`) and `SettingsScreen` (`760dp`), first-run auto-matte mode on weak devices, and a **Diagnostics & Device** card showing Android version, API, ABIs, Low-RAM flag, and loaded `.so` engines.
- **Typo fixed:** `"Iran VPN VPN"` notification channel → `"Iran VPN Tunnel"`.

---

## 4. Verification Summary (Honest Status)

| Check | Result |
| --- | --- |
| Source-built `libhev-socks5-tunnel.so` (`ndk 27.3.13750724`) | **PASS** — All 4 ABIs verified `api=24`, `LOAD align=0x4000` (16 KB) inside packaged APK |
| Gradle `:core-model:test` (incl. `sing-box 1.14.11 check` & `Xray v26.12.22 run -test` + ephemeral RFC 1929 auth + `Base64Compat`) | **PASS** |
| Gradle `:core-engine:testDebugUnitTest` (NDT7 & HTTP local Speed Test direct + SOCKS5) | **PASS** (`BUILD SUCCESSFUL` after isolated re-run; earlier parallel run hit CPU timing flake) |
| Gradle `:app:assembleRelease` + `lintVitalRelease` | **PASS** (all 5 ABI/universal APKs built) |
| `apksigner verify --min-sdk-version 21` (all 3 APKs) | **PASS** (`v1=true, v2=true, v3=true`, cert `ee9e2904a85f...`) |
| `apksigner verify --min-sdk-version 24` (all 3 APKs) | **PASS** (`v2=true, v3=true`) |
| `zipalign -c 4`, `zipalign -c -P 16 4`, `unzip -tq` (all 3 APKs) | **PASS** |
| `aapt2 dump badging` (all 3 APKs) | **PASS** (`minSdkVersion='24'`, `targetSdkVersion='35'`, `versionCode='4'`, `versionName='2.1.0'`) |
| Native `.so` audit on `arm64-v8a` APK | **ALL 16 `.so` present** (`libsingbox.so` `74.3 MB` `api=23` `align=0x1000`, `libxray.so` `34.8 MB` `api=24` `0x4000`, `libhev-socks5-tunnel.so` `api=24` `0x4000`, `libopenconnect.so` `api=26` `0x4000`, `libopenvpn.so` `api=21` `0x4000`, `libwg-go.so` `api=24` `0x4000`) |
| **Physical phone install / upgrade / live VPN traffic / DNS leak / Wi-Fi ↔ Cellular handoff** | **آزمایش‌نشده** (no physical device or KVM emulator available in this Linux VM) |

### Remaining Real Platform Limits
- **OpenConnect (`libopenconnect.so`)** requires **Android 8.0+ (API 26)** and **64-bit (`arm64-v8a` / `x86_64`)**; guarded cleanly on API 24–25 and 32-bit.
- **`libxray.so`** is bundled for 64-bit (`arm64-v8a` / `x86_64`); 32-bit falls back cleanly to `sing-box 1.14.11` except XHTTP/mKCP.
- **Native `IKEv2/IPsec` (`Ikev2VpnProfile`)** requires **Android 11+ (API 30)**.
- **Android 15+ 16 KB page-size kernel note:** `libsingbox.so` upstream binary is `0x1000`-aligned and executed via `ProcessBuilder` with `extractNativeLibs="true"`; all JNI `.so` libraries loaded via `dlopen` (`libhev-socks5-tunnel.so`, `libopenvpn.so`, `libopenconnect.so`, `libwg-go.so`, `CameraX`) are `0x4000` (16 KB) aligned.
- **`L2TP`, `L2TP/IPsec`, `PPTP`, `SSR`:** honestly flagged as unsupported/OS-removed. **`MTProto`:** Telegram-only (`tg://proxy`).

### If `App Not Installed` Still Appears on a Real Phone
Please send: (1) phone model & Android version, (2) whether an older `Iran VPN` build was installed (uninstall conflict if signed with a different key, or free storage check — need ~450 MB free for Universal / ~200 MB for `arm64-v8a`), and (3) output of `adb install IranVPN-Android-arm64-v8a.apk` (`INSTALL_FAILED_*`).
