using System.Text.Json;
using Avalonia;
using IranVPN.Core.Domain;
using IranVPN.Core.Storage;
using IranVPN.Engines.Services;

namespace IranVPN.App;

internal static class Program
{
    public static bool SplashShownThisProcess { get; set; }
    public static bool SkipSplash { get; private set; }
    public static string? InitialImportFile { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--version"))
        {
            Console.WriteLine($"Iran VPN v{AppMeta.Version} (sing-box {AppMeta.SingBoxVersion}, Xray {AppMeta.XrayVersion})");
            return 0;
        }
        if (args.Contains("--check-deps"))
        {
            var report = DependencyVerifier.InspectAll();
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return report.Any(r => r.Name == "sing-box" && r.Status == "MISSING") ? 1 : 0;
        }
        if (args.Contains("--write-dep-report"))
        {
            DependencyVerifier.WriteReport();
            return 0;
        }

        foreach (var a in args)
        {
            if (a == "--skip-splash") SkipSplash = true;
            else if (a.StartsWith("--import-file=")) InitialImportFile = a[14..];
        }

        // Write startup dependency snapshot safely
        Task.Run(DependencyVerifier.WriteReport);

        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
        return 0;
    }
}
