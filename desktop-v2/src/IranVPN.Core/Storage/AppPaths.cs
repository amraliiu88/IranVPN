using System.Runtime.InteropServices;

namespace IranVPN.Core.Storage;

public static class AppPaths
{
    public static string BaseDir => AppContext.BaseDirectory;
    public static string CoreDir => Path.Combine(BaseDir, "core");

    public static string DataDir { get; } = ResolveDataDir(out _usingFallback, out _storageNote);

    private static bool _usingFallback;
    private static string _storageNote = "";

    public static bool UsingFallbackDataDir => _usingFallback;
    public static string StorageNote => _storageNote;

    public static string RuntimeDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "runtime");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogsDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SingBoxBinaryPath => FindCoreBinary(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "sing-box.exe" : "sing-box",
        ["sing-box", ""]);

    public static string XrayBinaryPath => FindCoreBinary(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "xray.exe" : "xray",
        ["xray", ""]);

    public static string WintunDllPath =>
        Path.Combine(CoreDir, "wintun.dll");

    public static string FindCoreBinary(string fileName, string[] subDirs)
    {
        foreach (var sub in subDirs)
        {
            var p = string.IsNullOrEmpty(sub)
                ? Path.Combine(CoreDir, fileName)
                : Path.Combine(CoreDir, sub, fileName);
            if (File.Exists(p)) return p;
        }
        return Path.Combine(CoreDir, fileName);
    }

    /// <summary>
    /// Overrides DataDir for isolated unit/integration tests ONLY.
    /// </summary>
    public static string CreateIsolatedTestDir()
    {
        var p = Path.Combine(Path.GetTempPath(), "iranvpn-test-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(p);
        return p;
    }

    private static string ResolveDataDir(out bool fallbackUsed, out string note)
    {
        var envOverride = Environment.GetEnvironmentVariable("IRANVPN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            Directory.CreateDirectory(envOverride);
            fallbackUsed = false;
            note = "Custom IRANVPN_DATA_DIR";
            return envOverride;
        }

        // Primary: <InstallDir>\data\ (e.g. C:\Program Files\IranVPN\data\ on Windows, granted Modify ACL by installer)
        try
        {
            var local = Path.Combine(BaseDir, "data");
            Directory.CreateDirectory(local);
            var probe = Path.Combine(local, ".write_probe_" + Environment.ProcessId);
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            fallbackUsed = false;
            note = "App install data folder";
            return local;
        }
        catch (Exception ex)
        {
            fallbackUsed = true;
            var userDir = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IranVPN", "data")
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Library", "Application Support", "IranVPN", "data")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IranVPN", "data");
            Directory.CreateDirectory(userDir);
            note = $"Install folder read-only ({ex.GetType().Name}); using per-user folder";
            return userDir;
        }
    }
}
