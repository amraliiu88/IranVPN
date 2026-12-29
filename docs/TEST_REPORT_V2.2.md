# Iran VPN v2.2.0 — Test Report & Verification Matrix

> **Release Tag:** `v2.2.0` (`Pre-release`) — previous `v1.0.3` remains `Latest`, `v2.0.0` and `v2.1.0-android` remain preserved.
> **Author:** Amirali Jebelli ([GitHub](https://github.com/amraliiu88)) · **License:** GPL-3.0-or-later

## 1. Environment Limitations (Honest Declaration)
This build and QA run executed on a remote Linux `x86_64` container without:
- A physical Android phone (`adb devices -l` empty) or KVM hardware virtualization (`/dev/kvm` absent).
- A physical Windows 10/11 host (`x64`, `ARM64`, or `x86`).
- A physical macOS host (`arm64` or `x64`).

Therefore, **real-device Android, Windows installer runtime/driver install, and macOS Gatekeeper/app launch tests are honestly marked «آزمایش‌نشده» (Untested on hardware)** and this release is published as a **Pre-release**.

## 2. Key Technical Investigations & Decisions
- **Ookla Speedtest.net:** Ookla's Speedtest SDK/API is proprietary/commercial and its CLI license prohibits embedding/redistributing without written approval (`x86_64`-only binary). Iran VPN uses **legal open alternatives only**: M-Lab NDT7 (Apache-2.0, opt-in consent), Cloudflare Edge HTTPS, CacheFly Anycast CDN, OVH Proof, and user-supplied HTTPS URLs. No scraping or fake measurements.
- **Android L2TP/IPsec:** Google deprecated and removed creating L2TP/IPsec profiles in Android 12 (API 31) and removed `mtpd`/`racoon` in Android 15 (API 35). No unrooted `VpnService` L2TP/IPsec stack exists. On Android 12+, adding new L2TP profiles is cleanly disabled in `AddConfigSheet` with an honest bilingual notice recommending WireGuard, VLESS, OpenVPN, OpenConnect, or IKEv2. Existing saved L2TP profiles remain readable.
- **NPV Tunnel Proprietary Containers:** Encrypted `.npvt`/`.npvs`/`npvs1:`/`npvt1:` and `AppKey` JSON containers have no public specification. Encryption is **never bypassed**; unencrypted documented `NPVO1:`/`NPVT1:` JSON payloads remain importable, while encrypted/proprietary blobs return a clear honest `INCOMPATIBLE` message on Android, Desktop, and Web.
- **Windows OpenVPN / MSI 1603 / TAP-DCO Regression:** `desktop-v2` builds pure single-architecture NSIS installers (`x64`, `ARM64`, `x86`) with zero `msiexec` calls, explicit `IsNativeARM64`/`IsNativeAMD64`/`RunningX64` arch guards, `DisableX64FSRedirection` for `pnputil.exe`, and sing-box `1.14.11` built-in `openvpn-client` as the default (requiring zero TAP/DCO driver install). Optional signed TAP-Windows6 `9.27.0` and `ovpn-dco 2.8.15.0` drivers match each exact PE architecture (`0x8664` x64, `0xAA64` ARM64, `0x014C` x86).

## 3. Item-by-Item Implementation Evidence (`v2.2.0`)
| # | Requirement | Android (`2.2.0` / `vc=5`) | Desktop (`desktop-v2` `2.2.0`) | Web (`web/`) |
|---|---|---|---|---|
| 1 | PRISM style / OLED Liquid Glass / No fixed black text / Refined rounded Iran icon / Magnifying glass next to `+` | Kept OLED Liquid Glass matte; fixed black text audited (`0` violations); refined icon applied; `Search` icon right next to `+` (`ProfilesScreen.kt`) | PRISM Obsidian/Porcelain + compact default rows; fixed `Brushes.Black` fallback removed; rounded squircle icon; `Search` icon right next to `+` (`MainWindow.cs`) | Pure HTML/CSS/JS PRISM Web Console; rounded squircle icon; permanent toolbar search removed; `Search` icon next to `+` |
| 2 | Clipboard Auto-Detect Subscription URL / Sub cascade delete / Long-press & multi-select | `AppViewModel.importRawText` auto-fetches `batch.subscriptions`; `deleteSubscription` deletes exclusive configs & shows confirm counts; `combinedClickable` long-press + Select All / Clear / Ping Selected / Duplicates / Delete confirm | `ConfigParser` classifies credential-free `http(s)://` as `SUBSCRIPTION_URL`; `HandleBatchImport` auto-fetches; `OpenSubscriptionsModal` shows exclusive vs kept confirm; bulk bar with Select All / Clear / Ping Selected / Duplicates / Delete confirm | Multi-select bulk toolbar (`Select All`, `Clear`, `Remove Duplicates`, `Delete` confirm) |
| 3 | L2TP Android 12+ & NPV encrypted honest rejection | L2TP disabled on API 31+ w/ notice; `isEncryptedNpvsContainer` catches `npvs1:`, `npvt1:`, `.npvs`, `.npvt`, `AppKey` JSON | OS VPN preserved via native Windows RAS / NetworkManager / `.mobileconfig`; `ConfigParser` rejects encrypted NPV variants honestly | `parseInput` rejects encrypted NPV variants honestly with toast |
| 4 | Android 1×1 Home Screen widget, 1-time notif prompt & persistent notif | `IranVpnWidgetProvider` + `widget_toggle_1x1.xml` + `OmniTunnelApp` `TunnelStateBus.phase` observer; `asked_notif_once` `SharedPreferences` guard; existing foreground notification preserved | N/A (Desktop tray/status bar) | N/A (Browser) |
| 5 | Speed Test minimal UI + `Advanced Mode` (`VPN`/`Direct` warning, custom server, history, measured-only Jitter/Loss) | `SpeedTestScreen.kt` minimal default + `Advanced` pill revealing Route (`Direct` real-IP warning + TUN honesty), server/custom HTTPS, history, measured-only Jitter/Loss | `BuildSpeedView` minimal default + `Advanced Mode` pill; `ConnectionSupervisor.CreateRoutedHttpClient(forceDirect)` + custom HTTPS URL + measured-only Jitter/Loss | Minimal Speedtest.net-inspired UI + `Advanced` toggle revealing honest Browser Direct notice, custom HTTPS URL, history |

## 4. Test Matrix & Results
| Suite | Target | Result | Notes |
|---|---|---|---|
| Desktop Unit Tests (`dotnet test`) | `IranVPN.Tests` (`net10.0`) | **PASS (11/11)** | Includes `Parser_DetectsSubscriptionUrlAndRejectsEncryptedNpvVariants`, `sing-box check` (14 protocols), `xray run -test` (4 protocols), AES-256-GCM Vault recovery, QuotaTracker, LogRedactor, OS script escaping |
| Linux Loopback E2E (`scripts/live_e2e_linux.py`) | `sing-box 1.14.11` / `Xray 26.12.22` / `OpenVPN` / `WireGuard` | **PASS (15/15)** | Real loopback HTTP 200 echo, disconnect/reconnect, wrong-pw rejection (Trojan, OpenVPN TCP), native OpenVPN mgmt socket |
| Windows PE & NSIS Regression | `win-x64`, `win-arm64`, `win-x86` | **PASS (static)** | Zero `msiexec`; `IsNativeARM64`/`IsNativeAMD64`/`RunningX64` + `DisableX64FSRedirection`; exact PE machine headers (`0x8664`, `0xAA64`, `0x014C`) verified |
| Android Unit Tests (`:core-model:test`) | JVM | **PASS** | Includes `npvs1:`, `npvt1:`, `AppKey`, `SUBSCRIPTION_URL`, Base64, L2TP/PPTP legacy flags |
| Android Engine Test (`:core-engine:testDebugUnitTest`) | `SpeedTestEngineTest` | **PASS (3/3)** | Passed cleanly on `--rerun-tasks` (initial run had a timing flake under parallel build CPU load; direct + SOCKS5 NDT7 loopback verified) |
| Web JS Syntax & Visual Render | `web/app.js` + `IranVPN_PRISM_Web_UI.html` | **PASS** | `node --check web/app.js` OK; headless Chrome `1280×820` & `390×844` verified |
| Real Android Phone Install/Upgrade/VPN/Widget | Physical Android | **آزمایش‌نشده** | No physical phone / `/dev/kvm` in CI container |
| Real Windows 10/11 Install/TAP-DCO/VPN | Physical Windows | **آزمایش‌نشده** | No physical Windows host in CI container |
| Real macOS Launch/Gatekeeper/VPN | Physical macOS | **آزمایش‌نشده** | No physical macOS host in CI container |
| Real External VPN Servers | Live public/private VPNs | **آزمایش‌نشده** | No user-owned external test servers provided; loopback tests passed |
