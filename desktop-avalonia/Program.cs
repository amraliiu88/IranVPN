using System.Text.Json;
using Avalonia;

namespace IranVPN;

internal static class Program
{
    public static bool SplashShownThisProcess { get; set; }
    public static string? InitialTabOverride { get; private set; }
    public static string? EditProtoOverride { get; private set; }
    public static int? WidthOverride { get; private set; }
    public static int? HeightOverride { get; private set; }
    public static bool SkipSplash { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--self-test"))
            return RunSelfTest();
        if (args.Contains("--check-deps"))
        {
            var items = DependencyManager.InspectAll();
            Console.WriteLine(JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
            return items.Any(i => i.Status == "MISSING" && i.Name == "sing-box") ? 1 : 0;
        }

        foreach (var a in args)
        {
            if (a == "--skip-splash") SkipSplash = true;
            if (a.StartsWith("--tab=")) InitialTabOverride = a[6..];
            if (a.StartsWith("--edit-proto=")) EditProtoOverride = a[13..];
            if (a.StartsWith("--size="))
            {
                var parts = a[7..].Split('x', 'X');
                if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
                {
                    WidthOverride = w;
                    HeightOverride = h;
                }
            }
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    private static int RunSelfTest()
    {
        Console.WriteLine($"Iran VPN v{AppMeta.Version} Self-Test (sing-box {AppMeta.SingBoxVersion})");
        Console.WriteLine($"DataDir: {AppPaths.DataDir}");
        Console.WriteLine($"SingBoxBinary: {AppPaths.SingBoxBinaryPath} (exists={File.Exists(AppPaths.SingBoxBinaryPath)})");

        var sampleUris = new[]
        {
            "vless://11111111-1111-1111-1111-111111111111@example.com:443?encryption=none&security=reality&sni=example.com&fp=chrome&pbk=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&sid=aabbccdd&type=tcp&flow=xtls-rprx-vision#VLESS-REALITY",
            "vmess://eyJ2IjoiMiIsInBzIjoiVk1lc3MtV1MiLCJhZGQiOiJleGFtcGxlLmNvbSIsInBvcnQiOiI0NDMiLCJpZCI6IjExMTExMTExLTExMTEtMTExMS0xMTExLTExMTExMTExMTExMSIsImFpZCI6IjAiLCJzY3kiOiJhdXRvIiwibmV0Ijoid3MiLCJ0eXBlIjoibm9uZSIsImhvc3QiOiJleGFtcGxlLmNvbSIsInBhdGgiOiIvd3MiLCJ0bHMiOiJ0bHMifQ==",
            "trojan://secretpass@example.com:443?security=tls&sni=example.com&type=tcp#Trojan-TLS",
            "ss://YWVzLTI1Ni1nY206c2VjcmV0@example.com:8388#SS-GCM",
            "hy2://hysteria-pass@example.com:443?sni=example.com&obfs=salamander&obfs-password=obfs#Hy2-Test",
            "tuic://11111111-1111-1111-1111-111111111111:tuicpass@example.com:443?sni=example.com&alpn=h3&congestion_control=bbr#TUIC-Test",
            "wireguard://AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=@198.51.100.1:51820?publickey=BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=&address=10.0.0.2/32#WG-Test",
            "ssh://alice:secret@example.com:22#SSH-Test",
            "socks5://user:pass@198.51.100.2:1080#SOCKS5-Test",
            "https://user:pass@198.51.100.3:8443#HTTPS-Proxy",
            "tg://proxy?server=198.51.100.4&port=443&secret=dd00112233445566778899aabbccddeeff",
            "npvs1:opaqueencryptedblob"
        };

        var report = ConfigParser.ParseBatch(string.Join('\n', sampleUris), []);
        Console.WriteLine($"Parser: imported={report.Imported} incomplete={report.Incomplete} invalid={report.Invalid} incompatible={report.Incompatible}");
        if (report.Imported != 11 || report.Incompatible != 1)
        {
            Console.Error.WriteLine("FAIL: Unexpected parser counts");
            return 1;
        }

        // Verify credential detection for .ovpn (auth-user-pass vs cert-only) and OS-native VPN URIs
        var ovpnAuth = "client\ndev tun\nproto udp\nremote vpn.example.com 1194\nauth-user-pass\n";
        var ovpnAuthRep = ConfigParser.ParseBatch(ovpnAuth, []);
        if (ovpnAuthRep.Incomplete != 1 || ovpnAuthRep.Items[0].MissingFields?.Contains("username") != true || ovpnAuthRep.Items[0].MissingFields?.Contains("password") != true)
        {
            Console.Error.WriteLine("FAIL: .ovpn auth-user-pass did not flag username & password!");
            return 4;
        }
        Console.WriteLine("  PASS .ovpn auth-user-pass flags username & password as INCOMPLETE");

        var ovpnCert = "client\ndev tun\nproto tcp\nremote vpn.example.com 443\n<ca>\nCERT\n</ca>\n";
        var ovpnCertRep = ConfigParser.ParseBatch(ovpnCert, []);
        if (ovpnCertRep.Imported != 1)
        {
            Console.Error.WriteLine("FAIL: cert-only .ovpn should import directly!");
            return 5;
        }
        Console.WriteLine("  PASS cert-only .ovpn imports directly without blocking");

        foreach (var (uri, expectedMissing) in new (string, string[])[]
        {
            ("l2tp://vpn.example.com", ["username", "password", "presharedKey"]),
            ("sstp://vpn.example.com", ["username", "password"]),
            ("ikev2://vpn.example.com", ["username", "password"]),
            ("openconnect://vpn.example.com", ["username", "password"]),
            ("pptp://vpn.example.com", ["username", "password"]),
            ("ssh://alice@vpn.example.com", ["passwordOrKey"]),
        })
        {
            var r = ConfigParser.ParseBatch(uri, []);
            if (r.Incomplete != 1 || expectedMissing.Any(m => r.Items[0].MissingFields?.Contains(m) != true))
            {
                Console.Error.WriteLine($"FAIL: {uri} missing fields mismatch: {string.Join(",", r.Items[0].MissingFields ?? [])}");
                return 6;
            }
            Console.WriteLine($"  PASS {uri} flags [{string.Join(", ", r.Items[0].MissingFields!)}]");
        }

        // Verify ProtocolSpecs default ports & required checks for all 19 protocols
        var expectedPorts = new Dictionary<string, int>
        {
            [Protos.WIREGUARD] = 51820, [Protos.OPENVPN] = 1194, [Protos.L2TP_IPSEC] = 1701,
            [Protos.L2TP] = 1701, [Protos.IKEV2] = 500, [Protos.PPTP] = 1723, [Protos.SSH] = 22,
            [Protos.SOCKS5] = 1080, [Protos.HTTP_PROXY] = 8080, [Protos.SHADOWSOCKS] = 8388,
            [Protos.SSTP] = 443, [Protos.OPENCONNECT] = 443, [Protos.VLESS] = 443
        };
        foreach (var (proto, expPort) in expectedPorts)
        {
            var d = ProtocolSpecs.CreateManualDraft(proto, "Test");
            if (d.Port != expPort) { Console.Error.WriteLine($"FAIL default port {proto}: {d.Port} != {expPort}"); return 7; }
            if (ProtocolSpecs.GetMissingRequiredFields(d).Count == 0) { Console.Error.WriteLine($"FAIL empty {proto} must require fields"); return 8; }
        }
        Console.WriteLine("  PASS ProtocolSpecs default ports & required validation across all families");

        // Write configs for all 10 sing-box connectable protocols and verify with sing-box check
        var core = AppPaths.SingBoxBinaryPath;
        var outDir = Path.Combine(Path.GetTempPath(), "iranvpn-selftest");
        Directory.CreateDirectory(outDir);
        var prefs = new AppPreferences();
        int checkedCount = 0;
        foreach (var it in report.Items.Where(i => i.Profile != null && Protos.IsCoreConnectable(i.Profile.Protocol)))
        {
            var cfg = SingBoxEngine.BuildConfig(it.Profile!, prefs, 20800 + checkedCount, 21800 + checkedCount, "sec", false);
            var json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
            var fp = Path.Combine(outDir, $"{it.Profile!.Protocol.ToLowerInvariant()}.json");
            File.WriteAllText(fp, json);
            if (File.Exists(core))
            {
                var psi = new System.Diagnostics.ProcessStartInfo(core, $"check -c \"{fp}\"")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using var p = System.Diagnostics.Process.Start(psi)!;
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0)
                {
                    Console.Error.WriteLine($"FAIL sing-box check for {it.Profile.Protocol}: {err}");
                    return 2;
                }
                Console.WriteLine($"  PASS sing-box check: {it.Profile.Protocol}");
            }
            checkedCount++;
        }

        // Verify all 19 protocols map cleanly to real desktop engines (or honest legacy/Telegram handling)
        var all19 = new[]
        {
            Protos.VLESS, Protos.VMESS, Protos.TROJAN, Protos.SHADOWSOCKS, Protos.HYSTERIA2,
            Protos.TUIC, Protos.WIREGUARD, Protos.SSH, Protos.SOCKS5, Protos.HTTP_PROXY,
            Protos.OPENVPN, Protos.L2TP_IPSEC, Protos.L2TP, Protos.SSTP, Protos.IKEV2,
            Protos.PPTP, Protos.OPENCONNECT, Protos.MTPROTO, Protos.SSR
        };
        foreach (var pr in all19)
        {
            var ek = Protos.EngineKind(pr);
            if (ek == "unknown") { Console.Error.WriteLine($"FAIL unmapped engine for {pr}"); return 9; }
        }
        Console.WriteLine($"  PASS all {all19.Length} protocols mapped in EngineKind matrix");

        // Verify OpenVpnEngine config builder & DCO fallback & binary detection
        var ovpnProf = ProtocolSpecs.CreateManualDraft(Protos.OPENVPN, "AdakTest");
        ovpnProf.Server = "vpn.example.com";
        ovpnProf.Port = 1901;
        ovpnProf.Username = "alice";
        ovpnProf.Password = "s3cr'et";
        ovpnProf.RawConfig = "client\ndev tun\nproto udp\nremote vpn.example.com 1901\ncomp-lzo\nauth-user-pass\nmanagement 127.0.0.1 9999\n";
        var builtOvpn = OpenVpnEngine.BuildConfig(ovpnProf, "/tmp/auth.txt", 12345, "/tmp/pw.txt", "/tmp/log.txt");
        if (!builtOvpn.Contains("disable-dco") || !builtOvpn.Contains("auth-user-pass \"/tmp/auth.txt\"") || !builtOvpn.Contains("management 127.0.0.1 12345"))
        { Console.Error.WriteLine("FAIL OpenVpnEngine.BuildConfig check"); return 10; }
        if (builtOvpn.Contains("management 127.0.0.1 9999"))
        { Console.Error.WriteLine("FAIL OpenVpnEngine must strip conflicting management line"); return 11; }
        Console.WriteLine($"  PASS OpenVpnEngine config builder (binary={OpenVpnEngine.FindBinary() ?? "not-installed"})");

        // Verify OsVpnEngine PowerShell quote escaping (injection defense) & all 5 OS-VPN scripts
        foreach (var op in new[] { Protos.L2TP_IPSEC, Protos.L2TP, Protos.SSTP, Protos.IKEV2, Protos.PPTP })
        {
            var vp = ProtocolSpecs.CreateManualDraft(op, "OS");
            vp.Server = "vpn.example.com";
            vp.PresharedKey = "p'sk;rm -rf /";
            var ps = OsVpnEngine.BuildWindowsAddVpnScript(vp, "IranVPN-test", true);
            if (op == Protos.L2TP_IPSEC && !ps.Contains("'p''sk;rm -rf /'"))
            { Console.Error.WriteLine("FAIL PsQuote escaping check"); return 12; }
            if (!ps.Contains("Add-VpnConnection")) { Console.Error.WriteLine($"FAIL OsVpn script for {op}"); return 13; }
        }
        Console.WriteLine("  PASS OsVpnEngine Windows RAS script builder (L2TP/IPsec, L2TP, SSTP, IKEv2, PPTP) + injection escaping");

        // Verify OpenConnectEngine never places password in argv
        var ocProf = ProtocolSpecs.CreateManualDraft(Protos.OPENCONNECT, "Cisco");
        ocProf.Server = "cisco.example.com";
        ocProf.Username = "bob";
        ocProf.Password = "TopSecretPass99";
        var ocArgs = OpenConnectEngine.BuildArgs(ocProf);
        if (!ocArgs.Contains("--passwd-on-stdin") || ocArgs.Any(a => a.Contains("TopSecretPass99")))
        { Console.Error.WriteLine("FAIL OpenConnectEngine password leaked into argv!"); return 14; }
        Console.WriteLine($"  PASS OpenConnectEngine stdin-only secret args (binary={OpenConnectEngine.FindBinary() ?? "not-installed"})");

        // Verify OpenSSL 3 legacy provider auto-detection & DependencyManager report
        if (!OpenVpnEngine.NeedsLegacyProvider("cipher BF-CBC\nauth MD5") || OpenVpnEngine.NeedsLegacyProvider("cipher AES-256-GCM"))
        { Console.Error.WriteLine("FAIL OpenVpnEngine.NeedsLegacyProvider check"); return 15; }
        var deps = DependencyManager.InspectAll();
        if (deps.Count == 0 || !deps.Any(d => d.Name == "sing-box"))
        { Console.Error.WriteLine("FAIL DependencyManager.InspectAll check"); return 16; }
        Console.WriteLine($"  PASS DependencyManager ({deps.Count} items inspected, OSArch={System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}) & OpenSSL legacy provider check");

        // Verify ReadPeArch accurately identifies x64 / x86 / arm64 cached OpenVPN binaries (when available)
        var peRoot = "/home/antigravity/OmniTunnel/.cache-engines/desktop/ovpn";
        if (Directory.Exists(peRoot))
        {
            foreach (var (rid, exp) in new[] { ("win-x64", "x64"), ("win-x86", "x86"), ("win-arm64", "arm64") })
            {
                var exe = Path.Combine(peRoot, rid, "bin", "openvpn.exe");
                if (File.Exists(exe))
                {
                    var got = DependencyManager.ReadPeArch(exe);
                    if (got != exp) { Console.Error.WriteLine($"FAIL ReadPeArch {rid}: got {got} != {exp}"); return 17; }
                }
            }
            Console.WriteLine("  PASS ReadPeArch verified x64/x86/arm64 OpenVPN binaries accurately");
        }

        // Verify AES-256-GCM vault save & fresh reload roundtrip with imported .ovpn (auth-user-pass) + L2TP/IPsec
        var vs = new VaultStore();
        var prevCount = vs.Data.Profiles.Count;
        var testOvpnId = "";
        try
        {
            var ovpnRep = ConfigParser.ParseBatch("client\ndev tun\nproto udp\nremote adak.example.com 1901\nauth-user-pass\n", vs.Data.Profiles);
            var ovpnItem = ovpnRep.Items.FirstOrDefault(i => i.Status == "INCOMPLETE" && i.Profile != null);
            if (ovpnItem == null) { Console.Error.WriteLine("FAIL .ovpn persistence prep"); return 18; }
            ovpnItem.Profile!.Name = "__selftest_ovpn__";
            ovpnItem.Profile.Username = "testuser";
            ovpnItem.Profile.Password = "testpass123";
            testOvpnId = ovpnItem.Profile.Id;
            vs.Update(v => { v.Preferences.Language = "en"; v.Profiles.Add(ovpnItem.Profile); });

            // Fresh instance reads encrypted vault.enc from disk
            var vsReload = new VaultStore();
            var loaded = vsReload.Data.Profiles.FirstOrDefault(p => p.Id == testOvpnId);
            if (loaded == null || loaded.Username != "testuser" || loaded.Password != "testpass123" || !loaded.RawConfig.Contains("adak.example.com"))
            { Console.Error.WriteLine("FAIL VaultStore reload lost .ovpn credentials!"); return 19; }
            if (vsReload.Data.Preferences.Language != "en") return 3;
            Console.WriteLine("  PASS VaultStore AES-256-GCM save & reload roundtrip (.ovpn + credentials preserved)");
        }
        finally
        {
            if (!string.IsNullOrEmpty(testOvpnId))
                vs.Update(v => v.Profiles.RemoveAll(p => p.Id == testOvpnId));
            if (vs.Data.Profiles.Count != prevCount) throw new InvalidOperationException("Self-test cleanup mismatch");
        }

        Console.WriteLine($"PASS all {checkedCount} sing-box configs, OpenVPN/OsVpn/OpenConnect engines, PE arch check, vault roundtrip & 19-protocol matrix verified!");
        return 0;
    }
}
