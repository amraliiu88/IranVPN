using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IranVPN;

public sealed record ImportItem(
    string Status, // IMPORTED, DUPLICATE, INCOMPLETE, INVALID, INCOMPATIBLE, SUBSCRIPTION
    string Protocol,
    string Name,
    string Reason = "",
    string Url = "",
    string[]? MissingFields = null,
    VpnProfile? Profile = null);

public sealed class BatchImportReport
{
    public List<ImportItem> Items { get; } = [];
    public int Imported { get; set; }
    public int Duplicates { get; set; }
    public int Incomplete { get; set; }
    public int Invalid { get; set; }
    public int Incompatible { get; set; }
    public int Subscriptions { get; set; }
}

public sealed record SubscriptionMeta(
    string Body,
    long? ServerUsed,
    long? ServerTotal,
    long? ServerExpire);

public static class ConfigParser
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly HttpClient SubHttp = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public static byte[] DecodeBase64Loose(string s)
    {
        var clean = s.Trim().Replace('-', '+').Replace('_', '/');
        var mod = clean.Length % 4;
        if (mod != 0) clean += new string('=', 4 - mod);
        return Convert.FromBase64String(clean);
    }

    public static string Fingerprint(VpnProfile p)
    {
        var raw = $"{p.Protocol}|{p.Server.Trim().ToLowerInvariant()}|{p.Port}|{p.Uuid}|{p.Username}|{p.Password}|{p.Secret}|{p.PublicKey}|{p.Path}";
        var sum = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(sum).ToLowerInvariant();
    }

    public static BatchImportReport ParseBatch(string rawText, IEnumerable<VpnProfile> existing)
    {
        var report = new BatchImportReport();
        var seen = new HashSet<string>(existing.Select(Fingerprint), StringComparer.OrdinalIgnoreCase);

        var trim = (rawText ?? "").Trim();
        if (string.IsNullOrEmpty(trim)) return report;

        // Honest rejection of proprietary encrypted NPV containers
        if (trim.StartsWith("npvs1:", StringComparison.OrdinalIgnoreCase))
        {
            Append(report, new ImportItem("INCOMPATIBLE", "", "NPV Encrypted File",
                "Encrypted npvs1: containers cannot be decoded without proprietary NPV key."), seen);
            return report;
        }

        // 1. JSON backup / array / single profile / open NPV JSON
        if (trim.StartsWith('{') || trim.StartsWith('['))
        {
            if (TryParseJson(trim, out var items))
            {
                foreach (var it in items) Append(report, it, seen);
                return report;
            }
        }

        // 2. WireGuard INI (.conf)
        if (trim.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) &&
            trim.Contains("[Peer]", StringComparison.OrdinalIgnoreCase))
        {
            Append(report, ParseWireGuardConf(trim), seen);
            return report;
        }

        // 3. OpenVPN (.ovpn)
        if (trim.Contains("remote ", StringComparison.OrdinalIgnoreCase) &&
            (trim.Contains("<ca>", StringComparison.OrdinalIgnoreCase) ||
             trim.Contains("client", StringComparison.OrdinalIgnoreCase) ||
             trim.Contains("dev tun", StringComparison.OrdinalIgnoreCase) ||
             trim.Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase) ||
             trim.Contains("cipher ", StringComparison.OrdinalIgnoreCase)))
        {
            Append(report, ParseOvpn(trim), seen);
            return report;
        }

        // 4. Whole-blob Base64 subscription decode
        if (!trim.Contains("://", StringComparison.Ordinal) && !trim.Contains('\n') && trim.Length > 20)
        {
            try
            {
                var ds = Encoding.UTF8.GetString(DecodeBase64Loose(trim)).Trim();
                if (ds.Contains("://", StringComparison.Ordinal))
                    trim = ds;
            }
            catch { }
        }

        // 5. Line-by-line URI parse
        foreach (var rawLine in trim.Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            Append(report, ParseSingleLine(line), seen);
        }
        return report;
    }

    private static void Append(BatchImportReport report, ImportItem it, HashSet<string> seen)
    {
        if (it.Status == "IMPORTED" && it.Profile != null)
        {
            var fp = Fingerprint(it.Profile);
            if (!seen.Add(fp))
            {
                report.Duplicates++;
                report.Items.Add(new ImportItem("DUPLICATE", it.Profile.Protocol, it.Profile.Name, "Already exists in vault"));
                return;
            }
            report.Imported++;
        }
        else
        {
            switch (it.Status)
            {
                case "INCOMPLETE": report.Incomplete++; break;
                case "INVALID": report.Invalid++; break;
                case "INCOMPATIBLE": report.Incompatible++; break;
                case "SUBSCRIPTION": report.Subscriptions++; break;
            }
        }
        report.Items.Add(it);
    }

    private static bool TryParseJson(string trim, out List<ImportItem> items)
    {
        items = [];
        try
        {
            if (trim.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(trim);
                var root = doc.RootElement;
                if (root.TryGetProperty("profiles", out var profs) && profs.ValueKind == JsonValueKind.Array)
                {
                    var vault = JsonSerializer.Deserialize<VaultData>(trim, JsonOpts);
                    if (vault?.Profiles?.Count > 0)
                    {
                        foreach (var p in vault.Profiles)
                        {
                            NormalizeProfile(p);
                            items.Add(new ImportItem("IMPORTED", p.Protocol, p.Name, Profile: p));
                        }
                        return true;
                    }
                }
                if (root.TryGetProperty("protocol", out _) && root.TryGetProperty("server", out _))
                {
                    var p = JsonSerializer.Deserialize<VpnProfile>(trim, JsonOpts);
                    if (p != null && !string.IsNullOrWhiteSpace(p.Protocol) && !string.IsNullOrWhiteSpace(p.Server))
                    {
                        NormalizeProfile(p);
                        items.Add(new ImportItem("IMPORTED", p.Protocol, p.Name, Profile: p));
                        return true;
                    }
                }
                if (root.TryGetProperty("uri", out var uriProp) && uriProp.ValueKind == JsonValueKind.String)
                {
                    var s = uriProp.GetString() ?? "";
                    if (s.Contains("://", StringComparison.Ordinal))
                    {
                        items.Add(ParseSingleLine(s));
                        return true;
                    }
                }
            }
            else if (trim.StartsWith('['))
            {
                var arr = JsonSerializer.Deserialize<List<VpnProfile>>(trim, JsonOpts);
                if (arr != null && arr.Count > 0 && !string.IsNullOrWhiteSpace(arr[0].Protocol))
                {
                    foreach (var p in arr)
                    {
                        NormalizeProfile(p);
                        items.Add(new ImportItem("IMPORTED", p.Protocol, p.Name, Profile: p));
                    }
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static void NormalizeProfile(VpnProfile p)
    {
        if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N")[..16];
        if (string.IsNullOrWhiteSpace(p.Group)) p.Group = "Default";
        p.Quota ??= new DataQuota();
        if (string.IsNullOrWhiteSpace(p.Quota.Unit)) p.Quota.Unit = "GB";
        if (p.CreatedAt == 0) p.CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        p.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    public static ImportItem ParseSingleLine(string line)
    {
        var lower = line.ToLowerInvariant();
        if (lower.StartsWith("npvs1:"))
            return new ImportItem("INCOMPATIBLE", "", "NPV Encrypted", "Encrypted npvs1: format is proprietary and not supported.");
        if (lower.StartsWith("npvo1:") || lower.StartsWith("npvt1:"))
        {
            try
            {
                var ds = Encoding.UTF8.GetString(DecodeBase64Loose(line[6..])).Trim();
                if (ds.Contains("://", StringComparison.Ordinal)) return ParseSingleLine(ds);
                if (TryParseJson(ds, out var its) && its.Count > 0) return its[0];
            }
            catch { }
            return new ImportItem("INVALID", "", "NPV", "Malformed NPVO1/NPVT1 payload.");
        }
        if (lower.StartsWith("vless://")) return ParseVless(line);
        if (lower.StartsWith("vmess://")) return ParseVmess(line);
        if (lower.StartsWith("trojan://")) return ParseTrojan(line);
        if (lower.StartsWith("ss://")) return ParseSs(line);
        if (lower.StartsWith("ssr://"))
            return new ImportItem("INCOMPATIBLE", Protos.SSR, "ShadowsocksR", "ShadowsocksR is deprecated/unmaintained and not executed by sing-box 1.14.");
        if (lower.StartsWith("hy2://") || lower.StartsWith("hysteria2://")) return ParseHy2(line);
        if (lower.StartsWith("tuic://")) return ParseTuic(line);
        if (lower.StartsWith("wireguard://") || lower.StartsWith("wg://")) return ParseWireGuardUri(line);
        if (lower.StartsWith("openvpn://") || lower.StartsWith("ovpn://")) return ParseOsVpnUri(line, Protos.OPENVPN);
        if (lower.StartsWith("sstp://")) return ParseOsVpnUri(line, Protos.SSTP);
        if (lower.StartsWith("l2tp://")) return ParseOsVpnUri(line, Protos.L2TP_IPSEC);
        if (lower.StartsWith("ikev2://")) return ParseOsVpnUri(line, Protos.IKEV2);
        if (lower.StartsWith("openconnect://") || lower.StartsWith("cisco://") || lower.StartsWith("anyconnect://")) return ParseOsVpnUri(line, Protos.OPENCONNECT);
        if (lower.StartsWith("pptp://")) return ParseOsVpnUri(line, Protos.PPTP);
        if (lower.StartsWith("ssh://")) return ParseSsh(line);
        if (lower.StartsWith("socks5://") || lower.StartsWith("socks://") || lower.StartsWith("socks5h://")) return ParseSocksUri(line);
        if ((lower.StartsWith("http://") || lower.StartsWith("https://")) && line.Contains('@')) return ParseHttpProxyUri(line);
        if (lower.StartsWith("https://t.me/proxy") || lower.StartsWith("http://t.me/proxy") || lower.StartsWith("tg://proxy")) return ParseTelegramMtProto(line);
        if (lower.StartsWith("https://t.me/socks") || lower.StartsWith("http://t.me/socks") || lower.StartsWith("tg://socks")) return ParseTelegramSocks(line);
        if (lower.StartsWith("https://"))
            return new ImportItem("SUBSCRIPTION", "", "HTTPS Subscription", Url: line);
        if (lower.StartsWith("http://"))
            return new ImportItem("INVALID", "", "HTTP Subscription", "Insecure HTTP subscription URLs are rejected; use HTTPS.");
        return new ImportItem("INVALID", "", "", "Unrecognized config format or URI scheme.");
    }

    private static VpnProfile MakeBase(string proto, string name, string server, int port)
    {
        var srv = server.Trim();
        var nm = string.IsNullOrWhiteSpace(name) ? $"{proto} {srv}" : name.Trim();
        return new VpnProfile
        {
            Name = nm,
            Group = "Default",
            Protocol = proto,
            Server = srv,
            Port = port,
            Tls = true,
            Quota = new DataQuota { Unit = "GB", WarningPercent = 80, LimitValue = 50 }
        };
    }

    private static int ParsePort(string? s, int def) =>
        int.TryParse((s ?? "").Trim(), out var p) && p is > 0 and <= 65535 ? p : def;

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var q = query.TrimStart('?');
        if (string.IsNullOrEmpty(q)) return dict;
        foreach (var pair in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx < 0) dict[Uri.UnescapeDataString(pair.Replace('+', ' '))] = "";
            else
            {
                var k = Uri.UnescapeDataString(pair[..idx].Replace('+', ' '));
                var v = Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
                dict[k] = v;
            }
        }
        return dict;
    }

    private static string Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : "";

    private static (string user, string pass) ParseUserInfo(Uri u)
    {
        if (string.IsNullOrEmpty(u.UserInfo)) return ("", "");
        var idx = u.UserInfo.IndexOf(':');
        if (idx < 0) return (Uri.UnescapeDataString(u.UserInfo), "");
        return (Uri.UnescapeDataString(u.UserInfo[..idx]), Uri.UnescapeDataString(u.UserInfo[(idx + 1)..]));
    }

    private static string UnescapeFragment(Uri u) =>
        string.IsNullOrEmpty(u.Fragment) ? "" : Uri.UnescapeDataString(u.Fragment.TrimStart('#').Replace('+', ' '));

    private static ImportItem ParseVless(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.VLESS, "", "Malformed vless:// URI");
        var q = ParseQuery(u.Query);
        var (user, _) = ParseUserInfo(u);
        var p = MakeBase(Protos.VLESS, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 443);
        p.Uuid = user;
        var sec = Get(q, "security").ToLowerInvariant();
        p.Tls = sec is "tls" or "reality" or "xtls";
        p.Transport = string.IsNullOrEmpty(Get(q, "type")) ? "tcp" : Get(q, "type").ToLowerInvariant();
        p.Sni = Get(q, "sni");
        p.Host = Get(q, "host");
        p.Path = Get(q, "path");
        p.ServiceName = Get(q, "serviceName");
        p.Fingerprint = Get(q, "fp");
        p.Alpn = Get(q, "alpn");
        p.Flow = Get(q, "flow");
        p.PublicKey = Get(q, "pbk");
        p.ShortId = Get(q, "sid");
        p.AllowInsecure = Get(q, "allowInsecure") == "1" || Get(q, "allowInsecure").Equals("true", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(p.Uuid))
            return new ImportItem("INCOMPLETE", Protos.VLESS, p.Name, "Missing UUID", MissingFields: ["uuid"], Profile: p);
        return new ImportItem("IMPORTED", Protos.VLESS, p.Name, Profile: p);
    }

    private static ImportItem ParseVmess(string line)
    {
        var body = line["vmess://".Length..];
        var hashIdx = body.IndexOf('#');
        if (hashIdx >= 0) body = body[..hashIdx];
        try
        {
            var json = Encoding.UTF8.GetString(DecodeBase64Loose(body));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string Str(string k)
            {
                if (!root.TryGetProperty(k, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "";
                return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : el.ToString();
            }
            var server = Str("add");
            if (string.IsNullOrEmpty(server))
                return new ImportItem("INVALID", Protos.VMESS, "", "Missing server address (add)");
            var p = MakeBase(Protos.VMESS, Str("ps"), server, ParsePort(Str("port"), 443));
            p.Uuid = Str("id");
            p.Method = string.IsNullOrEmpty(Str("scy")) ? "auto" : Str("scy");
            p.Transport = string.IsNullOrEmpty(Str("net")) ? "tcp" : Str("net").ToLowerInvariant();
            p.Tls = Str("tls").Equals("tls", StringComparison.OrdinalIgnoreCase);
            p.Sni = Str("sni");
            p.Host = Str("host");
            p.Path = Str("path");
            p.Alpn = Str("alpn");
            p.Fingerprint = Str("fp");
            if (string.IsNullOrEmpty(p.Uuid))
                return new ImportItem("INCOMPLETE", Protos.VMESS, p.Name, "Missing UUID", MissingFields: ["uuid"], Profile: p);
            return new ImportItem("IMPORTED", Protos.VMESS, p.Name, Profile: p);
        }
        catch
        {
            return new ImportItem("INVALID", Protos.VMESS, "", "Invalid Base64/JSON inside vmess://");
        }
    }

    private static ImportItem ParseTrojan(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.TROJAN, "", "Malformed trojan:// URI");
        var q = ParseQuery(u.Query);
        var (pw, _) = ParseUserInfo(u);
        var p = MakeBase(Protos.TROJAN, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 443);
        p.Password = pw;
        p.Tls = !Get(q, "security").Equals("none", StringComparison.OrdinalIgnoreCase);
        p.Transport = string.IsNullOrEmpty(Get(q, "type")) ? "tcp" : Get(q, "type").ToLowerInvariant();
        p.Sni = Get(q, "sni");
        p.Host = Get(q, "host");
        p.Path = Get(q, "path");
        p.ServiceName = Get(q, "serviceName");
        p.Fingerprint = Get(q, "fp");
        p.Alpn = Get(q, "alpn");
        p.AllowInsecure = Get(q, "allowInsecure") == "1" || Get(q, "allowInsecure").Equals("true", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(p.Password))
            return new ImportItem("INCOMPLETE", Protos.TROJAN, p.Name, "Missing password", MissingFields: ["password"], Profile: p);
        return new ImportItem("IMPORTED", Protos.TROJAN, p.Name, Profile: p);
    }

    private static ImportItem ParseSs(string line)
    {
        var rest = line["ss://".Length..];
        var name = "";
        var hi = rest.IndexOf('#');
        if (hi >= 0) { name = Uri.UnescapeDataString(rest[(hi + 1)..].Replace('+', ' ')); rest = rest[..hi]; }
        var qi = rest.IndexOf('?');
        if (qi >= 0) rest = rest[..qi];

        string method = "", password = "", host = "";
        int port = 8388;
        if (rest.Contains('@'))
        {
            var parts = rest.Split('@', 2);
            var userPart = parts[0];
            try
            {
                var dec = Encoding.UTF8.GetString(DecodeBase64Loose(userPart));
                if (dec.Contains(':')) userPart = dec;
            }
            catch
            {
                var un = Uri.UnescapeDataString(userPart);
                if (un.Contains(':')) userPart = un;
            }
            var mp = userPart.Split(':', 2);
            if (mp.Length == 2) { method = mp[0]; password = mp[1]; }
            if (!Uri.TryCreate("ss://" + parts[1], UriKind.Absolute, out var u2))
                return new ImportItem("INVALID", Protos.SHADOWSOCKS, "", "Malformed ss:// host:port");
            host = u2.Host;
            port = u2.Port > 0 ? u2.Port : 8388;
        }
        else
        {
            string inner;
            try { inner = Encoding.UTF8.GetString(DecodeBase64Loose(rest)); }
            catch { return new ImportItem("INVALID", Protos.SHADOWSOCKS, "", "Malformed Base64 ss:// URI"); }
            var at = inner.LastIndexOf('@');
            if (at < 0) return new ImportItem("INVALID", Protos.SHADOWSOCKS, "", "Missing @ in decoded ss://");
            var mp = inner[..at].Split(':', 2);
            if (mp.Length == 2) { method = mp[0]; password = mp[1]; }
            if (!Uri.TryCreate("ss://" + inner[(at + 1)..], UriKind.Absolute, out var u2))
                return new ImportItem("INVALID", Protos.SHADOWSOCKS, "", "Invalid ss:// endpoint");
            host = u2.Host;
            port = u2.Port > 0 ? u2.Port : 8388;
        }
        if (string.IsNullOrEmpty(host))
            return new ImportItem("INVALID", Protos.SHADOWSOCKS, "", "Missing server host");
        var p = MakeBase(Protos.SHADOWSOCKS, name, host, port);
        p.Tls = false;
        p.Method = method;
        p.Password = password;
        if (string.IsNullOrEmpty(p.Method) || string.IsNullOrEmpty(p.Password))
            return new ImportItem("INCOMPLETE", Protos.SHADOWSOCKS, p.Name, "Missing method or password", MissingFields: ["method", "password"], Profile: p);
        return new ImportItem("IMPORTED", Protos.SHADOWSOCKS, p.Name, Profile: p);
    }

    private static ImportItem ParseHy2(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.HYSTERIA2, "", "Malformed hy2:// URI");
        var q = ParseQuery(u.Query);
        var (u1, u2) = ParseUserInfo(u);
        var p = MakeBase(Protos.HYSTERIA2, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 443);
        p.Password = string.IsNullOrEmpty(u2) ? u1 : $"{u1}:{u2}";
        p.Tls = true;
        p.Sni = Get(q, "sni");
        p.Obfs = Get(q, "obfs");
        p.ObfsPassword = Get(q, "obfs-password");
        p.AllowInsecure = Get(q, "insecure") == "1" || Get(q, "insecure").Equals("true", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(p.Password))
            return new ImportItem("INCOMPLETE", Protos.HYSTERIA2, p.Name, "Missing password", MissingFields: ["password"], Profile: p);
        return new ImportItem("IMPORTED", Protos.HYSTERIA2, p.Name, Profile: p);
    }

    private static ImportItem ParseTuic(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.TUIC, "", "Malformed tuic:// URI");
        var q = ParseQuery(u.Query);
        var (uuid, pw) = ParseUserInfo(u);
        var p = MakeBase(Protos.TUIC, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 443);
        p.Uuid = uuid;
        p.Password = pw;
        p.Tls = true;
        p.Sni = Get(q, "sni");
        p.Alpn = Get(q, "alpn");
        p.CongestionCtrl = Get(q, "congestion_control");
        p.UdpRelayMode = Get(q, "udp_relay_mode");
        p.AllowInsecure = Get(q, "allow_insecure") == "1";
        if (string.IsNullOrEmpty(p.Uuid) || string.IsNullOrEmpty(p.Password))
            return new ImportItem("INCOMPLETE", Protos.TUIC, p.Name, "Missing UUID/password", MissingFields: ["uuid", "password"], Profile: p);
        return new ImportItem("IMPORTED", Protos.TUIC, p.Name, Profile: p);
    }

    private static ImportItem ParseWireGuardUri(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.WIREGUARD, "", "Malformed wireguard:// URI");
        var q = ParseQuery(u.Query);
        var (pk, _) = ParseUserInfo(u);
        var p = MakeBase(Protos.WIREGUARD, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 51820);
        p.Tls = false;
        p.PrivateKey = pk;
        p.PublicKey = string.IsNullOrEmpty(Get(q, "publickey")) ? Get(q, "peer_public_key") : Get(q, "publickey");
        p.PresharedKey = Get(q, "psk");
        p.Address = string.IsNullOrEmpty(Get(q, "address")) ? "10.0.0.2/32" : Get(q, "address");
        p.Mtu = ParsePort(Get(q, "mtu"), 1420);
        if (string.IsNullOrEmpty(p.PrivateKey) || string.IsNullOrEmpty(p.PublicKey))
            return new ImportItem("INCOMPLETE", Protos.WIREGUARD, p.Name, "Missing keys", MissingFields: ["privateKey", "publicKey"], Profile: p);
        return new ImportItem("IMPORTED", Protos.WIREGUARD, p.Name, Profile: p);
    }

    private static ImportItem ParseWireGuardConf(string raw)
    {
        var p = MakeBase(Protos.WIREGUARD, "WireGuard Config", "", 51820);
        p.Tls = false;
        p.RawConfig = raw;
        var section = "";
        foreach (var rawLine in raw.Split('\n'))
        {
            var ln = rawLine.Trim();
            if (string.IsNullOrEmpty(ln) || ln.StartsWith('#')) continue;
            if (ln.StartsWith('[') && ln.EndsWith(']')) { section = ln[1..^1].ToLowerInvariant(); continue; }
            var kv = ln.Split('=', 2);
            if (kv.Length != 2) continue;
            var k = kv[0].Trim().ToLowerInvariant();
            var v = kv[1].Trim();
            if (section == "interface")
            {
                switch (k)
                {
                    case "privatekey": p.PrivateKey = v; break;
                    case "address": p.Address = v; break;
                    case "dns": p.Dns = v; break;
                    case "mtu": p.Mtu = ParsePort(v, 1420); break;
                }
            }
            else if (section == "peer")
            {
                switch (k)
                {
                    case "publickey": p.PublicKey = v; break;
                    case "presharedkey": p.PresharedKey = v; break;
                    case "endpoint":
                        if (Uri.TryCreate("wg://" + v, UriKind.Absolute, out var eu))
                        {
                            p.Server = eu.Host;
                            p.Port = eu.Port > 0 ? eu.Port : 51820;
                        }
                        break;
                }
            }
        }
        if (!string.IsNullOrEmpty(p.Server)) p.Name = "WG " + p.Server;
        var missing = new List<string>();
        if (string.IsNullOrEmpty(p.Server)) missing.Add("server");
        if (string.IsNullOrEmpty(p.PrivateKey)) missing.Add("privateKey");
        if (string.IsNullOrEmpty(p.PublicKey)) missing.Add("publicKey");
        if (missing.Count > 0)
            return new ImportItem("INCOMPLETE", Protos.WIREGUARD, p.Name, "Missing required fields", MissingFields: [.. missing], Profile: p);
        return new ImportItem("IMPORTED", Protos.WIREGUARD, p.Name, Profile: p);
    }

    private static ImportItem ParseOvpn(string raw)
    {
        var p = MakeBase(Protos.OPENVPN, "OpenVPN Config", "", 1194);
        p.RawConfig = raw;
        p.Transport = "udp";
        foreach (var rawLine in raw.Split('\n'))
        {
            var ln = rawLine.Trim();
            if (string.IsNullOrEmpty(ln) || ln.StartsWith('#') || ln.StartsWith(';')) continue;
            if (ln.StartsWith("remote ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = ln.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2) { p.Server = parts[1]; p.Name = "OVPN " + p.Server; }
                if (parts.Length >= 3) p.Port = ParsePort(parts[2], 1194);
            }
            else if (ln.StartsWith("proto tcp", StringComparison.OrdinalIgnoreCase))
                p.Transport = "tcp";
            else if (ln.StartsWith("auth-user-pass", StringComparison.OrdinalIgnoreCase))
                p.NeedsCredentials = true;
            else if (ln.StartsWith("tun-mtu ", StringComparison.OrdinalIgnoreCase))
            {
                var parts = ln.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2) p.Mtu = ParsePort(parts[1], 1420);
            }
        }
        var missing = ProtocolSpecs.GetMissingRequiredFields(p);
        if (missing.Count > 0)
            return new ImportItem("INCOMPLETE", Protos.OPENVPN, p.Name,
                p.NeedsCredentials ? "This .ovpn requires Username & Password." : "Missing required OpenVPN fields.",
                MissingFields: [.. missing], Profile: p);
        return new ImportItem("IMPORTED", Protos.OPENVPN, p.Name, Profile: p);
    }

    private static ImportItem ParseOsVpnUri(string line, string defaultProto)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", defaultProto, "", $"Malformed {defaultProto.ToLowerInvariant()}:// URI");
        var q = ParseQuery(u.Query);
        var (user, pw) = ParseUserInfo(u);
        var psk = Get(q, "psk");
        if (string.IsNullOrEmpty(psk)) psk = Get(q, "presharedKey");
        var proto = defaultProto;
        if (defaultProto == Protos.L2TP_IPSEC && string.IsNullOrEmpty(psk) && Get(q, "ipsec").Equals("0", StringComparison.OrdinalIgnoreCase))
            proto = Protos.L2TP;
        var p = MakeBase(proto, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : ProtocolSpecs.DefaultPort(proto));
        p.Transport = ProtocolSpecs.DefaultTransport(proto);
        p.Tls = ProtocolSpecs.DefaultTls(proto);
        p.Username = string.IsNullOrEmpty(user) ? Get(q, "user") : user;
        p.Password = string.IsNullOrEmpty(pw) ? Get(q, "pass") : pw;
        p.PresharedKey = psk;
        p.AuthGroup = Get(q, "group");
        p.Sni = Get(q, "sni");
        p.NeedsCredentials = true;
        var missing = ProtocolSpecs.GetMissingRequiredFields(p);
        if (missing.Count > 0)
            return new ImportItem("INCOMPLETE", proto, p.Name, "Missing required credentials", MissingFields: [.. missing], Profile: p);
        return new ImportItem("IMPORTED", proto, p.Name, Profile: p);
    }

    private static ImportItem ParseSsh(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.SSH, "", "Malformed ssh:// URI");
        var (user, pw) = ParseUserInfo(u);
        var p = MakeBase(Protos.SSH, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 22);
        p.Tls = false;
        p.Username = user;
        p.Password = pw;
        var missing = ProtocolSpecs.GetMissingRequiredFields(p);
        if (missing.Count > 0)
            return new ImportItem("INCOMPLETE", Protos.SSH, p.Name, "Missing SSH credentials", MissingFields: [.. missing], Profile: p);
        return new ImportItem("IMPORTED", Protos.SSH, p.Name, Profile: p);
    }

    private static ImportItem ParseSocksUri(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.SOCKS5, "", "Malformed socks5:// URI");
        var (user, pw) = ParseUserInfo(u);
        var p = MakeBase(Protos.SOCKS5, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : 1080);
        p.Tls = false;
        p.Username = user;
        p.Password = pw;
        return new ImportItem("IMPORTED", Protos.SOCKS5, p.Name, Profile: p);
    }

    private static ImportItem ParseHttpProxyUri(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return new ImportItem("INVALID", Protos.HTTP_PROXY, "", "Malformed http:// proxy URI");
        var (user, pw) = ParseUserInfo(u);
        var isTls = u.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);
        var p = MakeBase(Protos.HTTP_PROXY, UnescapeFragment(u), u.Host, u.Port > 0 ? u.Port : (isTls ? 443 : 8080));
        p.Tls = isTls;
        p.Username = user;
        p.Password = pw;
        return new ImportItem("IMPORTED", Protos.HTTP_PROXY, p.Name, Profile: p);
    }

    private static ImportItem ParseTelegramMtProto(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u))
            return new ImportItem("INVALID", Protos.MTPROTO, "", "Malformed MTProto link");
        var q = ParseQuery(u.Query);
        var srv = Get(q, "server");
        var sec = Get(q, "secret");
        var port = ParsePort(Get(q, "port"), 443);
        if (string.IsNullOrEmpty(srv) || string.IsNullOrEmpty(sec))
        {
            var inc = MakeBase(Protos.MTPROTO, "Telegram MTProto", srv, port);
            inc.Secret = sec;
            return new ImportItem("INCOMPLETE", Protos.MTPROTO, inc.Name, "Missing server/secret", MissingFields: ["server", "secret"], Profile: inc);
        }
        var p = MakeBase(Protos.MTPROTO, "TG " + srv, srv, port);
        p.Secret = sec;
        return new ImportItem("IMPORTED", Protos.MTPROTO, p.Name, Profile: p);
    }

    private static ImportItem ParseTelegramSocks(string line)
    {
        if (!Uri.TryCreate(line, UriKind.Absolute, out var u))
            return new ImportItem("INVALID", Protos.SOCKS5, "", "Malformed Telegram SOCKS link");
        var q = ParseQuery(u.Query);
        var srv = Get(q, "server");
        if (string.IsNullOrEmpty(srv))
            return new ImportItem("INVALID", Protos.SOCKS5, "", "Missing server parameter");
        var p = MakeBase(Protos.SOCKS5, "TG-SOCKS " + srv, srv, ParsePort(Get(q, "port"), 1080));
        p.Tls = false;
        p.Username = Get(q, "user");
        p.Password = Get(q, "pass");
        return new ImportItem("IMPORTED", Protos.SOCKS5, p.Name, Profile: p);
    }

    public static string ExportShareLink(VpnProfile p)
    {
        static string Q(string s) => Uri.EscapeDataString(s ?? "");
        static string BuildQuery(IEnumerable<(string k, string v)> pairs) =>
            string.Join("&", pairs.Where(x => !string.IsNullOrEmpty(x.v)).Select(x => $"{x.k}={Q(x.v)}"));

        switch (p.Protocol)
        {
            case Protos.VLESS:
                var vq = BuildQuery([
                    ("type", p.Transport),
                    ("security", !string.IsNullOrEmpty(p.PublicKey) ? "reality" : (p.Tls ? "tls" : "none")),
                    ("pbk", p.PublicKey),
                    ("sid", p.ShortId),
                    ("sni", p.Sni),
                    ("host", p.Host),
                    ("path", p.Path),
                    ("flow", p.Flow),
                    ("fp", p.Fingerprint)
                ]);
                return $"vless://{Q(p.Uuid)}@{p.Server}:{p.Port}?{vq}#{Q(p.Name)}";
            case Protos.TROJAN:
                var tq = BuildQuery([("sni", p.Sni), ("type", p.Transport)]);
                return $"trojan://{Q(p.Password)}@{p.Server}:{p.Port}?{tq}#{Q(p.Name)}";
            case Protos.SHADOWSOCKS:
                var cred = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{p.Method}:{p.Password}"))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                return $"ss://{cred}@{p.Server}:{p.Port}#{Q(p.Name)}";
            case Protos.HYSTERIA2:
                var hq = BuildQuery([("sni", p.Sni), ("obfs", p.Obfs), ("obfs-password", string.IsNullOrEmpty(p.Obfs) ? "" : p.ObfsPassword)]);
                return $"hy2://{Q(p.Password)}@{p.Server}:{p.Port}?{hq}#{Q(p.Name)}";
            case Protos.TUIC:
                var tuq = BuildQuery([("sni", p.Sni), ("alpn", p.Alpn), ("congestion_control", p.CongestionCtrl)]);
                return $"tuic://{Q(p.Uuid)}:{Q(p.Password)}@{p.Server}:{p.Port}?{tuq}#{Q(p.Name)}";
            case Protos.MTPROTO:
                return $"tg://proxy?server={Q(p.Server)}&port={p.Port}&secret={Q(p.Secret)}";
            case Protos.SOCKS5:
                var sa = string.IsNullOrEmpty(p.Username) ? "" : $"{Q(p.Username)}:{Q(p.Password)}@";
                return $"socks5://{sa}{p.Server}:{p.Port}#{Q(p.Name)}";
            case Protos.HTTP_PROXY:
                var ha = string.IsNullOrEmpty(p.Username) ? "" : $"{Q(p.Username)}:{Q(p.Password)}@";
                var scheme = p.Tls ? "https" : "http";
                return $"{scheme}://{ha}{p.Server}:{p.Port}#{Q(p.Name)}";
            case Protos.SSH:
                return $"ssh://{Q(p.Username)}:{Q(p.Password)}@{p.Server}:{p.Port}#{Q(p.Name)}";
            case Protos.WIREGUARD:
                if (!string.IsNullOrWhiteSpace(p.RawConfig)) return p.RawConfig;
                return $"[Interface]\nPrivateKey = {p.PrivateKey}\nAddress = {p.Address}\nMTU = {p.Mtu}\n\n[Peer]\nPublicKey = {p.PublicKey}\nEndpoint = {p.Server}:{p.Port}\nAllowedIPs = 0.0.0.0/0, ::/0\n";
            default:
                return JsonSerializer.Serialize(p, JsonOpts);
        }
    }

    public static async Task<SubscriptionMeta> FetchSubscriptionAsync(string rawUrl, CancellationToken ct = default)
    {
        var clean = (rawUrl ?? "").Trim();
        if (!clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only HTTPS subscription URLs are permitted.");

        using var req = new HttpRequestMessage(HttpMethod.Get, clean);
        req.Headers.UserAgent.ParseAdd("IranVPN/1.0");
        using var resp = await SubHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[16384];
        const int maxBytes = 4 * 1024 * 1024;
        int read;
        while ((read = await stream.ReadAsync(buf, ct)) > 0 && ms.Length < maxBytes)
            ms.Write(buf, 0, Math.Min(read, maxBytes - (int)ms.Length));

        var body = Encoding.UTF8.GetString(ms.ToArray());
        long? sUsed = null, sTotal = null, sExpire = null;
        if (resp.Headers.TryGetValues("Subscription-Userinfo", out var vals))
        {
            var ui = vals.FirstOrDefault() ?? "";
            long up = 0, dl = 0;
            var hasUpDl = false;
            foreach (var part in ui.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Trim().Split('=', 2);
                if (kv.Length != 2 || !long.TryParse(kv[1].Trim(), out var v)) continue;
                switch (kv[0].Trim().ToLowerInvariant())
                {
                    case "upload": up = v; hasUpDl = true; break;
                    case "download": dl = v; hasUpDl = true; break;
                    case "total": sTotal = v; break;
                    case "expire": sExpire = v; break;
                }
            }
            if (hasUpDl) sUsed = up + dl;
        }
        return new SubscriptionMeta(body, sUsed, sTotal, sExpire);
    }
}
