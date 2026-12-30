# Iran VPN v2.2.2 — Open NPV Tunnel Import Fix Test Report

- **Branch:** `fix/v2.2.2-npv-import` (branched from verified `v2.2.1` baseline `6d42ec4`; `main` untouched at `87dad55f56f88cce8eb4477dc4cc4549a7aafa4a`, tag `v2.2.1` untouched at `bda4ceb`)
- **Patch Commit:** `27d85a3` (`fix(npv-import): support open NPVO1/NPVT1/NPVTSUB1 and Xray JSON on Windows & Android (v2.2.2)`)
- **CI Workflow Commit:** `d9900ea` (one-shot workflow removed after publish)
- **GitHub Actions Run:** https://github.com/amraliiu88/IranVPN/actions/runs/52714326274 (`5/5` jobs passed)
- **Pre-release URL:** https://github.com/amraliiu88/IranVPN/releases/tag/v2.2.2 (`--prerelease --latest=false`; keeps `v1.0.3` as `Latest`)
- **Unchanged Scope:** UI, themes, VPN engines, dependencies, signing key, package ID (`org.omnitunnel.vpn`), ABI/`minSdk` (`24`), installer logic, routing, Linux, macOS, and Web remain untouched.

## Root Causes Fixed

1. **Windows `NPVT1:` dead-code shadowing** (`desktop-v2/src/IranVPN.Core/Parsing/ConfigParser.cs`): lowercase `npvt1:` `OrdinalIgnoreCase` rejection previously ran before open `NPVT1:` parsing, falsely rejecting valid unencrypted `NPVT1:` exports.
2. **Envelope truncation & missing `NPVO1:` / `NPVTSUB1:` support** (`ConfigParser.cs` & `core-model/src/main/kotlin/org/omnitunnel/core/model/ConfigParser.kt`):
   - Added `NPVO1:`, `NPVT1:`, `NPVTSUB1:`, and plaintext `NPVT1`/`NPVTSUB1` envelope decoding (Base64 or plaintext JSON/URI list) importing **all** entries instead of only entry #1.
   - Added UTF-8 BOM stripping and expanded extracted URI schemes.
   - Content-first file sniffing allows open UTF-8 JSON/NPVO1/URI exports saved with `.npvs`/`.npvt` extension, preserving valid entries even when locked `npvs1:` entries sit beside them.
3. **Xray/V2Ray JSON schemas**: added `configs`, `v2rayConfigs`, `xrayConfigs`, `sshConfigs`, `profiles`, singular `outbound`, `endpoints`, `settings.vnext`/`settings.servers`, `tlsSettings`, `realitySettings` (`serverName`, `fingerprint`, `publicKey`, `shortId`, `spiderX`), `wsSettings`, `grpcSettings`, `httpupgradeSettings`, and `xhttpSettings`.
4. **Binary-safe file picker & honest errors** (`MainWindow.cs`, `MainActivity.kt`, `AppViewModel.kt`): replaced lossy text-only reads (`ReadAllTextAsync` / silent `runCatching`) with capped 5 MiB strict UTF-8 byte reads, read-error toasts, and explicit bilingual `INCOMPATIBLE` messages for encrypted/binary NPV containers. Removed false positives on URIs whose remark ends in `.npvt`/`.npvs`.

## Release Artifacts & SHA-256

| File | Size (bytes) | SHA-256 | CDN Check |
|---|---:|---|---|
| `IranVPN-Windows-x64-Setup.exe` | 70,103,453 | `3b0f14dee7603d7e01cd0990428ec3718ab5848acd6bdbc59613795edacb6586` | `HTTP 206` |
| `IranVPN-Windows-ARM64-Setup.exe` | 62,288,534 | `0cf36f3c447687e535ef20037752c0b431f2eecad239724ff026aa7a2ac9e90d` | `HTTP 206` |
| `IranVPN-Windows-x86-Setup.exe` | 62,890,902 | `37a60efaf0971f4d563418f7a8676061fed3462b679b1d142700f501c9f1fee7` | `HTTP 206` |
| `IranVPN-Android-Universal.apk` | 187,557,467 | `864960d996ab0d2d8fd134e964f2f62b1bb2aafbeda6aa1b5b0396852a71a1f2` | `HTTP 206` |
| `IranVPN-Android-arm64-v8a.apk` | 63,603,401 | `34da8e4056a2653c931de5312a3628eedadaa2f25a8d47b580506fd217247584` | `HTTP 206` |
| `IranVPN-Android-armeabi-v7a.apk` | 48,476,851 | `c4ba1c066f66b9ba08ca0aec48bcd448e86e1159c72016cc22c750bcb38736f5` | `HTTP 206` |
| `SHA256SUMS-v2.2.2.txt` | 580 | Verified via `sha256sum -c` | `HTTP 206` |

## Verification Matrix

| Check | Environment | Result | Evidence |
|---|---|---|---|
| Desktop unit tests (`IranVPN.Tests`) | Devbox (.NET 10) | **PASS** | `13/13` passed (incl. open NPV envelopes, mixed `.npvs`, Xray `streamSettings`, binary `.npv4`/`.npvt` rejection) |
| Android unit tests (`core-model` + `core-engine`) | Devbox (Gradle) | **PASS** | `30/30` passed (`ConfigParserTest` 19, `CoreConfigCheckTest` 4, `ProtocolFamilyAndQuotaTest` 4, `SpeedTestEngineTest` 3) |
| Android APK verification | Devbox (`aapt2`, `apksigner`, `zipalign`) | **PASS** | `versionCode='7'`, `versionName='2.2.2'`, `minSdkVersion='24'`, `targetSdkVersion='35'`, `v1=true, v2=true, v3=true`, cert `ee9e2904a85f3c836a0651c81840510207664aee9a9fb5477ea5094db0e7ae5b`, `ZIPALIGN_16K_OK` |
| Windows clean install + UI click-through | CI `windows-latest` | **PASS** | `CLEAN_INSTALL_EXIT=0`, `ProductVersion=2.2.2+6d42ec4...` (published concurrently with commit `27d85a3`), `PASS: Clean-v2.2.2`, 0 `crash.log`, 0 Event Log errors |
| Windows open `NPVO1` `.npvs` (BOM + mixed locked `npvs1:`) + Connect/Disconnect | CI `windows-latest` | **PASS** | `PASS: NPVO1-Mixed-DotNpvs-Import`, `VAULT_LEN_AFTER_NPVO1=1670` |
| Windows binary `.npv4` rejection | CI `windows-latest` | **PASS** | `PASS: Binary-DotNpv4-Reject`, `VAULT_LEN_AFTER_BIN_NPV4=1670` (unchanged, 0 crashes) |
| Windows `NPVT1:<base64>` multi-URI import & persistence | CI `windows-latest` | **PASS** | `PASS: NPVT1-Base64-Import`, `VAULT_LEN_AFTER_NPVT1=4094 (prev=1670)` |
| Windows upgrade `v2.2.1 → v2.2.2` | CI `windows-latest` | **PASS** | `UPGRADE_V221_TO_V222_EXIT=0`, `vault.enc` SHA-256 identical (`181373CD643BE3CBA74E7A910CC01FFC2F0FF373AC7C5C5A10CE70C54F4F4C43`) |
| Android clean install, tabs, widget & upgrade matrix (`v2.0.0`, `v2.2.0`, `v2.2.1 → v2.2.2`) | CI API 35 emulator | **PASS** | `CLEAN_PID=2893`, `POST_TAP_PID=2893`, `versionCode=7`, `versionName=2.2.2`, `IranVpnWidgetProvider` registered, `ANDROID_RUNTIME_ERRS=` (empty), all 3 upgrades launched cleanly |
| Android clean install & launch | CI API 28 emulator | **PASS** | `API28_PID=4844`, `API28_RUNTIME_ERRS=` (empty) |
| Physical Android phone / physical Windows x64 / ARM64 / x86 | — | **Untested** | No physical user hardware available in CI |
| Encrypted/proprietary NPV containers (`.npvt`/`.npvs`/`.npv4`/`.inpv` binary, `npvs1:`, `AppKey`, HWID/passphrase/ECDH-locked) | — | **Unsupported by design** | Rejected honestly with clear bilingual export instructions; encryption is never bypassed |
