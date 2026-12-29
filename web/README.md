# Iran VPN — Web Console (PRISM-Inspired UI)

A calm, responsive, pure HTML/CSS/JS web companion for **Iran VPN** inspired by **PRISM Download Manager's "Obsidian Glass" & "Porcelain"** design language.

## Design Highlights
- **Obsidian Glass (Dark default) & Porcelain (Light)** + **Matte (No-Blur)** mode for weak GPUs.
- **6 Accent Colours:** `Emerald` (default Iran VPN identity), `Prism`, `Cyan`, `Amber`, `Rose`, and `Graphite`.
- **Minimal-first UI:** Everyday screens stay uncluttered; technical options (`DNS`, `MTU`, `Bypass LAN`, `Port`, `Transport`, `SNI`, `TLS`, `Quota`, JSON Backup/Restore) live behind **Advanced Mode**.
- **Bilingual EN / فارسی (RTL)** with full mirroring and keyboard shortcuts (`Ctrl+K` search, `Ctrl+L` theme, `Esc` close modal).
- **Responsive:** Floating glass sidebar on desktop (`> 840px`), floating bottom navigation bar on mobile/tablet (`<= 840px`).
- **Memorial splash** (`18 & 19 Dey — In Memory of Iran's Fallen` + `Created by Amirali Jebelli`, shown once per browser session, click to skip).

## Honest Scope Notice
Browsers cannot create OS-level TUN/VPN interfaces or modify system routing tables. This Web Console provides:
- Real client-side URI/file parsing (`VLESS`, `VMess`, `Trojan`, `Shadowsocks`, `Hysteria2`, `TUIC`, `WireGuard .conf`, `OpenVPN .ovpn`, `SSH`, `SOCKS5`, `HTTP`, `t.me/proxy`).
- `localStorage` CRUD management, Simple/Advanced editor, filters, sort, density toggle, and JSON backup/restore.
- Real browser HTTP timing probe to Cloudflare Edge (no synthetic speeds; clearly reports offline/CORS if blocked).

For real encrypted VPN routing, use the native **Android, Windows, Linux, or macOS** releases from [IranVPN Releases](https://github.com/amraliiu88/IranVPN/releases).

## Run Locally
Open `index.html` directly in any modern browser, or serve statically:
```bash
python3 -m http.server 8080 --directory web
```
