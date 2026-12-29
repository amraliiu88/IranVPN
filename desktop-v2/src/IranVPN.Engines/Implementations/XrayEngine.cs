using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using IranVPN.Core.Domain;
using IranVPN.Core.Security;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Platform;

namespace IranVPN.Engines.Implementations;

public sealed class XrayEngine : IConnectionEngine
{
    public string EngineId => EngineKind.Xray;
    private Process? _proc;
    private string _cfgPath = "";
    private int _httpPort;
    private bool _stopping;

    public bool IsRunning => _proc is { HasExited: false };

    public static string? FindBinary()
    {
        var p = AppPaths.XrayBinaryPath;
        if (File.Exists(p)) return p;
        var exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "xray.exe" : "xray";
        return ProcessRunner.FindInPath(exe);
    }

    public async Task<EngineStartResult> StartAsync(
        VpnProfile profile,
        AppPreferences prefs,
        Action<string, string, string> log,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default)
    {
        await StopAsync();
        var bin = FindBinary() ?? throw new FileNotFoundException("Bundled Xray-core v26.12.22 binary not found in core/xray/.");
        if (!BinaryHeaderInspector.MatchesOsArch(bin, out var arch, allowEmulatedX64OnArm64: false))
            throw new InvalidOperationException($"Xray-core arch mismatch: binary is {arch}, OS is {BinaryHeaderInspector.ExpectedOsArchString()}.");

        var socksPort = ProcessRunner.PickFreeTcpPort();
        _httpPort = ProcessRunner.PickFreeTcpPort();
        var apiPort = ProcessRunner.PickFreeTcpPort();
        var built = XrayConfigBuilder.Build(profile, prefs, socksPort, _httpPort, apiPort);

        _cfgPath = Path.Combine(AppPaths.RuntimeDir, $"xray_{Guid.NewGuid():N}.json");
        ProcessRunner.WriteSecretFile(_cfgPath, built.Json);

        var (chkRc, chkOut, chkErr) = await ProcessRunner.RunHiddenAsync(bin, $"run -test -c \"{_cfgPath}\"", Path.GetDirectoryName(bin), timeoutMs: 10000, ct: ct);
        if (chkRc != 0)
        {
            ProcessRunner.SecureDeleteFile(_cfgPath);
            throw new InvalidOperationException($"Xray config validation failed: {LogRedactor.Redact((chkErr + " " + chkOut).Trim())}");
        }

        _stopping = false;
        var psi = new ProcessStartInfo(bin, $"run -c \"{_cfgPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(bin) ?? AppPaths.BaseDir
        };
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Xray-core.");
        _proc = proc;
        proc.EnableRaisingEvents = true;
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log("CORE", "xray", LogRedactor.Redact(e.Data)); };
        proc.BeginErrorReadLine();
        proc.Exited += (_, _) => { if (!_stopping) onUnexpectedExit("Xray-core exited unexpectedly."); };

        // Wait until HTTP proxy listener opens
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var ready = false;
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (proc.HasExited) throw new InvalidOperationException("Xray-core exited early. Check Diagnostics Log.");
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", _httpPort, ct);
                ready = true;
                break;
            }
            catch { }
            await Task.Delay(200, ct);
        }
        if (!ready) { await StopAsync(); throw new TimeoutException("Xray-core listener did not start in 10s."); }

        var route = $"System Proxy (Xray · 127.0.0.1:{_httpPort} / SOCKS:{socksPort})";
        log("INFO", "xray", $"Started {profile.Protocol} via Xray-core v{AppMeta.XrayVersion}");
        return new EngineStartResult($"Xray-core {AppMeta.XrayVersion}", _httpPort, false, route, $"SOCKS {socksPort}");
    }

    public Task<EngineStats> GetStatsAsync(CancellationToken ct = default) =>
        Task.FromResult(new EngineStats(0, 0, Detail: "Xray stats via local proxy"));

    public Task StopAsync()
    {
        _stopping = true;
        ProcessRunner.TryKillTree(_proc);
        _proc?.Dispose();
        _proc = null;
        if (!string.IsNullOrEmpty(_cfgPath)) { ProcessRunner.SecureDeleteFile(_cfgPath); _cfgPath = ""; }
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
