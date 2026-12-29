using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using IranVPN.Core.Domain;
using IranVPN.Core.Security;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Platform;

namespace IranVPN.Engines.Implementations;

public sealed class SingBoxEngine : IConnectionEngine
{
    public string EngineId => EngineKind.SingBox;
    private Process? _proc;
    private string _cfgPath = "";
    private int _clashPort;
    private string _clashSecret = "";
    private int _mixedPort;
    private bool _stopping;
    private long _lastRx;
    private long _lastTx;
    private readonly HttpClient _apiHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

    public bool IsRunning => _proc is { HasExited: false };

    public static string? FindBinary()
    {
        var p = AppPaths.SingBoxBinaryPath;
        if (File.Exists(p)) return p;
        var exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "sing-box.exe" : "sing-box";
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
        var bin = FindBinary() ?? throw new FileNotFoundException("Bundled sing-box 1.14.11 binary not found in core/.");

        // Arch sanity check so we fail loudly with exact diagnosis instead of mysterious crash
        if (!BinaryHeaderInspector.MatchesOsArch(bin, out var arch, allowEmulatedX64OnArm64: false))
            throw new InvalidOperationException($"sing-box architecture mismatch: binary is {arch}, OS is {BinaryHeaderInspector.ExpectedOsArchString()}.");

        var useTun = prefs.FullTunnelMode && prefs.UseTunWhenElevated && Environment.IsPrivilegedProcess;
        if (useTun && RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var wintunBeside = Path.Combine(Path.GetDirectoryName(bin)!, "wintun.dll");
            if (!File.Exists(wintunBeside) && File.Exists(AppPaths.WintunDllPath))
                File.Copy(AppPaths.WintunDllPath, wintunBeside, overwrite: false);
            if (!File.Exists(wintunBeside))
            {
                log("WARN", "sing-box", "wintun.dll missing beside sing-box.exe — falling back to System Proxy mode.");
                useTun = false;
            }
        }

        _mixedPort = ProcessRunner.PickFreeTcpPort();
        _clashPort = ProcessRunner.PickFreeTcpPort();
        _clashSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var built = SingBoxConfigBuilder.Build(profile, prefs, _mixedPort, _clashPort, _clashSecret, useTun);

        _cfgPath = Path.Combine(AppPaths.RuntimeDir, $"sb_{Guid.NewGuid():N}.json");
        ProcessRunner.WriteSecretFile(_cfgPath, built.Json);

        // Pre-validate config with real sing-box check BEFORE launching!
        var (chkRc, _, chkErr) = await ProcessRunner.RunHiddenAsync(bin, $"check -c \"{_cfgPath}\"", Path.GetDirectoryName(bin), timeoutMs: 10000, ct: ct);
        if (chkRc != 0)
        {
            ProcessRunner.SecureDeleteFile(_cfgPath);
            throw new InvalidOperationException($"sing-box config validation failed: {LogRedactor.Redact(chkErr.Trim())}");
        }

        _stopping = false;
        _lastRx = 0;
        _lastTx = 0;
        var psi = new ProcessStartInfo(bin, $"run -c \"{_cfgPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(bin) ?? AppPaths.BaseDir
        };

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start sing-box process.");
        _proc = proc;
        proc.EnableRaisingEvents = true;
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                log("CORE", "sing-box", LogRedactor.Redact(e.Data));
        };
        proc.BeginErrorReadLine();
        proc.Exited += (_, _) =>
        {
            if (!_stopping)
                onUnexpectedExit($"sing-box exited unexpectedly with code {SafeExitCode(proc)}.");
        };

        // Wait until Clash API responds (real process readiness!)
        var deadline = DateTime.UtcNow.AddSeconds(12);
        var ready = false;
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (proc.HasExited)
                throw new InvalidOperationException($"sing-box terminated early (exit {SafeExitCode(proc)}). Check Diagnostics Log.");
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_clashPort}/version");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _clashSecret);
                using var resp = await _apiHttp.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode) { ready = true; break; }
            }
            catch { }
            await Task.Delay(250, ct);
        }
        if (!ready)
        {
            await StopAsync();
            throw new TimeoutException("sing-box did not become ready within 12s.");
        }

        var routeLabel = useTun
            ? $"Full Tunnel (TUN · {profile.Protocol})"
            : prefs.FullTunnelMode
                ? $"System Proxy (127.0.0.1:{_mixedPort} — run as Admin for TUN)"
                : $"Proxy Only (127.0.0.1:{_mixedPort})";
        log("INFO", "sing-box", $"Started {profile.Protocol} via {routeLabel}");
        return new EngineStartResult($"sing-box {AppMeta.SingBoxVersion}", _mixedPort, useTun, routeLabel, $"API 127.0.0.1:{_clashPort}");
    }

    public async Task<EngineStats> GetStatsAsync(CancellationToken ct = default)
    {
        if (!IsRunning || _clashPort <= 0) return new EngineStats(_lastRx, _lastTx);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_clashPort}/connections");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _clashSecret);
            using var resp = await _apiHttp.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return new EngineStats(_lastRx, _lastTx);
            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var rx = doc.RootElement.TryGetProperty("downloadTotal", out var dl) ? dl.GetInt64() : _lastRx;
            var tx = doc.RootElement.TryGetProperty("uploadTotal", out var ul) ? ul.GetInt64() : _lastTx;
            _lastRx = Math.Max(_lastRx, rx);
            _lastTx = Math.Max(_lastTx, tx);
            return new EngineStats(_lastRx, _lastTx);
        }
        catch { return new EngineStats(_lastRx, _lastTx); }
    }

    public Task StopAsync()
    {
        _stopping = true;
        ProcessRunner.TryKillTree(_proc);
        _proc?.Dispose();
        _proc = null;
        if (!string.IsNullOrEmpty(_cfgPath))
        {
            ProcessRunner.SecureDeleteFile(_cfgPath);
            _cfgPath = "";
        }
        return Task.CompletedTask;
    }

    private static int SafeExitCode(Process p) { try { return p.ExitCode; } catch { return -1; } }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _apiHttp.Dispose();
    }
}
