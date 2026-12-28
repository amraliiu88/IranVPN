package org.omnitunnel.core.model

import kotlinx.serialization.Serializable

/**
 * Import methods shown in exact order after selecting a protocol family.
 * Incompatible methods are never shown for a given family.
 */
@Serializable
enum class ImportMethod(val labelFa: String, val labelEn: String) {
    CLIPBOARD("کلیپ‌بورد (تشخیص خودکار)", "Clipboard (Auto-detect)"),
    QR_CODE("اسکن کد QR", "Scan QR Code"),
    FILE("وارد کردن فایل", "Import File"),
    SUBSCRIPTION("لینک اشتراک (Subscription)", "Subscription URL"),
    MANUAL("افزودن دستی (Advanced Mode)", "Manual Entry (Advanced Mode)")
}

/**
 * Protocol families in the exact requested picker order:
 * 1) V2Ray/Xray, 2) WireGuard, 3) OpenVPN, 4) SSTP, 5) L2TP, 6) IKEv2, 7) Cisco,
 * 8) PPTP, 9) Trojan, 10) Shadowsocks, 11) Hysteria, 12) TUIC, 13) SSH,
 * 14) SOCKS/HTTP, 15) MTProto, 16) NPV Tunnel.
 */
enum class ProtocolFamily(
    val displayNameFa: String,
    val displayNameEn: String,
    val protocols: List<ProtocolType>,
    val importMethods: List<ImportMethod>,
    val fileHintEn: String = "",
    val fileHintFa: String = "",
    val noteFa: String = "",
    val noteEn: String = "",
    val isLegacyWarning: Boolean = false
) {
    V2RAY_XRAY(
        displayNameFa = "V2Ray / Xray",
        displayNameEn = "V2Ray / Xray",
        protocols = listOf(ProtocolType.VLESS, ProtocolType.VMESS),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.SUBSCRIPTION,
            ImportMethod.MANUAL
        ),
        fileHintEn = "JSON, TXT, URI list (VMess / VLESS / REALITY / XTLS)",
        fileHintFa = "فایل JSON، TXT یا لیست لینک (VMess / VLESS / REALITY / XTLS)"
    ),
    WIREGUARD(
        displayNameFa = "WireGuard",
        displayNameEn = "WireGuard",
        protocols = listOf(ProtocolType.WIREGUARD),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = ".conf file or Iran VPN JSON",
        fileHintFa = "فایل .conf یا JSON"
    ),
    OPENVPN(
        displayNameFa = "OpenVPN",
        displayNameEn = "OpenVPN",
        protocols = listOf(ProtocolType.OPENVPN),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = ".ovpn profile, inline CA/cert/key, or JSON",
        fileHintFa = "فایل .ovpn، گواهی‌های inline یا JSON"
    ),
    SSTP(
        displayNameFa = "SSTP",
        displayNameEn = "SSTP (MS-SSTP)",
        protocols = listOf(ProtocolType.SSTP),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = "Standard SSTP profile / JSON",
        fileHintFa = "پروفایل استاندارد SSTP / JSON"
    ),
    L2TP(
        displayNameFa = "L2TP",
        displayNameEn = "L2TP / L2TP-IPsec",
        protocols = listOf(ProtocolType.L2TP_IPSEC, ProtocolType.L2TP),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = "JSON profile (awareness only on Android 12+)",
        fileHintFa = "فایل JSON (در اندروید ۱۲ به بعد حذف شده است)",
        noteFa = "اندروید ۱۲ به بعد L2TP/IPsec را حذف کرده است؛ برای ذخیره و آگاهی پشتیبانی می‌شود.",
        noteEn = "Android 12+ removed L2TP/IPsec; saved for awareness only without root.",
        isLegacyWarning = true
    ),
    IKEV2(
        displayNameFa = "IKEv2",
        displayNameEn = "IKEv2 / IPsec",
        protocols = listOf(ProtocolType.IKEV2_IPSEC),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = "Standard IKEv2 JSON / profile (API 30+)",
        fileHintFa = "پروفایل استاندارد IKEv2 / JSON (اندروید ۱۱ به بعد)"
    ),
    CISCO(
        displayNameFa = "Cisco VPN",
        displayNameEn = "Cisco (AnyConnect / OpenConnect)",
        protocols = listOf(ProtocolType.OPENCONNECT),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = "OpenConnect profile / JSON (64-bit devices)",
        fileHintFa = "پروفایل OpenConnect / JSON (دستگاه‌های ۶۴ بیتی)"
    ),
    PPTP(
        displayNameFa = "PPTP (ناامن)",
        displayNameEn = "PPTP (Insecure)",
        protocols = listOf(ProtocolType.PPTP),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.MANUAL
        ),
        fileHintEn = "JSON profile (security warning only)",
        fileHintFa = "فایل JSON (فقط هشدار امنیتی)",
        noteFa = "هشدار جدی: PPTP کاملاً ناامن و منسوخ است و در اندروید ۱۲+ حذف شده است.",
        noteEn = "CRITICAL: PPTP is broken/insecure and removed in Android 12+.",
        isLegacyWarning = true
    ),
    TROJAN(
        displayNameFa = "Trojan",
        displayNameEn = "Trojan",
        protocols = listOf(ProtocolType.TROJAN),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.SUBSCRIPTION,
            ImportMethod.MANUAL
        ),
        fileHintEn = "URI list, TXT, or JSON",
        fileHintFa = "لیست لینک، TXT یا JSON"
    ),
    SHADOWSOCKS(
        displayNameFa = "Shadowsocks",
        displayNameEn = "Shadowsocks / SSR",
        protocols = listOf(ProtocolType.SHADOWSOCKS, ProtocolType.SHADOWSOCKSR),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.SUBSCRIPTION,
            ImportMethod.MANUAL
        ),
        fileHintEn = "SIP002/2022 JSON, TXT, or URI list (SSR legacy only)",
        fileHintFa = "فایل JSON، TXT یا لیست لینک (SSR قدیمی و فقط نمایشی)"
    ),
    HYSTERIA(
        displayNameFa = "Hysteria",
        displayNameEn = "Hysteria 2",
        protocols = listOf(ProtocolType.HYSTERIA2),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.SUBSCRIPTION,
            ImportMethod.MANUAL
        ),
        fileHintEn = "hy2:// URI, JSON, or TXT",
        fileHintFa = "لینک hy2://، JSON یا TXT"
    ),
    TUIC(
        displayNameFa = "TUIC",
        displayNameEn = "TUIC v5",
        protocols = listOf(ProtocolType.TUIC),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.FILE,
            ImportMethod.SUBSCRIPTION,
            ImportMethod.MANUAL
        ),
        fileHintEn = "tuic:// URI, JSON, or TXT",
        fileHintFa = "لینک tuic://، JSON یا TXT"
    ),
    SSH(
        displayNameFa = "SSH",
        displayNameEn = "SSH Tunnel",
        protocols = listOf(ProtocolType.SSH),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.MANUAL
        ),
        noteFa = "SSH فقط TCP را تونل می‌کند؛ بسته‌های UDP/STUN برای جلوگیری از نشت WebRTC مسدود می‌شوند.",
        noteEn = "SSH tunnels TCP only; UDP/STUN packets are blocked to prevent WebRTC leaks."
    ),
    SOCKS_HTTP(
        displayNameFa = "SOCKS / HTTP",
        displayNameEn = "SOCKS5 / HTTP Proxy",
        protocols = listOf(ProtocolType.SOCKS5, ProtocolType.HTTP_PROXY),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.MANUAL
        ),
        noteFa = "پراکسی‌های SOCKS5 از طریق Android VpnService تمام برنامه‌ها را عبور می‌دهند.",
        noteEn = "SOCKS5 routes all apps system-wide via Android VpnService."
    ),
    MTPROTO(
        displayNameFa = "MTProto",
        displayNameEn = "MTProto (Telegram)",
        protocols = listOf(ProtocolType.MTPROTO),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.QR_CODE,
            ImportMethod.MANUAL
        ),
        noteFa = "مخصوص تلگرام است و سایر برنامه‌ها را تونل نمی‌کند.",
        noteEn = "Dedicated to Telegram only; does not tunnel other apps."
    ),
    NPV_TUNNEL(
        displayNameFa = "NPV Tunnel",
        displayNameEn = "NPV Tunnel (Compatible)",
        protocols = listOf(ProtocolType.VLESS, ProtocolType.VMESS, ProtocolType.TROJAN, ProtocolType.SSH),
        importMethods = listOf(
            ImportMethod.CLIPBOARD,
            ImportMethod.FILE
        ),
        fileHintEn = "Unencrypted NPVO1/NPVT1 JSON/TXT only (encrypted npvs1: containers rejected honestly)",
        fileHintFa = "فقط فایل‌های غیررمزگذاری‌شده NPVO1/NPVT1 (فایل‌های رمزگذاری‌شده npvs1: قابل استخراج نیستند)",
        noteFa = "فقط کانفیگ‌های استاندارد و غیررمزگذاری‌شده NPV Tunnel پشتیبانی می‌شوند.",
        noteEn = "Only open/unencrypted NPV Tunnel formats (NPVO1/NPVT1) are supported; encrypted npvs1: files are rejected."
    );

    companion object {
        fun forProtocol(protocol: ProtocolType): ProtocolFamily = when (protocol) {
            ProtocolType.VLESS, ProtocolType.VMESS -> V2RAY_XRAY
            ProtocolType.WIREGUARD -> WIREGUARD
            ProtocolType.OPENVPN -> OPENVPN
            ProtocolType.SSTP -> SSTP
            ProtocolType.L2TP, ProtocolType.L2TP_IPSEC -> L2TP
            ProtocolType.IKEV2_IPSEC -> IKEV2
            ProtocolType.OPENCONNECT -> CISCO
            ProtocolType.PPTP -> PPTP
            ProtocolType.TROJAN -> TROJAN
            ProtocolType.SHADOWSOCKS, ProtocolType.SHADOWSOCKSR -> SHADOWSOCKS
            ProtocolType.HYSTERIA2 -> HYSTERIA
            ProtocolType.TUIC -> TUIC
            ProtocolType.SSH -> SSH
            ProtocolType.SOCKS5, ProtocolType.HTTP_PROXY -> SOCKS_HTTP
            ProtocolType.MTPROTO -> MTPROTO
        }
    }
}
