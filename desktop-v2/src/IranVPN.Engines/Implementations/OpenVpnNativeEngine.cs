using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IranVPN.Core.Domain;
using IranVPN.Core.Security;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Platform;

namespace IranVPN.Engines.Implementations;

/// <summary>
/// Optional native OpenVPN 2.7.10 / 2.6.x backend (authenticated 127.0.0.1 management socket).
/// NOTE: Default OpenVPN engine in v2.0.0 is sing-box 1.14.11 openvpn-client (zero TAP/DCO 1603 risk!).
/// </summary>
public sealed class OpenVpnNativeEngine : IConnectionEngine
{
    public string EngineId => EngineKind.OpenVpnNative;
    private Process? _proc;
    private TcpClient? _mgmtClient;
    private StreamWriter? _mgmtWriter;
    private CancellationTokenSource? _cts;
    private readonly List<string> _tempFiles = [];
    private bool _stopping;
    private long _rxBytes;
    private long _txBytes;
    private string _virtualIp = "";

    public bool IsRunning => _proc is { HasExited: false };

    public static string? FindBinary()
    {
        var exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "openvpn.exe" : "openvpn";
        var candidates = new List<string>
        {
            Path.Combine(AppPaths.CoreDir, "openvpn", "bin", exe),
            Path.Combine(AppPaths.CoreDir, "openvpn", exe),
            Path.Combine(AppPaths.CoreDir, exe)
        };
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            foreach (var sub in new[] { @"SOFTWARE\OpenVPN", @"SOFTWARE\WOW6432Node\OpenVPN" })
            {
                var ep = ProcessRunner.ReadWindowsRegistryValue(sub, "exe_path");
                if (!string.IsNullOrWhiteSpace(ep)) candidates.Add(ep);
                var bd = ProcessRunner.ReadWindowsRegistryValue(sub, "bin_dir");
                if (!string.IsNullOrWhiteSpace(bd)) candidates.Add(Path.Combine(bd, "openvpn.exe"));
            }
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(pf)) candidates.Add(Path.Combine(pf, "OpenVPN", "bin", "openvpn.exe"));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            candidates.AddRange(["/opt/homebrew/sbin/openvpn", "/usr/local/sbin/openvpn"]);
        else
            candidates.AddRange(["/usr/sbin/openvpn", "/usr/bin/openvpn"]);

        return candidates.FirstOrDefault(File.Exists) ?? ProcessRunner.FindInPath(exe);
    }

    public async Task<EngineStartResult> StartAsync(
        VpnProfile profile,
        AppPreferences prefs,
        Action<string, string, string> log,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default)
    {
        await StopAsync();
        var bin = FindBinary() ?? throw new FileNotFoundException("Native OpenVPN binary not found. Switch Engine to 'auto' (sing-box built-in OpenVPN — requires no driver!) or install OpenVPN.");

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !BinaryHeaderInspector.MatchesOsArch(bin, out var arch, false))
            throw new InvalidOperationException($"Native openvpn.exe arch mismatch: {arch} vs OS {BinaryHeaderInspector.ExpectedOsArchString()}. Use Engine='sing-box' or re-run the matching installer.");

        var runId = Guid.NewGuid().ToString("N")[..10];
        var cfgFile = Path.Combine(AppPaths.RuntimeDir, $"ovpn_{runId}.ovpn");
        var mgmtFile = Path.Combine(AppPaths.RuntimeDir, $"ovpn_{runId}.mgmt");
        var logFile = Path.Combine(AppPaths.RuntimeDir, $"ovpn_{runId}.log");
        string? authFile = null;
        _tempFiles.Clear();
        _tempFiles.AddRange([cfgFile, mgmtFile, logFile]);

        if (profile.NeedsCredentials || !string.IsNullOrWhiteSpace(profile.Username) || !string.IsNullOrWhiteSpace(profile.Password))
        {
            if (string.IsNullOrWhiteSpace(profile.Username) || string.IsNullOrWhiteSpace(profile.Password))
                throw new InvalidOperationException("OpenVPN requires Username and Password.");
            authFile = Path.Combine(AppPaths.RuntimeDir, $"ovpn_{runId}.auth");
            ProcessRunner.WriteSecretFile(authFile, $"{profile.Username}\n{profile.Password}\n");
            _tempFiles.Add(authFile);
        }

        var mgmtPw = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var mgmtPort = ProcessRunner.PickFreeTcpPort();
        ProcessRunner.WriteSecretFile(mgmtFile, mgmtPw + "\n");
        var ovpnCfg = OpenVpnConfigBuilder.Build(profile, prefs.FullTunnelMode, authFile, mgmtPort, mgmtFile, logFile);
        ProcessRunner.WriteSecretFile(cfgFile, ovpnCfg);

        _stopping = false;
        _rxBytes = 0;
        _txBytes = 0;
        _virtualIp = "";
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var psi = new ProcessStartInfo(bin, $"--config \"{cfgFile}\"")
        {
            UseShellExecute = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !Environment.IsPrivilegedProcess,
            CreateNoWindow = !RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || Environment.IsPrivilegedProcess,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(bin) ?? AppPaths.BaseDir
        };
        if (psi.UseShellExecute) psi.Verb = "runas";

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch native openvpn.");
        _proc = proc;
        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) => { if (!_stopping) onUnexpectedExit("Native OpenVPN exited unexpectedly."); };

        var connected = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() => MonitorMgmtAsync(mgmtPort, mgmtPw, connected, log, _cts.Token));

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(40));
        using var reg = timeoutCts.Token.Register(() => connected.TrySetException(new TimeoutException("OpenVPN native handshake timed out.")));

        try
        {
            _virtualIp = await connected.Task;
        }
        catch
        {
            await StopAsync();
            throw;
        }
        return new EngineStartResult("OpenVPN Native", 0, true, $"Full Tunnel (Native OpenVPN · {_virtualIp})", _virtualIp);
    }

    private async Task MonitorMgmtAsync(int port, string pw, TaskCompletionSource<string> tcs, Action<string, string, string> log, CancellationToken ct)
    {
        for (var i = 0; i < 40 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                var client = new TcpClient();
                await client.ConnectAsync("127.0.0.1", port, ct);
                _mgmtClient = client;
                break;
            }
            catch { await Task.Delay(250, ct); }
        }
        if (_mgmtClient == null) { tcs.TrySetException(new InvalidOperationException("Could not attach to OpenVPN management socket.")); return; }

        try
        {
            using var reader = new StreamReader(_mgmtClient.GetStream(), Encoding.UTF8);
            _mgmtWriter = new StreamWriter(_mgmtClient.GetStream(), new UTF8Encoding(false)) { AutoFlush = true };
            var first = await reader.ReadLineAsync(ct);
            if (first != null && first.Contains("ENTER PASSWORD", StringComparison.OrdinalIgnoreCase))
            {
                await _mgmtWriter.WriteLineAsync(pw);
                var authResp = await reader.ReadLineAsync(ct);
                if (authResp == null || !authResp.Contains("SUCCESS", StringComparison.OrdinalIgnoreCase))
                {
                    tcs.TrySetException(new UnauthorizedAccessException("OpenVPN management socket auth failed."));
                    return;
                }
            }
            await _mgmtWriter.WriteLineAsync("state on");
            await _mgmtWriter.WriteLineAsync("bytecount 1");

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                if (line.StartsWith(">BYTECOUNT:"))
                {
                    var parts = line[11..].Split(',');
                    if (parts.Length == 2 && long.TryParse(parts[0], out var rx) && long.TryParse(parts[1], out var tx))
                    {
                        _rxBytes = rx;
                        _txBytes = tx;
                    }
                }
                else if (line.StartsWith(">STATE:"))
                {
                    var cols = line[7..].Split(',');
                    if (cols.Length >= 4 && cols[1] == "CONNECTED")
                    {
                        _virtualIp = cols[3];
                        tcs.TrySetResult(_virtualIp);
                    }
                    else if (cols.Length >= 2 && cols[1] == "AUTH_PENDING")
                    {
                        log("INFO", "openvpn-native", "Auth pending...");
                    }
                }
                else if (line.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase))
                {
                    tcs.TrySetException(new UnauthorizedAccessException("OpenVPN authentication failed (wrong username/password)."));
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }
    }

    public Task<EngineStats> GetStatsAsync(CancellationToken ct = default) =>
        Task.FromResult(new EngineStats(_rxBytes, _txBytes, _virtualIp));

    public Task StopAsync()
    {
        _stopping = true;
        try { _cts?.Cancel(); } catch { }
        try { _mgmtWriter?.WriteLine("signal SIGTERM"); } catch { }
        try { _mgmtClient?.Close(); } catch { }
        _mgmtClient = null;
        _mgmtWriter = null;
        ProcessRunner.TryKillTree(_proc);
        _proc?.Dispose();
        _proc = null;
        foreach (var f in _tempFiles) ProcessRunner.SecureDeleteFile(f);
        _tempFiles.Clear();
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
