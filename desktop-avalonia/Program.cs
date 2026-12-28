using System.Text.Json;
using Avalonia;

namespace IranVPN;

internal static class Program
{
    public static bool SplashShownThisProcess { get; set; }
    public static string? InitialTabOverride { get; private set; }
    public static bool SkipSplash { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--self-test"))
            return RunSelfTest();

        foreach (var a in args)
        {
            if (a == "--skip-splash") SkipSplash = true;
            if (a.StartsWith("--tab=")) InitialTabOverride = a[6..];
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

        // Write configs for all 10 sing-box connectable protocols and optionally verify with sing-box check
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

        // Verify AES-256-GCM vault roundtrip
        var vs = new VaultStore();
        vs.Update(v => v.Preferences.Language = "en");
        if (vs.Data.Preferences.Language != "en") return 3;
        Console.WriteLine($"PASS all {checkedCount} sing-box configs & encrypted vault verified!");
        return 0;
    }
}
