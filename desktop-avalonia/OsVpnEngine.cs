using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace IranVPN;

/// <summary>
/// Native OS VPN engine for L2TP/IPsec, L2TP, SSTP, IKEv2/IPsec, and PPTP.
/// - Windows 10/11: Built-in PowerShell Add-VpnConnection + rasdial (zero extra installs).
/// - Linux: NetworkManager (nmcli) when matching VPN plugin is installed.
/// - macOS: scutil --nc for configured L2TP/IKEv2 services (PPTP was removed in macOS 10.12+).
/// All PowerShell inputs use strict single-quote escaping + Base64 -EncodedCommand.
/// </summary>
public sealed class OsVpnEngine : IDisposable
{
    private readonly object _lock = new();
    private string _activeConnName = "";
    private string _activeProto = "";
    private string _activePassFile = "";
    private CancellationTokenSource? _cts;
    private bool _stopping;

    public bool IsRunning { get { lock (_lock) return !string.IsNullOrEmpty(_activeConnName); } }

    public static string PsQuote(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

    public static string BuildWindowsAddVpnScript(VpnProfile p, string connName, bool fullTunnel)
    {
        var server = (p.Server ?? "").Trim();
        if (p.Protocol == Protos.SSTP && p.Port > 0 && p.Port != 443 && !server.Contains(':'))
            server = $"{server}:{p.Port}";

        var tunnelType = p.Protocol switch
        {
            Protos.L2TP_IPSEC or Protos.L2TP => "L2tp",
            Protos.SSTP => "Sstp",
            Protos.IKEV2 => "Ikev2",
            Protos.PPTP => "Pptp",
            _ => throw new NotSupportedException($"Unsupported OS VPN protocol: {p.Protocol}")
        };

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$n = {PsQuote(connName)}");
        sb.AppendLine("Remove-VpnConnection -Name $n -Force -ErrorAction SilentlyContinue");

        var args = new List<string>
        {
            "-Name $n",
            $"-ServerAddress {PsQuote(server)}",
            $"-TunnelType {tunnelType}",
            "-RememberCredential:$false",
            $"-SplitTunneling:${(!fullTunnel).ToString().ToLowerInvariant()}",
            "-Force"
        };

        if (p.Protocol == Protos.L2TP_IPSEC)
        {
            args.Add($"-L2tpPsk {PsQuote(p.PresharedKey)}");
            args.Add("-AuthenticationMethod MSChapv2,Chap,Pap");
            args.Add("-EncryptionLevel Optional");
        }
        else if (p.Protocol == Protos.L2TP)
        {
            args.Add("-AuthenticationMethod MSChapv2,Chap,Pap");
            args.Add("-EncryptionLevel Optional");
        }
        else if (p.Protocol == Protos.SSTP)
        {
            args.Add("-AuthenticationMethod MSChapv2");
            args.Add("-EncryptionLevel Required");
        }
        else if (p.Protocol == Protos.IKEV2)
        {
            args.Add("-AuthenticationMethod Eap");
            args.Add("-EncryptionLevel Required");
        }
        else if (p.Protocol == Protos.PPTP)
        {
            args.Add("-AuthenticationMethod MSChapv2");
            args.Add("-EncryptionLevel Optional");
        }

        sb.AppendLine("Add-VpnConnection " + string.Join(" ", args));
        return sb.ToString();
    }

    public static string? LinuxNmPluginName(string proto) => proto switch
    {
        Protos.L2TP_IPSEC or Protos.L2TP => "l2tp",
        Protos.SSTP => "sstp",
        Protos.IKEV2 => "strongswan",
        Protos.PPTP => "pptp",
        _ => null
    };

    public static string LinuxNmPackageHint(string proto) => proto switch
    {
        Protos.L2TP_IPSEC or Protos.L2TP => "network-manager-l2tp",
        Protos.SSTP => "network-manager-sstp",
        Protos.IKEV2 => "network-manager-strongswan",
        Protos.PPTP => "network-manager-pptp",
        _ => "network-manager"
    };

    public async Task StartAsync(
        VpnProfile profile,
        bool fullTunnel,
        Action<string, string, string> log,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default)
    {
        Stop();

        if (string.IsNullOrWhiteSpace(profile.Server))
            throw new InvalidOperationException($"{profile.Protocol} requires a server address.");
        if (string.IsNullOrWhiteSpace(profile.Username) || string.IsNullOrWhiteSpace(profile.Password))
            throw new InvalidOperationException($"{profile.Protocol} requires Username and Password. Edit the profile first.");
        if (profile.Protocol == Protos.L2TP_IPSEC && string.IsNullOrWhiteSpace(profile.PresharedKey))
            throw new InvalidOperationException("L2TP/IPsec requires an IPsec Pre-shared Key (PSK).");

        var connName = $"IranVPN-{profile.Id[..Math.Min(8, profile.Id.Length)]}";

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            await StartWindowsAsync(profile, connName, fullTunnel, log, onByteCount, onUnexpectedExit, ct);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            await StartLinuxNmAsync(profile, connName, fullTunnel, log, onByteCount, onUnexpectedExit, ct);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            await StartMacScutilAsync(profile, log, onByteCount, onUnexpectedExit, ct);
        }
        else
        {
            throw new PlatformNotSupportedException($"{profile.Protocol} is not supported on this OS.");
        }
    }

    private async Task StartWindowsAsync(
        VpnProfile p,
        string connName,
        bool fullTunnel,
        Action<string, string, string> log,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken ct)
    {
        log("INFO", "OsVpn", $"Creating Windows native {p.Protocol} profile for {p.Server}...");
        var script = BuildWindowsAddVpnScript(p, connName, fullTunnel);
        var (addRc, _, addErr) = await RunPowerShellAsync(script, ct);
        if (addRc != 0)
            throw new InvalidOperationException($"Windows Add-VpnConnection failed: {CleanErr(addErr)}");

        lock (_lock)
        {
            _stopping = false;
            _activeConnName = connName;
            _activeProto = p.Protocol;
        }

        log("INFO", "OsVpn", $"Dialing Windows VPN '{connName}' via rasdial...");
        var (rc, stdout, stderr) = await RunProcessAsync("rasdial.exe", [connName, p.Username, p.Password], ct);
        if (rc != 0)
        {
            Stop();
            var msg = CleanErr(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
            if (msg.Contains("789") || msg.Contains("809"))
                msg += " (Tip: on Windows behind NAT, L2TP/IPsec often requires AssumeUDPEncapsulationContextOnSendRule=2 in registry.)";
            throw new InvalidOperationException($"Windows {p.Protocol} failed: {msg}");
        }

        var cts = new CancellationTokenSource();
        lock (_lock) _cts = cts;
        _ = Task.Run(() => PollWindowsAsync(connName, onByteCount, onUnexpectedExit, cts.Token));
    }

    private async Task PollWindowsAsync(
        string connName,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken ct)
    {
        long baseRx = -1, baseTx = -1;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(2000, ct); } catch { break; }
            var (rc, stdout, _) = await RunPowerShellAsync(
                $"(Get-VpnConnection -Name {PsQuote(connName)} -ErrorAction SilentlyContinue).ConnectionStatus", ct);
            if (rc != 0 || !stdout.Contains("Connected", StringComparison.OrdinalIgnoreCase))
            {
                if (!_stopping) onUnexpectedExit($"Windows VPN '{connName}' disconnected.");
                break;
            }
            var (rx, tx) = ReadInterfaceBytes(connName);
            if (rx >= 0 && tx >= 0)
            {
                if (baseRx < 0) { baseRx = rx; baseTx = tx; }
                onByteCount(Math.Max(0, rx - baseRx), Math.Max(0, tx - baseTx));
            }
        }
    }

    private async Task StartLinuxNmAsync(
        VpnProfile p,
        string connName,
        bool fullTunnel,
        Action<string, string, string> log,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken ct)
    {
        var plugin = LinuxNmPluginName(p.Protocol)
            ?? throw new NotSupportedException($"{p.Protocol} is not mapped for NetworkManager.");
        var pkgHint = LinuxNmPackageHint(p.Protocol);

        if (string.IsNullOrEmpty(OpenVpnEngine.FindInPath("nmcli")))
            throw new InvalidOperationException($"NetworkManager (nmcli) not found. Install network-manager and {pkgHint} to connect {p.Protocol} on Linux.");

        var pluginExists = File.Exists($"/usr/lib/NetworkManager/VPN/nm-{plugin}-service.name")
            || File.Exists($"/etc/NetworkManager/VPN/nm-{plugin}-service.name");
        if (!pluginExists)
            throw new InvalidOperationException($"Linux plugin missing for {p.Protocol}. Install it with: sudo apt install {pkgHint}");

        var runtimeDir = Path.Combine(AppPaths.DataDir, "runtime");
        Directory.CreateDirectory(runtimeDir);
        var pwFile = Path.Combine(runtimeDir, $"nm_{Guid.NewGuid():N}.pw");

        var dataArgs = p.Protocol switch
        {
            Protos.L2TP_IPSEC => $"gateway={p.Server},user={p.Username},ipsec-enabled=yes,ipsec-psk={p.PresharedKey},password-flags=0",
            Protos.L2TP => $"gateway={p.Server},user={p.Username},ipsec-enabled=no,password-flags=0",
            Protos.SSTP => $"gateway={p.Server},user={p.Username},password-flags=0,ignore-cert-warn=no",
            Protos.IKEV2 => $"address={p.Server},user={p.Username},method=eap,password-flags=0",
            Protos.PPTP => $"gateway={p.Server},user={p.Username},password-flags=0,require-mppe=yes",
            _ => throw new NotSupportedException()
        };

        var secretKey = "vpn.secrets.password";
        File.WriteAllText(pwFile, $"{secretKey}:{p.Password}\n", new UTF8Encoding(false));
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try { File.SetUnixFileMode(pwFile, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }

        await RunProcessAsync("nmcli", ["connection", "delete", connName], ct);
        var (addRc, _, addErr) = await RunProcessAsync("nmcli",
        [
            "connection", "add", "type", "vpn", "ifname", "*",
            "con-name", connName, "vpn-type", plugin,
            "vpn.data", dataArgs,
            "ipv4.never-default", fullTunnel ? "no" : "yes"
        ], ct);
        if (addRc != 0)
        {
            TrySecureDelete(pwFile);
            throw new InvalidOperationException($"nmcli add failed for {p.Protocol}: {CleanErr(addErr)}");
        }

        lock (_lock)
        {
            _stopping = false;
            _activeConnName = connName;
            _activeProto = p.Protocol;
            _activePassFile = pwFile;
        }

        log("INFO", "OsVpn", $"Connecting {p.Protocol} via NetworkManager ({connName})...");
        var (upRc, upOut, upErr) = await RunProcessAsync("nmcli", ["connection", "up", connName, "passwd-file", pwFile], ct);
        TrySecureDelete(pwFile);
        lock (_lock) _activePassFile = "";
        if (upRc != 0)
        {
            Stop();
            throw new InvalidOperationException($"Linux {p.Protocol} failed: {CleanErr(string.IsNullOrWhiteSpace(upErr) ? upOut : upErr)}");
        }

        var cts = new CancellationTokenSource();
        lock (_lock) _cts = cts;
        _ = Task.Run(() => PollLinuxNmAsync(connName, onByteCount, onUnexpectedExit, cts.Token));
    }

    private async Task PollLinuxNmAsync(string connName, Action<long, long> onByteCount, Action<string> onUnexpectedExit, CancellationToken ct)
    {
        long baseRx = -1, baseTx = -1;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(2000, ct); } catch { break; }
            var (rc, stdout, _) = await RunProcessAsync("nmcli", ["-t", "-f", "NAME,STATE", "connection", "show", "--active"], ct);
            if (rc != 0 || !stdout.Contains($"{connName}:activated", StringComparison.Ordinal))
            {
                if (!_stopping) onUnexpectedExit($"NetworkManager VPN '{connName}' disconnected.");
                break;
            }
            var (rx, tx) = ReadInterfaceBytes("ppp");
            if (rx < 0) (rx, tx) = ReadInterfaceBytes("tun");
            if (rx >= 0 && tx >= 0)
            {
                if (baseRx < 0) { baseRx = rx; baseTx = tx; }
                onByteCount(Math.Max(0, rx - baseRx), Math.Max(0, tx - baseTx));
            }
        }
    }

    private async Task StartMacScutilAsync(
        VpnProfile p,
        Action<string, string, string> log,
        Action<long, long> onByteCount,
        Action<string> onUnexpectedExit,
        CancellationToken ct)
    {
        if (p.Protocol == Protos.PPTP)
            throw new PlatformNotSupportedException("Apple removed built-in PPTP support from macOS (10.12+). Please use WireGuard, VLESS, Trojan, OpenVPN, or IKEv2.");
        if (p.Protocol == Protos.SSTP)
            throw new PlatformNotSupportedException("macOS does not include an SSTP client. Use OpenVPN, WireGuard, IKEv2, L2TP/IPsec, or VLESS/Trojan.");

        var (listRc, listOut, _) = await RunProcessAsync("/usr/sbin/scutil", ["--nc", "list"], ct);
        if (listRc != 0) throw new InvalidOperationException("Failed to query macOS VPN services via scutil.");

        string? matchName = null;
        foreach (var line in listOut.Split('\n'))
        {
            var q1 = line.IndexOf('"');
            var q2 = line.LastIndexOf('"');
            if (q1 >= 0 && q2 > q1)
            {
                var svc = line[(q1 + 1)..q2];
                if (svc.Equals(p.Name, StringComparison.OrdinalIgnoreCase) ||
                    svc.Contains(p.Server, StringComparison.OrdinalIgnoreCase))
                {
                    matchName = svc;
                    break;
                }
            }
        }
        if (matchName == null)
            throw new InvalidOperationException($"Add a {p.Protocol} service named '{p.Name}' once in macOS System Settings -> VPN, then click Connect here.");

        lock (_lock)
        {
            _stopping = false;
            _activeConnName = matchName;
            _activeProto = p.Protocol;
        }
        log("INFO", "OsVpn", $"Starting macOS VPN service '{matchName}' via scutil...");
        var (rc, _, err) = await RunProcessAsync("/usr/sbin/scutil", ["--nc", "start", matchName, "--user", p.Username, "--password", p.Password], ct);
        if (rc != 0)
        {
            Stop();
            throw new InvalidOperationException($"macOS VPN start failed: {CleanErr(err)}");
        }
        var cts = new CancellationTokenSource();
        lock (_lock) _cts = cts;
        _ = Task.Run(async () =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                try { await Task.Delay(2500, cts.Token); } catch { break; }
                var (_, statusOut, _) = await RunProcessAsync("/usr/sbin/scutil", ["--nc", "status", matchName], cts.Token);
                if (!statusOut.StartsWith("Connected", StringComparison.OrdinalIgnoreCase))
                {
                    if (!_stopping) onUnexpectedExit($"macOS VPN '{matchName}' disconnected.");
                    break;
                }
                var (rx, tx) = ReadInterfaceBytes("utun");
                if (rx >= 0 && tx >= 0) onByteCount(rx, tx);
            }
        });
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        string name, pw;
        lock (_lock)
        {
            _stopping = true;
            cts = _cts; _cts = null;
            name = _activeConnName; _activeConnName = "";
            _activeProto = "";
            pw = _activePassFile; _activePassFile = "";
        }
        try { cts?.Cancel(); } catch { }
        TrySecureDelete(pw);
        if (string.IsNullOrEmpty(name)) return;

        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                _ = RunProcessAsync("rasdial.exe", [name, "/DISCONNECT"], CancellationToken.None).GetAwaiter().GetResult();
                _ = RunPowerShellAsync($"Remove-VpnConnection -Name {PsQuote(name)} -Force -ErrorAction SilentlyContinue", CancellationToken.None).GetAwaiter().GetResult();
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                _ = RunProcessAsync("nmcli", ["connection", "down", name], CancellationToken.None).GetAwaiter().GetResult();
                _ = RunProcessAsync("nmcli", ["connection", "delete", name], CancellationToken.None).GetAwaiter().GetResult();
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                _ = RunProcessAsync("/usr/sbin/scutil", ["--nc", "stop", name], CancellationToken.None).GetAwaiter().GetResult();
            }
        }
        catch { }
    }

    private static (long rx, long tx) ReadInterfaceBytes(string hint)
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.Name.Contains(hint, StringComparison.OrdinalIgnoreCase) ||
                    ni.Description.Contains(hint, StringComparison.OrdinalIgnoreCase))
                {
                    var st = ni.GetIPStatistics();
                    return (st.BytesReceived, st.BytesSent);
                }
            }
        }
        catch { }
        return (-1, -1);
    }

    private static Task<(int rc, string stdout, string stderr)> RunPowerShellAsync(string script, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return RunProcessAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-EncodedCommand", encoded], ct);
    }

    private static async Task<(int rc, string stdout, string stderr)> RunProcessAsync(string file, IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {file}");
        var outTask = proc.StandardOutput.ReadToEndAsync(ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, await outTask, await errTask);
    }

    private static string CleanErr(string s) => LogRedactor.Redact((s ?? "").Replace("\r", " ").Replace("\n", " ").Trim());

    private static void TrySecureDelete(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        try { File.WriteAllBytes(path, new byte[Math.Min(1024, (int)new FileInfo(path).Length)]); File.Delete(path); } catch { }
    }

    public void Dispose() => Stop();
}
