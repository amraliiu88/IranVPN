# Third-Party Open Source Licenses & Provenance

All native engines and libraries bundled in OmniTunnel remain under their respective upstream open-source licenses:

| Component | Version | License | Source & Verification |
| --- | --- | --- | --- |
| `sing-box` (`libsingbox.so`) | `v1.14.11` | GPL-3.0 | Official `SagerNet/sing-box` release binaries |
| `Xray-core` (`libxray.so`) | `v26.12.22` | MPL-2.0 | Official `XTLS/Xray-core` release binaries (SHA-256 verified against `.dgst`) |
| `hev-socks5-tunnel` | `2.21.0` | MIT | Official `heiher/hev-socks5-tunnel` AAR |
| `wireguard-android` (`tunnel`) | `1.0.20260102` | Apache-2.0 | Maven Central (`com.wireguard.android:tunnel`) |
| `ics-openvpn` (`0.7.55-myst`) | `0.7.55` (OpenVPN3/OpenSSL) | GPL-2.0 | `mysteriumnetwork/openvpn_dart` auditable localmaven AAR (SHA-256 `3d19e450...4f8f37d`) |
| `OpenConnect` (`libopenconnect.so`) | `9.12` (16KB page-aligned) | LGPL-2.1 | Official OpenConnect JNI (`GeekOCTunnel` manifest SHA-256 verified; statically links libxml2/GMP/Nettle/GnuTLS/stoken/LZ4) |
| `Open-SSTP-Client` core | `1.10.x` | MIT | `kittoku/Open-SSTP-Client` (see `engine-sstp/LICENSE-Open-SSTP-Client.txt`) |
| `mwiede/jsch` | `2.28.10` | BSD-style | Maven Central (fixes CVE-2026-86231) |
| `ZXing core` | `3.5.3` | Apache-2.0 | Offline QR encoding & decoding |
| AndroidX / Jetpack Compose / CameraX | Stable | Apache-2.0 | Google Maven |

> **Copyleft Notice:** Because `sing-box` (GPL-3.0), `ics-openvpn` (GPL-2.0), and `libopenconnect.so` (LGPL-2.1) are bundled, any public distribution of OmniTunnel must comply with GPL/LGPL source-availability obligations.
