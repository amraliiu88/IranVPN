using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace IranVPN;

public sealed record LogEntry(string Timestamp, string Level, string Tag, string Message);

public sealed class TunnelSnapshot
{
    public string Phase { get; set; } = "DISCONNECTED"; // DISCONNECTED, CONNECTING, CONNECTED, KILL_SWITCH_HOLD, ERROR
    public string ActiveProfileId { get; set; } = "";
    public string ActiveProfileName { get; set; } = "";
    public string ActiveProtocol { get; set; } = "";
    public string ActiveServer { get; set; } = "";
    public string RouteMode { get; set; } = "Direct";
    public int LocalSocksPort { get; set; }
    public long ConnectedSinceMs { get; set; }
    public long RxBytes { get; set; }
    public long TxBytes { get; set; }
    public long RxBytesPerSec { get; set; }
    public long TxBytesPerSec { get; set; }
    public long? LatencyMs { get; set; }
    public string ExitIp { get; set; } = "";
    public string LastError { get; set; } = "";
    public bool IsElevated { get; set; }
    public List<long> RxHistory { get; set; } = [];
    public List<long> TxHistory { get; set; } = [];

    public TunnelSnapshot Clone() => new()
    {
        Phase = Phase,
        ActiveProfileId = ActiveProfileId,
        ActiveProfileName = ActiveProfileName,
        ActiveProtocol = ActiveProtocol,
        ActiveServer = ActiveServer,
        RouteMode = RouteMode,
        LocalSocksPort = LocalSocksPort,
        ConnectedSinceMs = ConnectedSinceMs,
        RxBytes = RxBytes,
        TxBytes = TxBytes,
        RxBytesPerSec = RxBytesPerSec,
        TxBytesPerSec = TxBytesPerSec,
        LatencyMs = LatencyMs,
        ExitIp = ExitIp,
        LastError = LastError,
        IsElevated = IsElevated,
        RxHistory = [.. RxHistory],
        TxHistory = [.. TxHistory]
    };
}

public sealed class SingBoxEngine : IDisposable
{
    private readonly object _lock = new();
    private readonly VaultStore _vault;
    private Process? _proc;
    private string _cfgFile = "";
    private int _mixedPort;
    private int _apiPort;
    private string _apiSecret = "";
    private bool _sysProxyOn;
    private CancellationTokenSource? _statsCts;
    private CancellationTokenSource? _batchCts;
    private bool _batchRunning;
    private int _batchDone;
    private int _batchTotal;
    private long _prevRxTotal;
    private long _prevTxTotal;
    private string _activeEngineKind = "none";
    private readonly OpenVpnEngine _ovpn = new();
    private readonly OsVpnEngine _osVpn = new();
    private readonly OpenConnectEngine _openConnect = new();
    private readonly List<LogEntry> _logs = [];
    private TunnelSnapshot _snap;

    public event Action<string>? OnAlert;
    public event Action? OnStateChanged;

    public SingBoxEngine(VaultStore vault)
    {
        _vault = vault;
        _snap = new TunnelSnapshot { IsElevated = IsProcessElevated() };
    }

    public TunnelSnapshot GetSnapshot()
    {
        lock (_lock) return _snap.Clone();
    }

    public List<LogEntry> GetLogs()
    {
        lock (_lock) return [.. _logs];
    }

    public void ClearLogs()
    {
        lock (_lock) _logs.Clear();
    }

    public (bool running, int done, int total) GetBatchStatus()
    {
        lock (_lock) return (_batchRunning, _batchDone, _batchTotal);
    }

    public string ActiveSocksAddr
    {
        get
        {
            lock (_lock)
                return _snap.Phase == "CONNECTED" && _mixedPort > 0 ? $"127.0.0.1:{_mixedPort}" : "";
        }
    }

    public void Log(string level, string tag, string message)
    {
        var safe = LogRedactor.Redact(message);
        lock (_lock)
        {
            _logs.Add(new LogEntry(DateTime.Now.ToString("HH:mm:ss"), level, tag, safe));
            if (_logs.Count > 300) _logs.RemoveRange(0, _logs.Count - 300);
        }
    }

    /// <summary>
    /// Builds a strict sing-box 1.14.11 configuration JSON (no legacy sniff field on mixed inbound!).
    /// </summary>
    public static Dictionary<string, object?> BuildConfig(
        VpnProfile p,
        AppPreferences prefs,
        int mixedPort,
        int apiPort,
        string apiSecret,
        bool enableTun)
    {
        var (outbound, isEndpoint) = BuildPrimaryOutbound(p);
        var inbounds = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["type"] = "mixed",
                ["tag"] = "mixed-in",
                ["listen"] = "127.0.0.1",
                ["listen_port"] = mixedPort
            }
        };

        var mtu = p.Mtu is >= 1280 and <= 9000 ? p.Mtu : prefs.GlobalMtu;
        if (mtu is < 1280 or > 9000) mtu = 1420;

        if (enableTun)
        {
            var addrs = new List<string> { "172.19.0.1/30" };
            if (prefs.Ipv6Mode != "DISABLED_ALLOW_BYPASS")
                addrs.Add("fdfe:dcba:9876::1/126");
            inbounds.Add(new Dictionary<string, object?>
            {
                ["type"] = "tun",
                ["tag"] = "tun-in",
                ["address"] = addrs,
                ["mtu"] = mtu,
                ["auto_route"] = true,
                ["strict_route"] = true,
                ["stack"] = "mixed"
            });
        }

        var dnsAddr = (p.Dns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(dnsAddr))
            dnsAddr = (prefs.GlobalDns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(dnsAddr)) dnsAddr = "1.1.1.1";

        Dictionary<string, object?> dnsServer;
        if (dnsAddr.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var host = dnsAddr["https://".Length..].Split('/', 2)[0];
            dnsServer = new() { ["tag"] = "remote-dns", ["type"] = "https", ["server"] = host, ["detour"] = "proxy" };
        }
        else
        {
            dnsServer = new() { ["tag"] = "remote-dns", ["type"] = "udp", ["server"] = dnsAddr, ["detour"] = "proxy" };
        }

        var rules = new List<Dictionary<string, object?>>
        {
            new() { ["action"] = "sniff" },
            new() { ["protocol"] = "dns", ["action"] = "hijack-dns" }
        };
        if (prefs.BypassLan)
            rules.Add(new() { ["ip_is_private"] = true, ["outbound"] = "direct" });
        if (prefs.Ipv6Mode == "BLOCK_LEAK")
            rules.Add(new() { ["ip_cidr"] = new[] { "::/0" }, ["action"] = "reject" });
        if (!Protos.SupportsUdp(p.Protocol))
            rules.Add(new() { ["network"] = "udp", ["action"] = "reject" });

        var outbounds = new List<Dictionary<string, object?>>
        {
            new() { ["type"] = "direct", ["tag"] = "direct" },
            new() { ["type"] = "block", ["tag"] = "block" }
        };
        List<Dictionary<string, object?>>? endpoints = null;
        if (isEndpoint) endpoints = [outbound];
        else outbounds.Insert(0, outbound);

        var cfg = new Dictionary<string, object?>
        {
            ["log"] = new Dictionary<string, object?> { ["level"] = "warn", ["timestamp"] = true },
            ["dns"] = new Dictionary<string, object?>
            {
                ["servers"] = new object[] { dnsServer, new Dictionary<string, object?> { ["tag"] = "local-dns", ["type"] = "local" } },
                ["final"] = "remote-dns",
                ["strategy"] = prefs.Ipv6Mode == "ENABLED" ? "prefer_ipv4" : "ipv4_only"
            },
            ["inbounds"] = inbounds,
            ["outbounds"] = outbounds,
            ["route"] = new Dictionary<string, object?>
            {
                ["rules"] = rules,
                ["final"] = "proxy",
                ["auto_detect_interface"] = enableTun,
                ["default_domain_resolver"] = "local-dns"
            },
            ["experimental"] = new Dictionary<string, object?>
            {
                ["clash_api"] = new Dictionary<string, object?>
                {
                    ["external_controller"] = $"127.0.0.1:{apiPort}",
                    ["secret"] = apiSecret
                }
            }
        };
        if (endpoints != null) cfg["endpoints"] = endpoints;
        return cfg;
    }

    private static (Dictionary<string, object?> outbound, bool isEndpoint) BuildPrimaryOutbound(VpnProfile p)
    {
        if (string.IsNullOrWhiteSpace(p.Server) || p.Port <= 0)
            throw new InvalidOperationException("Missing server or port.");

        static string First(params string?[] vals) => vals.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";
        static string[] SplitCsv(string? s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        static void AttachTls(Dictionary<string, object?> ob, VpnProfile pr)
        {
            if (!pr.Tls && string.IsNullOrEmpty(pr.PublicKey)) return;
            var tls = new Dictionary<string, object?>
            {
                ["enabled"] = true,
                ["server_name"] = First(pr.Sni, pr.Host, pr.Server),
                ["insecure"] = pr.AllowInsecure
            };
            var alpn = SplitCsv(pr.Alpn);
            if (alpn.Length > 0) tls["alpn"] = alpn;
            if (!string.IsNullOrEmpty(pr.Fingerprint) || !string.IsNullOrEmpty(pr.PublicKey))
            {
                tls["utls"] = new Dictionary<string, object?>
                {
                    ["enabled"] = true,
                    ["fingerprint"] = First(pr.Fingerprint, "chrome")
                };
            }
            if (!string.IsNullOrEmpty(pr.PublicKey))
            {
                tls["reality"] = new Dictionary<string, object?>
                {
                    ["enabled"] = true,
                    ["public_key"] = pr.PublicKey,
                    ["short_id"] = pr.ShortId ?? ""
                };
            }
            ob["tls"] = tls;
        }

        static void AttachTransport(Dictionary<string, object?> ob, VpnProfile pr)
        {
            switch ((pr.Transport ?? "tcp").ToLowerInvariant())
            {
                case "ws":
                case "websocket":
                    var ws = new Dictionary<string, object?> { ["type"] = "ws", ["path"] = First(pr.Path, "/") };
                    var wh = First(pr.Host, pr.Sni);
                    if (!string.IsNullOrEmpty(wh)) ws["headers"] = new Dictionary<string, string> { ["Host"] = wh };
                    ob["transport"] = ws;
                    break;
                case "grpc":
                    ob["transport"] = new Dictionary<string, object?> { ["type"] = "grpc", ["service_name"] = First(pr.ServiceName, pr.Path) };
                    break;
                case "httpupgrade":
                    var hu = new Dictionary<string, object?> { ["type"] = "httpupgrade", ["path"] = First(pr.Path, "/") };
                    var hh = First(pr.Host, pr.Sni);
                    if (!string.IsNullOrEmpty(hh)) hu["host"] = hh;
                    ob["transport"] = hu;
                    break;
                case "http":
                case "h2":
                    var ht = new Dictionary<string, object?> { ["type"] = "http", ["path"] = First(pr.Path, "/") };
                    var h2h = First(pr.Host, pr.Sni);
                    if (!string.IsNullOrEmpty(h2h)) ht["host"] = new[] { h2h };
                    ob["transport"] = ht;
                    break;
            }
        }

        switch (p.Protocol)
        {
            case Protos.VLESS:
                var vless = new Dictionary<string, object?>
                {
                    ["type"] = "vless", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port, ["uuid"] = p.Uuid
                };
                if (!string.IsNullOrEmpty(p.Flow)) vless["flow"] = p.Flow;
                AttachTls(vless, p);
                AttachTransport(vless, p);
                return (vless, false);

            case Protos.VMESS:
                var vmess = new Dictionary<string, object?>
                {
                    ["type"] = "vmess", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port,
                    ["uuid"] = p.Uuid, ["security"] = First(p.Method, "auto")
                };
                AttachTls(vmess, p);
                AttachTransport(vmess, p);
                return (vmess, false);

            case Protos.TROJAN:
                var trojan = new Dictionary<string, object?>
                {
                    ["type"] = "trojan", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port, ["password"] = p.Password
                };
                AttachTls(trojan, p);
                AttachTransport(trojan, p);
                return (trojan, false);

            case Protos.SHADOWSOCKS:
                return (new Dictionary<string, object?>
                {
                    ["type"] = "shadowsocks", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port,
                    ["method"] = First(p.Method, "aes-256-gcm"), ["password"] = p.Password
                }, false);

            case Protos.HYSTERIA2:
                var hy2 = new Dictionary<string, object?>
                {
                    ["type"] = "hysteria2", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port,
                    ["password"] = p.Password,
                    ["tls"] = new Dictionary<string, object?>
                    {
                        ["enabled"] = true, ["server_name"] = First(p.Sni, p.Server), ["insecure"] = p.AllowInsecure
                    }
                };
                if (!string.IsNullOrEmpty(p.Obfs))
                    hy2["obfs"] = new Dictionary<string, object?> { ["type"] = p.Obfs, ["password"] = p.ObfsPassword };
                return (hy2, false);

            case Protos.TUIC:
                var alpn = SplitCsv(p.Alpn);
                if (alpn.Length == 0) alpn = ["h3"];
                return (new Dictionary<string, object?>
                {
                    ["type"] = "tuic", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port,
                    ["uuid"] = p.Uuid, ["password"] = p.Password,
                    ["congestion_control"] = First(p.CongestionCtrl, "bbr"),
                    ["udp_relay_mode"] = First(p.UdpRelayMode, "native"),
                    ["tls"] = new Dictionary<string, object?>
                    {
                        ["enabled"] = true, ["server_name"] = First(p.Sni, p.Server), ["alpn"] = alpn, ["insecure"] = p.AllowInsecure
                    }
                }, false);

            case Protos.WIREGUARD:
                var addrs = new List<string>();
                foreach (var a in SplitCsv(First(p.Address, "10.0.0.2/32")))
                {
                    if (a.Contains('/')) addrs.Add(a);
                    else if (IPAddress.TryParse(a, out var ip)) addrs.Add(ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"{a}/128" : $"{a}/32");
                }
                if (addrs.Count == 0) addrs.Add("10.0.0.2/32");
                var peer = new Dictionary<string, object?>
                {
                    ["address"] = p.Server, ["port"] = p.Port, ["public_key"] = p.PublicKey,
                    ["allowed_ips"] = new[] { "0.0.0.0/0", "::/0" }
                };
                if (!string.IsNullOrEmpty(p.PresharedKey)) peer["pre_shared_key"] = p.PresharedKey;
                return (new Dictionary<string, object?>
                {
                    ["type"] = "wireguard", ["tag"] = "proxy", ["address"] = addrs,
                    ["private_key"] = p.PrivateKey, ["mtu"] = Math.Max(p.Mtu, 1280),
                    ["peers"] = new[] { peer }
                }, true);

            case Protos.SSH:
                var ssh = new Dictionary<string, object?>
                {
                    ["type"] = "ssh", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port,
                    ["user"] = First(p.Username, "root")
                };
                if (!string.IsNullOrEmpty(p.Password)) ssh["password"] = p.Password;
                if (!string.IsNullOrEmpty(p.PrivateKey)) ssh["private_key"] = p.PrivateKey;
                return (ssh, false);

            case Protos.SOCKS5:
                var socks = new Dictionary<string, object?>
                {
                    ["type"] = "socks", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port, ["version"] = "5"
                };
                if (!string.IsNullOrEmpty(p.Username)) { socks["username"] = p.Username; socks["password"] = p.Password; }
                return (socks, false);

            case Protos.HTTP_PROXY:
                var http = new Dictionary<string, object?>
                {
                    ["type"] = "http", ["tag"] = "proxy", ["server"] = p.Server, ["server_port"] = p.Port
                };
                if (!string.IsNullOrEmpty(p.Username)) { http["username"] = p.Username; http["password"] = p.Password; }
                if (p.Tls) http["tls"] = new Dictionary<string, object?> { ["enabled"] = true, ["server_name"] = First(p.Sni, p.Server), ["insecure"] = p.AllowInsecure };
                return (http, false);

            default:
                throw new NotSupportedException($"Protocol {p.Protocol} is not executed directly by the bundled sing-box core.");
        }
    }

    public async Task ConnectAsync(string profileId, bool allowOverQuota = false)
    {
        var prof = _vault.Data.Profiles.FirstOrDefault(x => x.Id == profileId)?.Clone()
            ?? throw new InvalidOperationException("Profile not found.");
        if (prof.Quota.IsExhausted && !allowOverQuota)
            throw new InvalidOperationException($"QUOTA_EXHAUSTED:{prof.Name}");

        var kind = Protos.EngineKind(prof.Protocol);
        if (kind == "telegram")
        {
            OpenMtProtoInTelegram(prof);
            return;
        }
        if (kind == "unsupported-legacy")
            throw new NotSupportedException("ShadowsocksR (SSR) was abandoned upstream in 2017 and is unsupported by modern VPN engines (sing-box / Xray). Please switch to Shadowsocks 2022, VLESS, or Trojan.");
        if (kind == "unknown")
            throw new NotSupportedException($"Unsupported protocol: {prof.Protocol}");

        if (kind != "sing-box")
        {
            await ConnectExternalEngineAsync(prof, kind);
            return;
        }

        var corePath = AppPaths.SingBoxBinaryPath;
        if (!File.Exists(corePath))
            throw new FileNotFoundException($"Bundled sing-box binary missing at {corePath}");

        Disconnect();

        var mixedPort = PickFreePort(0);
        var apiPort = PickFreePort(mixedPort);
        var apiSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var elevated = IsProcessElevated();
        var prefs = _vault.Data.Preferences;
        var enableTun = prefs.FullTunnelMode && prefs.UseTunWhenAdmin && elevated;
        var enableSysProxy = prefs.FullTunnelMode && !enableTun;

        var cfgJson = JsonSerializer.Serialize(
            BuildConfig(prof, prefs, mixedPort, apiPort, apiSecret, enableTun),
            new JsonSerializerOptions { WriteIndented = true });
        var cfgPath = Path.Combine(Path.GetTempPath(), $"iranvpn-sb-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(cfgPath, cfgJson, Encoding.UTF8);

        // Strict validation via sing-box check
        var (checkCode, checkOut) = await RunHiddenAsync(corePath, $"check -c \"{cfgPath}\"", 6000);
        if (checkCode != 0)
        {
            TryDelete(cfgPath);
            var safeErr = LogRedactor.Redact(checkOut.Trim());
            Log("ERROR", "ConfigCheck", safeErr);
            throw new InvalidOperationException($"Config validation failed: {safeErr}");
        }

        var routeMode = enableTun ? "TUN (Full Tunnel)" : (enableSysProxy ? "System Proxy" : "Local Proxy Only");
        lock (_lock)
        {
            _snap = new TunnelSnapshot
            {
                Phase = "CONNECTING",
                ActiveProfileId = prof.Id,
                ActiveProfileName = prof.Name,
                ActiveProtocol = prof.Protocol,
                ActiveServer = $"{prof.Server}:{prof.Port}",
                RouteMode = routeMode,
                LocalSocksPort = mixedPort,
                ConnectedSinceMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                IsElevated = elevated
            };
        }
        OnStateChanged?.Invoke();

        var psi = new ProcessStartInfo(corePath, $"run -c \"{cfgPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start sing-box core.");
        proc.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Log("INFO", "sing-box", e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Log("WARN", "sing-box", e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        if (!await WaitPortAsync(mixedPort, 4500, proc))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            TryDelete(cfgPath);
            SetError("Core timed out opening local proxy port.");
            throw new TimeoutException("Core timed out opening local proxy port.");
        }

        var sysProxyApplied = false;
        if (enableSysProxy)
        {
            try
            {
                SystemProxyHelper.Enable("127.0.0.1", mixedPort);
                sysProxyApplied = true;
                Log("INFO", "SysProxy", $"System proxy configured -> 127.0.0.1:{mixedPort}");
            }
            catch (Exception ex)
            {
                routeMode = $"Local Proxy (127.0.0.1:{mixedPort})";
                Log("WARN", "SysProxy", $"Could not set system proxy: {ex.Message}");
            }
        }

        _vault.Update(v =>
        {
            var target = v.Profiles.FirstOrDefault(x => x.Id == prof.Id);
            if (target != null) target.LastUsedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            v.Preferences.SelectedProfileId = prof.Id;
        });

        var cts = new CancellationTokenSource();
        lock (_lock)
        {
            _proc = proc;
            _cfgFile = cfgPath;
            _mixedPort = mixedPort;
            _apiPort = apiPort;
            _apiSecret = apiSecret;
            _sysProxyOn = sysProxyApplied;
            _statsCts = cts;
            _prevRxTotal = 0;
            _prevTxTotal = 0;
            _snap.Phase = "CONNECTED";
            _snap.RouteMode = routeMode;
        }
        Log("INFO", "Tunnel", $"Connected to {prof.Name} ({prof.Protocol}) via {routeMode} [127.0.0.1:{mixedPort}]");
        OnStateChanged?.Invoke();

        _ = Task.Run(() => WatchExitAsync(proc, prof.Id));
        _ = Task.Run(() => StatsLoopAsync(cts.Token, prof.Id, mixedPort, apiPort, apiSecret));
        _ = Task.Run(() => FetchExitIpAsync(mixedPort));
    }

    private async Task WatchExitAsync(Process proc, string profileId)
    {
        try { await proc.WaitForExitAsync(); } catch { }
        bool wasSys = false;
        string cfg = "";
        lock (_lock)
        {
            if (_proc != proc) return;
            _proc = null;
            cfg = _cfgFile;
            _cfgFile = "";
            _statsCts?.Cancel();
            _statsCts = null;
            var hold = _vault.Data.Preferences.KillSwitchHold;
            if (hold)
            {
                _snap.Phase = "KILL_SWITCH_HOLD";
                _snap.RouteMode = "Kill Switch Hold";
                _snap.LastError = "Core exited unexpectedly — traffic held to prevent IP leak.";
            }
            else
            {
                wasSys = _sysProxyOn;
                _sysProxyOn = false;
                _snap.Phase = "ERROR";
                _snap.LastError = "Core exited unexpectedly.";
            }
        }
        TryDelete(cfg);
        if (wasSys) TryDisableSystemProxy();
        Log("ERROR", "Tunnel", $"Core exited unexpectedly ({profileId})");
        OnStateChanged?.Invoke();
    }

    private async Task ConnectExternalEngineAsync(VpnProfile prof, string kind)
    {
        Disconnect();
        var fullTunnel = _vault.Data.Preferences.FullTunnelMode;
        var label = kind switch
        {
            "openvpn" => "VPN Tunnel (OpenVPN)",
            "openconnect" => "VPN Tunnel (OpenConnect)",
            _ => $"OS VPN ({prof.Protocol})"
        };

        lock (_lock)
        {
            _activeEngineKind = kind;
            _prevRxTotal = 0;
            _prevTxTotal = 0;
            _snap = new TunnelSnapshot
            {
                Phase = "CONNECTING",
                ActiveProfileId = prof.Id,
                ActiveProfileName = prof.Name,
                ActiveProtocol = prof.Protocol,
                ActiveServer = $"{prof.Server}:{prof.Port}",
                RouteMode = label,
                ConnectedSinceMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                IsElevated = IsProcessElevated()
            };
        }
        OnStateChanged?.Invoke();

        try
        {
            if (kind == "openvpn")
            {
                await _ovpn.StartAsync(
                    prof,
                    fullTunnel,
                    Log,
                    (phase, detail) =>
                    {
                        lock (_lock)
                        {
                            if (_activeEngineKind != "openvpn") return;
                            if (phase == "CONNECTED")
                            {
                                _snap.Phase = "CONNECTED";
                                _snap.RouteMode = string.IsNullOrEmpty(detail) ? label : $"{label} · {detail}";
                            }
                            else _snap.Phase = phase;
                        }
                        OnStateChanged?.Invoke();
                    },
                    (rx, tx) => UpdateExternalBytes(prof.Id, rx, tx),
                    err => HandleExternalExit(kind, prof.Id, err));
            }
            else if (kind == "os-vpn")
            {
                await _osVpn.StartAsync(
                    prof,
                    fullTunnel,
                    Log,
                    (rx, tx) => UpdateExternalBytes(prof.Id, rx, tx),
                    err => HandleExternalExit(kind, prof.Id, err));
            }
            else if (kind == "openconnect")
            {
                await _openConnect.StartAsync(
                    prof,
                    Log,
                    (rx, tx) => UpdateExternalBytes(prof.Id, rx, tx),
                    err => HandleExternalExit(kind, prof.Id, err));
            }
        }
        catch (Exception ex)
        {
            Disconnect();
            SetError(ex.Message);
            throw;
        }

        _vault.Update(v =>
        {
            var target = v.Profiles.FirstOrDefault(x => x.Id == prof.Id);
            if (target != null) target.LastUsedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            v.Preferences.SelectedProfileId = prof.Id;
        });

        lock (_lock)
        {
            if (_activeEngineKind == kind)
            {
                _snap.Phase = "CONNECTED";
                if (string.IsNullOrWhiteSpace(_snap.RouteMode)) _snap.RouteMode = label;
            }
        }
        Log("INFO", "Tunnel", $"Connected to {prof.Name} ({prof.Protocol}) via {label}");
        OnStateChanged?.Invoke();
        _ = Task.Run(async () =>
        {
            var ip = await SpeedTestService.FetchExitIpAsync("");
            if (!string.IsNullOrEmpty(ip))
            {
                lock (_lock) if (_activeEngineKind == kind) _snap.ExitIp = ip;
                OnStateChanged?.Invoke();
            }
        });
    }

    private void UpdateExternalBytes(string profileId, long rxTotal, long txTotal)
    {
        long dRx, dTx;
        lock (_lock)
        {
            if (_snap.Phase != "CONNECTED" || _snap.ActiveProfileId != profileId) return;
            dRx = Math.Max(0, rxTotal - _prevRxTotal);
            dTx = Math.Max(0, txTotal - _prevTxTotal);
            _prevRxTotal = rxTotal;
            _prevTxTotal = txTotal;
            _snap.RxBytes = rxTotal;
            _snap.TxBytes = txTotal;
            _snap.RxBytesPerSec = dRx;
            _snap.TxBytesPerSec = dTx;
            _snap.RxHistory.Add(dRx);
            if (_snap.RxHistory.Count > 32) _snap.RxHistory.RemoveAt(0);
            _snap.TxHistory.Add(dTx);
            if (_snap.TxHistory.Count > 32) _snap.TxHistory.RemoveAt(0);
        }
        if (dRx > 0 || dTx > 0) RecordTrafficDelta(profileId, dRx, dTx);
        OnStateChanged?.Invoke();
    }

    private void HandleExternalExit(string kind, string profileId, string reason)
    {
        lock (_lock)
        {
            if (_activeEngineKind != kind || _snap.ActiveProfileId != profileId) return;
            _activeEngineKind = "none";
            _snap.Phase = _vault.Data.Preferences.KillSwitchHold ? "KILL_SWITCH_HOLD" : "ERROR";
            _snap.RouteMode = _vault.Data.Preferences.KillSwitchHold ? "Kill Switch Hold" : "Direct";
            _snap.LastError = LogRedactor.Redact(reason);
        }
        Log("ERROR", "Tunnel", reason);
        OnStateChanged?.Invoke();
    }

    private void OpenMtProtoInTelegram(VpnProfile prof)
    {
        var port = prof.Port > 0 ? prof.Port : 443;
        var uri = $"tg://proxy?server={Uri.EscapeDataString(prof.Server)}&port={port}&secret={Uri.EscapeDataString(prof.Secret)}";
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                Process.Start(new ProcessStartInfo("xdg-open", uri) { UseShellExecute = false, CreateNoWindow = true });
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                Process.Start(new ProcessStartInfo("open", uri) { UseShellExecute = false, CreateNoWindow = true });
            else
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

            Log("INFO", "MTProto", $"Opened Telegram proxy {prof.Server}:{port} in native Telegram client.");
            OnAlert?.Invoke("Opened in Telegram — MTProto only proxies Telegram traffic, not system traffic.");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not open Telegram app for MTProto ({ex.Message}). Copy this link into Telegram: {uri}");
        }
    }

    public void Disconnect()
    {
        CancellationTokenSource? cts;
        Process? proc;
        string cfg;
        bool wasSys;
        string prevKind;
        lock (_lock)
        {
            prevKind = _activeEngineKind;
            _activeEngineKind = "none";
            cts = _statsCts; _statsCts = null;
            proc = _proc; _proc = null;
            cfg = _cfgFile; _cfgFile = "";
            wasSys = _sysProxyOn; _sysProxyOn = false;
            _mixedPort = 0; _apiPort = 0;
            _snap = new TunnelSnapshot { IsElevated = IsProcessElevated() };
        }
        cts?.Cancel();
        if (proc != null)
        {
            try { proc.Kill(entireProcessTree: true); proc.WaitForExit(1500); } catch { }
            try { proc.Dispose(); } catch { }
        }
        if (prevKind == "openvpn" || _ovpn.IsRunning) _ovpn.Stop();
        if (prevKind == "os-vpn" || _osVpn.IsRunning) _osVpn.Stop();
        if (prevKind == "openconnect" || _openConnect.IsRunning) _openConnect.Stop();
        TryDelete(cfg);
        if (wasSys) TryDisableSystemProxy();
        OnStateChanged?.Invoke();
    }

    private async Task StatsLoopAsync(CancellationToken ct, string profileId, int mixedPort, int apiPort, string apiSecret)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
        var tick = 0;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct); } catch { break; }
            tick++;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{apiPort}/connections");
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiSecret);
                using var resp = await http.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                    var dl = doc.RootElement.TryGetProperty("downloadTotal", out var dlEl) ? dlEl.GetInt64() : 0;
                    var ul = doc.RootElement.TryGetProperty("uploadTotal", out var ulEl) ? ulEl.GetInt64() : 0;
                    long dRx, dTx;
                    lock (_lock)
                    {
                        dRx = Math.Max(0, dl - _prevRxTotal);
                        dTx = Math.Max(0, ul - _prevTxTotal);
                        _prevRxTotal = dl;
                        _prevTxTotal = ul;
                        _snap.RxBytes = dl;
                        _snap.TxBytes = ul;
                        _snap.RxBytesPerSec = dRx;
                        _snap.TxBytesPerSec = dTx;
                        _snap.RxHistory.Add(dRx);
                        if (_snap.RxHistory.Count > 32) _snap.RxHistory.RemoveAt(0);
                        _snap.TxHistory.Add(dTx);
                        if (_snap.TxHistory.Count > 32) _snap.TxHistory.RemoveAt(0);
                    }
                    if (dRx > 0 || dTx > 0) RecordTrafficDelta(profileId, dRx, dTx);
                }
            }
            catch { }

            if (tick % 8 == 1)
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    using var tcp = new TcpClient();
                    await tcp.ConnectAsync("127.0.0.1", mixedPort, ct);
                    sw.Stop();
                    lock (_lock) _snap.LatencyMs = sw.ElapsedMilliseconds;
                }
                catch { }
            }
            OnStateChanged?.Invoke();
        }
    }

    private void RecordTrafficDelta(string profileId, long dRx, long dTx)
    {
        string? warnMsg = null, limitMsg = null;
        _vault.Update(v =>
        {
            var p = v.Profiles.FirstOrDefault(x => x.Id == profileId);
            if (p == null) return;
            p.Quota.UsedRxBytes += dRx;
            p.Quota.UsedTxBytes += dTx;
            if (p.Quota.Enabled && p.Quota.LimitBytes > 0)
            {
                if (!p.Quota.WarnedThisCycle && p.Quota.IsNearLimit)
                {
                    p.Quota.WarnedThisCycle = true;
                    var pct = (int)(p.Quota.UsedTotalBytes * 100.0 / p.Quota.LimitBytes);
                    warnMsg = $"Data warning ({p.Name}): {pct}% of {p.Quota.LimitValue:0.#} {p.Quota.Unit} used";
                }
                if (!p.Quota.LimitReached && p.Quota.UsedTotalBytes >= p.Quota.LimitBytes)
                {
                    p.Quota.LimitReached = true;
                    limitMsg = $"Data limit reached ({p.Name}): {p.Quota.LimitValue:0.#} {p.Quota.Unit}. Stopped automatically.";
                }
            }
        });
        if (warnMsg != null) { Log("WARN", "Quota", warnMsg); OnAlert?.Invoke(warnMsg); }
        if (limitMsg != null) { Log("ERROR", "Quota", limitMsg); OnAlert?.Invoke(limitMsg); Task.Run(() => StopForQuotaHold(limitMsg)); }
    }

    private void StopForQuotaHold(string msg)
    {
        if (!_vault.Data.Preferences.KillSwitchHold)
        {
            Disconnect();
            SetError(msg);
            return;
        }
        CancellationTokenSource? cts;
        Process? proc;
        string cfg;
        lock (_lock)
        {
            _activeEngineKind = "none";
            cts = _statsCts; _statsCts = null;
            proc = _proc; _proc = null;
            cfg = _cfgFile; _cfgFile = "";
            _mixedPort = 0;
            _snap.Phase = "KILL_SWITCH_HOLD";
            _snap.RouteMode = "Kill Switch Hold";
            _snap.LastError = msg;
        }
        cts?.Cancel();
        if (proc != null) { try { proc.Kill(entireProcessTree: true); } catch { } }
        _ovpn.Stop();
        _osVpn.Stop();
        _openConnect.Stop();
        TryDelete(cfg);
        OnStateChanged?.Invoke();
    }

    private async Task FetchExitIpAsync(int mixedPort)
    {
        var ip = await SpeedTestService.FetchExitIpAsync($"127.0.0.1:{mixedPort}");
        if (!string.IsNullOrEmpty(ip))
        {
            lock (_lock)
            {
                if (_snap.Phase == "CONNECTED") _snap.ExitIp = ip;
            }
            Log("INFO", "ExitIP", $"Verified exit IP: {ip}");
            OnStateChanged?.Invoke();
        }
    }

    public async Task<(long? latencyMs, string probeType, bool ok, string detail)> ProbeProfileAsync(VpnProfile p, bool tunnelHealth, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(p.Server) || p.Port <= 0)
            return (null, "NONE", false, "Missing server/port");

        if (tunnelHealth && p.Protocol == Protos.SOCKS5)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                using var tcp = new TcpClient();
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(4000);
                await tcp.ConnectAsync(p.Server, p.Port, timeoutCts.Token);
                var s = tcp.GetStream();
                byte[] greet = string.IsNullOrEmpty(p.Username) ? [0x05, 0x01, 0x00] : [0x05, 0x02, 0x00, 0x02];
                await s.WriteAsync(greet, timeoutCts.Token);
                var rep = new byte[2];
                await s.ReadExactlyAsync(rep, timeoutCts.Token);
                if (rep[0] != 0x05 || rep[1] == 0xFF) return (null, "SOCKS5", false, "SOCKS5 rejected");
                if (rep[1] == 0x02)
                {
                    var uBytes = Encoding.UTF8.GetBytes(p.Username);
                    var pBytes = Encoding.UTF8.GetBytes(p.Password);
                    var auth = new byte[3 + uBytes.Length + pBytes.Length];
                    auth[0] = 0x01; auth[1] = (byte)uBytes.Length;
                    Buffer.BlockCopy(uBytes, 0, auth, 2, uBytes.Length);
                    auth[2 + uBytes.Length] = (byte)pBytes.Length;
                    Buffer.BlockCopy(pBytes, 0, auth, 3 + uBytes.Length, pBytes.Length);
                    await s.WriteAsync(auth, timeoutCts.Token);
                    var ar = new byte[2];
                    await s.ReadExactlyAsync(ar, timeoutCts.Token);
                    if (ar[1] != 0x00) return (null, "SOCKS5", false, "Auth failed");
                }
                sw.Stop();
                return (sw.ElapsedMilliseconds, "SOCKS5", true, "SOCKS5 handshake OK");
            }
            catch (Exception ex) { return (null, "SOCKS5", false, ex.Message); }
        }

        if (tunnelHealth && Protos.IsCoreConnectable(p.Protocol) && File.Exists(AppPaths.SingBoxBinaryPath))
        {
            try
            {
                var json = JsonSerializer.Serialize(BuildConfig(p, new AppPreferences(), PickFreePort(0), PickFreePort(0), "chk", false));
                var tf = Path.Combine(Path.GetTempPath(), $"iranvpn-chk-{Guid.NewGuid():N}.json");
                await File.WriteAllTextAsync(tf, json, ct);
                var (code, output) = await RunHiddenAsync(AppPaths.SingBoxBinaryPath, $"check -c \"{tf}\"", 5000);
                TryDelete(tf);
                if (code != 0) return (null, "TUNNEL", false, "Config invalid: " + LogRedactor.Redact(output));
            }
            catch (Exception ex) { return (null, "TUNNEL", false, ex.Message); }
        }

        try
        {
            var sw = Stopwatch.StartNew();
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(4000);
            await tcp.ConnectAsync(p.Server, p.Port, timeoutCts.Token);
            sw.Stop();
            var ms = sw.ElapsedMilliseconds;
            return (ms, tunnelHealth ? "TunnelCheck" : "TCP", true, tunnelHealth ? $"Config valid · TCP {ms}ms" : $"TCP {ms}ms");
        }
        catch (OperationCanceledException) { return (null, "TCP", false, "Timeout"); }
        catch { return (null, "TCP", false, "Unreachable"); }
    }

    public void StartBatchPing(List<string> ids, Action? onTick = null)
    {
        StopBatchPing();
        var cts = new CancellationTokenSource();
        lock (_lock) { _batchCts = cts; _batchRunning = true; _batchDone = 0; _batchTotal = ids.Count; }

        _ = Task.Run(async () =>
        {
            using var sem = new SemaphoreSlim(4);
            var tasks = ids.Select(async id =>
            {
                var prof = _vault.Data.Profiles.FirstOrDefault(x => x.Id == id)?.Clone();
                if (prof == null)
                {
                    lock (_lock) _batchDone++;
                    onTick?.Invoke();
                    return;
                }
                try { await sem.WaitAsync(cts.Token); } catch { return; }
                try
                {
                    var (ms, ptype, ok, detail) = await ProbeProfileAsync(prof, false, cts.Token);
                    _vault.Update(v =>
                    {
                        var t = v.Profiles.FirstOrDefault(x => x.Id == id);
                        if (t == null) return;
                        t.LastLatencyMs = ok ? ms : null;
                        t.LastTestFailed = !ok;
                        t.LastProbeType = ptype;
                        t.LastTestDetail = detail;
                        t.LastTestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    });
                }
                finally
                {
                    sem.Release();
                    lock (_lock) _batchDone++;
                    onTick?.Invoke();
                }
            });
            try { await Task.WhenAll(tasks); } catch { }
            lock (_lock) { _batchRunning = false; _batchCts = null; }
            onTick?.Invoke();
        });
    }

    public void StopBatchPing()
    {
        lock (_lock) { _batchCts?.Cancel(); _batchCts = null; _batchRunning = false; }
    }

    private void SetError(string msg)
    {
        lock (_lock) { _snap.Phase = "ERROR"; _snap.LastError = LogRedactor.Redact(msg); }
        OnStateChanged?.Invoke();
    }

    internal static int PickFreePort(int exclude)
    {
        for (int i = 0; i < 6; i++)
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            if (p != exclude) return p;
        }
        return 10808;
    }

    private static async Task<bool> WaitPortAsync(int port, int timeoutMs, Process proc)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (proc.HasExited) return false;
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", port);
                return true;
            }
            catch { await Task.Delay(120); }
        }
        return false;
    }

    private static async Task<(int code, string output)> RunHiddenAsync(string file, string args, int timeoutMs)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Cannot start {file}");
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); } catch { try { p.Kill(); } catch { } }
        return (p.HasExited ? p.ExitCode : -1, await so + "\n" + await se);
    }

    private static void TryDelete(string path)
    {
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
            try { File.Delete(path); } catch { }
    }

    private static void TryDisableSystemProxy()
    {
        try { SystemProxyHelper.Disable(); } catch { }
    }

    public static bool IsProcessElevated()
    {
        if (OperatingSystem.IsWindows())
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        return Environment.UserName == "root";
    }

    public void Dispose() => Disconnect();
}

internal static class SystemProxyHelper
{
    private const int InternetOptionSettingsChanged = 39;
    private const int InternetOptionRefresh = 37;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOptionW(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    public static void Enable(string host, int port)
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true)
                ?? throw new InvalidOperationException("Internet Settings registry key unavailable");
            key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            key.SetValue("ProxyServer", $"{host}:{port}", RegistryValueKind.String);
            key.SetValue("ProxyOverride", "localhost;127.*;10.*;172.16.*;192.168.*;<local>", RegistryValueKind.String);
            InternetSetOptionW(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOptionW(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }
        else if (OperatingSystem.IsMacOS())
        {
            var services = GetMacServices();
            foreach (var svc in services)
            {
                ExecQuiet("networksetup", $"-setwebproxy \"{svc}\" {host} {port}");
                ExecQuiet("networksetup", $"-setsecurewebproxy \"{svc}\" {host} {port}");
                ExecQuiet("networksetup", $"-setsocksfirewallproxy \"{svc}\" {host} {port}");
                ExecQuiet("networksetup", $"-setproxybypassdomains \"{svc}\" localhost 127.0.0.1 ::1");
            }
        }
        else
        {
            ExecQuiet("gsettings", "set org.gnome.system.proxy mode manual", throwOnMissing: true);
            ExecQuiet("gsettings", $"set org.gnome.system.proxy.http host {host}");
            ExecQuiet("gsettings", $"set org.gnome.system.proxy.http port {port}");
            ExecQuiet("gsettings", $"set org.gnome.system.proxy.https host {host}");
            ExecQuiet("gsettings", $"set org.gnome.system.proxy.https port {port}");
            ExecQuiet("gsettings", $"set org.gnome.system.proxy.socks host {host}");
            ExecQuiet("gsettings", $"set org.gnome.system.proxy.socks port {port}");
        }
    }

    public static void Disable()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
            key?.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            InternetSetOptionW(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOptionW(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }
        else if (OperatingSystem.IsMacOS())
        {
            foreach (var svc in GetMacServices())
            {
                ExecQuiet("networksetup", $"-setwebproxystate \"{svc}\" off");
                ExecQuiet("networksetup", $"-setsecurewebproxystate \"{svc}\" off");
                ExecQuiet("networksetup", $"-setsocksfirewallproxystate \"{svc}\" off");
            }
        }
        else
        {
            ExecQuiet("gsettings", "set org.gnome.system.proxy mode none");
        }
    }

    private static List<string> GetMacServices()
    {
        var list = new List<string>();
        try
        {
            var psi = new ProcessStartInfo("networksetup", "-listallnetworkservices")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using var p = Process.Start(psi);
            if (p != null)
            {
                var txt = p.StandardOutput.ReadToEnd();
                p.WaitForExit(2000);
                foreach (var ln in txt.Split('\n'))
                {
                    var t = ln.Trim();
                    if (string.IsNullOrEmpty(t) || t.StartsWith("An asterisk") || t.StartsWith('*')) continue;
                    if (t.Contains("Wi-Fi") || t.Contains("Ethernet") || t.Contains("USB")) list.Add(t);
                }
            }
        }
        catch { }
        if (list.Count == 0) list.Add("Wi-Fi");
        return list;
    }

    private static void ExecQuiet(string cmd, string args, bool throwOnMissing = false)
    {
        try
        {
            var psi = new ProcessStartInfo(cmd, args) { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            p?.WaitForExit(2500);
        }
        catch
        {
            if (throwOnMissing) throw;
        }
    }
}
