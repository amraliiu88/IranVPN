using System.Text;
using IranVPN.Core.Domain;
using IranVPN.Core.Parsing;
using IranVPN.Core.Security;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Engines.Implementations;
using IranVPN.Platform;
using Xunit;

namespace IranVPN.Tests;

public sealed class CoreAndEngineTests
{
    private const string SingBoxBin = "/home/antigravity/OmniTunnel/.cache-engines/desktop/bins/sing-box-linux-amd64";
    private const string XrayBin = "/home/antigravity/OmniTunnel/.cache-engines/desktop/xray/linux-amd64/xray";

    [Fact]
    public void Parser_SupportsAllStandardProtocolsAndRejectsEncryptedNpv()
    {
        var samples = new[]
        {
            "vless://11111111-1111-1111-1111-111111111111@v.example.com:443?encryption=none&security=reality&sni=example.com&fp=chrome&pbk=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&sid=aabbccdd&type=tcp&flow=xtls-rprx-vision#VLESS",
            "vmess://eyJ2IjoiMiIsInBzIjoiVk1lc3MiLCJhZGQiOiJtLmV4YW1wbGUuY29tIiwicG9ydCI6IjQ0MyIsImlkIjoiMTExMTExMTEtMTExMS0xMTExLTExMTEtMTExMTExMTExMTExIiwiYWlkIjoiMCIsInNjeSI6ImF1dG8iLCJuZXQiOiJ3cyIsInBhdGgiOiIvd3MiLCJ0bHMiOiJ0bHMifQ==",
            "trojan://pass123@t.example.com:443?security=tls&sni=t.example.com#Trojan",
            "ss://YWVzLTI1Ni1nY206c2VjcmV0@s.example.com:8388#SS",
            "hysteria://h1.example.com:443?auth=myauth&upmbps=50&downmbps=100&peer=h1.example.com#Hy1",
            "hy2://h2pass@h2.example.com:443?sni=h2.example.com&obfs=salamander&obfs-password=op#Hy2",
            "tuic://11111111-1111-1111-1111-111111111111:tp@tu.example.com:443?sni=tu.example.com&alpn=h3#TUIC",
            "wireguard://AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=@198.51.100.1:51820?publickey=BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=&address=10.0.0.2/32#WG",
            "ssh://alice:sshpass@sh.example.com:22#SSH",
            "socks4://198.51.100.2:1080#S4",
            "socks4a://198.51.100.3:1080#S4a",
            "socks5://u:p@198.51.100.4:1080#S5",
            "http://u:p@198.51.100.5:8080#HTTP",
            "https://u:p@198.51.100.6:8443#HTTPS",
            "tg://proxy?server=198.51.100.7&port=443&secret=dd00112233445566778899aabbccddeeff",
            "t.me/socks?server=198.51.100.8&port=1080&user=u&pass=p",
            "npvs1:opaqueencrypted",
            "ssr://MTk4LjUxLjEwMC45OjgzODg6b3JpZ2luOmFlcy0yNTYtY2ZiOnBsYWluOnkybHdkSEJoYzNNLw"
        };

        var report = ConfigParser.ParseBatch(string.Join('\n', samples), []);
        Assert.Equal(16, report.Imported);
        Assert.Equal(2, report.Incompatible); // npvs1 + ssr
        Assert.Equal(0, report.Invalid);
    }

    [Fact]
    public void Parser_DetectsIncompleteCredentialsForOvpnAndOsVpn()
    {
        var ovpn = "client\ndev tun\nproto udp\nremote vpn.example.com 1194\nauth-user-pass\n<ca>\n-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n</ca>";
        var rOvpn = ConfigParser.ParseBatch(ovpn, []);
        Assert.Equal(1, rOvpn.Incomplete);
        Assert.Contains("username", rOvpn.Items[0].MissingFields!);
        Assert.Contains("password", rOvpn.Items[0].MissingFields!);

        var rL2tp = ConfigParser.ParseBatch("l2tp://vpn.example.com", []);
        Assert.Equal(1, rL2tp.Incomplete);
        Assert.Contains("presharedKey", rL2tp.Items[0].MissingFields!);

        var rSstp = ConfigParser.ParseBatch("sstp://vpn.example.com", []);
        Assert.Equal(1, rSstp.Incomplete);
        Assert.Contains("username", rSstp.Items[0].MissingFields!);

        var rOc = ConfigParser.ParseBatch("openconnect://vpn.example.com", []);
        Assert.Equal(1, rOc.Incomplete);
        Assert.Contains("password", rOc.Items[0].MissingFields!);
    }

    [Fact]
    public void Parser_SupportsOpenNpvo1AndDetectsDuplicates()
    {
        var inner = "{\"protocol\":\"VLESS\",\"server\":\"npv.example.com\",\"port\":443,\"uuid\":\"11111111-1111-1111-1111-111111111111\",\"tls\":true}";
        var line = "NPVO1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(inner));
        var r1 = ConfigParser.ParseBatch(line, []);
        Assert.Equal(1, r1.Imported);
        var r2 = ConfigParser.ParseBatch(line, [r1.Items[0].Profile!]);
        Assert.Equal(1, r2.Duplicates);
    }

    [Fact]
    public void Parser_DetectsSubscriptionUrlAndRejectsEncryptedNpvVariants()
    {
        var rSub = ConfigParser.ParseBatch("https://panel.example.com/sub/abc123", []);
        Assert.Equal("SUBSCRIPTION_URL", rSub.Items[0].Status);

        var rProxy = ConfigParser.ParseBatch("https://user:pass@proxy.example.com:8443#HTTPS", []);
        Assert.Equal(1, rProxy.Imported);

        var rNpvt = ConfigParser.ParseBatch("npvt1:opaqueencryptedblob", []);
        Assert.Equal("INCOMPATIBLE", rNpvt.Items[0].Status);
        Assert.Contains("encrypted", rNpvt.Items[0].Reason, StringComparison.OrdinalIgnoreCase);

        var rAppKey = ConfigParser.ParseBatch("{\"AppKey\":\"abc\",\"Data\":\"xyz\"}", []);
        Assert.Equal("INCOMPATIBLE", rAppKey.Items[0].Status);
    }

    [Fact]
    public async Task SingBoxConfigBuilder_All14ProtocolsPassRealSingBoxCheck()
    {
        Assert.True(File.Exists(SingBoxBin), "sing-box-linux-amd64 missing in cache");
        var prefs = new AppPreferences { FullTunnelMode = true, Ipv6Mode = "BLOCK_LEAK" };
        var profiles = new[]
        {
            new VpnProfile { Protocol = ProtocolId.VLESS, Server = "198.51.100.1", Port = 443, Uuid = "11111111-1111-1111-1111-111111111111", Tls = true, Sni = "example.com", PublicKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", ShortId = "aabbccdd", Flow = "xtls-rprx-vision" },
            new VpnProfile { Protocol = ProtocolId.VMESS, Server = "198.51.100.1", Port = 443, Uuid = "11111111-1111-1111-1111-111111111111", Tls = true, Sni = "example.com", Transport = "ws", Path = "/ws" },
            new VpnProfile { Protocol = ProtocolId.TROJAN, Server = "198.51.100.1", Port = 443, Password = "pw", Tls = true, Sni = "example.com" },
            new VpnProfile { Protocol = ProtocolId.SHADOWSOCKS, Server = "198.51.100.1", Port = 8388, Method = "aes-256-gcm", Password = "pw" },
            new VpnProfile { Protocol = ProtocolId.HYSTERIA, Server = "198.51.100.1", Port = 443, AuthStr = "auth", UpMbps = 20, DownMbps = 50, Tls = true, Sni = "example.com" },
            new VpnProfile { Protocol = ProtocolId.HYSTERIA2, Server = "198.51.100.1", Port = 443, Password = "pw", Tls = true, Sni = "example.com", Obfs = "salamander", ObfsPassword = "obfs" },
            new VpnProfile { Protocol = ProtocolId.TUIC, Server = "198.51.100.1", Port = 443, Uuid = "11111111-1111-1111-1111-111111111111", Password = "pw", Tls = true, Sni = "example.com", Alpn = "h3" },
            new VpnProfile { Protocol = ProtocolId.WIREGUARD, Server = "198.51.100.1", Port = 51820, PrivateKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", PublicKey = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=", Address = "10.0.0.2/32" },
            new VpnProfile { Protocol = ProtocolId.OPENVPN, Server = "198.51.100.1", Port = 1194, Transport = "udp", Username = "u", Password = "p", PeerFingerprint = new string('a', 64) },
            new VpnProfile { Protocol = ProtocolId.OPENCONNECT, Server = "vpn.example.com", Port = 443, OpenConnectFlavor = "anyconnect", Username = "u", Password = "p" },
            new VpnProfile { Protocol = ProtocolId.SSH, Server = "198.51.100.1", Port = 22, Username = "alice", Password = "pw" },
            new VpnProfile { Protocol = ProtocolId.SOCKS4, Server = "198.51.100.1", Port = 1080, Method = "4" },
            new VpnProfile { Protocol = ProtocolId.SOCKS5, Server = "198.51.100.1", Port = 1080, Username = "u", Password = "p" },
            new VpnProfile { Protocol = ProtocolId.HTTP_PROXY, Server = "198.51.100.1", Port = 8443, Tls = true, Sni = "example.com", Username = "u", Password = "p" }
        };

        foreach (var p in profiles)
        {
            var built = SingBoxConfigBuilder.Build(p, prefs, 20080, 20090, "secret", enableTun: false);
            var tmp = Path.Combine(Path.GetTempPath(), $"sb_test_{p.Protocol}_{Guid.NewGuid():N}.json");
            try
            {
                await File.WriteAllTextAsync(tmp, built.Json);
                var (rc, stdout, stderr) = await ProcessRunner.RunHiddenAsync(SingBoxBin, $"check -c \"{tmp}\"", timeoutMs: 10000);
                Assert.True(rc == 0, $"sing-box check failed for {p.Protocol}: {stderr} {stdout}\n{built.Json}");
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    [Fact]
    public async Task XrayConfigBuilder_PassesRealXrayValidation()
    {
        Assert.True(File.Exists(XrayBin), "xray linux-amd64 missing in cache");
        var prefs = new AppPreferences();
        var profiles = new[]
        {
            new VpnProfile { Protocol = ProtocolId.VLESS, Server = "198.51.100.1", Port = 443, Uuid = "11111111-1111-1111-1111-111111111111", Tls = true, Sni = "example.com", PublicKey = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", ShortId = "aabbccdd", Flow = "xtls-rprx-vision" },
            new VpnProfile { Protocol = ProtocolId.VMESS, Server = "198.51.100.1", Port = 443, Uuid = "11111111-1111-1111-1111-111111111111", Tls = true, Transport = "ws", Path = "/ws" },
            new VpnProfile { Protocol = ProtocolId.TROJAN, Server = "198.51.100.1", Port = 443, Password = "pw", Tls = true, Sni = "example.com" },
            new VpnProfile { Protocol = ProtocolId.SHADOWSOCKS, Server = "198.51.100.1", Port = 8388, Method = "aes-256-gcm", Password = "pw" }
        };
        foreach (var p in profiles)
        {
            var built = XrayConfigBuilder.Build(p, prefs, 21080, 21081, 21082);
            var tmp = Path.Combine(Path.GetTempPath(), $"xr_test_{p.Protocol}_{Guid.NewGuid():N}.json");
            try
            {
                await File.WriteAllTextAsync(tmp, built.Json);
                var (rc, stdout, stderr) = await ProcessRunner.RunHiddenAsync(XrayBin, $"run -test -c \"{tmp}\"", Path.GetDirectoryName(XrayBin), timeoutMs: 10000);
                Assert.True(rc == 0, $"xray run -test failed for {p.Protocol}: {stderr} {stdout}");
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    [Fact]
    public void VaultStore_PersistsEncryptsAndRecoversFromBackup()
    {
        var dir = AppPaths.CreateIsolatedTestDir();
        try
        {
            var v1 = new VaultStore(dir);
            v1.Update(d => d.Profiles.Add(new VpnProfile { Name = "OVPN-Secret", Protocol = ProtocolId.OPENVPN, Server = "vpn.test", Username = "alice", Password = "SuperSecretPassword!" }));
            v1.Update(d => d.Profiles.Add(new VpnProfile { Name = "Second", Protocol = ProtocolId.VLESS, Server = "v.test", Uuid = "11111111-1111-1111-1111-111111111111" }));

            // Ensure vault on disk is encrypted (no plaintext secret!)
            var cipherBytes = File.ReadAllText(v1.VaultFilePath);
            Assert.DoesNotContain("SuperSecretPassword!", cipherBytes);

            // Corrupt primary file -> must automatically recover from .bak!
            File.WriteAllBytes(v1.VaultFilePath, [0x01, 0x02, 0x03]);
            var v2 = new VaultStore(dir);
            Assert.Equal("recovered_from_backup", v2.LastLoadStatus);
            Assert.NotEmpty(v2.Data.Profiles);
            Assert.Equal("SuperSecretPassword!", v2.Data.Profiles[0].Password);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void QuotaTracker_EnforcesLimitAndRedactorStripsSecrets()
    {
        var dir = AppPaths.CreateIsolatedTestDir();
        try
        {
            var v = new VaultStore(dir);
            var p = new VpnProfile { Name = "QTest", Protocol = ProtocolId.VLESS, Server = "q.test", Quota = new DataQuota { Enabled = true, LimitValue = 0.001, Unit = "GB" } }; // 1 MB
            v.Update(d => d.Profiles.Add(p));
            var qt = new QuotaTracker(v);
            qt.BeginSession(p.Id);
            Assert.Equal(QuotaCheckResult.NearLimitWarning, qt.RecordSessionTotals(850_000, 0));
            Assert.Equal(QuotaCheckResult.Exhausted, qt.RecordSessionTotals(1_100_000, 0));
            Assert.Equal(QuotaCheckResult.Exhausted, qt.CanConnect(p.Id));
            qt.ResetQuota(p.Id);
            Assert.Equal(QuotaCheckResult.Ok, qt.CanConnect(p.Id));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

        var redacted = LogRedactor.Redact("password=MySecret123 uuid=11111111-1111-1111-1111-111111111111");
        Assert.DoesNotContain("MySecret123", redacted);
        Assert.DoesNotContain("11111111-1111-1111-1111-111111111111", redacted);
    }

    [Fact]
    public void OsVpnBuilder_EscapesQuotesAndDecodesRasErrors()
    {
        var p = new VpnProfile { Protocol = ProtocolId.L2TP_IPSEC, Server = "vpn.example.com", Username = "u'$(calc)", Password = "p'1", PresharedKey = "k'2" };
        var script = OsVpnBuilder.BuildWindowsRasCreateAndDialScript(p, "IranVPN-Test", true);
        Assert.Contains("'u''$(calc)'", script);
        Assert.Contains("691", OsVpnBuilder.DecodeWindowsRasError(691));
        var mc = OsVpnBuilder.BuildMacMobileConfig(p);
        Assert.Contains("com.apple.vpn.managed", mc);
    }

    [Fact]
    public void BinaryHeaderInspector_DetectsPeAndElfCorrectly()
    {
        Assert.Equal("x64", BinaryHeaderInspector.InspectArchitecture(SingBoxBin));
        Assert.Equal("x64", BinaryHeaderInspector.InspectArchitecture("/home/antigravity/OmniTunnel/.cache-engines/desktop/ovpn/win-x64/bin/openvpn.exe"));
        Assert.Equal("x86", BinaryHeaderInspector.InspectArchitecture("/home/antigravity/OmniTunnel/.cache-engines/desktop/ovpn/win-x86/bin/openvpn.exe"));
        Assert.Equal("arm64", BinaryHeaderInspector.InspectArchitecture("/home/antigravity/OmniTunnel/.cache-engines/desktop/ovpn/win-arm64/bin/openvpn.exe"));
    }

    [Fact]
    public void QrCodeCodec_RoundTripsPngCorrectly()
    {
        const string payload = "vless://11111111-1111-1111-1111-111111111111@example.com:443?security=tls#IranVPN-QR";
        var png = QrCodeCodec.EncodeToPng(payload, 300);
        Assert.True(png.Length > 200);
        using var ms = new MemoryStream(png);
        Assert.Equal(payload, QrCodeCodec.DecodeFromStream(ms));
    }

    [Fact]
    public void NpvOpenEnvelopes_And_XrayJson_ImportAllEntriesWithoutDropping()
    {
        const string u1 = "vless://11111111-2222-3333-4444-555555555555@one.example.com:443?security=tls&sni=one.example.com#Node1";
        const string u2 = "trojan://synthetic-pass@two.example.com:443?sni=two.example.com#Node2";
        var b64Bundle = Convert.ToBase64String(Encoding.UTF8.GetBytes(u1 + "\n" + u2));

        // Previously shadowed by OrdinalIgnoreCase npvt1: rejection!
        var rNpvt1 = ConfigParser.ParseBatch("NPVT1:" + b64Bundle, []);
        Assert.Equal(2, rNpvt1.Imported);
        Assert.Equal(0, rNpvt1.Incompatible);

        var rNpvo1 = ConfigParser.ParseBatch("NPVO1:" + b64Bundle, []);
        Assert.Equal(2, rNpvo1.Imported);

        var rSub1 = ConfigParser.ParseBatch("NPVTSUB1:" + b64Bundle, []);
        Assert.Equal(2, rSub1.Imported);

        var rPlain = ConfigParser.ParseBatch("NPVT1\n" + u1 + "\n" + u2, []);
        Assert.Equal(2, rPlain.Imported);

        // Open NPVO1 JSON saved with .npvs extension + UTF-8 BOM + mixed locked npvs1: string
        var bomJson = "\uFEFF" + """{"format":"NPVO1","v2rayConfigs":[""" + $"\"{u1}\",\"npvs1:lockedSyntheticBlob\"" + "]}";
        var rMixed = ConfigParser.ParseFileBytes(Encoding.UTF8.GetBytes(bomJson), "exported.npvs", []);
        Assert.Equal(1, rMixed.Imported);
        Assert.Equal(1, rMixed.Incompatible);

        // Xray JSON with settings.vnext + streamSettings.realitySettings
        const string xrayJson = """
        {
          "outbounds": [
            {
              "tag": "Xray-REALITY",
              "protocol": "vless",
              "settings": {
                "vnext": [{"address": "xray.example.com", "port": 443, "users": [{"id": "11111111-2222-3333-4444-555555555555", "flow": "xtls-rprx-vision"}]}]
              },
              "streamSettings": {
                "network": "grpc",
                "security": "reality",
                "realitySettings": {"serverName": "cdn.example.com", "fingerprint": "chrome", "publicKey": "pbkSynthetic123", "shortId": "a1b2"},
                "grpcSettings": {"serviceName": "svc"}
              }
            }
          ]
        }
        """;
        var rXray = ConfigParser.ParseBatch(xrayJson, []);
        Assert.Equal(1, rXray.Imported);
        var xp = rXray.Items[0].Profile!;
        Assert.Equal("xray.example.com", xp.Server);
        Assert.Equal("xtls-rprx-vision", xp.Flow);
        Assert.Equal("grpc", xp.Transport);
        Assert.Equal("cdn.example.com", xp.Sni);
        Assert.Equal("pbkSynthetic123", xp.PublicKey);
        Assert.Equal("a1b2", xp.ShortId);
        Assert.Equal("chrome", xp.Fingerprint);
        Assert.Equal("svc", xp.Path);

        // URI remark ending in .npvt must NOT be falsely flagged as encrypted file
        var rRemark = ConfigParser.ParseBatch(u1 + ".npvt", []);
        Assert.Equal(1, rRemark.Imported);
        Assert.Equal(0, rRemark.Incompatible);
    }

    [Fact]
    public void NpvEncryptedAndBinaryContainers_AreRejectedHonestly()
    {
        byte[] binary = [0x00, 0x01, 0x02, 0xFF, 0xFE, 0x10, 0x00];
        var rBin = ConfigParser.ParseFileBytes(binary, "locked.npv4", []);
        Assert.Equal(0, rBin.Imported);
        Assert.Equal(1, rBin.Incompatible);
        Assert.Contains("encryption", rBin.Items[0].Reason, StringComparison.OrdinalIgnoreCase);

        var rBinTxt = ConfigParser.ParseFileBytes(binary, "sample.npvt", []);
        Assert.Equal(0, rBinTxt.Imported);
        Assert.Equal(1, rBinTxt.Incompatible);

        foreach (var bad in new[]
        {
            "npvs1:eyJ2Ijo1LCJlbmNyeXB0ZWQiOnRydWV9",
            "npvt1:opaqueEncryptedBlob",
            """{"AppKey":"synthetic","Data":"encrypted"}""",
            "locked.npvs"
        })
        {
            var r = ConfigParser.ParseBatch(bad, []);
            Assert.Equal(0, r.Imported);
            Assert.Equal(1, r.Incompatible);
        }
    }
}
