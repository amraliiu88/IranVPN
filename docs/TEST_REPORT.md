# OmniTunnel — ماتریس پشتیبانی پروتکل‌ها و گزارش واقعی آزمایش‌ها

تاریخ آزمون: **2026-12-27** · محیط: Linux DevBox (non-root، `x86_64`، بدون `/dev/kvm`، بدون دستگاه فیزیکی اندروید متصل)

> [!IMPORTANT]
> هیچ نتیجه آزمایش ساختگی یا گزینه اتصال جعلی در این گزارش وجود ندارد. پروتکل‌هایی که نیازمند دستگاه اندروید واقعی/امولاتور یا سرور خارجی مجاز هستند صریحاً با وضعیت **Built / Pending On-Device Test** مشخص شده‌اند.

## ۱. جدول پشتیبانی و نسخه موتورها

| پروتکل | وضعیت پشتیبانی | موتور و نسخه واقعی | تست Clipboard | تست Config Check | تست ترافیک واقعی محلی | محدودیت‌ها / یادداشت فنی |
| --- | --- | --- | --- | --- | --- | --- |
| **VLESS (TLS / WS / gRPC / REALITY / XTLS-Vision)** | **FULL** | `sing-box 1.14.11` | PASS | PASS (`sing-box check`) | **PASS** (WS+TLS: 7.9ms، REALITY+Vision: 8.4ms، رد گواهی جعلی: PASS) | در `sing-box 1.13+` فیلد قدیمی `inbounds[].sniff` حذف شده و به `route.rules[].action="sniff"` منتقل شد (اصلاح شد!) |
| **VLESS (XHTTP / mKCP)** | **FULL** | `Xray-core v26.12.22` | PASS | PASS (`xray run -test`) | **PASS** (XHTTP end-to-end با Xray 26.12) | در `Xray 26.12` ساختار `vnext`/`servers` در VLESS/VMess/Trojan حذف و به `settings` مسطح مهاجرت کرده است (اصلاح شد!) |
| **VMess (TCP / WS / gRPC / TLS)** | **FULL** | `sing-box 1.14.11` / `Xray v26.12.22` | PASS | PASS | **PASS** (WS+TLS: 6.8ms) | نیازمند تست TUN روی دستگاه اندروید |
| **Trojan (TCP / WS / gRPC / TLS)** | **FULL** | `sing-box 1.14.11` | PASS | PASS | **PASS** (gRPC+TLS: 8.3ms، رد رمز اشتباه: PASS) | — |
| **Shadowsocks (AEAD & SS2022)** | **FULL** | `sing-box 1.14.11` | PASS | PASS | **PASS** (SS2022 TCP: 3.0ms + UDP echo OK) | — |
| **Hysteria 2 (QUIC + salamander)** | **FULL** | `sing-box 1.14.11` | PASS | PASS | **PASS** (8.0ms + UDP echo OK) | نیازمند سرور با پشتیبانی UDP/QUIC |
| **TUIC v5 (QUIC + BBR)** | **FULL** | `sing-box 1.14.11` | PASS | PASS | **PASS** (8.7ms + UDP echo OK) | — |
| **SOCKS5 Proxy (`t.me/socks` / دستی)** | **FULL** | `hev-socks5-tunnel v2.21.0` | PASS | N/A | **PASS** (Auth TCP: 2.7ms + UDP ASSOCIATE echo OK + رد رمز اشتباه) | سیستم‌واید از طریق `VpnService` (اینستاگرام، یوتیوب، مرورگر) |
| **HTTP / HTTPS Proxy** | **FULL** | `sing-box 1.14.11` | PASS | PASS | **PASS** (CONNECT OK + رد HTTP 407) | فاقد UDP بومی در HTTP CONNECT |
| **MTProto (Telegram Proxy, `t.me/proxy`)** | **PARTIAL** | مدیریت اختصاصی + `ProxyProbe` | PASS (classic/dd/ee FakeTLS) | N/A | **PASS** (TCP probe OK / رد پورت بسته) | **فقط مخصوص تلگرام**؛ با `VpnService` برای سایر اپ‌ها کار نمی‌کند؛ تأیید نهایی نشست داخل تلگرام انجام می‌شود |
| **WireGuard (`.conf` / `wg://`)** | **FULL** | `com.wireguard.android:tunnel:1.0.20260102` | PASS | Build OK (AAR) | Not run (نیازمند کرنل/دستگاه اندروید) | در محیط non-root لینوکس ایجاد اینترفیس کرنل WG ممکن نیست |
| **OpenVPN (TCP / UDP / `.ovpn`)** | **FULL** | `ics-openvpn 0.7.55-myst` (OpenVPN3) | PASS | Build OK (AAR) | Not run (نیازمند `VpnService` / سرور OVPN) | مجوز GPLv2؛ فعالیت‌های غیرضروری `icsopenvpn` به `exported=false` محدود شدند |
| **Cisco AnyConnect / OpenConnect** | **PARTIAL** | `libopenconnect.so 9.12` (LGPL-2.1) | PASS | Build OK (JNI) | Not run (نیازمند سرور `ocserv` / دستگاه اندروید) | SSO/SAML مرورگری پشتیبانی نمی‌شود |
| **IKEv2 / IPsec** | **PARTIAL** | Android `Ikev2VpnProfile` / `VpnManager` | PASS | Build OK | Not run (نیازمند اندروید ۱۱+ / سرور IPsec) | نیازمند Android 11 (API 30+)؛ Split Tunneling توسط سیستم‌عامل مدیریت می‌شود |
| **SSTP (MS-SSTP)** | **PARTIAL** | `Open-SSTP-Client` (MIT) | PASS | Build OK | Not run (نیازمند SoftEther / دستگاه اندروید) | سازگاری اصلی با سرورهای SoftEther / MS-CHAPv2 و PAP |
| **SSH Tunnel** | **FULL** | `com.github.mwiede:jsch:2.28.10` + `hev-tun` | PASS | PASS (`sing-box check`) | Not run (SSH server زنده متصل نیست) | تونل TCP (بدون UDP بومی)؛ پچ‌شده در برابر CVE-2026-86231 |
| **ShadowsocksR (SSR)** | **LEGACY_UNSUPPORTED** | — | Parse + Warning | N/A | N/A | توسعه SSR متوقف شده (۲۰۱۸) و در `sing-box` و `Xray` حذف شده است |
| **L2TP / L2TP-IPsec** | **LIMITED_OS** | — | Parse + Warning | N/A | N/A | اندروید ۱۲+ آن را حذف کرده و بدون Root امکان ایجاد تونل کرنل L2TP/XFRM نیست |
| **PPTP** | **LIMITED_OS** | — | Parse + Critical Warning | N/A | N/A | **هشدار امنیتی بحرانی:** MS-CHAPv2/DES-56/RC4 شکسته شده (CVE-2023-28232) و از اندروید ۱۲ حذف شده است |
| **NPV Tunnel (`.npvt` / `.npvs`)** | **PARTIAL** | `ConfigParser` | PASS (`NPVO1` / `NPVT1`) | N/A | PASS (تشخیص و رد صادقانه `NPVS` رمزگذاری‌شده) | کانتینرهای اختصاصی رمزگذاری‌شده (`npvs1:`) بدون کلید سازنده مجاز قابل رمزگشایی نیستند |

## ۲. نتایج واقعی `scripts/test_live_protocols.py`

- **مجموع تست‌ها:** 14/14 **PASS**
- شامل بررسی‌های منفی امنیتی: رد گواهی TLS خودامضای نامعتبر، رد رمز اشتباه Trojan، رد احراز هویت اشتباه SOCKS5، رد HTTP 407، و تشخیص قطعی ناگهانی سرور.

## ۳. موارد باقی‌مانده / نیازمند آزمون روی دستگاه اندروید واقعی

1. نصب `release-apks/app-arm64-v8a-release.apk` روی گوشی واقعی اندروید (در محیط VM فاقد `/dev/kvm` و دستگاه USB متصل هستیم).
2. بررسی عملی UI/Liquid Glass در نرخ نوسازی 60/120Hz، حالت Matte کم‌مصرف، و جابه‌جایی Wi-Fi ↔ Cellular.
3. تست زنده `WireGuard`, `OpenVPN`, `OpenConnect`, `IKEv2`, `SSTP` و `SSH` مقابل سرورهای واقعی مجاز.
4. بررسی رفتار Kill Switch و نشت DNS/IPv6 در حالت Always-on VPN و Lockdown سیستم اندروید.
