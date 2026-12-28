# Bundled Third-Party VPN Engines & Integrity Manifest (Desktop v1.0.3)

All desktop engines in **Iran VPN v1.0.3** are sourced exclusively from official upstream open-source releases. No cracked, modified, or untrusted binaries are used.

| Engine | Version | License | Official Upstream | Bundled Architectures (Windows) | Upstream File SHA-256 |
| --- | --- | --- | --- | --- | --- |
| **sing-box** | `1.14.11` | `GPL-3.0-or-later` | https://github.com/SagerNet/sing-box | `x64` (`sing-box-windows-amd64.exe`), `x86` (`386`), `ARM64` | `x64`: `221a7ecb4e3caa723f77976ed4e085d625f54d776d1425492aeef4a90cb814d6`<br>`x86`: `6064816b11055a38cb65042e19ad7e64c64272eff01bc9d4b415f810f3e538a2`<br>`arm64`: `12dac4b1eab31b4220b278d6bee306fa2103ef5d25bb5059cf7f9e5af197d957` |
| **Xray-core** | `v26.12.22` | `MPL-2.0` | https://github.com/XTLS/Xray-core | `x64`, `x86`, `ARM64` (verified against upstream `.dgst`) | `x64`: `911102b2e68f91e38c44a54081657c25c586a1f4119a809b68e24c2e382a369d`<br>`x86`: `032816b84bd5405bbab7035c40ad21f2e8668b83faf0d1a7adc35e5482c22adc`<br>`arm64`: `7617ed02a0cbe8c1257d042b3adc0ce480df148fbd60dce72259341e606811db` |
| **OpenVPN Community** (+ OpenSSL 3.6.5, `legacy.dll`, `tapctl.exe`, `ovpn-dco 2.8.15.0`) | `2.7.10-I001` | `GPL-2.0` | https://openvpn.net/community/ | `x64`, `x86`, `ARM64` (`core\openvpn\bin\openvpn.exe` + OpenSSL DLLs + `legacy.dll` + `ovpn-dco`) | `x64`: `77b20c83628280422ca04d8979ff61e5871592283231b258eec63afd1e8f3bc3`<br>`x86`: `9cd953ebae5358b5c5f2b19bf5aaedfd369a96da0861e5b472310e0ca43e9b2f`<br>`arm64`: `07c8aa83d9c0d682b23ec4e5b3e3aa1ca71759b17eef54ea786b21ba95131926` |
| **TAP-Windows6** (`OemVista.inf`, `tap0901.cat`, `tap0901.sys`, `devcon.exe`) | `9.27.0` | `GPL-2.0` | https://github.com/OpenVPN/tap-windows6 | `x64` (`amd64`), `x86` (`i386`), `ARM64` (`arm64`) — installed directly via `pnputil.exe` + `tapctl.exe`/`devcon.exe` (no `msiexec 1603`!) | `dist.win10.zip`: `36e2609b7ceefedcb978ce5c48caf9e0e5af83423717c4e2e3c1d7ebca8f62a5` |
| **OpenConnect** (+ GnuTLS, `wintun.dll`, `vpnc-script-win.js`) | `v9.12` (`1.6.2-win64`) / `1.5.3-win32` | `LGPL-2.1` | https://www.infradead.org/openconnect/ | `x64` (`1.6.2-win64`), `x86` (`1.5.3-win32`), `ARM64` (uses `win64` build via Windows 11 ARM64 emulation — no native ARM64 release published upstream) | `win64`: `de08d8968e40e219932d01025521f879178ec99246802db488c0fdac9fcef11a`<br>`win32`: `b1d4bd76b41f32d08287bf043b3dc8c798a145c02319217d45a74b0d9545a23d` |

## Native OS Engines (No External Binaries Required)
- **Windows 10/11:** `L2TP/IPsec`, `L2TP`, `SSTP`, `IKEv2/IPsec`, and `PPTP` via built-in `Add-VpnConnection` / `rasdial` (`RasMan` service).
- **Linux:** `NetworkManager` (`nmcli`) with matching plugin (`network-manager-l2tp`, `network-manager-sstp`, `network-manager-strongswan`, `network-manager-pptp`).
- **macOS:** `scutil --nc` for configured `L2TP`/`IKEv2` services. Apple removed `PPTP` in macOS 10.12+ and does not include `SSTP`.

## Known Legacy / Platform Limits
- **ShadowsocksR (`SSR`):** Abandoned upstream since 2017; unsupported by modern VPN engines (`sing-box` / `Xray-core`). Honestly flagged instead of faked.
- **Telegram `MTProto`:** Dedicated Telegram proxy (`tg://proxy`), NOT a system-wide VPN tunnel.
- **OpenVPN/OpenConnect on macOS:** Native darwin binaries are not cross-compiled on Linux; install once via `brew install openvpn openconnect`.
- **NPV Tunnel:** Only open/unencrypted `NPVO1`/`NPVT1` formats are imported; encrypted `npvs1:` containers are rejected honestly.
