using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IranVPN;

/// <summary>
/// Cross-platform native OpenVPN engine (Windows / Linux / macOS).
/// Runs official openvpn binary hidden (zero terminal/CMD window) and monitors
/// live connection state, virtual IP, and exact RX/TX byte counters over an
/// authenticated localhost management socket (127.0.0.1).
/// Credentials and inline configs are written to 0600 temp files and wiped on exit.
/// </summary>
public sealed class OpenVpnEngine : IDisposable
{
    private readonly object _lock = new();
    private Process? _proc;
    private TcpClient? _mgmtClient;
    private StreamWriter? _mgmtWriter;
    private CancellationTokenSource? _cts;
    private readonly List<string> _tempFiles = [];
    private string _activeMgmtPw = "";
    private bool _stopping;

    public bool IsRunning { get { lock (_lock) return _proc != null || _cts != null; } }

    public static string? FindBinary()
    {
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "openvpn.exe" : "openvpn";
        var candidates = new List<string>
        {
            Path.Combine(AppPaths.CoreDir, "openvpn", "bin", exeName),
            Path.Combine(AppPaths.CoreDir, "openvpn", exeName),
            Path.Combine(AppPaths.CoreDir, exeName),
            Path.Combine(AppPaths.DataDir, "core", "openvpn", "bin", exeName),
            Path.Combine(AppPaths.DataDir, "core", exeName),
        };

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // Check official OpenVPN Windows Registry keys in both 64-bit & 32-bit views
            foreach (var sub in new[] { @"SOFTWARE\OpenVPN", @"SOFTWARE\WOW6432Node\OpenVPN" })
            {
                var exePath = DependencyManager.ReadWindowsRegistryValue(sub, "exe_path");
                if (!string.IsNullOrWhiteSpace(exePath)) candidates.Add(exePath);
                var binDir = DependencyManager.ReadWindowsRegistryValue(sub, "bin_dir");
                if (!string.IsNullOrWhiteSpace(binDir)) candidates.Add(Path.Combine(binDir, "openvpn.exe"));
                var rootDir = DependencyManager.ReadWindowsRegistryValue(sub, "");
                if (!string.IsNullOrWhiteSpace(rootDir)) candidates.Add(Path.Combine(rootDir, "bin", "openvpn.exe"));
            }

            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var baseDir in new[] { pf, pf86 })
            {
                if (string.IsNullOrEmpty(baseDir)) continue;
                candidates.Add(Path.Combine(baseDir, "OpenVPN", "bin", "openvpn.exe"));
                candidates.Add(Path.Combine(baseDir, "OpenVPN Connect", "openvpn.exe"));
            }
            if (!string.IsNullOrEmpty(localApp))
                candidates.Add(Path.Combine(localApp, "Programs", "OpenVPN", "bin", "openvpn.exe"));
            if (!string.IsNullOrEmpty(userProf))
                candidates.Add(Path.Combine(userProf, "scoop", "apps", "openvpn", "current", "bin", "openvpn.exe"));
            candidates.Add(@"C:\ProgramData\chocolatey\bin\openvpn.exe");
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            candidates.AddRange([
                "/opt/homebrew/sbin/openvpn",
                "/usr/local/sbin/openvpn",
                "/opt/homebrew/bin/openvpn",
                "/usr/local/bin/openvpn",
                "/Applications/OpenVPN Connect/OpenVPN Connect.app/Contents/MacOS/openvpn"
            ]);
        }
        else
        {
            candidates.AddRange(["/usr/sbin/openvpn", "/usr/bin/openvpn", "/sbin/openvpn"]);
        }

        foreach (var c in candidates)
        {
            try { if (!string.IsNullOrWhiteSpace(c) && File.Exists(c)) return c; } catch { }
        }

        return FindInPath(exeName);
    }

    public static bool NeedsLegacyProvider(string rawConfig)
    {
        if (string.IsNullOrWhiteSpace(rawConfig)) return false;
        return Regex.IsMatch(rawConfig, @"(?mi)^\s*(cipher\s+(BF-CBC|DES-|CAST5|RC2|IDEA)|auth\s+MD5)\b");
    }

    internal static string? FindInPath(string exeName)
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

    public static bool NeedsDisableDco(string rawConfig)
    {
        if (string.IsNullOrWhiteSpace(rawConfig)) return false;
        // OpenVPN 2.6/2.7 kernel DCO rejects legacy options (comp-lzo, BF-CBC, fragment, etc.)
        return Regex.IsMatch(
            rawConfig,
            @"(?mi)^\s*(comp-lzo|compress\s+lzo|fragment\b|cipher\s+(BF-CBC|AES-\d+-CBC|DES-)|topology\s+p2p|dev\s+tap)\b");
    }

    public static string BuildConfig(
        VpnProfile p,
        string? authFilePath,
        int mgmtPort,
        string mgmtPwFilePath,
        string? logFilePath = null)
    {
        var sb = new StringBuilder();
        var raw = (p.RawConfig ?? "").Replace("\r\n", "\n").Trim();

        if (!string.IsNullOrWhiteSpace(raw))
        {
            var inInlineBlock = false;
            foreach (var origLine in raw.Split('\n'))
            {
                var trimmed = origLine.Trim();
                if (trimmed.StartsWith("<") && !trimmed.StartsWith("</") && trimmed.EndsWith(">"))
                    inInlineBlock = true;
                else if (trimmed.StartsWith("</") && trimmed.EndsWith(">"))
                    inInlineBlock = false;

                if (!inInlineBlock)
                {
                    // Strip directives managed by Iran VPN so we never conflict or write logs to arbitrary paths
                    if (Regex.IsMatch(trimmed, @"^(management|management-client|management-query-passwords|management-hold|management-log-cache|daemon|log|log-append|status|writepid|askpass)\b", RegexOptions.IgnoreCase))
                        continue;
                    if (Regex.IsMatch(trimmed, @"^auth-user-pass(\s+.*)?$", RegexOptions.IgnoreCase))
                        continue;
                }
                sb.AppendLine(origLine);
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(p.Server))
                throw new InvalidOperationException("OpenVPN server address is required.");
            var port = p.Port > 0 ? p.Port : 1194;
            var proto = p.Transport.Equals("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp-client" : "udp";
            sb.AppendLine("client");
            sb.AppendLine("dev tun");
            sb.AppendLine($"proto {proto}");
            sb.AppendLine($"remote {p.Server.Trim()} {port}");
            sb.AppendLine("resolv-retry infinite");
            sb.AppendLine("nobind");
            sb.AppendLine("persist-key");
            sb.AppendLine("persist-tun");
            sb.AppendLine("remote-cert-tls server");
            sb.AppendLine("data-ciphers AES-256-GCM:AES-128-GCM:CHACHA20-POLY1305:AES-256-CBC");
            sb.AppendLine("data-ciphers-fallback AES-256-CBC");
            sb.AppendLine("verb 3");
            if (p.Mtu is >= 1280 and <= 9000) sb.AppendLine($"tun-mtu {p.Mtu}");
            if (!string.IsNullOrWhiteSpace(p.PublicKey) && p.PublicKey.Contains("BEGIN CERTIFICATE"))
            {
                sb.AppendLine("<ca>");
                sb.AppendLine(p.PublicKey.Trim());
                sb.AppendLine("</ca>");
            }
            if (!string.IsNullOrWhiteSpace(p.PrivateKey) && p.PrivateKey.Contains("BEGIN"))
            {
                sb.AppendLine("<key>");
                sb.AppendLine(p.PrivateKey.Trim());
                sb.AppendLine("</key>");
            }
        }

        if (!string.IsNullOrEmpty(authFilePath))
        {
            sb.AppendLine($"auth-user-pass \"{EscapeOvpnPath(authFilePath)}\"");
            sb.AppendLine("auth-nocache");
        }
        else if (raw.Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This OpenVPN profile requires a Username and Password. Edit the profile and enter your credentials.");
        }

        // Disable DCO safely when TAP-Windows6 or legacy ciphers/compression are detected
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || NeedsDisableDco(raw))
            sb.AppendLine("disable-dco");

        // Load OpenSSL 3 legacy provider when connecting to old BF-CBC/DES/MD5 servers
        if (NeedsLegacyProvider(raw))
            sb.AppendLine("providers legacy default");

        // Block DNS leaks on Windows when full tunnel is active
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            sb.AppendLine("block-outside-dns");

        sb.AppendLine($"management 127.0.0.1 {mgmtPort} \"{EscapeOvpnPath(mgmtPwFilePath)}\"");
        sb.AppendLine("management-log-cache 40");
        if (!string.IsNullOrEmpty(logFilePath))
            sb.AppendLine($"log \"{EscapeOvpnPath(logFilePath)}\"");
        sb.AppendLine("mute-replay-warnings");
        return sb.ToString();
    }

    private static string EscapeOvpnPath(string path) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? path.Replace("\\", "\\\\") : path;

    public async Task StartAsync(
        VpnProfile profile,
        bool fullTunnel,
        Action<string, string, string> log,
        Action<string, string> onState,      // (phase, detailOrVirtualIp)
        Action<long, long> onByteCount,       // (rxBytes, txBytes)
        Action<string> onUnexpectedExit,
        CancellationToken outerCt = default)
    {
        Stop();

        var binary = FindBinary() ?? throw new InvalidOperationException(BuildMissingBinaryMessage());
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var (drvOk, drvDetail) = DependencyManager.CheckWindowsTapDriver();
            if (!drvOk)
                log("WARN", "OpenVPN", $"Driver check warning: {drvDetail}. Open Settings -> Repair Dependencies if tunnel fails to open.");
        }
        var runtimeDir = Path.Combine(AppPaths.DataDir, "runtime");
        Directory.CreateDirectory(runtimeDir);

        var runId = Guid.NewGuid().ToString("N")[..10];
        var cfgFile = Path.Combine(runtimeDir, $"ovpn_{runId}.ovpn");
        var mgmtPwFile = Path.Combine(runtimeDir, $"ovpn_{runId}.mgmt");
        var logFile = Path.Combine(runtimeDir, $"ovpn_{runId}.log");
        string? authFile = null;

        var mgmtPw = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var mgmtPort = SingBoxEngine.PickFreePort(0);

        var needsAuth = profile.NeedsCredentials
            || !string.IsNullOrWhiteSpace(profile.Username)
            || !string.IsNullOrWhiteSpace(profile.Password)
            || (profile.RawConfig ?? "").Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase);

        if (needsAuth)
        {
            if (string.IsNullOrWhiteSpace(profile.Username) || string.IsNullOrWhiteSpace(profile.Password))
                throw new InvalidOperationException("OpenVPN requires Username and Password. Edit this config and enter your credentials.");
            authFile = Path.Combine(runtimeDir, $"ovpn_{runId}.auth");
            WriteSecretFile(authFile, $"{profile.Username}\n{profile.Password}\n");
        }

        var cfgContent = BuildConfig(profile, authFile, mgmtPort, mgmtPwFile, logFile);
        if (!fullTunnel && !Regex.IsMatch(cfgContent, @"(?mi)^\s*pull-filter\s+ignore\s+""?redirect-gateway"))
            cfgContent += "\npull-filter ignore \"redirect-gateway\"\n";

        WriteSecretFile(mgmtPwFile, mgmtPw + "\n");
        WriteSecretFile(cfgFile, cfgContent);

        lock (_lock)
        {
            _stopping = false;
            _activeMgmtPw = mgmtPw;
            _tempFiles.Clear();
            _tempFiles.AddRange([cfgFile, mgmtPwFile, logFile]);
            if (authFile != null) _tempFiles.Add(authFile);
        }

        var proc = LaunchOpenVpn(binary, cfgFile, log);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        lock (_lock)
        {
            _proc = proc;
            _cts = cts;
        }

        log("INFO", "OpenVPN", $"Started {Path.GetFileName(binary)} (mgmt 127.0.0.1:{mgmtPort})");

        // Wait up to 35s for management socket + CONNECTED state
        var connectedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mgmtTask = Task.Run(() => RunManagementLoopAsync(
            mgmtPort, mgmtPw, proc, logFile, connectedTcs, log, onState, onByteCount, onUnexpectedExit, cts.Token));

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));
        using var reg = timeoutCts.Token.Register(() =>
            connectedTcs.TrySetException(new TimeoutException("OpenVPN connection timed out (check server, credentials, or admin permission).")));

        try
        {
            var vip = await connectedTcs.Task;
            onState("CONNECTED", vip);
        }
        catch
        {
            Stop();
            throw;
        }
        _ = mgmtTask;
    }

    private static Process LaunchOpenVpn(string binary, string cfgFile, Action<string, string, string> log)
    {
        var privileged = Environment.IsPrivilegedProcess;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var psi = new ProcessStartInfo
            {
                FileName = binary,
                Arguments = $"--config \"{cfgFile}\"",
                WorkingDirectory = Path.GetDirectoryName(binary) ?? AppPaths.BaseDir,
                UseShellExecute = !privileged,
                CreateNoWindow = privileged,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            if (!privileged) psi.Verb = "runas";
            var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch openvpn.exe.");
            return p;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && !privileged)
        {
            var cmd = $"\"{binary}\" --config \"{cfgFile}\" >/dev/null 2>&1 & echo $!";
            var esc = cmd.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/osascript",
                Arguments = $"-e \"do shell script \\\"{esc}\\\" with administrator privileges\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            log("INFO", "OpenVPN", "Requesting macOS administrator authorization for TUN interface...");
            return Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch macOS elevation prompt.");
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && !privileged)
        {
            var pkexec = FindInPath("pkexec");
            if (!string.IsNullOrEmpty(pkexec))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = pkexec,
                    Arguments = $"\"{binary}\" --config \"{cfgFile}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                log("INFO", "OpenVPN", "Requesting PolicyKit authorization for TUN interface...");
                return Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch pkexec for OpenVPN.");
            }
            throw new InvalidOperationException("OpenVPN requires root/CAP_NET_ADMIN on Linux. Install PolicyKit (pkexec) or run Iran VPN with elevated privileges.");
        }

        var direct = new ProcessStartInfo
        {
            FileName = binary,
            Arguments = $"--config \"{cfgFile}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        return Process.Start(direct) ?? throw new InvalidOperationException("Failed to launch openvpn process.");
    }

    private async Task RunManagementLoopAsync(
        int port,
        string password,
        Process proc,
        string logFile,
        TaskCompletionSource<string> connectedTcs,
        Action<string, string, string> log,
        Action<string, string> onState,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken ct)
    {
        try
        {
            TcpClient? client = null;
            var deadline = DateTime.UtcNow.AddSeconds(25);
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                if (proc.HasExited && RuntimeInformation.IsOSPlatform(OSPlatform.Windows) == false && !RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    var errTail = ReadLogTail(logFile);
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(errTail)
                        ? $"OpenVPN exited early (code {proc.ExitCode})."
                        : $"OpenVPN failed: {errTail}");
                }
                try
                {
                    var attempt = new TcpClient();
                    await attempt.ConnectAsync("127.0.0.1", port, ct);
                    client = attempt;
                    break;
                }
                catch
                {
                    await Task.Delay(250, ct);
                }
            }
            if (client == null)
            {
                var errTail = ReadLogTail(logFile);
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(errTail)
                    ? "Could not reach OpenVPN management interface (admin permission may have been denied)."
                    : $"OpenVPN failed to start: {errTail}");
            }

            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

            lock (_lock)
            {
                _mgmtClient = client;
                _mgmtWriter = writer;
            }

            // OpenVPN immediately sends "ENTER PASSWORD:" (without newline!)
            var buf = new char[128];
            var n = await reader.ReadAsync(buf.AsMemory(0, buf.Length), ct);
            var greet = new string(buf, 0, n);
            if (greet.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase))
                await writer.WriteLineAsync(password);

            await writer.WriteLineAsync("state on");
            await writer.WriteLineAsync("bytecount 1");
            await writer.WriteLineAsync("log on");

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;

                if (line.StartsWith(">STATE:", StringComparison.Ordinal))
                {
                    var parts = line[7..].Split(',');
                    var state = parts.Length > 1 ? parts[1] : "";
                    var desc = parts.Length > 2 ? parts[2] : "";
                    var vip = parts.Length > 3 ? parts[3] : "";
                    log("INFO", "OpenVPN", $"State: {state} {desc}".Trim());

                    if (state.Equals("CONNECTED", StringComparison.OrdinalIgnoreCase) &&
                        desc.Equals("SUCCESS", StringComparison.OrdinalIgnoreCase))
                    {
                        connectedTcs.TrySetResult(vip);
                    }
                    else if (state.Equals("AUTH", StringComparison.OrdinalIgnoreCase))
                    {
                        onState("CONNECTING", "Authenticating...");
                    }
                    else if (state.Equals("EXITING", StringComparison.OrdinalIgnoreCase))
                    {
                        var reason = string.IsNullOrWhiteSpace(desc) ? "Connection closed" : desc;
                        if (desc.Contains("auth-failure", StringComparison.OrdinalIgnoreCase))
                            reason = "Authentication failed — check your Username and Password.";
                        if (!connectedTcs.Task.IsCompleted)
                            connectedTcs.TrySetException(new InvalidOperationException($"OpenVPN: {reason}"));
                        else if (!_stopping)
                            onUnexpectedExit($"OpenVPN exited: {reason}");
                        return;
                    }
                }
                else if (line.StartsWith(">BYTECOUNT:", StringComparison.Ordinal))
                {
                    var parts = line[11..].Split(',');
                    if (parts.Length >= 2 &&
                        long.TryParse(parts[0], out var rx) &&
                        long.TryParse(parts[1], out var tx))
                    {
                        onByteCount(rx, tx);
                    }
                }
                else if (line.StartsWith(">LOG:", StringComparison.Ordinal))
                {
                    var parts = line[5..].Split(',', 3);
                    if (parts.Length == 3)
                    {
                        var msg = parts[2];
                        if (msg.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase))
                        {
                            connectedTcs.TrySetException(new InvalidOperationException("OpenVPN AUTH_FAILED — invalid username or password."));
                            return;
                        }
                        if (parts[1].Contains("F") || parts[1].Contains("W"))
                            log(parts[1].Contains("F") ? "ERROR" : "WARN", "OpenVPN", msg);
                    }
                }
            }

            if (!_stopping && connectedTcs.Task.IsCompletedSuccessfully)
                onUnexpectedExit("OpenVPN tunnel disconnected unexpectedly.");
            else if (!connectedTcs.Task.IsCompleted)
            {
                var errTail = ReadLogTail(logFile);
                connectedTcs.TrySetException(new InvalidOperationException(string.IsNullOrWhiteSpace(errTail)
                    ? "OpenVPN connection closed before completing handshake."
                    : $"OpenVPN failed: {errTail}"));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!connectedTcs.Task.IsCompleted)
                connectedTcs.TrySetException(ex);
            else if (!_stopping)
                onUnexpectedExit($"OpenVPN error: {ex.Message}");
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        StreamWriter? writer;
        TcpClient? client;
        Process? proc;
        List<string> files;

        lock (_lock)
        {
            _stopping = true;
            cts = _cts; _cts = null;
            writer = _mgmtWriter; _mgmtWriter = null;
            client = _mgmtClient; _mgmtClient = null;
            proc = _proc; _proc = null;
            files = [.. _tempFiles];
            _tempFiles.Clear();
            _activeMgmtPw = "";
        }

        try { writer?.WriteLine("signal SIGTERM"); writer?.Flush(); } catch { }
        try { cts?.Cancel(); } catch { }
        try { writer?.Dispose(); } catch { }
        try { client?.Dispose(); } catch { }

        if (proc != null)
        {
            try
            {
                if (!proc.WaitForExit(1800))
                    proc.Kill(entireProcessTree: true);
            }
            catch { }
            try { proc.Dispose(); } catch { }
        }

        foreach (var f in files) SecureDelete(f);
    }

    private static void WriteSecretFile(string path, string content)
    {
        File.WriteAllText(path, content, new UTF8Encoding(false));
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
    }

    private static void SecureDelete(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        try
        {
            var len = new FileInfo(path).Length;
            if (len is > 0 and < 1_048_576)
                File.WriteAllBytes(path, new byte[len]);
            File.Delete(path);
        }
        catch { }
    }

    private static string ReadLogTail(string path)
    {
        try
        {
            if (!File.Exists(path)) return "";
            var lines = File.ReadAllLines(path);
            return LogRedactor.Redact(string.Join(" | ", lines.TakeLast(3)).Trim());
        }
        catch { return ""; }
    }

    private static string BuildMissingBinaryMessage()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return "OpenVPN binary not found. Re-run IranVPN-Windows-Setup.exe (bundles OpenVPN 2.7.10) or install OpenVPN Community.";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return "OpenVPN binary not found on macOS. Install it once via Homebrew: brew install openvpn";
        return "OpenVPN binary not found on Linux. Install it with: sudo apt install openvpn";
    }

    public void Dispose() => Stop();
}
