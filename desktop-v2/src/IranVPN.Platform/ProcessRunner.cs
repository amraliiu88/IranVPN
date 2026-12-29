using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace IranVPN.Platform;

public static class ProcessRunner
{
    public static string? FindInPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        var sep = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ';' : ':';
        foreach (var dir in pathEnv.Split(sep, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var full = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    public static async Task<(int exitCode, string stdout, string stderr)> RunHiddenAsync(
        string fileName,
        string arguments,
        string? workingDir = null,
        string? stdinText = null,
        int timeoutMs = 15000,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdinText != null,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDir) ? Environment.CurrentDirectory : workingDir
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        if (stdinText != null)
        {
            await proc.StandardInput.WriteAsync(stdinText);
            await proc.StandardInput.FlushAsync();
            proc.StandardInput.Close();
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);

        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);

        try
        {
            await proc.WaitForExitAsync(cts.Token);
            return (proc.ExitCode, await outTask, await errTask);
        }
        catch (OperationCanceledException)
        {
            TryKillTree(proc);
            return (-1, "", "Command timed out or was canceled.");
        }
    }

    public static void TryKillTree(Process? proc)
    {
        if (proc == null) return;
        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
    }

    public static void WriteSecretFile(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, content);
        if (!OperatingSystem.IsWindows())
        {
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
    }

    public static void SecureDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var len = new FileInfo(path).Length;
            if (len > 0 && len < 1024 * 1024)
            {
                var zeros = RandomNumberGenerator.GetBytes((int)len);
                File.WriteAllBytes(path, zeros);
            }
            File.Delete(path);
        }
        catch
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }

    public static string? ReadWindowsRegistryValue(string subKey, string valueName)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return null;
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = baseKey.OpenSubKey(subKey);
                var val = key?.GetValue(valueName)?.ToString();
                if (!string.IsNullOrWhiteSpace(val)) return val.Trim('"');
            }
            catch { }
        }
        return null;
    }

    public static int PickFreeTcpPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public static string GetWindowsSystemExe(string relativeExe)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return relativeExe;
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
        {
            var sysNative = Path.Combine(winDir, "Sysnative", relativeExe);
            if (File.Exists(sysNative)) return sysNative;
        }
        var sys32 = Path.Combine(winDir, "System32", relativeExe);
        return File.Exists(sys32) ? sys32 : relativeExe;
    }

    public static void OpenUrlInBrowser(string url)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                Process.Start("open", url);
            else
                Process.Start("xdg-open", url);
        }
        catch { }
    }
}
