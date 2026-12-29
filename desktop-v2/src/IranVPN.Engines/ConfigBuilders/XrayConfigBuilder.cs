using System.Text.Json;
using IranVPN.Core.Domain;

namespace IranVPN.Engines.ConfigBuilders;

public sealed record XrayBuildResult(string Json, int SocksPort, int HttpPort, int ApiPort);

/// <summary>
/// Generates strictly validated Xray-core v26.12.22 JSON configs using the new flat outbound settings schema
/// (settings.vnext/settings.servers were removed in Xray 26.x).
/// </summary>
public static class XrayConfigBuilder
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static XrayBuildResult Build(VpnProfile p, AppPreferences prefs, int socksPort, int httpPort, int apiPort)
    {
        var outbound = BuildOutbound(p);
        var root = new Dictionary<string, object?>
        {
            ["log"] = new Dictionary<string, object?> { ["loglevel"] = "warning" },
            ["inbounds"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["tag"] = "socks-in",
                    ["listen"] = "127.0.0.1",
                    ["port"] = socksPort,
                    ["protocol"] = "socks",
                    ["settings"] = new Dictionary<string, object?> { ["udp"] = true, ["auth"] = "noauth" }
                },
                new Dictionary<string, object?>
                {
                    ["tag"] = "http-in",
                    ["listen"] = "127.0.0.1",
                    ["port"] = httpPort,
                    ["protocol"] = "http"
                }
            },
            ["outbounds"] = new object[]
            {
                outbound,
                new Dictionary<string, object?> { ["tag"] = "direct", ["protocol"] = "freedom" }
            },
            ["routing"] = new Dictionary<string, object?>
            {
                ["domainStrategy"] = prefs.Ipv6Mode == "TUNNEL" ? "AsIs" : "IPIfNonMatch",
                ["rules"] = prefs.BypassLan
                    ? new object[] { new Dictionary<string, object?> { ["type"] = "field", ["ip"] = new[] { "geoip:private" }, ["outboundTag"] = "direct" } }
                    : Array.Empty<object>()
            }
        };
        return new XrayBuildResult(JsonSerializer.Serialize(root, JsonOpts), socksPort, httpPort, apiPort);
    }

    private static Dictionary<string, object?> BuildOutbound(VpnProfile p)
    {
        var port = p.Port > 0 ? p.Port : ProtocolSpecs.DefaultPort(p.Protocol);
        var stream = BuildStreamSettings(p);

        return p.Protocol switch
        {
            ProtocolId.VLESS => new Dictionary<string, object?>
            {
                ["tag"] = "proxy",
                ["protocol"] = "vless",
                ["settings"] = new Dictionary<string, object?>
                {
                    ["address"] = p.Server.Trim(),
                    ["port"] = port,
                    ["id"] = p.Uuid.Trim(),
                    ["encryption"] = "none",
                    ["flow"] = string.IsNullOrWhiteSpace(p.Flow) ? "" : p.Flow.Trim()
                },
                ["streamSettings"] = stream
            },
            ProtocolId.VMESS => new Dictionary<string, object?>
            {
                ["tag"] = "proxy",
                ["protocol"] = "vmess",
                ["settings"] = new Dictionary<string, object?>
                {
                    ["address"] = p.Server.Trim(),
                    ["port"] = port,
                    ["id"] = p.Uuid.Trim(),
                    ["security"] = string.IsNullOrWhiteSpace(p.Method) ? "auto" : p.Method.Trim()
                },
                ["streamSettings"] = stream
            },
            ProtocolId.TROJAN => new Dictionary<string, object?>
            {
                ["tag"] = "proxy",
                ["protocol"] = "trojan",
                ["settings"] = new Dictionary<string, object?>
                {
                    ["address"] = p.Server.Trim(),
                    ["port"] = port,
                    ["password"] = p.Password
                },
                ["streamSettings"] = stream
            },
            ProtocolId.SHADOWSOCKS => new Dictionary<string, object?>
            {
                ["tag"] = "proxy",
                ["protocol"] = "shadowsocks",
                ["settings"] = new Dictionary<string, object?>
                {
                    ["address"] = p.Server.Trim(),
                    ["port"] = port,
                    ["method"] = string.IsNullOrWhiteSpace(p.Method) ? "aes-256-gcm" : p.Method.Trim(),
                    ["password"] = p.Password
                }
            },
            _ => throw new NotSupportedException($"Protocol {p.Protocol} is not handled by XrayConfigBuilder.")
        };
    }

    private static Dictionary<string, object?> BuildStreamSettings(VpnProfile p)
    {
        var net = p.Transport.Trim().ToLowerInvariant() switch
        {
            "ws" => "ws",
            "grpc" => "grpc",
            "httpupgrade" => "httpupgrade",
            "xhttp" or "splithttp" => "xhttp",
            _ => "raw"
        };

        var stream = new Dictionary<string, object?> { ["network"] = net };
        var sni = string.IsNullOrWhiteSpace(p.Sni) ? p.Server.Trim() : p.Sni.Trim();
        var fp = string.IsNullOrWhiteSpace(p.Fingerprint) ? "chrome" : p.Fingerprint.Trim();

        if (!string.IsNullOrWhiteSpace(p.PublicKey) && p.Protocol == ProtocolId.VLESS)
        {
            stream["security"] = "reality";
            stream["realitySettings"] = new Dictionary<string, object?>
            {
                ["serverName"] = sni,
                ["fingerprint"] = fp,
                ["publicKey"] = p.PublicKey.Trim(),
                ["shortId"] = p.ShortId.Trim(),
                ["spiderX"] = string.IsNullOrWhiteSpace(p.SpiderX) ? "/" : p.SpiderX.Trim()
            };
        }
        else if (p.Tls)
        {
            stream["security"] = "tls";
            stream["tlsSettings"] = new Dictionary<string, object?>
            {
                ["serverName"] = sni,
                ["allowInsecure"] = p.AllowInsecure,
                ["fingerprint"] = fp
            };
        }
        else
        {
            stream["security"] = "none";
        }

        if (net == "ws")
            stream["wsSettings"] = new Dictionary<string, object?>
            {
                ["path"] = string.IsNullOrWhiteSpace(p.Path) ? "/" : p.Path,
                ["headers"] = string.IsNullOrWhiteSpace(p.Host) ? null : new Dictionary<string, string> { ["Host"] = p.Host }
            };
        else if (net == "grpc")
            stream["grpcSettings"] = new Dictionary<string, object?> { ["serviceName"] = p.Path };
        else if (net == "httpupgrade")
            stream["httpupgradeSettings"] = new Dictionary<string, object?>
            {
                ["path"] = string.IsNullOrWhiteSpace(p.Path) ? "/" : p.Path,
                ["host"] = string.IsNullOrWhiteSpace(p.Host) ? sni : p.Host
            };
        else if (net == "xhttp")
            stream["xhttpSettings"] = new Dictionary<string, object?>
            {
                ["path"] = string.IsNullOrWhiteSpace(p.Path) ? "/" : p.Path,
                ["host"] = string.IsNullOrWhiteSpace(p.Host) ? sni : p.Host
            };

        return stream;
    }
}
