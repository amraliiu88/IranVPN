using System.Text.Json;
using System.Text.Json.Serialization;

namespace IranVPN.Core.Domain;

public static class AppMeta
{
    public const string Name = "Iran VPN";
    public const string Version = "2.2.5";
    public const int UpdateVersionCode = 10;
    public const bool IsPrerelease = true;
    public const string SingBoxVersion = "1.14.11";
    public const string XrayVersion = "26.12.22";
    public const string OpenVpnVersion = "2.7.10";
    public const string OpenConnectVersion = "9.12";
    public const string TapWindowsVersion = "9.27.0";
    public const string OvpnDcoVersion = "2.8.15.0";
    public const string WintunVersion = "0.14.1";
    public const string AuthorCredit = "Created by Amirali Jebelli";
    public const string AuthorGitHubUrl = "https://github.com/amraliiu88";
    public const string RepoUrl = "https://github.com/amraliiu88/IranVPN";
}

public static class ProtocolId
{
    public const string VLESS = "VLESS";
    public const string VMESS = "VMESS";
    public const string TROJAN = "TROJAN";
    public const string SHADOWSOCKS = "SHADOWSOCKS";
    public const string SSR = "SHADOWSOCKSR";
    public const string HYSTERIA = "HYSTERIA";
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
    public const string SOCKS4 = "SOCKS4";
    public const string SOCKS5 = "SOCKS5";
    public const string HTTP_PROXY = "HTTP_PROXY";
    public const string MTPROTO = "MTPROTO";

    public static readonly string[] All =
    [
        VLESS, VMESS, TROJAN, SHADOWSOCKS, SSR,
        HYSTERIA, HYSTERIA2, TUIC, WIREGUARD,
        OPENVPN, OPENCONNECT, SSTP, IKEV2, L2TP_IPSEC, L2TP, PPTP,
        SSH, SOCKS4, SOCKS5, HTTP_PROXY, MTPROTO
    ];
}

public static class EngineKind
{
    public const string Auto = "auto";
    public const string SingBox = "sing-box";
    public const string Xray = "xray";
    public const string OpenVpnNative = "openvpn-native";
    public const string OpenConnectNative = "openconnect-native";
    public const string OsNative = "os-native";
    public const string TelegramProxy = "telegram";
    public const string UnsupportedLegacy = "unsupported-legacy";
}

public enum ConnectionPhase
{
    Disconnected,
    Preparing,
    Connecting,
    VerifyingTunnel,
    Connected,
    Reconnecting,
    KillSwitchHold,
    Disconnecting,
    Error
}

public sealed class DataQuota
{
    public bool Enabled { get; set; }
    public double LimitValue { get; set; } = 50;
    public string Unit { get; set; } = "GB"; // GB (10^9) or GiB (2^30)
    public int WarnPercent { get; set; } = 80;
    public long UsedRxBytes { get; set; }
    public long UsedTxBytes { get; set; }
    public bool WarnedThisCycle { get; set; }
    public bool LimitReached { get; set; }

    // Kept strictly separate from local device counters (never guess other users' usage)
    public long? ServerQuotaTotalBytes { get; set; }
    public long? ServerQuotaUsedBytes { get; set; }
    public long? ServerQuotaExpireAt { get; set; }

    [JsonIgnore]
    public long UsedTotalBytes => Math.Max(0, UsedRxBytes) + Math.Max(0, UsedTxBytes);

    [JsonIgnore]
    public long LimitBytes
    {
        get
        {
            var unitBytes = string.Equals(Unit, "GiB", StringComparison.OrdinalIgnoreCase)
                ? 1024d * 1024d * 1024d
                : 1000d * 1000d * 1000d;
            return (long)Math.Max(0, LimitValue * unitBytes);
        }
    }

    [JsonIgnore]
    public double ProgressFraction => (!Enabled || LimitBytes <= 0)
        ? 0d
        : Math.Clamp((double)UsedTotalBytes / LimitBytes, 0d, 1d);

    [JsonIgnore]
    public bool IsExhausted => Enabled && LimitBytes > 0 && (LimitReached || UsedTotalBytes >= LimitBytes);

    [JsonIgnore]
    public bool IsNearLimit => Enabled && LimitBytes > 0 && !IsExhausted
        && ((double)UsedTotalBytes / LimitBytes * 100d) >= Math.Clamp(WarnPercent, 10, 99);
}

public sealed class VpnProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..16];
    public string Name { get; set; } = "Untitled";
    public string Protocol { get; set; } = ProtocolId.VLESS;
    public string PreferredEngine { get; set; } = EngineKind.Auto;
    public string Server { get; set; } = "";
    public int Port { get; set; } = 443;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool NeedsCredentials { get; set; }
    public string Uuid { get; set; } = "";
    public string Method { get; set; } = "";
    public string Transport { get; set; } = "tcp"; // tcp, udp, ws, grpc, httpupgrade, xhttp, quic
    public bool Tls { get; set; }
    public string Sni { get; set; } = "";
    public string Host { get; set; } = "";
    public string Path { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public string Alpn { get; set; } = "";
    public string Flow { get; set; } = "";
    public string PublicKey { get; set; } = "";      // REALITY pbk, WireGuard peer pubkey, or PEM CA
    public string PrivateKey { get; set; } = "";     // WireGuard private key, SSH PEM key, or OpenVPN client key
    public string ClientCert { get; set; } = "";     // PEM client cert (OpenVPN/OpenConnect/IKEv2)
    public string PresharedKey { get; set; } = "";   // WireGuard PSK or L2TP/IKEv2 IPsec PSK
    public string ShortId { get; set; } = "";        // REALITY sid
    public string SpiderX { get; set; } = "";        // REALITY/Xray spx
    public string Obfs { get; set; } = "";           // Hysteria/Hy2 obfs
    public string ObfsPassword { get; set; } = "";   // Hysteria/Hy2 obfs password
    public string AuthStr { get; set; } = "";        // Hysteria v1 auth_str
    public int UpMbps { get; set; } = 50;            // Hysteria v1/v2 bandwidth hint
    public int DownMbps { get; set; } = 100;         // Hysteria v1/v2 bandwidth hint
    public string CongestionCtrl { get; set; } = ""; // TUIC: bbr, cubic, new_reno
    public string UdpRelayMode { get; set; } = "";   // TUIC: native, quic
    public string Secret { get; set; } = "";         // MTProto secret
    public string Address { get; set; } = "";        // WireGuard CIDR address(es)
    public string Reserved { get; set; } = "";       // WireGuard reserved bytes (e.g. 0,0,0)
    public int KeepAliveSeconds { get; set; }        // WireGuard persistent keepalive
    public string AuthGroup { get; set; } = "";      // OpenConnect group / domain
    public string OpenConnectFlavor { get; set; } = "anyconnect"; // anyconnect, gp, fortinet, f5, pulse, nc
    public string Cookie { get; set; } = "";         // OpenConnect session cookie
    public string PeerFingerprint { get; set; } = "";// OpenVPN / OpenConnect pinned SHA-256 cert fingerprint
    public string Dns { get; set; } = "";
    public int Mtu { get; set; } = 1420;
    public bool AllowInsecure { get; set; }
    public string RawConfig { get; set; } = "";
    public string SourceFormat { get; set; } = "";   // uri, ovpn, conf, json, npvo1, npvt1, manual, subscription
    public string GroupTag { get; set; } = "";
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

    private static readonly JsonSerializerOptions CloneOpts = new() { WriteIndented = false };

    public VpnProfile Clone() =>
        JsonSerializer.Deserialize<VpnProfile>(JsonSerializer.Serialize(this, CloneOpts), CloneOpts)!;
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
    public bool AutoCheckUpdates { get; set; } = true;
    public bool AutoDownloadUpdates { get; set; } = true;
    public bool IncludePrereleaseUpdates { get; set; } = AppMeta.IsPrerelease;
    public string Language { get; set; } = "en";
    public string ThemeMode { get; set; } = "dark"; // dark (OLED #000000) | light
    public bool MatteLowPowerMode { get; set; }
    public bool ReduceMotion { get; set; }
    public bool FullTunnelMode { get; set; } = true;
    public bool UseTunWhenElevated { get; set; } = true;
    public bool KillSwitchHold { get; set; } = true;
    public bool AutoReconnect { get; set; } = true;
    public bool BypassLan { get; set; } = true;
    public string Ipv6Mode { get; set; } = "BLOCK_LEAK"; // BLOCK_LEAK | TUNNEL | ALLOW_DIRECT
    public string GlobalDns { get; set; } = "1.1.1.1,9.9.9.9";
    public int GlobalMtu { get; set; } = 1420;
    public string SelectedProfileId { get; set; } = "";
    public bool MlabConsentGiven { get; set; }
    public string SpeedTestServerId { get; set; } = "auto";
    public string SpeedTestCustomUrl { get; set; } = "";
    public List<SpeedTestResult> SpeedTestHistory { get; set; } = [];
    public bool V1MigrationAttempted { get; set; }
}

public sealed class VaultData
{
    public int SchemaVersion { get; set; } = 2;
    public List<VpnProfile> Profiles { get; set; } = [];
    public List<SubscriptionItem> Subscriptions { get; set; } = [];
    public AppPreferences Preferences { get; set; } = new();
}

public sealed record LogEntry(
    long TimestampMs,
    string Level,
    string Component,
    string Message)
{
    public override string ToString()
    {
        var ts = DateTimeOffset.FromUnixTimeMilliseconds(TimestampMs).ToLocalTime().ToString("HH:mm:ss");
        return $"[{ts}] [{Level}] [{Component}] {Message}";
    }
}

public sealed record ConnectionSnapshot(
    ConnectionPhase Phase,
    string ActiveProfileId,
    string ActiveProfileName,
    string ActiveProtocol,
    string ActiveEngine,
    string RouteLabel,
    bool IsFullTunnelActive,
    string ExitIp,
    long? LatencyMs,
    string ProbeType,
    long StartedAtMs,
    long SessionRxBytes,
    long SessionTxBytes,
    long DownBps,
    long UpBps,
    string LastError,
    string StatusDetail)
{
    public static readonly ConnectionSnapshot Idle = new(
        ConnectionPhase.Disconnected, "", "", "", "", "Direct (No VPN)",
        false, "", null, "", 0, 0, 0, 0, 0, "", "Disconnected");
}

public static class Formatters
{
    public static string Bytes(long b)
    {
        if (b < 1024) return $"{Math.Max(0, b)} B";
        var kb = b / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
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
