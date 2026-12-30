using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IranVPN.Core.Domain;

namespace IranVPN.Core.Parsing;

public sealed record ImportItem(
    string RawSnippet,
    string Status, // IMPORTED, INCOMPLETE, DUPLICATE, INVALID, INCOMPATIBLE
    VpnProfile? Profile = null,
    string[]? MissingFields = null,
    string Reason = "");

public sealed record BatchImportReport(
    List<ImportItem> Items,
    int Imported,
    int Incomplete,
    int Duplicates,
    int Invalid,
    int Incompatible);

public sealed record SubscriptionMeta(
    string Body,
    string Title,
    long? ServerTotal,
    long? ServerUsed,
    long? ServerExpire);

public static class ConfigParser
{
    public static BatchImportReport ParseBatch(string rawInput, IReadOnlyList<VpnProfile> existing)
    {
        var items = new List<ImportItem>();
        var text = (rawInput ?? "").Trim();
        if (string.IsNullOrEmpty(text))
            return new BatchImportReport(items, 0, 0, 0, 0, 0);

        var seenKeys = new HashSet<string>(existing.Select(Fingerprint), StringComparer.OrdinalIgnoreCase);

        void AddItem(ImportItem item)
        {
            if (item.Profile != null && item.Status == "IMPORTED")
            {
                var fp = Fingerprint(item.Profile);
                if (!seenKeys.Add(fp))
                {
                    items.Add(new ImportItem(item.RawSnippet, "DUPLICATE", item.Profile, Reason: "Already exists in config list"));
                    return;
                }
            }
            items.Add(item);
        }

        // 1. Check whole-document WireGuard .conf
        if (text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("[Peer]", StringComparison.OrdinalIgnoreCase))
        {
            AddItem(ParseWireGuardConf(text));
            return Summarize(items);
        }

        // 2. Check whole-document OpenVPN .ovpn
        if (IsOvpnDocument(text))
        {
            AddItem(ParseOvpnDocument(text));
            return Summarize(items);
        }

        // 3. Check whole-document JSON (Iran VPN profile, sing-box, Xray, NPVO1/NPVT1)
        if ((text.StartsWith('{') && text.EndsWith('}')) || (text.StartsWith('[') && text.EndsWith(']')))
        {
            foreach (var it in ParseJsonDocument(text))
                AddItem(it);
            return Summarize(items);
        }

        // 4. Split lines and decode Base64 bundle if single opaque block
        var lines = SplitLines(text);
        if (lines.Count == 1 && !lines[0].Contains("://") && !lines[0].StartsWith("t.me/", StringComparison.OrdinalIgnoreCase)
            && !lines[0].StartsWith("npvs1:", StringComparison.OrdinalIgnoreCase)
            && !lines[0].StartsWith("npvt1:", StringComparison.OrdinalIgnoreCase)
            && !lines[0].EndsWith(".npvs", StringComparison.OrdinalIgnoreCase)
            && !lines[0].EndsWith(".npvt", StringComparison.OrdinalIgnoreCase)
            && !lines[0].StartsWith("NPV", StringComparison.OrdinalIgnoreCase))
        {
            var decoded = TryDecodeBase64Utf8(lines[0]);
            if (!string.IsNullOrWhiteSpace(decoded) && (decoded.Contains("://") || decoded.StartsWith('{')))
                return ParseBatch(decoded, existing);
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
            AddItem(ParseSingleLine(trimmed));
        }

        return Summarize(items);
    }

    private static BatchImportReport Summarize(List<ImportItem> items) => new(
        items,
        Imported: items.Count(i => i.Status == "IMPORTED"),
        Incomplete: items.Count(i => i.Status == "INCOMPLETE"),
        Duplicates: items.Count(i => i.Status == "DUPLICATE"),
        Invalid: items.Count(i => i.Status == "INVALID"),
        Incompatible: items.Count(i => i.Status == "INCOMPATIBLE"));

    public static string Fingerprint(VpnProfile p)
    {
        var server = p.Server.Trim().ToLowerInvariant();
        var userPart = string.IsNullOrEmpty(p.Uuid) ? p.Username : p.Uuid;
        return $"{p.Protocol}|{server}|{p.Port}|{userPart}|{p.Path}|{p.Sni}|{p.PublicKey}";
    }

    public static List<VpnProfile> FindDuplicates(IReadOnlyList<VpnProfile> profiles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dups = new List<VpnProfile>();
        foreach (var p in profiles)
        {
            if (!seen.Add(Fingerprint(p))) dups.Add(p);
        }
        return dups;
    }

    private static ImportItem ParseSingleLine(string line)
    {
        var snippet = line.Length > 64 ? line[..64] + "..." : line;

        if (line.StartsWith("npvs1:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("npvt1:", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("NPVS", StringComparison.Ordinal)
            || line.EndsWith(".npvs", StringComparison.OrdinalIgnoreCase)
            || line.EndsWith(".npvt", StringComparison.OrdinalIgnoreCase))
            return new(snippet, "INCOMPATIBLE", Reason: "Encrypted/proprietary NPV Tunnel format (.npvt/.npvs/npvs1:/npvt1:) has no public specification and cannot be imported without bypassing encryption.");

        if (line.StartsWith("NPVO1:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("NPVT1:", StringComparison.OrdinalIgnoreCase))
        {
            var b64 = line[6..].Trim();
            var decoded = TryDecodeBase64Utf8(b64);
            if (string.IsNullOrWhiteSpace(decoded))
                return new(snippet, "INCOMPATIBLE", Reason: "Could not decode NPV payload (may be encrypted/proprietary .npvt/.npvs container).");
            var res = ParseJsonDocument(decoded).FirstOrDefault();
            return res ?? new(snippet, "INCOMPATIBLE", Reason: "Unsupported or encrypted NPV payload structure.");
        }

        if (line.StartsWith("https://t.me/", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("http://t.me/", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("t.me/", StringComparison.OrdinalIgnoreCase))
        {
            var normalized = line.StartsWith("t.me/", StringComparison.OrdinalIgnoreCase) ? "https://" + line : line;
            return ParseTelegramLink(normalized, snippet);
        }

        if (line.StartsWith("tg://", StringComparison.OrdinalIgnoreCase))
            return ParseTelegramLink(line, snippet);

        var idx = line.IndexOf("://", StringComparison.Ordinal);
        if (idx <= 0)
            return new(snippet, "INVALID", Reason: "Unrecognized config format or missing URI scheme.");

        var scheme = line[..idx].ToLowerInvariant();
        if (scheme is "http" or "https")
        {
            if (Uri.TryCreate(line, UriKind.Absolute, out var httpUri) && string.IsNullOrWhiteSpace(httpUri.UserInfo) && !string.IsNullOrWhiteSpace(httpUri.Host))
                return new(line, "SUBSCRIPTION_URL", Reason: "Detected HTTP/HTTPS subscription URL.");
        }

        return scheme switch
        {
            "vless" => ParseVless(line, snippet),
            "vmess" => ParseVmess(line, snippet),
            "trojan" => ParseTrojan(line, snippet),
            "ss" => ParseShadowsocks(line, snippet),
            "ssr" => ParseShadowsocksR(line, snippet),
            "hysteria" => ParseHysteria1(line, snippet),
            "hy2" or "hysteria2" => ParseHysteria2(line, snippet),
            "tuic" => ParseTuic(line, snippet),
            "wireguard" or "wg" => ParseWireGuardUri(line, snippet),
            "ssh" => ParseSsh(line, snippet),
            "socks4" => ParseProxyUri(line, snippet, ProtocolId.SOCKS4, "socks4"),
            "socks4a" => ParseProxyUri(line, snippet, ProtocolId.SOCKS4, "socks4a"),
            "socks5" or "socks" => ParseProxyUri(line, snippet, ProtocolId.SOCKS5, "socks5"),
            "http" => ParseProxyUri(line, snippet, ProtocolId.HTTP_PROXY, "http"),
            "https" => ParseProxyUri(line, snippet, ProtocolId.HTTP_PROXY, "https"),
            "l2tp" or "l2tp-ipsec" => ParseOsVpnUri(line, snippet, ProtocolId.L2TP_IPSEC),
            "sstp" => ParseOsVpnUri(line, snippet, ProtocolId.SSTP),
            "ikev2" or "ipsec" => ParseOsVpnUri(line, snippet, ProtocolId.IKEV2),
            "pptp" => ParseOsVpnUri(line, snippet, ProtocolId.PPTP),
            "openconnect" or "anyconnect" or "cisco" => ParseOpenConnectUri(line, snippet),
            "openvpn" or "ovpn" => ParseOpenVpnUri(line, snippet),
            _ => new(snippet, "INCOMPATIBLE", Reason: $"Unsupported URI scheme '{scheme}://'.")
        };
    }

    private static ImportItem Finalize(VpnProfile p, string snippet)
    {
        if (p.Port is <= 0 or > 65535) p.Port = ProtocolSpecs.DefaultPort(p.Protocol);
        if (string.IsNullOrWhiteSpace(p.Transport)) p.Transport = ProtocolSpecs.DefaultTransport(p.Protocol);
        if (string.IsNullOrWhiteSpace(p.Name)) p.Name = $"{p.Protocol} {p.Server}";
        var missing = ProtocolSpecs.GetMissingRequiredFields(p);
        if (missing.Count > 0)
            return new ImportItem(snippet, "INCOMPLETE", p, missing.ToArray(), "Missing required field(s)");
        return new ImportItem(snippet, "IMPORTED", p);
    }

    private static (string user, string pass, string host, int port, Dictionary<string, string> query, string fragment)? SplitUri(string raw, int defaultPort)
    {
        try
        {
            var schemeEnd = raw.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd < 0) return null;
            var rest = raw[(schemeEnd + 3)..];
            var frag = "";
            var hashIdx = rest.IndexOf('#');
            if (hashIdx >= 0)
            {
                frag = Uri.UnescapeDataString(rest[(hashIdx + 1)..]);
                rest = rest[..hashIdx];
            }
            var queryStr = "";
            var qIdx = rest.IndexOf('?');
            if (qIdx >= 0)
            {
                queryStr = rest[(qIdx + 1)..];
                rest = rest[..qIdx];
            }
            var slashIdx = rest.IndexOf('/');
            if (slashIdx >= 0) rest = rest[..slashIdx];

            var user = "";
            var pass = "";
            var hostPort = rest;
            var atIdx = rest.LastIndexOf('@');
            if (atIdx >= 0)
            {
                var creds = rest[..atIdx];
                hostPort = rest[(atIdx + 1)..];
                var colon = creds.IndexOf(':');
                if (colon >= 0)
                {
                    user = Uri.UnescapeDataString(creds[..colon]);
                    pass = Uri.UnescapeDataString(creds[(colon + 1)..]);
                }
                else
                {
                    user = Uri.UnescapeDataString(creds);
                }
            }

            string host;
            var port = defaultPort;
            if (hostPort.StartsWith('['))
            {
                var endBr = hostPort.IndexOf(']');
                if (endBr < 0) return null;
                host = hostPort[1..endBr];
                if (endBr + 1 < hostPort.Length && hostPort[endBr + 1] == ':' &&
                    int.TryParse(hostPort[(endBr + 2)..], out var pt))
                    port = pt;
            }
            else
            {
                var lastColon = hostPort.LastIndexOf(':');
                if (lastColon > 0 && int.TryParse(hostPort[(lastColon + 1)..], out var pt))
                {
                    host = hostPort[..lastColon];
                    port = pt;
                }
                else
                {
                    host = hostPort;
                }
            }

            return (user, pass, host.Trim(), port, ParseQuery(queryStr), frag);
        }
        catch { return null; }
    }

    private static Dictionary<string, string> ParseQuery(string qs)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(qs)) return dict;
        foreach (var pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq > 0)
            {
                var k = Uri.UnescapeDataString(pair[..eq]).Trim();
                var v = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
                dict[k] = v;
            }
            else
            {
                dict[Uri.UnescapeDataString(pair)] = "";
            }
        }
        return dict;
    }

    private static string Get(Dictionary<string, string> q, params string[] keys)
    {
        foreach (var k in keys)
            if (q.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v))
                return v.Trim();
        return "";
    }

    private static bool IsTruthy(string v) =>
        v.Equals("1", StringComparison.OrdinalIgnoreCase) || v.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static ImportItem ParseVless(string raw, string snippet)
    {
        var u = SplitUri(raw, 443);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed vless:// URI.");
        var sec = Get(u.Value.query, "security").ToLowerInvariant();
        var net = Get(u.Value.query, "type", "net");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.VLESS,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"VLESS {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Uuid = u.Value.user,
            Transport = string.IsNullOrEmpty(net) ? "tcp" : net.ToLowerInvariant(),
            Tls = sec is "tls" or "reality",
            Sni = Get(u.Value.query, "sni", "peer"),
            Host = Get(u.Value.query, "host"),
            Path = Get(u.Value.query, "path", "serviceName"),
            Fingerprint = Get(u.Value.query, "fp", "fingerprint"),
            Alpn = Get(u.Value.query, "alpn"),
            Flow = Get(u.Value.query, "flow"),
            PublicKey = Get(u.Value.query, "pbk"),
            ShortId = Get(u.Value.query, "sid"),
            SpiderX = Get(u.Value.query, "spx"),
            AllowInsecure = IsTruthy(Get(u.Value.query, "allowInsecure", "insecure")),
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseVmess(string raw, string snippet)
    {
        var b64 = raw["vmess://".Length..].Trim();
        var jsonStr = TryDecodeBase64Utf8(b64);
        if (string.IsNullOrWhiteSpace(jsonStr))
            return new(snippet, "INVALID", Reason: "Invalid Base64 VMess URI.");
        try
        {
            using var doc = JsonDocument.Parse(jsonStr);
            var r = doc.RootElement;
            string S(string k) => r.TryGetProperty(k, out var el) ? (el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.ToString()) : "";
            var portStr = S("port");
            int.TryParse(portStr, out var port);
            var net = S("net");
            var tlsVal = S("tls").ToLowerInvariant();
            var p = new VpnProfile
            {
                Protocol = ProtocolId.VMESS,
                Name = string.IsNullOrWhiteSpace(S("ps")) ? $"VMess {S("add")}" : S("ps"),
                Server = S("add"),
                Port = port > 0 ? port : 443,
                Uuid = S("id"),
                Method = string.IsNullOrWhiteSpace(S("scy")) ? "auto" : S("scy"),
                Transport = string.IsNullOrWhiteSpace(net) ? "tcp" : net.ToLowerInvariant(),
                Host = S("host"),
                Path = S("path"),
                Tls = tlsVal is "tls" or "reality" or "1" or "true",
                Sni = S("sni"),
                Alpn = S("alpn"),
                Fingerprint = S("fp"),
                SourceFormat = "uri"
            };
            return Finalize(p, snippet);
        }
        catch (Exception ex)
        {
            return new(snippet, "INVALID", Reason: $"Invalid VMess JSON: {ex.Message}");
        }
    }

    private static ImportItem ParseTrojan(string raw, string snippet)
    {
        var u = SplitUri(raw, 443);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed trojan:// URI.");
        var sec = Get(u.Value.query, "security").ToLowerInvariant();
        var p = new VpnProfile
        {
            Protocol = ProtocolId.TROJAN,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"Trojan {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Password = u.Value.user,
            Transport = string.IsNullOrEmpty(Get(u.Value.query, "type", "net")) ? "tcp" : Get(u.Value.query, "type", "net").ToLowerInvariant(),
            Tls = sec != "none",
            Sni = Get(u.Value.query, "sni", "peer"),
            Host = Get(u.Value.query, "host"),
            Path = Get(u.Value.query, "path", "serviceName"),
            Alpn = Get(u.Value.query, "alpn"),
            Fingerprint = Get(u.Value.query, "fp"),
            AllowInsecure = IsTruthy(Get(u.Value.query, "allowInsecure", "insecure")),
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseShadowsocks(string raw, string snippet)
    {
        var body = raw["ss://".Length..].Trim();
        var name = "";
        var hIdx = body.IndexOf('#');
        if (hIdx >= 0) { name = Uri.UnescapeDataString(body[(hIdx + 1)..]); body = body[..hIdx]; }
        var qIdx = body.IndexOf('?');
        if (qIdx >= 0) body = body[..qIdx];

        string method = "", password = "", host = "";
        var port = 8388;

        var atIdx = body.LastIndexOf('@');
        if (atIdx >= 0)
        {
            var left = body[..atIdx];
            var right = body[(atIdx + 1)..];
            var dec = left.Contains(':') ? left : (TryDecodeBase64Utf8(left) ?? left);
            var col = dec.IndexOf(':');
            if (col >= 0) { method = dec[..col]; password = Uri.UnescapeDataString(dec[(col + 1)..]); }
            var lastCol = right.LastIndexOf(':');
            if (lastCol > 0 && int.TryParse(right[(lastCol + 1)..], out var pt))
            {
                host = right[..lastCol].Trim('[', ']');
                port = pt;
            }
            else host = right.Trim('[', ']');
        }
        else
        {
            var dec = TryDecodeBase64Utf8(body);
            if (string.IsNullOrWhiteSpace(dec)) return new(snippet, "INVALID", Reason: "Invalid ss:// Base64 URI.");
            var m = Regex.Match(dec, @"^([^:]+):(.*)@(\[[^\]]+\]|[^:]+):(\d+)$");
            if (!m.Success) return new(snippet, "INVALID", Reason: "Malformed decoded ss:// URI.");
            method = m.Groups[1].Value;
            password = m.Groups[2].Value;
            host = m.Groups[3].Value.Trim('[', ']');
            int.TryParse(m.Groups[4].Value, out port);
        }

        var p = new VpnProfile
        {
            Protocol = ProtocolId.SHADOWSOCKS,
            Name = string.IsNullOrWhiteSpace(name) ? $"SS {host}" : name,
            Server = host,
            Port = port,
            Method = method,
            Password = password,
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseShadowsocksR(string raw, string snippet)
    {
        var dec = TryDecodeBase64Utf8(raw["ssr://".Length..].Trim().Split('#')[0]);
        if (string.IsNullOrWhiteSpace(dec))
            return new(snippet, "INCOMPATIBLE", Reason: "ShadowsocksR (SSR) is abandoned upstream (2017) and unsupported by sing-box/Xray.");
        var parts = dec.Split('/')[0].Split(':');
        if (parts.Length >= 6)
        {
            var p = new VpnProfile
            {
                Protocol = ProtocolId.SSR,
                Name = $"SSR {parts[0]} (Unsupported Legacy)",
                Server = parts[0],
                Port = int.TryParse(parts[1], out var pt) ? pt : 8388,
                Method = parts[3],
                Password = TryDecodeBase64Utf8(parts[5]) ?? "",
                SourceFormat = "uri"
            };
            return new(snippet, "INCOMPATIBLE", p, Reason: "SSR was parsed for reference only. Upstream SSR was abandoned in 2017 and cannot connect via sing-box/Xray.");
        }
        return new(snippet, "INCOMPATIBLE", Reason: "ShadowsocksR (SSR) is unsupported.");
    }

    private static ImportItem ParseHysteria1(string raw, string snippet)
    {
        var u = SplitUri(raw, 443);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed hysteria:// URI.");
        var up = int.TryParse(Get(u.Value.query, "upmbps", "up"), out var uv) ? uv : 50;
        var dn = int.TryParse(Get(u.Value.query, "downmbps", "down"), out var dv) ? dv : 100;
        var auth = Get(u.Value.query, "auth");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.HYSTERIA,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"Hysteria1 {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            AuthStr = string.IsNullOrEmpty(auth) ? u.Value.user : auth,
            Password = string.IsNullOrEmpty(auth) ? u.Value.user : auth,
            Obfs = Get(u.Value.query, "obfsParam", "obfs"),
            Sni = Get(u.Value.query, "peer", "sni"),
            Alpn = Get(u.Value.query, "alpn"),
            UpMbps = Math.Max(1, up),
            DownMbps = Math.Max(1, dn),
            Tls = true,
            Transport = "udp",
            AllowInsecure = IsTruthy(Get(u.Value.query, "insecure", "allowInsecure")),
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseHysteria2(string raw, string snippet)
    {
        var u = SplitUri(raw, 443);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed hy2:// URI.");
        var pw = string.IsNullOrEmpty(u.Value.pass) ? u.Value.user : $"{u.Value.user}:{u.Value.pass}";
        var p = new VpnProfile
        {
            Protocol = ProtocolId.HYSTERIA2,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"Hy2 {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Password = pw,
            Sni = Get(u.Value.query, "sni", "peer"),
            Obfs = Get(u.Value.query, "obfs"),
            ObfsPassword = Get(u.Value.query, "obfs-password"),
            AllowInsecure = IsTruthy(Get(u.Value.query, "insecure", "allowInsecure")),
            Tls = true,
            Transport = "udp",
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseTuic(string raw, string snippet)
    {
        var u = SplitUri(raw, 443);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed tuic:// URI.");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.TUIC,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"TUIC {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Uuid = u.Value.user,
            Password = u.Value.pass,
            Sni = Get(u.Value.query, "sni"),
            Alpn = string.IsNullOrEmpty(Get(u.Value.query, "alpn")) ? "h3" : Get(u.Value.query, "alpn"),
            CongestionCtrl = string.IsNullOrEmpty(Get(u.Value.query, "congestion_control")) ? "bbr" : Get(u.Value.query, "congestion_control"),
            UdpRelayMode = string.IsNullOrEmpty(Get(u.Value.query, "udp_relay_mode")) ? "native" : Get(u.Value.query, "udp_relay_mode"),
            AllowInsecure = IsTruthy(Get(u.Value.query, "allow_insecure", "insecure")),
            Tls = true,
            Transport = "udp",
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseWireGuardUri(string raw, string snippet)
    {
        var u = SplitUri(raw, 51820);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed wireguard:// URI.");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.WIREGUARD,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"WireGuard {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            PrivateKey = u.Value.user,
            PublicKey = Get(u.Value.query, "publickey", "pbk"),
            PresharedKey = Get(u.Value.query, "presharedkey", "psk"),
            Address = string.IsNullOrEmpty(Get(u.Value.query, "address")) ? "10.0.0.2/32" : Get(u.Value.query, "address"),
            Reserved = Get(u.Value.query, "reserved"),
            Dns = Get(u.Value.query, "dns"),
            Mtu = int.TryParse(Get(u.Value.query, "mtu"), out var m) ? m : 1420,
            Transport = "udp",
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseWireGuardConf(string conf)
    {
        var p = new VpnProfile
        {
            Protocol = ProtocolId.WIREGUARD,
            Name = "WireGuard Profile",
            Transport = "udp",
            RawConfig = conf,
            SourceFormat = "conf"
        };
        var section = "";
        foreach (var rawLine in conf.Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith(';')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].ToLowerInvariant(); continue; }
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var k = line[..eq].Trim().ToLowerInvariant();
            var v = line[(eq + 1)..].Trim();
            if (section == "interface")
            {
                if (k == "privatekey") p.PrivateKey = v;
                else if (k == "address") p.Address = v;
                else if (k == "dns") p.Dns = v;
                else if (k == "mtu" && int.TryParse(v, out var m)) p.Mtu = m;
            }
            else if (section == "peer")
            {
                if (k == "publickey") p.PublicKey = v;
                else if (k == "presharedkey") p.PresharedKey = v;
                else if (k == "persistentkeepalive" && int.TryParse(v, out var ka)) p.KeepAliveSeconds = ka;
                else if (k == "endpoint")
                {
                    var lastCol = v.LastIndexOf(':');
                    if (lastCol > 0 && int.TryParse(v[(lastCol + 1)..], out var pt))
                    {
                        p.Server = v[..lastCol].Trim('[', ']');
                        p.Port = pt;
                    }
                    else
                    {
                        p.Server = v.Trim('[', ']');
                        p.Port = 51820;
                    }
                }
            }
        }
        if (!string.IsNullOrEmpty(p.Server)) p.Name = $"WG {p.Server}";
        return Finalize(p, "WireGuard .conf");
    }

    private static ImportItem ParseSsh(string raw, string snippet)
    {
        var u = SplitUri(raw, 22);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed ssh:// URI.");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.SSH,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"SSH {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Username = u.Value.user,
            Password = u.Value.pass,
            Transport = "tcp",
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseProxyUri(string raw, string snippet, string proto, string scheme)
    {
        var defPort = scheme == "https" ? 443 : (proto == ProtocolId.HTTP_PROXY ? 8080 : 1080);
        var u = SplitUri(raw, defPort);
        if (u == null) return new(snippet, "INVALID", Reason: $"Malformed {scheme}:// URI.");
        var p = new VpnProfile
        {
            Protocol = proto,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"{proto} {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Username = u.Value.user,
            Password = u.Value.pass,
            Tls = scheme == "https",
            Method = scheme == "socks4a" ? "4a" : (scheme == "socks4" ? "4" : ""),
            Transport = "tcp",
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseOsVpnUri(string raw, string snippet, string proto)
    {
        var u = SplitUri(raw, ProtocolSpecs.DefaultPort(proto));
        if (u == null) return new(snippet, "INVALID", Reason: $"Malformed {proto} URI.");
        var psk = Get(u.Value.query, "psk", "presharedkey", "secret");
        var effectiveProto = (proto == ProtocolId.L2TP_IPSEC && string.IsNullOrEmpty(psk) && Get(u.Value.query, "mode").Equals("plain", StringComparison.OrdinalIgnoreCase))
            ? ProtocolId.L2TP
            : proto;
        var p = new VpnProfile
        {
            Protocol = effectiveProto,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"{effectiveProto} {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Username = string.IsNullOrEmpty(u.Value.user) ? Get(u.Value.query, "user", "username") : u.Value.user,
            Password = string.IsNullOrEmpty(u.Value.pass) ? Get(u.Value.query, "pass", "password") : u.Value.pass,
            PresharedKey = psk,
            Sni = Get(u.Value.query, "sni", "remoteid"),
            NeedsCredentials = true,
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseOpenConnectUri(string raw, string snippet)
    {
        var u = SplitUri(raw, 443);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed openconnect:// URI.");
        var flavor = Get(u.Value.query, "flavor", "protocol");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.OPENCONNECT,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"OpenConnect {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Username = string.IsNullOrEmpty(u.Value.user) ? Get(u.Value.query, "user", "username") : u.Value.user,
            Password = string.IsNullOrEmpty(u.Value.pass) ? Get(u.Value.query, "pass", "password") : u.Value.pass,
            AuthGroup = Get(u.Value.query, "group", "authgroup"),
            OpenConnectFlavor = string.IsNullOrEmpty(flavor) ? "anyconnect" : flavor.ToLowerInvariant(),
            Cookie = Get(u.Value.query, "cookie"),
            PeerFingerprint = Get(u.Value.query, "servercert", "fingerprint"),
            Tls = true,
            NeedsCredentials = true,
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseOpenVpnUri(string raw, string snippet)
    {
        var u = SplitUri(raw, 1194);
        if (u == null) return new(snippet, "INVALID", Reason: "Malformed openvpn:// URI.");
        var proto = Get(u.Value.query, "proto", "transport");
        var p = new VpnProfile
        {
            Protocol = ProtocolId.OPENVPN,
            Name = string.IsNullOrWhiteSpace(u.Value.fragment) ? $"OpenVPN {u.Value.host}" : u.Value.fragment,
            Server = u.Value.host,
            Port = u.Value.port,
            Username = string.IsNullOrEmpty(u.Value.user) ? Get(u.Value.query, "user", "username") : u.Value.user,
            Password = string.IsNullOrEmpty(u.Value.pass) ? Get(u.Value.query, "pass", "password") : u.Value.pass,
            Transport = string.IsNullOrEmpty(proto) ? "udp" : (proto.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp" : "udp"),
            NeedsCredentials = true,
            SourceFormat = "uri"
        };
        return Finalize(p, snippet);
    }

    private static ImportItem ParseTelegramLink(string raw, string snippet)
    {
        var qIdx = raw.IndexOf('?');
        if (qIdx < 0) return new(snippet, "INVALID", Reason: "Telegram link missing query parameters.");
        var q = ParseQuery(raw[(qIdx + 1)..]);
        var server = Get(q, "server");
        int.TryParse(Get(q, "port"), out var port);
        var secret = Get(q, "secret");
        var isSocks = raw.Contains("/socks", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("tg://socks", StringComparison.OrdinalIgnoreCase);

        if (isSocks)
        {
            var sp = new VpnProfile
            {
                Protocol = ProtocolId.SOCKS5,
                Name = $"TG SOCKS5 {server}",
                Server = server,
                Port = port > 0 ? port : 1080,
                Username = Get(q, "user"),
                Password = Get(q, "pass"),
                Transport = "tcp",
                SourceFormat = "uri"
            };
            return Finalize(sp, snippet);
        }

        var mp = new VpnProfile
        {
            Protocol = ProtocolId.MTPROTO,
            Name = $"MTProto {server}",
            Server = server,
            Port = port > 0 ? port : 443,
            Secret = secret,
            SourceFormat = "uri"
        };
        return Finalize(mp, snippet);
    }

    public static bool IsOvpnDocument(string text) =>
        Regex.IsMatch(text, @"(?mi)^\s*remote\s+\S+") &&
        (text.Contains("<ca>", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase) ||
         Regex.IsMatch(text, @"(?mi)^\s*(client|dev\s+(tun|tap)|proto\s+(udp|tcp))"));

    private static ImportItem ParseOvpnDocument(string text)
    {
        var p = new VpnProfile
        {
            Protocol = ProtocolId.OPENVPN,
            Name = "OpenVPN Profile",
            Port = 1194,
            Transport = "udp",
            RawConfig = text,
            SourceFormat = "ovpn"
        };

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith(';')) continue;
            var rm = Regex.Match(line, @"^remote\s+(\S+)(?:\s+(\d+))?(?:\s+(udp|tcp|udp4|tcp4|udp6|tcp6|tcp-client))?", RegexOptions.IgnoreCase);
            if (rm.Success && string.IsNullOrEmpty(p.Server))
            {
                p.Server = rm.Groups[1].Value;
                if (rm.Groups[2].Success && int.TryParse(rm.Groups[2].Value, out var pt)) p.Port = pt;
                if (rm.Groups[3].Success) p.Transport = rm.Groups[3].Value.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp" : "udp";
                continue;
            }
            var pm = Regex.Match(line, @"^proto\s+(\S+)", RegexOptions.IgnoreCase);
            if (pm.Success) p.Transport = pm.Groups[1].Value.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp" : "udp";
            if (Regex.IsMatch(line, @"^auth-user-pass\b", RegexOptions.IgnoreCase)) p.NeedsCredentials = true;
            var cm = Regex.Match(line, @"^cipher\s+(\S+)", RegexOptions.IgnoreCase);
            if (cm.Success && string.IsNullOrEmpty(p.Method)) p.Method = cm.Groups[1].Value;
            var vxm = Regex.Match(line, @"^verify-x509-name\s+""?([^""\s]+)""?", RegexOptions.IgnoreCase);
            if (vxm.Success) p.Sni = vxm.Groups[1].Value;
            var fpm = Regex.Match(line, @"^peer-fingerprint\s+(\S+)", RegexOptions.IgnoreCase);
            if (fpm.Success) p.PeerFingerprint = fpm.Groups[1].Value;
        }

        // Extract inline PEM blocks for display/editing
        p.PublicKey = ExtractXmlBlock(text, "ca");
        p.ClientCert = ExtractXmlBlock(text, "cert");
        p.PrivateKey = ExtractXmlBlock(text, "key");

        if (!string.IsNullOrEmpty(p.Server)) p.Name = $"OpenVPN {p.Server}";
        return Finalize(p, "OpenVPN .ovpn");
    }

    public static string ExtractXmlBlock(string ovpn, string tag)
    {
        var m = Regex.Match(ovpn, $@"<{tag}>\s*([\s\S]*?)\s*</{tag}>", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    private static List<ImportItem> ParseJsonDocument(string json)
    {
        var list = new List<ImportItem>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                // sing-box config with outbounds / endpoints
                if (root.TryGetProperty("outbounds", out var obs) && obs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ob in obs.EnumerateArray())
                    {
                        var item = ParseSingBoxNode(ob);
                        if (item != null) list.Add(item);
                    }
                }
                if (root.TryGetProperty("endpoints", out var eps) && eps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var ep in eps.EnumerateArray())
                    {
                        var item = ParseSingBoxNode(ep);
                        if (item != null) list.Add(item);
                    }
                }
                if (list.Count > 0) return list;

                // Encrypted proprietary NPV container (e.g., AppKey + Data/Config)
                if (root.TryGetProperty("AppKey", out _) || (root.TryGetProperty("npvs", out _)))
                {
                    list.Add(new("NPV Encrypted", "INCOMPATIBLE", Reason: "Encrypted/proprietary NPV Tunnel container has no public specification and cannot be imported without bypassing encryption."));
                    return list;
                }

                // Direct Iran VPN JSON profile
                if (root.TryGetProperty("protocol", out _) && root.TryGetProperty("server", out _))
                {
                    var p = JsonSerializer.Deserialize<VpnProfile>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (p != null) { p.Id = Guid.NewGuid().ToString("N")[..16]; p.SourceFormat = "json"; list.Add(Finalize(p, "JSON Profile")); return list; }
                }

                // Single outbound/endpoint object
                var single = ParseSingBoxNode(root);
                if (single != null) { list.Add(single); return list; }
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in root.EnumerateArray())
                {
                    var it = ParseSingBoxNode(el);
                    if (it != null) list.Add(it);
                }
            }
        }
        catch (Exception ex)
        {
            list.Add(new("JSON", "INVALID", Reason: $"Invalid JSON: {ex.Message}"));
        }

        if (list.Count == 0)
            list.Add(new("JSON", "INCOMPATIBLE", Reason: "No recognized VPN nodes found in JSON."));
        return list;
    }

    private static ImportItem? ParseSingBoxNode(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        string S(string k) => el.TryGetProperty(k, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
        int I(string k, int def) => el.TryGetProperty(k, out var x) && x.TryGetInt32(out var v) ? v : def;
        var type = (S("type").Length > 0 ? S("type") : S("protocol")).ToLowerInvariant();
        if (type is "direct" or "block" or "dns" or "selector" or "urltest" or "freedom" or "blackhole" or "") return null;

        var server = S("server");
        var port = I("server_port", 443);
        var tag = S("tag");

        var proto = type switch
        {
            "vless" => ProtocolId.VLESS,
            "vmess" => ProtocolId.VMESS,
            "trojan" => ProtocolId.TROJAN,
            "shadowsocks" => ProtocolId.SHADOWSOCKS,
            "hysteria" => ProtocolId.HYSTERIA,
            "hysteria2" => ProtocolId.HYSTERIA2,
            "tuic" => ProtocolId.TUIC,
            "wireguard" => ProtocolId.WIREGUARD,
            "openvpn-client" => ProtocolId.OPENVPN,
            "openconnect" => ProtocolId.OPENCONNECT,
            "ssh" => ProtocolId.SSH,
            "socks" => S("version").StartsWith('4') ? ProtocolId.SOCKS4 : ProtocolId.SOCKS5,
            "http" => ProtocolId.HTTP_PROXY,
            _ => ""
        };
        if (string.IsNullOrEmpty(proto)) return null;

        var p = new VpnProfile
        {
            Protocol = proto,
            Name = string.IsNullOrEmpty(tag) ? $"{proto} {server}" : tag,
            Server = server,
            Port = port,
            Uuid = S("uuid"),
            Password = S("password"),
            Username = S("username"),
            Method = S("method"),
            Flow = S("flow"),
            AuthStr = S("auth_str"),
            PrivateKey = S("private_key"),
            PublicKey = S("peer_public_key"),
            PresharedKey = S("pre_shared_key"),
            SourceFormat = "json"
        };
        if (el.TryGetProperty("tls", out var tls) && tls.ValueKind == JsonValueKind.Object)
        {
            p.Tls = tls.TryGetProperty("enabled", out var en) && en.GetBoolean();
            if (tls.TryGetProperty("server_name", out var sn)) p.Sni = sn.GetString() ?? "";
            if (tls.TryGetProperty("insecure", out var ins)) p.AllowInsecure = ins.GetBoolean();
            if (tls.TryGetProperty("reality", out var real) && real.ValueKind == JsonValueKind.Object)
            {
                if (real.TryGetProperty("public_key", out var pbk)) p.PublicKey = pbk.GetString() ?? "";
                if (real.TryGetProperty("short_id", out var sid)) p.ShortId = sid.GetString() ?? "";
            }
        }
        return Finalize(p, $"JSON:{type}");
    }

    public static string ExportShareLink(VpnProfile p)
    {
        var tag = Uri.EscapeDataString(p.Name);
        return p.Protocol switch
        {
            ProtocolId.VLESS =>
                $"vless://{Uri.EscapeDataString(p.Uuid)}@{p.Server}:{p.Port}?encryption=none&security={(string.IsNullOrEmpty(p.PublicKey) ? (p.Tls ? "tls" : "none") : "reality")}&sni={Uri.EscapeDataString(p.Sni)}&type={Uri.EscapeDataString(p.Transport)}&host={Uri.EscapeDataString(p.Host)}&path={Uri.EscapeDataString(p.Path)}&flow={Uri.EscapeDataString(p.Flow)}&pbk={Uri.EscapeDataString(p.PublicKey)}&sid={Uri.EscapeDataString(p.ShortId)}&fp={Uri.EscapeDataString(p.Fingerprint)}#{tag}",
            ProtocolId.TROJAN =>
                $"trojan://{Uri.EscapeDataString(p.Password)}@{p.Server}:{p.Port}?security={(p.Tls ? "tls" : "none")}&sni={Uri.EscapeDataString(p.Sni)}&type={Uri.EscapeDataString(p.Transport)}&path={Uri.EscapeDataString(p.Path)}#{tag}",
            ProtocolId.SHADOWSOCKS =>
                $"ss://{Convert.ToBase64String(Encoding.UTF8.GetBytes($"{p.Method}:{p.Password}")).TrimEnd('=')}@{p.Server}:{p.Port}#{tag}",
            ProtocolId.HYSTERIA2 =>
                $"hy2://{Uri.EscapeDataString(p.Password)}@{p.Server}:{p.Port}?sni={Uri.EscapeDataString(p.Sni)}&insecure={(p.AllowInsecure ? 1 : 0)}#{tag}",
            ProtocolId.HYSTERIA =>
                $"hysteria://{p.Server}:{p.Port}?auth={Uri.EscapeDataString(string.IsNullOrEmpty(p.AuthStr) ? p.Password : p.AuthStr)}&upmbps={p.UpMbps}&downmbps={p.DownMbps}&peer={Uri.EscapeDataString(p.Sni)}#{tag}",
            ProtocolId.TUIC =>
                $"tuic://{Uri.EscapeDataString(p.Uuid)}:{Uri.EscapeDataString(p.Password)}@{p.Server}:{p.Port}?sni={Uri.EscapeDataString(p.Sni)}&alpn={Uri.EscapeDataString(p.Alpn)}&congestion_control={Uri.EscapeDataString(p.CongestionCtrl)}#{tag}",
            ProtocolId.WIREGUARD =>
                $"wireguard://{Uri.EscapeDataString(p.PrivateKey)}@{p.Server}:{p.Port}?publickey={Uri.EscapeDataString(p.PublicKey)}&address={Uri.EscapeDataString(p.Address)}&mtu={p.Mtu}#{tag}",
            ProtocolId.SSH =>
                $"ssh://{Uri.EscapeDataString(p.Username)}:{Uri.EscapeDataString(p.Password)}@{p.Server}:{p.Port}#{tag}",
            ProtocolId.SOCKS4 =>
                $"{(p.Method == "4a" ? "socks4a" : "socks4")}://{p.Server}:{p.Port}#{tag}",
            ProtocolId.SOCKS5 =>
                $"socks5://{(string.IsNullOrEmpty(p.Username) ? "" : Uri.EscapeDataString(p.Username) + ":" + Uri.EscapeDataString(p.Password) + "@")}{p.Server}:{p.Port}#{tag}",
            ProtocolId.HTTP_PROXY =>
                $"{(p.Tls ? "https" : "http")}://{(string.IsNullOrEmpty(p.Username) ? "" : Uri.EscapeDataString(p.Username) + ":" + Uri.EscapeDataString(p.Password) + "@")}{p.Server}:{p.Port}#{tag}",
            ProtocolId.MTPROTO =>
                $"tg://proxy?server={Uri.EscapeDataString(p.Server)}&port={p.Port}&secret={Uri.EscapeDataString(p.Secret)}",
            _ => JsonSerializer.Serialize(p, new JsonSerializerOptions { WriteIndented = true })
        };
    }

    public static async Task<SubscriptionMeta> FetchSubscriptionAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && uri.Scheme != "http"))
            throw new ArgumentException("Subscription URL must start with https:// or http://");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"IranVPN/{AppMeta.Version}");
        using var resp = await http.GetAsync(uri, ct);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadAsStringAsync(ct);

        string title = "Subscription";
        if (resp.Headers.TryGetValues("profile-title", out var ptVals))
            title = ptVals.FirstOrDefault() ?? title;

        long? total = null, used = null, expire = null;
        if (resp.Headers.TryGetValues("subscription-userinfo", out var uiVals))
        {
            var hdr = uiVals.FirstOrDefault() ?? "";
            long up = 0, down = 0;
            foreach (var part in hdr.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=');
                if (kv.Length != 2) continue;
                var k = kv[0].Trim().ToLowerInvariant();
                if (!long.TryParse(kv[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val)) continue;
                if (k == "upload") up = val;
                else if (k == "download") down = val;
                else if (k == "total") total = val;
                else if (k == "expire") expire = val;
            }
            if (up > 0 || down > 0 || total.HasValue) used = up + down;
        }
        return new SubscriptionMeta(body, title, total, used, expire);
    }

    private static List<string> SplitLines(string s) =>
        s.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public static string? TryDecodeBase64Utf8(string input)
    {
        var s = input.Trim().Replace('-', '+').Replace('_', '/');
        s = Regex.Replace(s, @"\s+", "");
        if (s.Length < 4) return null;
        var mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        else if (mod == 1) return null;
        try
        {
            var bytes = Convert.FromBase64String(s);
            var text = Encoding.UTF8.GetString(bytes);
            if (text.Any(c => c < 0x09 && c != 0)) return null;
            return text;
        }
        catch { return null; }
    }
}
