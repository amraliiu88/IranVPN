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
        var text = (rawInput ?? "").TrimStart('\uFEFF').Trim();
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

        // 0. Plaintext NPVT1 / NPVTSUB1 header block (with or without colon)
        if (TryParseNpvEnvelope(text, existing, out var npvItems))
        {
            foreach (var it in npvItems) AddItem(it);
            return Summarize(items);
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

        // 3. Check whole-document JSON (Iran VPN profile, sing-box, Xray, NPVO1 open envelope)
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
            && !lines[0].StartsWith("NPVS", StringComparison.Ordinal)
            && !lines[0].EndsWith(".npvs", StringComparison.OrdinalIgnoreCase)
            && !lines[0].EndsWith(".npvt", StringComparison.OrdinalIgnoreCase)
            && !lines[0].EndsWith(".npv4", StringComparison.OrdinalIgnoreCase)
            && !lines[0].EndsWith(".inpv", StringComparison.OrdinalIgnoreCase))
        {
            var decoded = TryDecodeBase64Utf8(lines[0]);
            if (!string.IsNullOrWhiteSpace(decoded) && (decoded.Contains("://") || decoded.TrimStart().StartsWith('{') || decoded.TrimStart().StartsWith('[')))
                return ParseBatch(decoded, existing);
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
            if (TryParseNpvEnvelope(trimmed, [], out var envItems))
            {
                foreach (var it in envItems) AddItem(it);
                continue;
            }
            AddItem(ParseSingleLine(trimmed));
        }

        return Summarize(items);
    }

    public static BatchImportReport ParseFileBytes(byte[] bytes, string? fileName, IReadOnlyList<VpnProfile> existing)
    {
        const int MaxFileBytes = 5 * 1024 * 1024;
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var isNpvExt = ext is ".npvt" or ".npvs" or ".npv4" or ".inpv";

        if (bytes == null || bytes.Length == 0)
            return Summarize([new(fileName ?? "file", "INVALID", Reason: "Selected file is empty.")]);
        if (bytes.Length > MaxFileBytes)
            return Summarize([new(fileName ?? "file", "INVALID", Reason: "File exceeds 5 MiB import limit.")]);

        // Sniff content first: even a .npvs/.npvt file may contain open UTF-8 JSON/NPVO1/URIs.
        if (IsBinaryPayload(bytes))
        {
            var msg = isNpvExt
                ? $"Encrypted/binary NPV Tunnel file ({ext}) cannot be imported without bypassing proprietary encryption. Export an unprotected V2Ray/Xray link (vless://, vmess://, trojan://, ss://, ssh://), Xray/sing-box JSON, or open NPVO1/NPVT1 config from the owner app."
                : "Binary file is not a supported UTF-8 text/JSON VPN configuration.";
            return Summarize([new(fileName ?? "file", isNpvExt ? "INCOMPATIBLE" : "INVALID", Reason: msg)]);
        }

        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        return ParseBatch(text, existing);
    }

    private static bool IsBinaryPayload(byte[] bytes)
    {
        var checkLen = Math.Min(bytes.Length, 4096);
        var ctrl = 0;
        for (var i = 0; i < checkLen; i++)
        {
            var b = bytes[i];
            if (b == 0) return true;
            if (b < 0x09 || (b >= 0x0E && b <= 0x1F)) ctrl++;
        }
        if (checkLen > 0 && (double)ctrl / checkLen > 0.05) return true;
        try
        {
            _ = new UTF8Encoding(false, true).GetString(bytes);
            return false;
        }
        catch { return true; }
    }

    private static bool TryParseNpvEnvelope(string input, IReadOnlyList<VpnProfile> existing, out List<ImportItem> results)
    {
        results = [];
        var trimmed = input.Trim();
        var snippet = trimmed.Length > 64 ? trimmed[..64] + "..." : trimmed;

        string? payload = null;
        if (trimmed.StartsWith("NPVO1:", StringComparison.OrdinalIgnoreCase))
            payload = trimmed[6..].Trim();
        else if (trimmed.StartsWith("NPVT1:", StringComparison.OrdinalIgnoreCase))
            payload = trimmed[6..].Trim();
        else if (trimmed.StartsWith("NPVTSUB1:", StringComparison.OrdinalIgnoreCase))
            payload = trimmed[9..].Trim();
        else if (trimmed.StartsWith("NPVT1 ", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("NPVT1\n", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("NPVT1\r", StringComparison.OrdinalIgnoreCase))
            payload = trimmed[5..].Trim();
        else if (trimmed.StartsWith("NPVTSUB1 ", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("NPVTSUB1\n", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("NPVTSUB1\r", StringComparison.OrdinalIgnoreCase))
            payload = trimmed[8..].Trim();
        else
            return false;

        if (string.IsNullOrWhiteSpace(payload))
        {
            results.Add(new(snippet, "INCOMPATIBLE", Reason: "Empty NPV envelope payload."));
            return true;
        }

        // Plaintext JSON or URI list directly after header
        if (payload.StartsWith('{') || payload.StartsWith('['))
        {
            results.AddRange(ParseJsonDocument(payload));
            return true;
        }
        if (payload.Contains("://"))
        {
            var extracted = ExtractSupportedUris(payload);
            if (extracted.Count > 0)
            {
                foreach (var u in extracted) results.Add(ParseSingleLine(u));
                return true;
            }
        }

        // Base64-encoded open JSON or multi-line URI bundle
        var decoded = TryDecodeBase64Utf8(payload);
        if (!string.IsNullOrWhiteSpace(decoded))
        {
            var dTrim = decoded.TrimStart('\uFEFF').Trim();
            if (dTrim.StartsWith('{') || dTrim.StartsWith('['))
            {
                results.AddRange(ParseJsonDocument(dTrim));
                return true;
            }
            if (dTrim.Contains("://"))
            {
                var nested = ParseBatch(dTrim, existing);
                results.AddRange(nested.Items);
                return true;
            }
        }

        results.Add(new(snippet, "INCOMPATIBLE", Reason: "Encrypted/proprietary or unsupported NPV Tunnel payload (.npvt/.npvs/npvs1:/npvt1:). Export an unprotected link (vless://, vmess://, trojan://, ss://, ssh://) or Xray/sing-box JSON from the owner app."));
        return true;
    }

    private static List<string> ExtractSupportedUris(string text)
    {
        var matches = Regex.Matches(
            text,
            @"(?:vless|vmess|trojan|ss|ssr|hysteria2|hy2|hysteria|tuic|wireguard|wg|ssh|socks5|socks4a|socks4|socks|https?|tg)://[^\s""'<>]+",
            RegexOptions.IgnoreCase);
        return matches.Select(m => m.Value).ToList();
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
            || line.StartsWith("NPVS", StringComparison.Ordinal)
            || line.StartsWith("npv4://", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("inpv://", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("npvt://", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("npvs://", StringComparison.OrdinalIgnoreCase)
            || (!line.Contains("://") && (line.EndsWith(".npvs", StringComparison.OrdinalIgnoreCase)
                || line.EndsWith(".npvt", StringComparison.OrdinalIgnoreCase)
                || line.EndsWith(".npv4", StringComparison.OrdinalIgnoreCase)
                || line.EndsWith(".inpv", StringComparison.OrdinalIgnoreCase))))
            return new(snippet, "INCOMPATIBLE", Reason: "Encrypted/proprietary NPV Tunnel format (.npvt/.npvs/.npv4/.inpv/npvs1:) has no public unprotected specification and cannot be imported without bypassing encryption.");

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
                // Encrypted proprietary NPV container (e.g., AppKey + Data/Config)
                if (root.TryGetProperty("AppKey", out _) || root.TryGetProperty("npvs", out _))
                {
                    list.Add(new("NPV Encrypted", "INCOMPATIBLE", Reason: "Encrypted/proprietary NPV Tunnel container has no public specification and cannot be imported without bypassing encryption."));
                    return list;
                }

                // Open NPVO1 / NPVT1 JSON envelopes (even if saved with .npvs/.npvt extension)
                var isNpvo = root.TryGetProperty("format", out var fmtEl)
                    && fmtEl.ValueKind == JsonValueKind.String
                    && string.Equals(fmtEl.GetString(), "NPVO1", StringComparison.OrdinalIgnoreCase);
                foreach (var key in new[] { "configs", "v2rayConfigs", "xrayConfigs", "sshConfigs", "profiles" })
                {
                    if (!root.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                    var defaultType = key == "sshConfigs" ? "ssh" : "";
                    foreach (var el in arr.EnumerateArray())
                    {
                        if (el.ValueKind == JsonValueKind.String)
                        {
                            var s = (el.GetString() ?? "").Trim();
                            if (string.IsNullOrEmpty(s)) continue;
                            if (TryParseNpvEnvelope(s, [], out var envItems))
                                list.AddRange(envItems);
                            else
                                list.Add(ParseSingleLine(s));
                        }
                        else if (el.ValueKind == JsonValueKind.Object)
                        {
                            var item = ParseSingBoxNode(el, defaultType);
                            if (item != null) list.Add(item);
                        }
                    }
                }
                if (list.Count > 0) return list;
                if (isNpvo)
                {
                    list.Add(new("NPVO1", "INCOMPATIBLE", Reason: "NPVO1 JSON envelope did not contain any supported config entries."));
                    return list;
                }

                // sing-box / Xray config with outbounds / endpoints / singular outbound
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
                if (root.TryGetProperty("outbound", out var singleOb) && singleOb.ValueKind == JsonValueKind.Object)
                {
                    var item = ParseSingBoxNode(singleOb);
                    if (item != null) list.Add(item);
                }
                if (list.Count > 0) return list;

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
                    if (el.ValueKind == JsonValueKind.String)
                    {
                        var s = (el.GetString() ?? "").Trim();
                        if (string.IsNullOrEmpty(s)) continue;
                        if (TryParseNpvEnvelope(s, [], out var envItems))
                            list.AddRange(envItems);
                        else
                            list.Add(ParseSingleLine(s));
                    }
                    else
                    {
                        var it = ParseSingBoxNode(el);
                        if (it != null) list.Add(it);
                    }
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

    private static ImportItem? ParseSingBoxNode(JsonElement el, string defaultType = "")
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        static string SOf(JsonElement obj, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (obj.TryGetProperty(k, out var x) && x.ValueKind == JsonValueKind.String)
                {
                    var v = x.GetString() ?? "";
                    if (v.Length > 0) return v;
                }
            }
            return "";
        }
        static int IOf(JsonElement obj, int def, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (!obj.TryGetProperty(k, out var x)) continue;
                if (x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var v)) return v;
                if (x.ValueKind == JsonValueKind.String && int.TryParse(x.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv)) return sv;
            }
            return def;
        }
        static bool BOf(JsonElement obj, string key) =>
            obj.TryGetProperty(key, out var x) && x.ValueKind is JsonValueKind.True or JsonValueKind.False && x.GetBoolean();
        static JsonElement? ObjOf(JsonElement obj, string key) =>
            obj.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.Object ? x : null;
        static JsonElement? FirstArrObj(JsonElement obj, string key) =>
            obj.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.Array && x.GetArrayLength() > 0 && x[0].ValueKind == JsonValueKind.Object ? x[0] : null;

        string S(string k) => SOf(el, k);
        var type = SOf(el, "type", "protocol").ToLowerInvariant();
        if (string.IsNullOrEmpty(type))
        {
            if (el.TryGetProperty("v", out _) && el.TryGetProperty("add", out _) && el.TryGetProperty("id", out _))
                type = "vmess";
            else
                type = defaultType;
        }
        if (type is "direct" or "block" or "dns" or "selector" or "urltest" or "freedom" or "blackhole" or "") return null;

        var settingsObj = ObjOf(el, "settings");
        var vnextFirst = settingsObj.HasValue ? FirstArrObj(settingsObj.Value, "vnext") : null;
        var vnextUser = vnextFirst.HasValue ? FirstArrObj(vnextFirst.Value, "users") : null;
        var serverFirst = settingsObj.HasValue ? FirstArrObj(settingsObj.Value, "servers") : null;

        var server = SOf(el, "server", "address", "add", "host");
        if (string.IsNullOrEmpty(server) && vnextFirst.HasValue) server = SOf(vnextFirst.Value, "address", "server");
        if (string.IsNullOrEmpty(server) && serverFirst.HasValue) server = SOf(serverFirst.Value, "address", "server");

        var defPort = type == "ssh" ? 22 : (type == "shadowsocks" ? 8388 : (type == "socks" ? 1080 : (type == "http" ? 8080 : 443)));
        var port = IOf(el, -1, "server_port", "port");
        if (port <= 0 && vnextFirst.HasValue) port = IOf(vnextFirst.Value, -1, "port", "server_port");
        if (port <= 0 && serverFirst.HasValue) port = IOf(serverFirst.Value, -1, "port", "server_port");
        if (port <= 0) port = defPort;

        var tag = SOf(el, "tag", "remarks", "ps", "name");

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

        var uuid = SOf(el, "uuid", "id");
        if (string.IsNullOrEmpty(uuid) && vnextUser.HasValue) uuid = SOf(vnextUser.Value, "id", "uuid");
        var flow = S("flow");
        if (string.IsNullOrEmpty(flow) && vnextUser.HasValue) flow = SOf(vnextUser.Value, "flow");
        var password = S("password");
        if (string.IsNullOrEmpty(password) && serverFirst.HasValue) password = SOf(serverFirst.Value, "password");
        var method = S("method");
        if (string.IsNullOrEmpty(method) && serverFirst.HasValue) method = SOf(serverFirst.Value, "method");
        var username = SOf(el, "username", "user");

        var p = new VpnProfile
        {
            Protocol = proto,
            Name = string.IsNullOrEmpty(tag) ? $"{proto} {server}" : tag,
            Server = server,
            Port = port,
            Uuid = uuid,
            Password = password,
            Username = username,
            Method = method,
            Flow = flow,
            AuthStr = S("auth_str"),
            PrivateKey = S("private_key"),
            PublicKey = S("peer_public_key"),
            PresharedKey = S("pre_shared_key"),
            Host = SOf(el, "host"),
            Path = SOf(el, "path"),
            Sni = SOf(el, "sni"),
            SourceFormat = "json"
        };

        // sing-box TLS + transport
        if (ObjOf(el, "tls") is { } tls)
        {
            p.Tls = BOf(tls, "enabled");
            var sn = SOf(tls, "server_name", "serverName");
            if (!string.IsNullOrEmpty(sn)) p.Sni = sn;
            p.AllowInsecure = BOf(tls, "insecure");
            if (ObjOf(tls, "utls") is { } utls)
            {
                var fp = SOf(utls, "fingerprint");
                if (!string.IsNullOrEmpty(fp)) p.Fingerprint = fp;
            }
            if (ObjOf(tls, "reality") is { } real)
            {
                if (BOf(real, "enabled")) p.Tls = true;
                var pbk = SOf(real, "public_key", "publicKey");
                var sid = SOf(real, "short_id", "shortId");
                if (!string.IsNullOrEmpty(pbk)) p.PublicKey = pbk;
                if (!string.IsNullOrEmpty(sid)) p.ShortId = sid;
            }
        }
        if (ObjOf(el, "transport") is { } tr)
        {
            var net = SOf(tr, "type");
            if (!string.IsNullOrEmpty(net)) p.Transport = net.ToLowerInvariant();
            var trPath = SOf(tr, "path", "service_name");
            if (!string.IsNullOrEmpty(trPath)) p.Path = trPath;
            if (ObjOf(tr, "headers") is { } hdrs)
            {
                var h = SOf(hdrs, "Host", "host");
                if (!string.IsNullOrEmpty(h)) p.Host = h;
            }
            var trHost = SOf(tr, "host");
            if (!string.IsNullOrEmpty(trHost)) p.Host = trHost;
        }

        // Xray streamSettings (TLS / REALITY / WS / gRPC / HTTPUpgrade / XHTTP)
        if (ObjOf(el, "streamSettings") is { } ss)
        {
            var net = SOf(ss, "network");
            if (!string.IsNullOrEmpty(net)) p.Transport = net.ToLowerInvariant();
            var sec = SOf(ss, "security").ToLowerInvariant();
            if (sec is "tls" or "reality") p.Tls = true;
            if (ObjOf(ss, "tlsSettings") is { } ts)
            {
                p.Tls = true;
                var sn = SOf(ts, "serverName", "server_name");
                if (!string.IsNullOrEmpty(sn)) p.Sni = sn;
                var fp = SOf(ts, "fingerprint");
                if (!string.IsNullOrEmpty(fp)) p.Fingerprint = fp;
                if (BOf(ts, "allowInsecure")) p.AllowInsecure = true;
            }
            if (ObjOf(ss, "realitySettings") is { } rs)
            {
                p.Tls = true;
                var sn = SOf(rs, "serverName", "server_name");
                if (!string.IsNullOrEmpty(sn)) p.Sni = sn;
                var fp = SOf(rs, "fingerprint");
                if (!string.IsNullOrEmpty(fp)) p.Fingerprint = fp;
                var pbk = SOf(rs, "publicKey", "public_key");
                var sid = SOf(rs, "shortId", "short_id");
                var spx = SOf(rs, "spiderX", "spider_x");
                if (!string.IsNullOrEmpty(pbk)) p.PublicKey = pbk;
                if (!string.IsNullOrEmpty(sid)) p.ShortId = sid;
                if (!string.IsNullOrEmpty(spx)) p.SpiderX = spx;
            }
            if (ObjOf(ss, "wsSettings") is { } ws)
            {
                var wp = SOf(ws, "path");
                if (!string.IsNullOrEmpty(wp)) p.Path = wp;
                if (ObjOf(ws, "headers") is { } wsHdrs)
                {
                    var wh = SOf(wsHdrs, "Host", "host");
                    if (!string.IsNullOrEmpty(wh)) p.Host = wh;
                }
            }
            if (ObjOf(ss, "grpcSettings") is { } gs)
            {
                var svc = SOf(gs, "serviceName", "service_name");
                if (!string.IsNullOrEmpty(svc)) p.Path = svc;
            }
            if (ObjOf(ss, "httpupgradeSettings") is { } hu)
            {
                var hp = SOf(hu, "path");
                var hh = SOf(hu, "host");
                if (!string.IsNullOrEmpty(hp)) p.Path = hp;
                if (!string.IsNullOrEmpty(hh)) p.Host = hh;
            }
            if (ObjOf(ss, "xhttpSettings") is { } xh)
            {
                var xp = SOf(xh, "path");
                var xhHost = SOf(xh, "host");
                if (!string.IsNullOrEmpty(xp)) p.Path = xp;
                if (!string.IsNullOrEmpty(xhHost)) p.Host = xhHost;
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
