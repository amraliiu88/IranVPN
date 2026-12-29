using System.Runtime.InteropServices;

namespace IranVPN.Core.Domain;

public sealed record FamilyDescriptor(
    string Key,
    string ShortCode,
    string NameEn,
    string NameFa,
    string ColorHex,
    string[] Protocols,
    string[] ImportMethods,
    bool IsLegacyWarning = false,
    string NoteEn = "",
    string NoteFa = "");

public static class ProtocolCatalog
{
    /// <summary>
    /// Exact 16-family order required by Iran VPN specification.
    /// </summary>
    public static readonly FamilyDescriptor[] Families =
    [
        new("V2RAY", "V2", "V2Ray / Xray", "V2Ray / Xray", "#3B82F6",
            [ProtocolId.VLESS, ProtocolId.VMESS],
            ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"],
            NoteEn: "Supports REALITY, XTLS Vision, WS, gRPC, HTTPUpgrade, XHTTP (via Xray-core v26.12.22 or sing-box 1.14.11).",
            NoteFa: "پشتیبانی از REALITY، XTLS Vision، WS، gRPC، HTTPUpgrade و XHTTP با sing-box 1.14.11 یا Xray-core v26.12.22."),
        new("WIREGUARD", "WG", "WireGuard", "WireGuard", "#88171A",
            [ProtocolId.WIREGUARD],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            NoteEn: "Runs via sing-box 1.14.11 userspace WireGuard endpoint (+ Wintun 0.14.1 in TUN mode on Windows).",
            NoteFa: "اجرا با موتور رسمی sing-box 1.14.11 (+ درایور امضاشده Wintun 0.14.1 در حالت TUN ویندوز)."),
        new("OPENVPN", "OV", "OpenVPN", "OpenVPN", "#EA7E20",
            [ProtocolId.OPENVPN],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            NoteEn: "Default engine uses sing-box 1.14.11 built-in OpenVPN client (TCP/UDP, zero TAP/DCO driver error). Optional native OpenVPN 2.7.10 also bundled on Windows.",
            NoteFa: "موتور پیش‌فرض از کلاینت داخلی sing-box 1.14.11 استفاده می‌کند (بدون نیاز به درایور TAP/DCO و بدون خطای ۱۶۰۳). موتور بومی OpenVPN 2.7.10 نیز به‌عنوان گزینه کمکی موجود است."),
        new("SSTP", "SS", "SSTP", "SSTP", "#0284C7",
            [ProtocolId.SSTP],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            NoteEn: "Uses Windows RAS natively or Linux NetworkManager (network-manager-sstp). macOS has no built-in SSTP client.",
            NoteFa: "در ویندوز از RAS بومی و در لینوکس از NetworkManager (افزونه sstp) استفاده می‌کند. macOS کلاینت بومی SSTP ندارد."),
        new("L2TP", "L2", "L2TP / IPsec", "L2TP / IPsec", "#6366F1",
            [ProtocolId.L2TP_IPSEC, ProtocolId.L2TP],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            IsLegacyWarning: true,
            NoteEn: "Plain L2TP has no encryption. Prefer L2TP/IPsec with a strong PSK, WireGuard, or OpenVPN.",
            NoteFa: "حالت L2TP ساده رمزنگاری ندارد. از L2TP/IPsec با PSK قوی، WireGuard یا OpenVPN استفاده کنید."),
        new("IKEV2", "IK", "IKEv2 / IPsec", "IKEv2 / IPsec", "#0F766E",
            [ProtocolId.IKEV2],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            NoteEn: "Uses Windows RAS natively, Linux strongSwan plugin (nmcli), or macOS scutil / .mobileconfig profile.",
            NoteFa: "در ویندوز با RAS بومی، در لینوکس با strongSwan و در macOS با scutil / پروفایل mobileconfig."),
        new("CISCO", "OC", "Cisco / OpenConnect", "Cisco / OpenConnect", "#049FD9",
            [ProtocolId.OPENCONNECT],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            NoteEn: "Default engine uses sing-box 1.14.11 built-in OpenConnect (AnyConnect, GlobalProtect, Fortinet, F5, Pulse, NC) with zero external DLL/script failures.",
            NoteFa: "موتور پیش‌فرض از کلاینت داخلی sing-box 1.14.11 استفاده می‌کند (پشتیبانی از AnyConnect، GlobalProtect، Fortinet، F5، Pulse و NC بدون خطای وابستگی)."),
        new("PPTP", "PP", "PPTP (Legacy)", "PPTP (منسوخ و ناامن)", "#DC2626",
            [ProtocolId.PPTP],
            ["CLIPBOARD", "QR", "FILE", "MANUAL"],
            IsLegacyWarning: true,
            NoteEn: "SECURITY WARNING: PPTP encryption (MS-CHAPv2/MPPE) is cryptographically broken. Apple removed PPTP from macOS 10.12+.",
            NoteFa: "هشدار امنیتی: رمزنگاری PPTP شکسته شده و ناامن است. اپل پشتیبانی آن را از macOS 10.12+ حذف کرده است."),
        new("TROJAN", "TR", "Trojan", "Trojan", "#7C3AED",
            [ProtocolId.TROJAN],
            ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"]),
        new("SHADOWSOCKS", "SS", "Shadowsocks / SSR", "Shadowsocks / SSR", "#0EA5E9",
            [ProtocolId.SHADOWSOCKS, ProtocolId.SSR],
            ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"],
            IsLegacyWarning: true,
            NoteEn: "Shadowsocks (AEAD & 2022) is fully supported. ShadowsocksR (SSR) was abandoned upstream in 2017 and is NOT supported by sing-box or Xray-core.",
            NoteFa: "Shadowsocks (AEAD و 2022) کاملاً پشتیبانی می‌شود. ShadowsocksR (SSR) از سال ۲۰۱۷ متروکه شده و پشتیبانی نمی‌شود."),
        new("HYSTERIA", "HY", "Hysteria / Hysteria 2", "Hysteria / Hysteria 2", "#F59E0B",
            [ProtocolId.HYSTERIA2, ProtocolId.HYSTERIA],
            ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"],
            NoteEn: "Supports both Hysteria 2 (hy2://) and legacy Hysteria 1 (hysteria://) natively via sing-box 1.14.11 QUIC engine.",
            NoteFa: "پشتیبانی هم‌زمان از Hysteria 2 و Hysteria 1 با موتور QUIC در sing-box 1.14.11."),
        new("TUIC", "TU", "TUIC v5", "TUIC v5", "#14B8A6",
            [ProtocolId.TUIC],
            ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"]),
        new("SSH", "SH", "SSH Tunnel", "تونل SSH", "#64748B",
            [ProtocolId.SSH],
            ["CLIPBOARD", "QR", "MANUAL"]),
        new("PROXY", "PX", "SOCKS4 / SOCKS5 / HTTP", "SOCKS4 / SOCKS5 / HTTP", "#10B981",
            [ProtocolId.SOCKS5, ProtocolId.SOCKS4, ProtocolId.HTTP_PROXY],
            ["CLIPBOARD", "QR", "MANUAL"],
            NoteEn: "Supports SOCKS4, SOCKS4a, SOCKS5 (TCP+UDP), HTTP, and HTTPS TLS Proxy.",
            NoteFa: "پشتیبانی از SOCKS4، SOCKS4a، SOCKS5 (TCP+UDP)، HTTP و HTTPS Proxy."),
        new("MTPROTO", "MT", "Telegram MTProto", "پروکسی تلگرام MTProto", "#2AABEE",
            [ProtocolId.MTPROTO],
            ["CLIPBOARD", "QR", "MANUAL"],
            NoteEn: "Dedicated Telegram proxy ONLY (launches tg://proxy in Telegram). NOT a system-wide VPN tunnel.",
            NoteFa: "فقط مخصوص تلگرام است (بازکردن در تلگرام با tg://proxy) و VPN سراسری سیستم نیست."),
        new("NPV", "NP", "NPV Tunnel", "NPV Tunnel", "#4F46E5",
            [ProtocolId.VLESS, ProtocolId.VMESS, ProtocolId.TROJAN],
            ["CLIPBOARD", "FILE"],
            NoteEn: "Imports open/unencrypted NPVO1/NPVT1 JSON configs only. Encrypted proprietary npvs1: containers are rejected honestly.",
            NoteFa: "فقط فرمت‌های باز NPVO1/NPVT1 را می‌پذیرد؛ فایل‌های رمزنگاری‌شده npvs1: بدون مشخصات عمومی قابل پشتیبانی نیستند."),
    ];

    public static FamilyDescriptor ForProtocol(string proto) =>
        Families.FirstOrDefault(f => f.Protocols.Contains(proto, StringComparer.OrdinalIgnoreCase))
        ?? Families[0];

    public static string[] AvailableEnginesFor(string proto)
    {
        return proto switch
        {
            ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN or ProtocolId.SHADOWSOCKS
                => [EngineKind.Auto, EngineKind.SingBox, EngineKind.Xray],
            ProtocolId.OPENVPN
                => [EngineKind.Auto, EngineKind.SingBox, EngineKind.OpenVpnNative],
            ProtocolId.OPENCONNECT
                => [EngineKind.Auto, EngineKind.SingBox, EngineKind.OpenConnectNative],
            ProtocolId.WIREGUARD or ProtocolId.HYSTERIA or ProtocolId.HYSTERIA2
                or ProtocolId.TUIC or ProtocolId.SSH or ProtocolId.SOCKS4
                or ProtocolId.SOCKS5 or ProtocolId.HTTP_PROXY
                => [EngineKind.SingBox],
            ProtocolId.L2TP_IPSEC or ProtocolId.L2TP or ProtocolId.SSTP
                or ProtocolId.IKEV2 or ProtocolId.PPTP
                => [EngineKind.OsNative],
            ProtocolId.MTPROTO
                => [EngineKind.TelegramProxy],
            ProtocolId.SSR
                => [EngineKind.UnsupportedLegacy],
            _ => [EngineKind.Auto]
        };
    }

    public static string ResolveEffectiveEngine(VpnProfile profile)
    {
        var allowed = AvailableEnginesFor(profile.Protocol);
        if (profile.PreferredEngine != EngineKind.Auto && allowed.Contains(profile.PreferredEngine))
            return profile.PreferredEngine;

        return profile.Protocol switch
        {
            ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN or ProtocolId.SHADOWSOCKS =>
                // Prefer Xray automatically for XHTTP/SplitHTTP, else sing-box 1.14.11
                profile.Transport.Equals("xhttp", StringComparison.OrdinalIgnoreCase)
                || profile.Transport.Equals("splithttp", StringComparison.OrdinalIgnoreCase)
                    ? EngineKind.Xray
                    : EngineKind.SingBox,
            ProtocolId.OPENVPN => EngineKind.SingBox, // Zero TAP/DCO 1603 failures by default!
            ProtocolId.OPENCONNECT => EngineKind.SingBox, // Zero external DLL/script failures by default!
            ProtocolId.WIREGUARD or ProtocolId.HYSTERIA or ProtocolId.HYSTERIA2
                or ProtocolId.TUIC or ProtocolId.SSH or ProtocolId.SOCKS4
                or ProtocolId.SOCKS5 or ProtocolId.HTTP_PROXY => EngineKind.SingBox,
            ProtocolId.L2TP_IPSEC or ProtocolId.L2TP or ProtocolId.SSTP
                or ProtocolId.IKEV2 or ProtocolId.PPTP => EngineKind.OsNative,
            ProtocolId.MTPROTO => EngineKind.TelegramProxy,
            ProtocolId.SSR => EngineKind.UnsupportedLegacy,
            _ => EngineKind.SingBox
        };
    }

    public static string PlatformLimitationNote(string proto)
    {
        if (proto == ProtocolId.SSR)
            return "ShadowsocksR (SSR) is abandoned upstream (2017) with unpatched CVEs and is unsupported by sing-box/Xray.";
        if (proto == ProtocolId.MTPROTO)
            return "Telegram MTProto is a Telegram-only proxy, NOT a system-wide VPN.";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            if (proto == ProtocolId.PPTP) return "Apple removed PPTP from macOS 10.12+.";
            if (proto == ProtocolId.SSTP) return "macOS has no built-in SSTP client.";
        }
        return "";
    }

    public static bool SupportsUdp(string proto) => proto is
        ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN or ProtocolId.SHADOWSOCKS
        or ProtocolId.HYSTERIA or ProtocolId.HYSTERIA2 or ProtocolId.TUIC
        or ProtocolId.WIREGUARD or ProtocolId.SOCKS5 or ProtocolId.OPENVPN or ProtocolId.OPENCONNECT;
}

public static class ProtocolSpecs
{
    public static int DefaultPort(string proto) => proto switch
    {
        ProtocolId.WIREGUARD => 51820,
        ProtocolId.OPENVPN => 1194,
        ProtocolId.L2TP_IPSEC or ProtocolId.L2TP => 1701,
        ProtocolId.IKEV2 => 500,
        ProtocolId.PPTP => 1723,
        ProtocolId.SSH => 22,
        ProtocolId.SOCKS4 or ProtocolId.SOCKS5 => 1080,
        ProtocolId.HTTP_PROXY => 8080,
        ProtocolId.SHADOWSOCKS or ProtocolId.SSR => 8388,
        _ => 443
    };

    public static string DefaultTransport(string proto) => proto switch
    {
        ProtocolId.WIREGUARD or ProtocolId.OPENVPN or ProtocolId.HYSTERIA
            or ProtocolId.HYSTERIA2 or ProtocolId.TUIC
            or ProtocolId.L2TP_IPSEC or ProtocolId.L2TP or ProtocolId.IKEV2 => "udp",
        _ => "tcp"
    };

    public static bool DefaultTls(string proto) => proto is
        ProtocolId.VLESS or ProtocolId.VMESS or ProtocolId.TROJAN
        or ProtocolId.HYSTERIA or ProtocolId.HYSTERIA2 or ProtocolId.TUIC
        or ProtocolId.SSTP or ProtocolId.OPENCONNECT;

    public static string DefaultMethod(string proto) => proto switch
    {
        ProtocolId.SHADOWSOCKS or ProtocolId.SSR => "aes-256-gcm",
        ProtocolId.VMESS => "auto",
        _ => ""
    };

    public static VpnProfile CreateManualDraft(string proto, string displayName) => new()
    {
        Protocol = proto,
        Name = displayName,
        Port = DefaultPort(proto),
        Transport = DefaultTransport(proto),
        Tls = DefaultTls(proto),
        Method = DefaultMethod(proto),
        Address = proto == ProtocolId.WIREGUARD ? "10.0.0.2/32" : "",
        Alpn = proto == ProtocolId.TUIC ? "h3" : "",
        CongestionCtrl = proto == ProtocolId.TUIC ? "bbr" : "",
        UdpRelayMode = proto == ProtocolId.TUIC ? "native" : "",
        SourceFormat = "manual",
        NeedsCredentials = proto is ProtocolId.OPENVPN or ProtocolId.SSTP or ProtocolId.L2TP_IPSEC
            or ProtocolId.L2TP or ProtocolId.IKEV2 or ProtocolId.OPENCONNECT or ProtocolId.PPTP
    };

    public static bool UsesUsernamePassword(string proto) => proto is
        ProtocolId.OPENVPN or ProtocolId.SSTP or ProtocolId.L2TP_IPSEC or ProtocolId.L2TP
        or ProtocolId.IKEV2 or ProtocolId.OPENCONNECT or ProtocolId.PPTP
        or ProtocolId.SSH or ProtocolId.SOCKS4 or ProtocolId.SOCKS5 or ProtocolId.HTTP_PROXY;

    public static bool RequiresUsernamePassword(string proto, VpnProfile? p = null) => proto switch
    {
        ProtocolId.SSTP or ProtocolId.L2TP_IPSEC or ProtocolId.L2TP
            or ProtocolId.PPTP or ProtocolId.IKEV2 => true,
        ProtocolId.OPENCONNECT => string.IsNullOrWhiteSpace(p?.Cookie),
        ProtocolId.OPENVPN => p?.NeedsCredentials == true || string.IsNullOrWhiteSpace(p?.RawConfig),
        _ => false
    };

    public static List<string> GetMissingRequiredFields(VpnProfile p)
    {
        var missing = new List<string>();
        var pr = p.Protocol;
        var isOvpnRaw = pr == ProtocolId.OPENVPN && !string.IsNullOrWhiteSpace(p.RawConfig);

        if (string.IsNullOrWhiteSpace(p.Server) && !isOvpnRaw)
            missing.Add("server");

        switch (pr)
        {
            case ProtocolId.VLESS or ProtocolId.VMESS:
                if (string.IsNullOrWhiteSpace(p.Uuid)) missing.Add("uuid");
                break;
            case ProtocolId.TUIC:
                if (string.IsNullOrWhiteSpace(p.Uuid)) missing.Add("uuid");
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case ProtocolId.TROJAN or ProtocolId.HYSTERIA2:
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case ProtocolId.HYSTERIA:
                if (string.IsNullOrWhiteSpace(p.AuthStr) && string.IsNullOrWhiteSpace(p.Password))
                    missing.Add("authStr");
                break;
            case ProtocolId.SHADOWSOCKS or ProtocolId.SSR:
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                if (string.IsNullOrWhiteSpace(p.Method)) missing.Add("method");
                break;
            case ProtocolId.WIREGUARD:
                if (string.IsNullOrWhiteSpace(p.PrivateKey)) missing.Add("privateKey");
                if (string.IsNullOrWhiteSpace(p.PublicKey)) missing.Add("publicKey");
                break;
            case ProtocolId.MTPROTO:
                if (string.IsNullOrWhiteSpace(p.Secret)) missing.Add("secret");
                break;
            case ProtocolId.SSH:
                if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                if (string.IsNullOrWhiteSpace(p.Password) && string.IsNullOrWhiteSpace(p.PrivateKey))
                    missing.Add("passwordOrKey");
                break;
            case ProtocolId.L2TP_IPSEC:
                if (string.IsNullOrWhiteSpace(p.PresharedKey)) missing.Add("presharedKey");
                if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case ProtocolId.L2TP or ProtocolId.SSTP or ProtocolId.PPTP or ProtocolId.IKEV2:
                if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case ProtocolId.OPENCONNECT:
                if (string.IsNullOrWhiteSpace(p.Cookie))
                {
                    if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                    if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                }
                break;
            case ProtocolId.OPENVPN:
                if (RequiresUsernamePassword(pr, p))
                {
                    if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                    if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                }
                break;
        }
        return missing;
    }

    public static string FieldLabel(string key, bool isRtl) => key switch
    {
        "server" => isRtl ? "آدرس سرور" : "Server Address",
        "username" => isRtl ? "نام کاربری" : "Username",
        "password" => isRtl ? "رمز عبور" : "Password",
        "passwordOrKey" => isRtl ? "رمز عبور یا کلید خصوصی SSH" : "Password or SSH Private Key",
        "presharedKey" => isRtl ? "کلید اشتراکی IPsec (PSK)" : "IPsec Pre-shared Key (PSK)",
        "uuid" => "UUID",
        "method" => isRtl ? "روش رمزنگاری" : "Cipher / Method",
        "privateKey" => isRtl ? "کلید خصوصی" : "Private Key",
        "publicKey" => isRtl ? "کلید عمومی سرور" : "Peer Public Key",
        "secret" => isRtl ? "کلید سکرت تلگرام" : "MTProto Secret",
        "authStr" => isRtl ? "رشته احراز هویت (Auth)" : "Hysteria Auth String",
        _ => key
    };

    public static string DefaultsSummary(VpnProfile p, bool isRtl)
    {
        var port = p.Port > 0 ? p.Port : DefaultPort(p.Protocol);
        var tr = string.IsNullOrWhiteSpace(p.Transport) ? DefaultTransport(p.Protocol) : p.Transport;
        var mtu = p.Mtu is >= 1280 and <= 9000 ? p.Mtu : 1420;
        var eng = ProtocolCatalog.ResolveEffectiveEngine(p);
        return isRtl
            ? $"مقادیر پیش‌فرض: پورت {port} · انتقال {tr.ToUpperInvariant()} · MTU {mtu} · موتور: {eng} (قابل تغییر در Advanced Mode)"
            : $"Defaults: Port {port} · {tr.ToUpperInvariant()} · MTU {mtu} · Engine: {eng} (editable in Advanced Mode)";
    }
}
