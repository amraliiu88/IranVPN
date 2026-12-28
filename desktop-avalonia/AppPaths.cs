using System.Runtime.InteropServices;

namespace IranVPN;

public static class AppPaths
{
    public static string BaseDir => AppContext.BaseDirectory;

    /// <summary>
    /// Stores configs inside the app's own installation folder (e.g. C:\Program Files\IranVPN\data\)
    /// whenever writable (our Windows installer grants Users modify permission on data\).
    /// Falls back cleanly to per-user OS config directory if the install directory is read-only.
    /// </summary>
    public static string DataDir { get; } = ResolveDataDir();

    public static string CoreDir => Path.Combine(BaseDir, "core");

    public static string SingBoxBinaryPath
    {
        get
        {
            var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "sing-box.exe" : "sing-box";
            var beside = Path.Combine(CoreDir, exeName);
            if (File.Exists(beside)) return beside;
            return Path.Combine(DataDir, "core", exeName);
        }
    }

    private static string ResolveDataDir()
    {
        try
        {
            var local = Path.Combine(BaseDir, "data");
            Directory.CreateDirectory(local);
            var probe = Path.Combine(local, ".write_test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return local;
        }
        catch
        {
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "IranVPN");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }
}
