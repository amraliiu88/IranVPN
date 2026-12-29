using System.Diagnostics;
using System.Runtime.InteropServices;
using IranVPN.Core.Domain;
using IranVPN.Core.Security;
using IranVPN.Core.Storage;
using IranVPN.Platform;

namespace IranVPN.Engines.Implementations;

/// <summary>
/// Optional native OpenConnect CLI fallback (default OpenConnect uses sing-box 1.14.11 built-in endpoint!).
/// Password is supplied strictly via stdin, never argv or logs.
/// </summary>
public sealed class OpenConnectNativeEngine : IConnectionEngine
{
    public string EngineId => EngineKind.OpenConnectNative;
    private Process? _proc;
    private bool _stopping;

    public bool IsRunning => _proc is { HasExited: false };

    public static string? FindBinary()
    {
        var exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "openconnect.exe" : "openconnect";
        var bundled = Path.Combine(AppPaths.CoreDir, "openconnect", exe);
        if (File.Exists(bundled)) return bundled;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            foreach (var c in new[] { "/opt/homebrew/bin/openconnect", "/usr/local/bin/openconnect" })
                if (File.Exists(c)) return c;
        }
        return ProcessRunner.FindInPath(exe);
    }

    public static string BuildArgs(VpnProfile p)
    {
        var server = p.Server.Trim();
        var port = p.Port > 0 && p.Port != 443 ? $":{p.Port}" : "";
        var args = new List<string> { "--passwd-on-stdin", "--non-inter" };
        if (!string.IsNullOrWhiteSpace(p.OpenConnectFlavor) && p.OpenConnectFlavor != "anyconnect")
            args.Add($"--protocol={p.OpenConnectFlavor}");
        if (!string.IsNullOrWhiteSpace(p.Username))
            args.Add($"--user=\"{p.Username.Replace("\"", "")}\"");
        if (!string.IsNullOrWhiteSpace(p.AuthGroup))
            args.Add($"--authgroup=\"{p.AuthGroup.Replace("\"", "")}\"");
        if (!string.IsNullOrWhiteSpace(p.PeerFingerprint))
            args.Add($"--servercert=\"{p.PeerFingerprint.Replace("\"", "")}\"");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var bin = FindBinary();
            var script = bin != null ? Path.Combine(Path.GetDirectoryName(bin)!, "vpnc-script-win.js") : "";
            if (File.Exists(script)) args.Add($"--script=\"{script}\"");
        }
        args.Add($"\"https://{server}{port}\"");
        return string.Join(' ', args);
    }

    public async Task<EngineStartResult> StartAsync(
        VpnProfile profile,
        AppPreferences prefs,
        Action<string, string, string> log,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default)
    {
        await StopAsync();
        var bin = FindBinary() ?? throw new FileNotFoundException("Native openconnect binary not found. Switch Engine to 'auto' (sing-box built-in OpenConnect) or install openconnect.");
        var args = BuildArgs(profile);
        _stopping = false;
        var psi = new ProcessStartInfo(bin, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(bin) ?? AppPaths.BaseDir
        };
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch openconnect.");
        _proc = proc;
        await proc.StandardInput.WriteLineAsync(profile.Password ?? "");
        await proc.StandardInput.FlushAsync();
        proc.StandardInput.Close();

        var connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        proc.EnableRaisingEvents = true;
        proc.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            log("CORE", "openconnect", LogRedactor.Redact(e.Data));
            if (e.Data.Contains("Connected as", StringComparison.OrdinalIgnoreCase) ||
                e.Data.Contains("Established DTLS", StringComparison.OrdinalIgnoreCase))
                connected.TrySetResult(true);
            else if (e.Data.Contains("Login failed", StringComparison.OrdinalIgnoreCase))
                connected.TrySetException(new UnauthorizedAccessException("OpenConnect login failed."));
        };
        proc.OutputDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            log("CORE", "openconnect", LogRedactor.Redact(e.Data));
            if (e.Data.Contains("Connected as", StringComparison.OrdinalIgnoreCase))
                connected.TrySetResult(true);
        };
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        proc.Exited += (_, _) =>
        {
            connected.TrySetException(new InvalidOperationException("openconnect exited before connecting (check admin privileges/credentials)."));
            if (!_stopping) onUnexpectedExit("OpenConnect exited unexpectedly.");
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var reg = timeout.Token.Register(() => connected.TrySetException(new TimeoutException("OpenConnect connection timed out.")));
        try { await connected.Task; }
        catch { await StopAsync(); throw; }
        return new EngineStartResult("OpenConnect Native", 0, true, "Full Tunnel (OpenConnect Native)", profile.Server);
    }

    public Task<EngineStats> GetStatsAsync(CancellationToken ct = default) =>
        Task.FromResult(new EngineStats(0, 0));

    public Task StopAsync()
    {
        _stopping = true;
        ProcessRunner.TryKillTree(_proc);
        _proc?.Dispose();
        _proc = null;
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
