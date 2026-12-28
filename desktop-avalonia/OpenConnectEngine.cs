using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace IranVPN;

/// <summary>
/// Cross-platform Cisco AnyConnect / OpenConnect engine.
/// Launches the openconnect CLI hidden (zero terminal window) and feeds passwords strictly
/// over stdin (--passwd-on-stdin) so secrets never appear on the command line or in logs.
/// </summary>
public sealed class OpenConnectEngine : IDisposable
{
    private readonly object _lock = new();
    private Process? _proc;
    private CancellationTokenSource? _cts;
    private bool _stopping;

    public bool IsRunning { get { lock (_lock) return _proc != null; } }

    public static string? FindBinary()
    {
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "openconnect.exe" : "openconnect";
        var candidates = new List<string>
        {
            Path.Combine(AppPaths.CoreDir, exeName),
            Path.Combine(AppPaths.DataDir, "core", exeName),
        };
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf)) candidates.Add(Path.Combine(pf, "OpenConnect-GUI", "openconnect.exe"));
            if (!string.IsNullOrEmpty(pf86)) candidates.Add(Path.Combine(pf86, "OpenConnect-GUI", "openconnect.exe"));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            candidates.AddRange(["/opt/homebrew/bin/openconnect", "/usr/local/bin/openconnect"]);
        }
        else
        {
            candidates.AddRange(["/usr/sbin/openconnect", "/usr/bin/openconnect"]);
        }

        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        return OpenVpnEngine.FindInPath(exeName);
    }

    public static List<string> BuildArgs(VpnProfile p)
    {
        var proto = (p.Transport ?? "").ToLowerInvariant() switch
        {
            "gp" or "globalprotect" => "gp",
            "pulse" => "pulse",
            "fortinet" => "fortinet",
            "nc" or "juniper" => "nc",
            "f5" => "f5",
            _ => "anyconnect"
        };
        var host = p.Port > 0 && p.Port != 443 ? $"{p.Server}:{p.Port}" : p.Server;
        var args = new List<string>
        {
            $"--protocol={proto}",
            "--non-inter",
            "--passwd-on-stdin",
            $"--user={p.Username}"
        };
        if (!string.IsNullOrWhiteSpace(p.AuthGroup))
            args.Add($"--authgroup={p.AuthGroup}");
        if (!string.IsNullOrWhiteSpace(p.Fingerprint) && p.Fingerprint.StartsWith("pin-sha256:", StringComparison.OrdinalIgnoreCase))
            args.Add($"--servercert={p.Fingerprint}");
        args.Add($"https://{host}");
        return args;
    }

    public async Task StartAsync(
        VpnProfile profile,
        Action<string, string, string> log,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken outerCt = default)
    {
        Stop();

        var binary = FindBinary() ?? throw new InvalidOperationException(BuildMissingMessage());
        if (string.IsNullOrWhiteSpace(profile.Server))
            throw new InvalidOperationException("OpenConnect server address is required.");
        if (string.IsNullOrWhiteSpace(profile.Username) || string.IsNullOrWhiteSpace(profile.Password))
            throw new InvalidOperationException("OpenConnect requires Username and Password.");

        var args = BuildArgs(profile);
        var privileged = Environment.IsPrivilegedProcess;
        ProcessStartInfo psi;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && !privileged)
        {
            var pkexec = OpenVpnEngine.FindInPath("pkexec")
                ?? throw new InvalidOperationException("OpenConnect requires root/PolicyKit (pkexec) on Linux to create a TUN interface.");
            psi = new ProcessStartInfo
            {
                FileName = pkexec,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(binary);
            foreach (var a in args) psi.ArgumentList.Add(a);
        }
        else
        {
            psi = new ProcessStartInfo
            {
                FileName = binary,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
        }

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start openconnect.");
        // Send password strictly via stdin (never on command line)
        await proc.StandardInput.WriteLineAsync(profile.Password);
        await proc.StandardInput.FlushAsync();
        proc.StandardInput.Close();

        var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        lock (_lock)
        {
            _stopping = false;
            _proc = proc;
            _cts = cts;
        }

        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() => ReadOutputAsync(proc.StandardOutput, connectedTcs, log, cts.Token));
        _ = Task.Run(() => ReadOutputAsync(proc.StandardError, connectedTcs, log, cts.Token));
        _ = Task.Run(async () =>
        {
            try { await proc.WaitForExitAsync(cts.Token); } catch { }
            if (!connectedTcs.Task.IsCompleted)
                connectedTcs.TrySetException(new InvalidOperationException($"OpenConnect exited early (code {(proc.HasExited ? proc.ExitCode : -1)}). Check server, credentials, or admin permission."));
            else if (!_stopping)
                onUnexpectedExit("OpenConnect disconnected unexpectedly.");
        });

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var reg = timeout.Token.Register(() => connectedTcs.TrySetException(new TimeoutException("OpenConnect handshake timed out.")));
        try
        {
            await connectedTcs.Task;
        }
        catch
        {
            Stop();
            throw;
        }

        _ = Task.Run(() => PollBytesAsync(onByteCount, cts.Token));
    }

    private static async Task ReadOutputAsync(StreamReader reader, TaskCompletionSource<bool> tcs, Action<string, string, string> log, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;
                log("INFO", "OpenConnect", line);
                if (line.Contains("Connected as", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("Configured as", StringComparison.OrdinalIgnoreCase))
                    tcs.TrySetResult(true);
                else if (line.Contains("Login failed", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Failed to complete authentication", StringComparison.OrdinalIgnoreCase))
                    tcs.TrySetException(new InvalidOperationException("OpenConnect authentication failed — check Username/Password or Auth Group."));
            }
        }
        catch { }
    }

    private static async Task PollBytesAsync(Action<long, long> onByteCount, CancellationToken ct)
    {
        long baseRx = -1, baseTx = -1;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1500, ct); } catch { break; }
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up && ni.Name.StartsWith("tun", StringComparison.OrdinalIgnoreCase))
                {
                    var st = ni.GetIPStatistics();
                    if (baseRx < 0) { baseRx = st.BytesReceived; baseTx = st.BytesSent; }
                    onByteCount(Math.Max(0, st.BytesReceived - baseRx), Math.Max(0, st.BytesSent - baseTx));
                    break;
                }
            }
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Process? proc;
        lock (_lock)
        {
            _stopping = true;
            cts = _cts; _cts = null;
            proc = _proc; _proc = null;
        }
        try { cts?.Cancel(); } catch { }
        if (proc != null)
        {
            try { proc.Kill(entireProcessTree: true); proc.WaitForExit(1500); } catch { }
            try { proc.Dispose(); } catch { }
        }
    }

    private static string BuildMissingMessage()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return "OpenConnect not found. Install OpenConnect-GUI (winget install OpenConnect-GUI.OpenConnect-GUI) to connect Cisco AnyConnect natively.";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return "OpenConnect not found on macOS. Install it via Homebrew: brew install openconnect";
        return "OpenConnect not found on Linux. Install it with: sudo apt install openconnect";
    }

    public void Dispose() => Stop();
}
