# Iran VPN v2.2.1 — Regression Fix & Verification Report (Pre-release)

**Branch:** `fix/v2.2.1-regression` (branched from working desktop `v2.0.0` baseline `33a923c39be77ab684e16eec084a3468c3e397fe`; `main` untouched)
**Release:** [v2.2.1 Pre-release](https://github.com/amraliiu88/IranVPN/releases/tag/v2.2.1) (`--prerelease --latest=false`; `v1.0.3` remains `Latest`, `v1.0.0`–`v2.2.0` preserved intact)

## 1. Root-Cause Evidence

### Windows `v2.2.0` Crash (`0xe0434352`)
Reproduced natively on `windows-latest` (GitHub Actions diagnostic run `52696915251`) AND Linux `Xvfb` (`SIGABRT`). Exact Windows Application Event Log (`.NET Runtime`, Event ID `1026`):

```text
Application: IranVPN.exe
Version: 2.0.0.0
Exception code: 0xe0434352
System.InvalidOperationException: The Control already has a parent.
   at Avalonia.Controls.Decorator.ChildChanged(AvaloniaPropertyChangedEventArgs e)
   at Avalonia.Controls.Decorator.set_Child(Control value)
   at IranVPN.App.MainWindow.BuildShell()
   at IranVPN.App.MainWindow.<>c__DisplayClass95_0.<MakeSideNavItem>b__2(Object _, RoutedEventArgs _)
```

- **Cause:** The `bd2b97f` rewrite (`MainWindow.cs` `+2075/-690`) recreated `_sheetBorder = new Border { ..., Child = _bodyHost };` on every `BuildShell()` call while the previous `Border` still owned `_bodyHost` as logical parent.
- **Additional finding:** `v2.2.0` also crashed immediately on `--import-file=` during `MainWindow` init (`BuildShell()` called before `HandleBatchImport`), confirmed in CI run `52701266390`.
- **Fix:** Rebased cleanly on `v2.0.0` (`33a923c`, `1,654`-line `MainWindow.cs`) where `_navContainer` and `_bodyHost` are placed directly inside `_shellGrid`. Added redacted crash logging (`data/crash.log`) and bumped PE/Assembly version (`2.0.0.0` → `2.2.1`).

### Android `v2.2.0` Investigation & Fixes
In diagnostic run `52696915251` on Android 15 (API 35, `x86_64` emulator), `v2.2.0` Universal installed cleanly and upgraded cleanly from `v1.0.3`, `v2.0.0`, and `v2.1.0-android` (`RC=0`, `org.omnitunnel.vpn`, same cert `ee9e2904a85f3c836a0651c81840510207664aee9a9fb5477ea5094db0e7ae5b`, `v1+v2+v3` valid at `--min-sdk-version 21`). Real defects found and fixed in `v2.2.1`:
1. **`IranVpnWidgetProvider` had `android:exported="false"`** → changed to `android:exported="true"` with only `android.appwidget.action.APPWIDGET_UPDATE`; tap toggle moved to non-exported `IranVpnWidgetToggleReceiver` with `goAsync()` safety.
2. **NDT7 WebSocket prefetch bug in `SpeedTestEngine.kt`** → `openNdt7WebSocket()` wrapped `sock.getInputStream()` in a throwaway `BufferedInputStream(..., 4096)`, discarding initial `TCPInfo` frames. Fixed to read upgrade headers directly from `sock.getInputStream()` (`SpeedTestEngineTest`: `3/3` PASS).
3. **`versionCode` incremented monotonically** (`5` → `6`, `versionName = "2.2.1"`, `minSdk = 24`, `targetSdk = 35`).

> **Note on physical phone "App not installed":** If your device still rejects `v2.2.1`, please run `adb install IranVPN-Android-Universal.apk` and share the exact `INSTALL_FAILED_*` code. Common causes outside emulator reproduction include: (a) installing a single-ABI split that mismatches the phone CPU (prefer `Universal`), (b) a pre-existing copy signed with a different keystore, (c) OEM/Play Protect blocker, or (d) strict 16KB page-size enforcement (`libsingbox.so` 64-bit `PT_LOAD` alignment is `4096`, compressed with `extractNativeLibs=true`; `zipalign -c -P 16 4` passes).

## 2. Isolated Commits on `fix/v2.2.1-regression`

| Commit | Scope |
|---|---|
| `dbef2f9` | (A) Redacted crash logging (`AppDomain`, `TaskScheduler`, `Dispatcher.UIThread` → `data/crash.log`) + desktop version bump to `2.2.1` |
| `3c492fe` | (B) Refined Iran map icon (`docs/brand-icons/`, Desktop assets, Android mipmaps) + rounded outer tile clip on Desktop |
| `688f40f` | (C) PRISM-inspired Obsidian/Porcelain palette, Light/Dark contrast fixes (zero fixed black text), bundled OFL fonts & graph controls on `v2.0.0` shell |
| `80da232` | (D) Configs magnifier toggle next to `+` (expandable inline search) + tighter compact config rows |
| `655a7f5` | (E) Clipboard auto-detect Subscription URL, encrypted NPV honest rejection, cascade subscription deletion with exact count confirmation, multi-select bulk bar (`Select All`, `Clear`, `Ping Selected`, `Remove Duplicates`, confirmed `Delete Selected`) |
| `6239928` | (F) Minimal Speed Test + optional `Advanced Mode` toggle (VPN default vs Direct with real-IP warning, custom HTTPS server, history, measured-only jitter/loss) |
| `fdec2f4` | (G) Android `v2.2.1` (`versionCode=6`, `minSdk=24`, exported widget + non-exported toggle receiver) and Web console `v2.2.1` |
| `022d51c` | (H) Fix `SpeedTestEngine.kt` NDT7 WebSocket upgrade prefetch bug |

## 3. Executed Test Matrix

| Suite / Environment | Result | Evidence |
|---|---|---|
| `.NET` unit tests (`IranVPN.Tests`) | **PASS (11/11)** | `Failed: 0, Passed: 11, Skipped: 0` |
| Live Linux protocol E2E (`scripts/live_e2e_linux.py`) | **PASS (15/15)** | VLESS/Xray/VMess/Trojan/SS/Hy2/Hy1/TUIC/SOCKS5/SOCKS4/HTTPS/OpenVPN/WireGuard |
| Linux `Xvfb` + `xdotool` click-through | **PASS** | All tabs, magnifier, `+`, ConnectOrb, 3 cycles `ALIVE=True`, `CRASH_LOGS: 0` |
| Android unit tests (`core-model` + `core-engine`) | **PASS (28/28)** | `SpeedTestEngineTest 3/3`, `ConfigParserTest 17/17`, `CoreConfigCheckTest 4/4`, `ProtocolFamilyAndQuotaTest 4/4` |
| Web JS syntax (`node --check web/app.js`) | **PASS** | `WEB_JS_OK=1` |
| **Windows `windows-latest` CI (`52702281034`)** | **PASS** | `CLEAN_INSTALL_EXIT=0`, `ProductVersion=2.2.1`, `Clean-v2.2.1`, `Import-Connect-Disconnect-v2.2.1` (`vault.enc` `1671 B`), `Upgrade-v2.0.0-to-v2.2.1` & `Upgrade-v2.2.0-to-v2.2.1` (SHA-256 `4B9C1C23…1561` preserved identically), 0 `crash.log`, 0 Event Log errors |
| **Android 15 (API 35) Emulator CI (`52702281034`)** | **PASS** | Clean install, tab taps (`PID=3130`), `IranVpnWidgetProvider` listed in `dumpsys appwidget`, `ANDROID_RUNTIME_ERRS` empty, upgrades `v1.0.3`/`v2.0.0`/`v2.1.0`/`v2.2.0` → `v2.2.1` all `PASS` |
| **Android 9 (API 28) Emulator CI (`52702281034`)** | **PASS** | Clean install & launch (`API28_PID=4676` in `52701266390`, `PASS` in `52702281034`), 0 runtime errors |
| Physical Android phone | **Untested (آزمایش‌نشده)** | No physical device attached |
| Physical Windows 10/11 / Windows ARM64 / x86 | **Untested (آزمایش‌نشده)** | CI tested `windows-latest` x64 only |
| Physical macOS (arm64 / x64) | **Untested (آزمایش‌نشده)** | No macOS hardware available (DMGs are unsigned ISO9660/RockRidge images) |
| Live Linux `.deb` GUI install on fresh desktop | **Untested (آزمایش‌نشده)** | Only build + direct `Xvfb` binary click-through tested |

## 4. Known Platform Limitations (Honest)
- **Android 12+ L2TP/IPsec** is disabled/not supported without root or deprecated legacy system APIs.
- **Encrypted/proprietary NPV Tunnel containers** (`.npvt`/`.npvs`/`npvs1:`/`npvt1:`/`AppKey`) are rejected honestly with explanation.
- **64-bit `libsingbox.so`** currently has ELF `PT_LOAD` alignment `4096` (packaged with `extractNativeLibs=true`; `zipalign -c -P 16 4` passes).
- **Direct Speed Test mode** warns that real ISP IP is exposed; Full Tunnel requires disconnecting VPN for a true Direct test.
- **Telegram MTProto** is a Telegram-only proxy, not a system-wide VPN.

## 5. Artifacts & SHA-256 (`SHA256SUMS-v2.2.1.txt`)

| File | Bytes | SHA-256 |
|---|---:|---|
| `IranVPN-Android-Universal.apk` | `187,552,996` | `15ccb2e8aa15e51001c5277d56764a6f96fd8ca4986f49391bfa0b724f401090` |
| `IranVPN-Android-arm64-v8a.apk` | `63,598,934` | `32159611dc9c9e7be8761f2512f00c7c3db8ad8c6c1ff33b581ad87eb4cd28cf` |
| `IranVPN-Android-armeabi-v7a.apk` | `48,472,383` | `55fd635e5d6195d7392525ac29dd27ea6928edb3451e8f2c7fb7ea7f44e366b5` |
| `IranVPN-Windows-x64-Setup.exe` | `70,099,561` | `fd9e579dfada03c529dfa180abcf7d2b5f57b03589de7f6515c5d5a924ca8e6d` |
| `IranVPN-Windows-ARM64-Setup.exe` | `62,258,507` | `44d8934e9b65b6c50392962bf220a983039cbd98349e50eddc2212f777cb596a` |
| `IranVPN-Windows-x86-Setup.exe` | `62,889,832` | `103bf691047137a101300a29fd83b5efd817a15398726a307be9185d3f16252f` |
| `IranVPN-Linux-amd64.deb` | `63,369,344` | `87b8b8e34bfba85dfb1f6ef347aecb65329404b8909b6df62cc3ac5c32ef953d` |
| `IranVPN-Linux-arm64.deb` | `54,878,760` | `5f0bbed909eb0552d49517ec3deba4c5b605afa88fddb36844007ab2d80c2346` |
| `IranVPN-macOS-arm64.dmg` | `237,453,312` | `d5916298933e287d58458b73aba317b28d8bfd72b9d0adb150bfd811761d689d` |
| `IranVPN-macOS-x64.dmg` | `238,051,328` | `ce70ed2601aa86b3f18d2a7c96836e1a06fa56a5214f7a15e1b157cdc0ea6cfd` |
