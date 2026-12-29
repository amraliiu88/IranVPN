using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using IranVPN.Core.Domain;
using IranVPN.Core.Parsing;

namespace IranVPN.Engines.ConfigBuilders;

public sealed record SingBoxBuildResult(string Json, int MixedPort, int ClashApiPort, string ClashSecret, bool UsesTun);

/// <summary>
/// Generates strictly validated sing-box 1.14.11 JSON configs for ALL 14 supported protocols:
/// VLESS, VMess, Trojan, Shadowsocks, Hysteria v1, Hysteria 2, TUIC v5, WireGuard (endpoint),
/// OpenVPN (built-in userspace openvpn-client endpoint — zero TAP/DCO/MSI 1603!),
/// OpenConnect (built-in openconnect endpoint), SSH, SOCKS4/4a, SOCKS5, HTTP/HTTPS Proxy.
/// </summary>
public static class SingBoxConfigBuilder
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static SingBoxBuildResult Build(
        VpnProfile profile,
        AppPreferences prefs,
        int mixedPort,
        int clashApiPort,
        string clashSecret,
        bool enableTun)
    {
        var dnsServers = BuildDnsServers(profile, prefs, out var dnsTag);
        var inbounds = new List<object>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "mixed",
                ["tag"] = "mixed-in",
                ["listen"] = "127.0.0.1",
                ["listen_port"] = mixedPort,
                ["set_system_proxy"] = false
            }
        };

        if (enableTun)
        {
            var addrs = prefs.Ipv6Mode == "TUNNEL"
                ? new[] { "172.19.0.1/30", "fdfe:dcba:9876::1/126" }
                : new[] { "172.19.0.1/30" };
            var tun = new Dictionary<string, object?>
            {
                ["type"] = "tun",
                ["tag"] = "tun-in",
                ["address"] = addrs,
                ["mtu"] = ClampMtu(profile.Mtu > 0 ? profile.Mtu : prefs.GlobalMtu),
                ["auto_route"] = true,
                ["strict_route"] = prefs.KillSwitchHold,
                ["stack"] = "system"
            };
            inbounds.Add(tun);
        }

        var endpoints = new List<object>();
        var outbounds = new List<object>();
        var finalTag = "proxy";

        if (profile.Protocol == ProtocolId.WIREGUARD)
        {
            endpoints.Add(BuildWireGuardEndpoint(profile, "proxy"));
        }
        else if (profile.Protocol == ProtocolId.OPENVPN)
        {
            endpoints.Add(BuildOpenVpnEndpoint(profile, prefs, "proxy"));
        }
        else if (profile.Protocol == ProtocolId.OPENCONNECT)
        {
            endpoints.Add(BuildOpenConnectEndpoint(profile, prefs, "proxy"));
        }
        else
        {
            outbounds.Add(BuildOutbound(profile, "proxy"));
        }

        outbounds.Add(new Dictionary<string, object?> { ["type"] = "direct", ["tag"] = "direct" });

        var routeRules = new List<object>
        {
            new Dictionary<string, object?> { ["action"] = "sniff" },
            new Dictionary<string, object?> { ["protocol"] = "dns", ["action"] = "hijack-dns" }
        };

        if (prefs.BypassLan)
        {
            routeRules.Add(new Dictionary<string, object?> { ["ip_is_private"] = true, ["outbound"] = "direct" });
        }

        if (prefs.Ipv6Mode == "BLOCK_LEAK" && prefs.FullTunnelMode)
        {
            routeRules.Add(new Dictionary<string, object?>
            {
                ["ip_cidr"] = new[] { "::/0" },
                ["action"] = "reject"
            });
        }

        // Route VPN server address itself directly to prevent routing loops in TUN mode
        if (!string.IsNullOrWhiteSpace(profile.Server) && IPAddress.TryParse(profile.Server.Trim(), out var srvIp))
        {
            var cidr = srvIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                ? $"{srvIp}/128"
                : $"{srvIp}/32";
            routeRules.Insert(0, new Dictionary<string, object?> { ["ip_cidr"] = new[] { cidr }, ["outbound"] = "direct" });
        }

        var root = new Dictionary<string, object?>
        {
            ["log"] = new Dictionary<string, object?> { ["level"] = "warn", ["timestamp"] = true },
            ["dns"] = new Dictionary<string, object?>
            {
                ["servers"] = dnsServers,
                ["final"] = dnsTag,
                ["strategy"] = prefs.Ipv6Mode == "TUNNEL" ? "prefer_ipv4" : "ipv4_only"
            },
            ["inbounds"] = inbounds,
            ["outbounds"] = outbounds,
            ["route"] = new Dictionary<string, object?>
            {
                ["auto_detect_interface"] = true,
                ["default_domain_resolver"] = "dns-local",
                ["rules"] = routeRules,
                ["final"] = finalTag
            },
            ["experimental"] = new Dictionary<string, object?>
            {
                ["clash_api"] = new Dictionary<string, object?>
                {
                    ["external_controller"] = $"127.0.0.1:{clashApiPort}",
                    ["secret"] = clashSecret
                }
            }
        };

        if (endpoints.Count > 0) root["endpoints"] = endpoints;

        return new SingBoxBuildResult(
            JsonSerializer.Serialize(root, JsonOpts),
            mixedPort,
            clashApiPort,
            clashSecret,
            enableTun);
    }

    private static List<object> BuildDnsServers(VpnProfile profile, AppPreferences prefs, out string finalTag)
    {
        var rawDns = string.IsNullOrWhiteSpace(profile.Dns) ? prefs.GlobalDns : profile.Dns;
        var primary = rawDns.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(s => IPAddress.TryParse(s, out _)) ?? "1.1.1.1";

        var servers = new List<object>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "local",
                ["tag"] = "dns-local"
            }
        };

        if (profile.Protocol == ProtocolId.OPENVPN)
        {
            servers.Add(new Dictionary<string, object?>
            {
                ["type"] = "openvpn",
                ["tag"] = "dns-remote",
                ["endpoint"] = "proxy",
                ["accept_default_resolvers"] = true
            });
            finalTag = "dns-remote";
            return servers;
        }
        if (profile.Protocol == ProtocolId.OPENCONNECT)
        {
            servers.Add(new Dictionary<string, object?>
            {
                ["type"] = "openconnect",
                ["tag"] = "dns-remote",
                ["endpoint"] = "proxy",
                ["accept_default_resolvers"] = true
            });
            finalTag = "dns-remote";
            return servers;
        }

        servers.Add(new Dictionary<string, object?>
        {
            ["type"] = "udp",
            ["tag"] = "dns-remote",
            ["server"] = primary,
            ["detour"] = "proxy"
        });
        finalTag = "dns-remote";
        return servers;
    }

    private static Dictionary<string, object?> BuildOutbound(VpnProfile p, string tag)
    {
        var port = p.Port > 0 ? p.Port : ProtocolSpecs.DefaultPort(p.Protocol);
        var host = p.Server.Trim();

        switch (p.Protocol)
        {
            case ProtocolId.VLESS:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "vless",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["uuid"] = p.Uuid.Trim()
                };
                if (!string.IsNullOrWhiteSpace(p.Flow)) ob["flow"] = p.Flow.Trim();
                if (p.Tls || !string.IsNullOrWhiteSpace(p.PublicKey)) ob["tls"] = BuildTls(p, allowReality: true);
                var tr = BuildTransport(p);
                if (tr != null) ob["transport"] = tr;
                return ob;
            }
            case ProtocolId.VMESS:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "vmess",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["uuid"] = p.Uuid.Trim(),
                    ["security"] = string.IsNullOrWhiteSpace(p.Method) ? "auto" : p.Method.Trim(),
                    ["alter_id"] = 0
                };
                if (p.Tls) ob["tls"] = BuildTls(p, allowReality: false);
                var tr = BuildTransport(p);
                if (tr != null) ob["transport"] = tr;
                return ob;
            }
            case ProtocolId.TROJAN:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "trojan",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["password"] = p.Password
                };
                if (p.Tls) ob["tls"] = BuildTls(p, allowReality: false);
                var tr = BuildTransport(p);
                if (tr != null) ob["transport"] = tr;
                return ob;
            }
            case ProtocolId.SHADOWSOCKS:
                return new Dictionary<string, object?>
                {
                    ["type"] = "shadowsocks",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["method"] = string.IsNullOrWhiteSpace(p.Method) ? "aes-256-gcm" : p.Method.Trim(),
                    ["password"] = p.Password
                };
            case ProtocolId.HYSTERIA:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "hysteria",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["up_mbps"] = Math.Max(1, p.UpMbps),
                    ["down_mbps"] = Math.Max(1, p.DownMbps),
                    ["tls"] = BuildTls(p, allowReality: false)
                };
                var auth = string.IsNullOrWhiteSpace(p.AuthStr) ? p.Password : p.AuthStr;
                if (!string.IsNullOrWhiteSpace(auth)) ob["auth_str"] = auth;
                if (!string.IsNullOrWhiteSpace(p.Obfs)) ob["obfs"] = p.Obfs;
                return ob;
            }
            case ProtocolId.HYSTERIA2:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "hysteria2",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["password"] = p.Password,
                    ["tls"] = BuildTls(p, allowReality: false)
                };
                if (!string.IsNullOrWhiteSpace(p.Obfs))
                    ob["obfs"] = new Dictionary<string, object?>
                    {
                        ["type"] = p.Obfs,
                        ["password"] = p.ObfsPassword
                    };
                return ob;
            }
            case ProtocolId.TUIC:
                return new Dictionary<string, object?>
                {
                    ["type"] = "tuic",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["uuid"] = p.Uuid.Trim(),
                    ["password"] = p.Password,
                    ["congestion_control"] = string.IsNullOrWhiteSpace(p.CongestionCtrl) ? "bbr" : p.CongestionCtrl,
                    ["udp_relay_mode"] = string.IsNullOrWhiteSpace(p.UdpRelayMode) ? "native" : p.UdpRelayMode,
                    ["tls"] = BuildTls(p, allowReality: false)
                };
            case ProtocolId.SSH:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "ssh",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["user"] = p.Username
                };
                if (!string.IsNullOrWhiteSpace(p.PrivateKey)) ob["private_key"] = p.PrivateKey;
                else ob["password"] = p.Password;
                return ob;
            }
            case ProtocolId.SOCKS4:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "socks",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["version"] = p.Method == "4a" ? "4a" : "4"
                };
                if (!string.IsNullOrWhiteSpace(p.Username)) ob["username"] = p.Username;
                return ob;
            }
            case ProtocolId.SOCKS5:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "socks",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port,
                    ["version"] = "5"
                };
                if (!string.IsNullOrWhiteSpace(p.Username)) ob["username"] = p.Username;
                if (!string.IsNullOrWhiteSpace(p.Password)) ob["password"] = p.Password;
                return ob;
            }
            case ProtocolId.HTTP_PROXY:
            {
                var ob = new Dictionary<string, object?>
                {
                    ["type"] = "http",
                    ["tag"] = tag,
                    ["server"] = host,
                    ["server_port"] = port
                };
                if (!string.IsNullOrWhiteSpace(p.Username)) ob["username"] = p.Username;
                if (!string.IsNullOrWhiteSpace(p.Password)) ob["password"] = p.Password;
                if (p.Tls) ob["tls"] = BuildTls(p, allowReality: false);
                return ob;
            }
            default:
                throw new NotSupportedException($"Protocol {p.Protocol} is not handled by SingBoxConfigBuilder.");
        }
    }

    private static Dictionary<string, object?> BuildWireGuardEndpoint(VpnProfile p, string tag)
    {
        var addrs = (string.IsNullOrWhiteSpace(p.Address) ? "10.0.0.2/32" : p.Address)
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var peer = new Dictionary<string, object?>
        {
            ["address"] = p.Server.Trim(),
            ["port"] = p.Port > 0 ? p.Port : 51820,
            ["public_key"] = p.PublicKey.Trim(),
            ["allowed_ips"] = new[] { "0.0.0.0/0", "::/0" }
        };
        if (!string.IsNullOrWhiteSpace(p.PresharedKey)) peer["pre_shared_key"] = p.PresharedKey.Trim();
        if (p.KeepAliveSeconds > 0) peer["persistent_keepalive_interval"] = p.KeepAliveSeconds;
        if (!string.IsNullOrWhiteSpace(p.Reserved))
        {
            var res = p.Reserved.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out var b) ? Math.Clamp(b, 0, 255) : -1)
                .Where(x => x >= 0).Take(3).ToArray();
            if (res.Length == 3) peer["reserved"] = res;
        }

        return new Dictionary<string, object?>
        {
            ["type"] = "wireguard",
            ["tag"] = tag,
            ["system"] = false,
            ["mtu"] = ClampMtu(p.Mtu),
            ["address"] = addrs,
            ["private_key"] = p.PrivateKey.Trim(),
            ["peers"] = new[] { peer }
        };
    }

    private static Dictionary<string, object?> BuildOpenVpnEndpoint(VpnProfile p, AppPreferences prefs, string tag)
    {
        var raw = p.RawConfig ?? "";
        var ca = !string.IsNullOrWhiteSpace(p.PublicKey) ? p.PublicKey : ConfigParser.ExtractXmlBlock(raw, "ca");
        var cert = !string.IsNullOrWhiteSpace(p.ClientCert) ? p.ClientCert : ConfigParser.ExtractXmlBlock(raw, "cert");
        var key = !string.IsNullOrWhiteSpace(p.PrivateKey) ? p.PrivateKey : ConfigParser.ExtractXmlBlock(raw, "key");
        var tlsAuth = ConfigParser.ExtractXmlBlock(raw, "tls-auth");
        var tlsCrypt = ConfigParser.ExtractXmlBlock(raw, "tls-crypt");
        var tlsCryptV2 = ConfigParser.ExtractXmlBlock(raw, "tls-crypt-v2");

        var tls = new Dictionary<string, object?>
        {
            ["version_min"] = "1.2",
            ["remote_certificate_tls"] = "server"
        };
        if (!string.IsNullOrWhiteSpace(p.Sni))
            tls["server_name"] = p.Sni.Trim();
        if (!string.IsNullOrWhiteSpace(ca))
            tls["certificate"] = SplitPemLines(ca);
        if (!string.IsNullOrWhiteSpace(cert) && !string.IsNullOrWhiteSpace(key))
        {
            tls["client_certificate"] = SplitPemLines(cert);
            tls["client_key"] = SplitPemLines(key);
        }
        if (!string.IsNullOrWhiteSpace(p.PeerFingerprint))
            tls["peer_fingerprint"] = new[] { p.PeerFingerprint.Replace(":", "").ToLowerInvariant() };

        if (!string.IsNullOrWhiteSpace(tlsCryptV2))
        {
            tls["control_wrap"] = new Dictionary<string, object?>
            {
                ["type"] = "tls_crypt_v2",
                ["key"] = SplitPemLines(tlsCryptV2)
            };
        }
        else if (!string.IsNullOrWhiteSpace(tlsCrypt))
        {
            tls["control_wrap"] = new Dictionary<string, object?>
            {
                ["type"] = "tls_crypt",
                ["key"] = SplitPemLines(tlsCrypt)
            };
        }
        else if (!string.IsNullOrWhiteSpace(tlsAuth))
        {
            var cw = new Dictionary<string, object?>
            {
                ["type"] = "tls_auth",
                ["key"] = SplitPemLines(tlsAuth)
            };
            var dirMatch = Regex.Match(raw, @"(?mi)^\s*key-direction\s+([01])");
            if (dirMatch.Success)
                cw["direction"] = dirMatch.Groups[1].Value == "0" ? "server" : "client";
            tls["control_wrap"] = cw;
        }

        var ep = new Dictionary<string, object?>
        {
            ["type"] = "openvpn-client",
            ["tag"] = tag,
            ["mode"] = "tls",
            ["server"] = p.Server.Trim(),
            ["server_port"] = p.Port > 0 ? p.Port : 1194,
            ["network"] = p.Transport.Equals("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp" : "udp",
            ["system"] = false,
            ["mtu"] = ClampMtu(p.Mtu > 0 ? p.Mtu : 1500),
            ["block_ipv6"] = prefs.Ipv6Mode == "BLOCK_LEAK",
            ["tls"] = tls
        };

        if (!string.IsNullOrWhiteSpace(p.Username)) ep["username"] = p.Username;
        if (!string.IsNullOrWhiteSpace(p.Password)) ep["password"] = p.Password;

        if (!string.IsNullOrWhiteSpace(p.Method))
            ep["data_ciphers"] = new[] { p.Method.Trim(), "AES-256-GCM", "AES-128-GCM", "CHACHA20-POLY1305" };

        var authMatch = Regex.Match(raw, @"(?mi)^\s*auth\s+(\S+)");
        if (authMatch.Success) ep["auth"] = authMatch.Groups[1].Value;

        if (Regex.IsMatch(raw, @"(?mi)^\s*comp-lzo\s+yes\b"))
        {
            ep["compression_lzo"] = "yes";
            ep["allow_compression"] = "yes";
        }
        else if (Regex.IsMatch(raw, @"(?mi)^\s*comp-lzo\b"))
        {
            ep["compression_lzo"] = "adaptive";
            ep["allow_compression"] = "asym";
        }

        if (!prefs.FullTunnelMode)
        {
            ep["pull_filters"] = new[] { new Dictionary<string, object?> { ["action"] = "ignore", ["text"] = "redirect-gateway" } };
        }
        else
        {
            ep["redirect_gateway"] = true;
        }

        return ep;
    }

    private static Dictionary<string, object?> BuildOpenConnectEndpoint(VpnProfile p, AppPreferences prefs, string tag)
    {
        var serverUrl = p.Server.Trim();
        if (!serverUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            serverUrl = $"https://{serverUrl}";
        if (p.Port > 0 && p.Port != 443 && !Regex.IsMatch(serverUrl, @":\d+(/|$)"))
            serverUrl = $"{serverUrl.TrimEnd('/')}:{p.Port}";

        var tls = new Dictionary<string, object?>
        {
            ["insecure"] = p.AllowInsecure
        };
        if (!string.IsNullOrWhiteSpace(p.Sni)) tls["server_name"] = p.Sni.Trim();
        if (!string.IsNullOrWhiteSpace(p.PeerFingerprint)) tls["peer_fingerprint"] = new[] { p.PeerFingerprint.Trim() };
        if (!string.IsNullOrWhiteSpace(p.PublicKey) && p.PublicKey.Contains("BEGIN CERTIFICATE"))
            tls["certificate_authority"] = SplitPemLines(p.PublicKey);
        if (!string.IsNullOrWhiteSpace(p.ClientCert) && !string.IsNullOrWhiteSpace(p.PrivateKey))
        {
            tls["client_certificate"] = SplitPemLines(p.ClientCert);
            tls["client_key"] = SplitPemLines(p.PrivateKey);
        }

        var ep = new Dictionary<string, object?>
        {
            ["type"] = "openconnect",
            ["tag"] = tag,
            ["system"] = false,
            ["server"] = serverUrl,
            ["flavor"] = string.IsNullOrWhiteSpace(p.OpenConnectFlavor) ? "anyconnect" : p.OpenConnectFlavor.Trim().ToLowerInvariant(),
            ["ipv6_disabled"] = prefs.Ipv6Mode == "BLOCK_LEAK",
            ["mtu"] = ClampMtu(p.Mtu > 0 ? p.Mtu : 1406),
            ["tls"] = tls
        };
        if (!string.IsNullOrWhiteSpace(p.Username)) ep["username"] = p.Username;
        if (!string.IsNullOrWhiteSpace(p.Password)) ep["password"] = p.Password;
        if (!string.IsNullOrWhiteSpace(p.AuthGroup)) ep["auth_group"] = p.AuthGroup;
        if (!string.IsNullOrWhiteSpace(p.Cookie)) ep["cookie"] = p.Cookie;
        return ep;
    }

    private static Dictionary<string, object?> BuildTls(VpnProfile p, bool allowReality)
    {
        var tls = new Dictionary<string, object?>
        {
            ["enabled"] = true,
            ["server_name"] = string.IsNullOrWhiteSpace(p.Sni) ? p.Server.Trim() : p.Sni.Trim(),
            ["insecure"] = p.AllowInsecure
        };
        if (!string.IsNullOrWhiteSpace(p.Alpn))
            tls["alpn"] = p.Alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var fp = string.IsNullOrWhiteSpace(p.Fingerprint) ? "chrome" : p.Fingerprint.Trim();
        if (allowReality && !string.IsNullOrWhiteSpace(p.PublicKey))
        {
            tls["utls"] = new Dictionary<string, object?> { ["enabled"] = true, ["fingerprint"] = fp };
            tls["reality"] = new Dictionary<string, object?>
            {
                ["enabled"] = true,
                ["public_key"] = p.PublicKey.Trim(),
                ["short_id"] = p.ShortId.Trim()
            };
        }
        else if (!string.IsNullOrWhiteSpace(p.Fingerprint))
        {
            tls["utls"] = new Dictionary<string, object?> { ["enabled"] = true, ["fingerprint"] = fp };
        }
        return tls;
    }

    private static Dictionary<string, object?>? BuildTransport(VpnProfile p)
    {
        var net = p.Transport.Trim().ToLowerInvariant();
        return net switch
        {
            "ws" => new Dictionary<string, object?>
            {
                ["type"] = "ws",
                ["path"] = string.IsNullOrWhiteSpace(p.Path) ? "/" : p.Path,
                ["headers"] = string.IsNullOrWhiteSpace(p.Host) ? null : new Dictionary<string, string> { ["Host"] = p.Host }
            },
            "grpc" => new Dictionary<string, object?>
            {
                ["type"] = "grpc",
                ["service_name"] = p.Path
            },
            "httpupgrade" => new Dictionary<string, object?>
            {
                ["type"] = "httpupgrade",
                ["host"] = string.IsNullOrWhiteSpace(p.Host) ? p.Sni : p.Host,
                ["path"] = string.IsNullOrWhiteSpace(p.Path) ? "/" : p.Path
            },
            _ => null
        };
    }

    private static string[] SplitPemLines(string pem) =>
        pem.Replace("\r\n", "\n").Trim().Split('\n');

    private static int ClampMtu(int mtu) =>
        mtu is >= 1280 and <= 9000 ? mtu : 1420;
}
