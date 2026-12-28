using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace IranVPN;

public static class AppMeta
{
    public const string Name = "Iran VPN";
    public const string Version = "1.0.4";
    public const string SingBoxVersion = "1.14.11";
    public const string XrayVersion = "26.12.22";
    public const string OpenVpnVersion = "2.7.10";
    public const string OpenConnectVersion = "9.12";
    public const string AuthorCredit = "Created by Amirali Jebelli";
    public const string AuthorGitHubUrl = "https://github.com/amraliiu88";
}

public static class Protos
{
    public const string VLESS = "VLESS";
    public const string VMESS = "VMESS";
    public const string TROJAN = "TROJAN";
    public const string SHADOWSOCKS = "SHADOWSOCKS";
    public const string SSR = "SHADOWSOCKSR";
    public const string HYSTERIA2 = "HYSTERIA2";
    public const string TUIC = "TUIC";
    public const string WIREGUARD = "WIREGUARD";
    public const string OPENVPN = "OPENVPN";
    public const string OPENCONNECT = "OPENCONNECT";
    public const string SSTP = "SSTP";
    public const string IKEV2 = "IKEV2_IPSEC";
    public const string L2TP_IPSEC = "L2TP_IPSEC";
    public const string L2TP = "L2TP";
    public const string PPTP = "PPTP";
    public const string SSH = "SSH";
    public const string SOCKS5 = "SOCKS5";
    public const string HTTP_PROXY = "HTTP_PROXY";
    public const string MTPROTO = "MTPROTO";

    public static bool IsCoreConnectable(string proto) => proto is
        VLESS or VMESS or TROJAN or SHADOWSOCKS or HYSTERIA2 or TUIC or WIREGUARD or SSH or SOCKS5 or HTTP_PROXY;

    public static string EngineKind(string proto) => proto switch
    {
        VLESS or VMESS or TROJAN or SHADOWSOCKS or HYSTERIA2 or TUIC or WIREGUARD or SSH or SOCKS5 or HTTP_PROXY => "sing-box",
        OPENVPN => "openvpn",
        L2TP_IPSEC or L2TP or SSTP or IKEV2 or PPTP => "os-vpn",
        OPENCONNECT => "openconnect",
        MTPROTO => "telegram",
        SSR => "unsupported-legacy",
        _ => "unknown"
    };

    public static bool SupportsUdp(string proto) => proto is
        VLESS or VMESS or TROJAN or SHADOWSOCKS or HYSTERIA2 or TUIC or WIREGUARD or SOCKS5 or OPENVPN;
}

public static class ProtocolSpecs
{
    public static int DefaultPort(string proto) => proto switch
    {
        Protos.WIREGUARD => 51820,
        Protos.OPENVPN => 1194,
        Protos.L2TP_IPSEC or Protos.L2TP => 1701,
        Protos.IKEV2 => 500,
        Protos.PPTP => 1723,
        Protos.SSH => 22,
        Protos.SOCKS5 => 1080,
        Protos.HTTP_PROXY => 8080,
        Protos.SHADOWSOCKS or Protos.SSR => 8388,
        _ => 443
    };

    public static string DefaultTransport(string proto) => proto switch
    {
        Protos.WIREGUARD or Protos.OPENVPN or Protos.HYSTERIA2 or Protos.TUIC
            or Protos.L2TP_IPSEC or Protos.L2TP or Protos.IKEV2 => "udp",
        _ => "tcp"
    };

    public static bool DefaultTls(string proto) => proto is
        Protos.VLESS or Protos.VMESS or Protos.TROJAN or Protos.HYSTERIA2 or Protos.TUIC
        or Protos.SSTP or Protos.OPENCONNECT;

    public static string DefaultMethod(string proto) => proto switch
    {
        Protos.SHADOWSOCKS or Protos.SSR => "aes-256-gcm",
        Protos.VMESS => "auto",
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
        Address = proto == Protos.WIREGUARD ? "10.0.0.2/32" : "",
        Alpn = proto == Protos.TUIC ? "h3" : "",
        CongestionCtrl = proto == Protos.TUIC ? "bbr" : "",
        UdpRelayMode = proto == Protos.TUIC ? "native" : "",
        NeedsCredentials = proto is Protos.OPENVPN or Protos.SSTP or Protos.L2TP_IPSEC or Protos.L2TP
            or Protos.IKEV2 or Protos.OPENCONNECT or Protos.PPTP
    };

    /// <summary>
    /// Returns true if the protocol uses Username/Password authentication (either required or optional).
    /// </summary>
    public static bool UsesUsernamePassword(string proto) => proto is
        Protos.OPENVPN or Protos.SSTP or Protos.L2TP_IPSEC or Protos.L2TP
        or Protos.IKEV2 or Protos.OPENCONNECT or Protos.PPTP
        or Protos.SSH or Protos.SOCKS5 or Protos.HTTP_PROXY;

    public static bool RequiresUsernamePassword(string proto, VpnProfile? p = null) => proto switch
    {
        Protos.SSTP or Protos.L2TP_IPSEC or Protos.L2TP or Protos.PPTP
            or Protos.OPENCONNECT or Protos.IKEV2 => true,
        Protos.OPENVPN => p?.NeedsCredentials == true || string.IsNullOrWhiteSpace(p?.RawConfig)
            || (p!.RawConfig.Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(p.Username)),
        _ => false
    };

    public static List<string> GetMissingRequiredFields(VpnProfile p)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(p.Server)) missing.Add("server");

        switch (p.Protocol)
        {
            case Protos.VLESS:
            case Protos.VMESS:
                if (string.IsNullOrWhiteSpace(p.Uuid)) missing.Add("uuid");
                break;
            case Protos.TROJAN:
            case Protos.HYSTERIA2:
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case Protos.SHADOWSOCKS:
            case Protos.SSR:
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                if (string.IsNullOrWhiteSpace(p.Method)) missing.Add("method");
                break;
            case Protos.TUIC:
                if (string.IsNullOrWhiteSpace(p.Uuid)) missing.Add("uuid");
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case Protos.WIREGUARD:
                if (string.IsNullOrWhiteSpace(p.PrivateKey)) missing.Add("privateKey");
                if (string.IsNullOrWhiteSpace(p.PublicKey)) missing.Add("publicKey");
                break;
            case Protos.OPENVPN:
                if (RequiresUsernamePassword(p.Protocol, p))
                {
                    if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                    if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                }
                break;
            case Protos.SSTP:
            case Protos.L2TP:
            case Protos.PPTP:
            case Protos.OPENCONNECT:
            case Protos.IKEV2:
                if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                break;
            case Protos.L2TP_IPSEC:
                if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                if (string.IsNullOrWhiteSpace(p.Password)) missing.Add("password");
                if (string.IsNullOrWhiteSpace(p.PresharedKey)) missing.Add("presharedKey");
                break;
            case Protos.SSH:
                if (string.IsNullOrWhiteSpace(p.Username)) missing.Add("username");
                if (string.IsNullOrWhiteSpace(p.Password) && string.IsNullOrWhiteSpace(p.PrivateKey))
                    missing.Add("passwordOrKey");
                break;
            case Protos.MTPROTO:
                if (string.IsNullOrWhiteSpace(p.Secret)) missing.Add("secret");
                break;
            case Protos.SOCKS5:
            case Protos.HTTP_PROXY:
                // Username/Password are optional for proxies, required only if one is filled without the other
                if (!string.IsNullOrWhiteSpace(p.Username) && string.IsNullOrWhiteSpace(p.Password))
                    missing.Add("password");
                break;
        }
        return missing;
    }

    public static string FieldLabel(string key, bool isRtl) => key switch
    {
        "server" => isRtl ? "آدرس سرور (Server Host / IP)" : "Server Host / IP",
        "username" => isRtl ? "نام کاربری (Username)" : "Username",
        "password" => isRtl ? "رمز عبور (Password)" : "Password",
        "passwordOrKey" => isRtl ? "رمز عبور یا کلید خصوصی SSH" : "Password or SSH Private Key",
        "presharedKey" => isRtl ? "کلید اشتراکی (IPsec PSK)" : "Pre-shared Key (IPsec PSK)",
        "uuid" => "UUID",
        "method" => isRtl ? "روش رمزنگاری (Cipher / Method)" : "Cipher / Method",
        "privateKey" => isRtl ? "کلید خصوصی (Private Key)" : "Private Key",
        "publicKey" => isRtl ? "کلید عمومی سرور (Public Key)" : "Peer Public Key",
        "secret" => isRtl ? "کلید سکرت (Secret)" : "Secret",
        _ => key
    };

    public static string DefaultsSummary(VpnProfile p, bool isRtl)
    {
        var port = p.Port > 0 ? p.Port : DefaultPort(p.Protocol);
        var tr = string.IsNullOrWhiteSpace(p.Transport) ? DefaultTransport(p.Protocol) : p.Transport;
        var mtu = p.Mtu is >= 1280 and <= 9000 ? p.Mtu : 1420;
        return isRtl
            ? $"پیش‌فرض‌ها: پورت {port} · {tr.ToUpperInvariant()} · MTU {mtu} (تغییر در حالت پیشرفته)"
            : $"Defaults: Port {port} · {tr.ToUpperInvariant()} · MTU {mtu} (change in Advanced Mode)";
    }
}

public sealed record FamilyInfo(
    string Id,
    string NameEn,
    string NameFa,
    string ColorHex,
    string ShortCode,
    string[] Protocols,
    string[] ImportMethods,
    string NoteEn = "",
    string NoteFa = "",
    bool IsLegacyWarning = false);

public static class ProtocolCatalog
{
    // Exact 16-family ordering with CLIPBOARD always first
    public static readonly FamilyInfo[] Families =
    [
        new("V2RAY_XRAY", "V2Ray / Xray", "V2Ray / Xray", "#3186FF", "V2", [Protos.VLESS, Protos.VMESS], ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"]),
        new("WIREGUARD", "WireGuard", "WireGuard", "#E0405A", "WG", [Protos.WIREGUARD], ["CLIPBOARD", "QR", "FILE", "MANUAL"]),
        new("OPENVPN", "OpenVPN", "OpenVPN", "#F38A20", "OV", [Protos.OPENVPN], ["CLIPBOARD", "QR", "FILE", "MANUAL"], "Built-in engine via official OpenVPN 2.7.10 (Windows bundled MSI) or system openvpn on Linux/macOS. Enter Username & Password if required.", "اتصال مستقیم با موتور رسمی OpenVPN (در ویندوز همراه نصاب است؛ در لینوکس/مک از openvpn سیستم استفاده می‌شود)."),
        new("SSTP", "SSTP (MS-SSTP)", "SSTP", "#00A3D7", "SS", [Protos.SSTP], ["CLIPBOARD", "QR", "FILE", "MANUAL"], "Uses native Windows RAS (built-in) or Linux NetworkManager (network-manager-sstp). Not built into macOS.", "در ویندوز با کلاینت داخلی ویندوز و در لینوکس با NetworkManager کار می‌کند."),
        new("L2TP", "L2TP / IPsec", "L2TP", "#7F8C9A", "L2", [Protos.L2TP_IPSEC, Protos.L2TP], ["CLIPBOARD", "QR", "FILE", "MANUAL"], "Uses native Windows RAS, Linux NetworkManager (network-manager-l2tp), or macOS scutil. L2TP/IPsec requires PSK; plain L2TP is unencrypted.", "در ویندوز/لینوکس/مک با سرویس بومی سیستم‌عامل متصل می‌شود. L2TP/IPsec نیاز به PSK دارد؛ L2TP ساده بدون رمزنگاری است.", true),
        new("IKEV2", "IKEv2 / IPsec", "IKEv2", "#34A853", "IK", [Protos.IKEV2], ["CLIPBOARD", "QR", "FILE", "MANUAL"], "Uses native Windows RAS, Linux NetworkManager (network-manager-strongswan), or macOS scutil.", "در ویندوز با RAS، در لینوکس با StrongSwan/NM و در مک با scutil متصل می‌شود."),
        new("CISCO", "Cisco (OpenConnect)", "Cisco VPN", "#049FD9", "OC", [Protos.OPENCONNECT], ["CLIPBOARD", "QR", "FILE", "MANUAL"], "Connects via OpenConnect CLI (password sent strictly over stdin). Install openconnect if absent.", "با موتور OpenConnect متصل می‌شود (رمز عبور فقط از stdin ارسال می‌شود)."),
        new("PPTP", "PPTP (Insecure)", "PPTP (ناامن)", "#FC413D", "PP", [Protos.PPTP], ["CLIPBOARD", "QR", "FILE", "MANUAL"], "CRITICAL: PPTP is broken and insecure. Supported on Windows RAS and Linux NM; removed by Apple from macOS 10.12+.", "هشدار جدی: PPTP منسوخ و ناامن است. در ویندوز و لینوکس قابل اتصال است؛ اپل آن را از مک حذف کرده است.", true),
        new("TROJAN", "Trojan", "Trojan", "#8E5FF5", "TR", [Protos.TROJAN], ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"]),
        new("SHADOWSOCKS", "Shadowsocks / SSR", "Shadowsocks", "#26A4E3", "SC", [Protos.SHADOWSOCKS, Protos.SSR], ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"], "Shadowsocks runs via sing-box 1.14.11. Legacy SSR (abandoned 2017) is unsupported.", "Shadowsocks با sing-box اجرا می‌شود. SSR قدیمی (متوقف‌شده از ۲۰۱۷) پشتیبانی نمی‌شود."),
        new("HYSTERIA", "Hysteria 2", "Hysteria", "#FF6B35", "H2", [Protos.HYSTERIA2], ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"]),
        new("TUIC", "TUIC v5", "TUIC", "#00B95C", "TU", [Protos.TUIC], ["CLIPBOARD", "QR", "FILE", "SUBSCRIPTION", "MANUAL"]),
        new("SSH", "SSH Tunnel", "SSH", "#5E6AD2", "SH", [Protos.SSH], ["CLIPBOARD", "QR", "MANUAL"], "TCP only; UDP/STUN blocked against WebRTC leaks. Username + Password or Private Key required.", "فقط TCP؛ بسته‌های UDP/STUN مسدود می‌شوند. نام کاربری و رمز عبور یا کلید خصوصی ضروری است."),
        new("SOCKS_HTTP", "SOCKS5 / HTTP Proxy", "SOCKS / HTTP", "#00BFA5", "PX", [Protos.SOCKS5, Protos.HTTP_PROXY], ["CLIPBOARD", "QR", "MANUAL"], "Server required; Username & Password optional if your proxy needs auth.", "آدرس سرور ضروری است؛ نام کاربری و رمز عبور در صورت نیاز سرور اختیاری هستند."),
        new("MTPROTO", "MTProto (Telegram)", "MTProto", "#2AABEE", "TG", [Protos.MTPROTO], ["CLIPBOARD", "QR", "MANUAL"], "Dedicated to Telegram only (tg://proxy). Requires Server & Secret.", "فقط برای تلگرام است. آدرس سرور و Secret ضروری هستند."),
        new("NPV_TUNNEL", "NPV Tunnel (Compatible)", "NPV Tunnel", "#FFB300", "NP", [Protos.VLESS, Protos.VMESS, Protos.TROJAN, Protos.SSH], ["CLIPBOARD", "FILE"], "Only unencrypted NPVO1/NPVT1 supported; npvs1: rejected.", "فقط NPVO1/NPVT1 غیررمزگذاری‌شده پشتیبانی می‌شوند.", false),
    ];

    public static FamilyInfo ForProtocol(string proto) =>
        Families.FirstOrDefault(f => f.Protocols.Contains(proto)) ?? Families[0];
}

public sealed class DataQuota
{
    public bool Enabled { get; set; }
    public double LimitValue { get; set; } = 50;
    public string Unit { get; set; } = "GB"; // "GB" or "GiB"
    public int WarningPercent { get; set; } = 80;
    public long UsedRxBytes { get; set; }
    public long UsedTxBytes { get; set; }
    public long? ServerQuotaTotalBytes { get; set; }
    public long? ServerQuotaUsedBytes { get; set; }
    public long? ServerQuotaExpireAt { get; set; }
    public bool LimitReached { get; set; }
    public bool WarnedThisCycle { get; set; }

    [JsonIgnore] public long LimitBytes => LimitValue <= 0 ? 0 : (long)(LimitValue * (Unit.Equals("GiB", StringComparison.OrdinalIgnoreCase) ? 1073741824.0 : 1_000_000_000.0));
    [JsonIgnore] public long UsedTotalBytes => Math.Max(0, UsedRxBytes) + Math.Max(0, UsedTxBytes);
    [JsonIgnore] public bool IsExhausted => Enabled && LimitBytes > 0 && (LimitReached || UsedTotalBytes >= LimitBytes);
    [JsonIgnore] public bool IsNearLimit => Enabled && LimitBytes > 0 && !IsExhausted && (UsedTotalBytes * 100.0 / LimitBytes) >= Math.Clamp(WarningPercent, 10, 99);
}

public sealed class VpnProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..16];
    public string Name { get; set; } = "";
    public string Group { get; set; } = "Default";
    public string Protocol { get; set; } = Protos.VLESS;
    public string Server { get; set; } = "";
    public int Port { get; set; } = 443;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string Secret { get; set; } = "";
    public string Method { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string PresharedKey { get; set; } = "";
    public string Address { get; set; } = "";
    public string AuthGroup { get; set; } = "";
    public bool NeedsCredentials { get; set; }
    public string Transport { get; set; } = "tcp";
    public bool Tls { get; set; } = true;
    public string Sni { get; set; } = "";
    public string Host { get; set; } = "";
    public string Path { get; set; } = "";
    public string ServiceName { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public string Alpn { get; set; } = "";
    public string Flow { get; set; } = "";
    public string ShortId { get; set; } = "";
    public string Obfs { get; set; } = "";
    public string ObfsPassword { get; set; } = "";
    public string CongestionCtrl { get; set; } = "";
    public string UdpRelayMode { get; set; } = "";
    public string Dns { get; set; } = "";
    public int Mtu { get; set; } = 1420;
    public bool AllowInsecure { get; set; }
    public string RawConfig { get; set; } = "";
    public bool IsFavorite { get; set; }
    public string SubscriptionId { get; set; } = "";
    public long? LastLatencyMs { get; set; }
    public string LastProbeType { get; set; } = "";
    public bool LastTestFailed { get; set; }
    public string LastTestDetail { get; set; } = "";
    public long LastTestedAt { get; set; }
    public long LastUsedAt { get; set; }
    public long CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long UpdatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public DataQuota Quota { get; set; } = new();

    public VpnProfile Clone() => System.Text.Json.JsonSerializer.Deserialize<VpnProfile>(
        System.Text.Json.JsonSerializer.Serialize(this))!;
}

public sealed class SubscriptionItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "Subscription";
    public string Url { get; set; } = "";
    public long LastUpdatedAt { get; set; }
    public int LastCount { get; set; }
    public string LastError { get; set; } = "";
}

public sealed class SpeedTestResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public long TimestampMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public string ServerName { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";
    public string ExitIp { get; set; } = "";
    public bool VpnActive { get; set; }
    public string RouteLabel { get; set; } = "";
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double? PingMs { get; set; }
    public double? JitterMs { get; set; }
    public double? PacketLossPercent { get; set; }
    public long BytesDownloaded { get; set; }
    public long BytesUploaded { get; set; }
    public string EngineLabel { get; set; } = "";
}

public sealed class AppPreferences
{
    public string Language { get; set; } = "en"; // English default; Persian RTL selectable
    public string ThemeMode { get; set; } = "dark"; // "dark" (OLED #000000) or "light"
    public bool MatteLowPowerMode { get; set; }
    public bool FullTunnelMode { get; set; } = true;
    public bool UseTunWhenAdmin { get; set; } = true;
    public bool KillSwitchHold { get; set; } = true;
    public bool AutoReconnect { get; set; } = true;
    public string Ipv6Mode { get; set; } = "BLOCK_LEAK"; // BLOCK_LEAK, ENABLED, DISABLED_ALLOW_BYPASS
    public bool BypassLan { get; set; }
    public string GlobalDns { get; set; } = "1.1.1.1,9.9.9.9";
    public int GlobalMtu { get; set; } = 1420;
    public string SelectedProfileId { get; set; } = "";
    public bool MlabConsentGiven { get; set; }
    public string SpeedTestCustomServer { get; set; } = "";
    public List<SpeedTestResult> SpeedTestHistory { get; set; } = [];
}

public sealed class VaultData
{
    public int Version { get; set; } = 1;
    public List<VpnProfile> Profiles { get; set; } = [];
    public List<SubscriptionItem> Subscriptions { get; set; } = [];
    public AppPreferences Preferences { get; set; } = new();
}

public static class LogRedactor
{
    private static readonly Regex ReUuid = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);
    private static readonly Regex ReKv = new(@"(?i)(password|passwd|pwd|secret|token|private[_-]?key|psk|pre[_-]?shared[_-]?key|pbk|auth)=([^&\s;""',]+)", RegexOptions.Compiled);
    private static readonly Regex ReJson = new(@"(?i)""(password|secret|private_key|privateKey|pre_shared_key|presharedKey|uuid|token|key)""\s*:\s*""[^""]*""", RegexOptions.Compiled);

    public static string Redact(string s)
    {
        var outStr = ReUuid.Replace(s, "[REDACTED-UUID]");
        outStr = ReKv.Replace(outStr, "$1=[REDACTED]");
        outStr = ReJson.Replace(outStr, "\"$1\":\"[REDACTED]\"");
        return outStr.Length > 400 ? outStr[..400] + "..." : outStr;
    }
}

public static class Formatters
{
    public static string Bytes(long b)
    {
        if (b < 1024) return $"{Math.Max(0, b)} B";
        var kb = b / 1024.0;
        if (kb < 1024) return $"{kb:0} KB";
        var mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:0.0} MB";
        return $"{mb / 1024.0:0.00} GB";
    }

    public static string Rate(long bps) => $"{Bytes(bps)}/s";

    public static string Duration(long startedMs)
    {
        if (startedMs <= 0) return "00:00";
        var sec = Math.Max(0, (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - startedMs) / 1000);
        var h = sec / 3600;
        var m = (sec % 3600) / 60;
        var s = sec % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }
}
