using System.Runtime.InteropServices;
using System.Text;
using IranVPN.Core.Domain;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Platform;

namespace IranVPN.Engines.Implementations;

public sealed class OsVpnEngine : IConnectionEngine
{
    public string EngineId => EngineKind.OsNative;
    private string _activeConnName = "";
    private bool _running;

    public bool IsRunning => _running;

    public async Task<EngineStartResult> StartAsync(
        VpnProfile profile,
        AppPreferences prefs,
        Action<string, string, string> log,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default)
    {
        var connName = $"IranVPN-{profile.Protocol}-{profile.Id[..Math.Min(6, profile.Id.Length)]}";

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var script = OsVpnBuilder.BuildWindowsRasCreateAndDialScript(profile, connName, prefs.FullTunnelMode);
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var ps = ProcessRunner.GetWindowsSystemExe(@"WindowsPowerShell\v1.0\powershell.exe");
            log("INFO", "os-vpn", $"Dialing Windows RAS {profile.Protocol} ({connName})...");
            var (rc, stdout, stderr) = await ProcessRunner.RunHiddenAsync(ps, $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}", timeoutMs: 45000, ct: ct);
            if (rc != 0)
            {
                var combined = (stderr + "\n" + stdout).Trim();
                var m = System.Text.RegularExpressions.Regex.Match(combined, @"code\s+(\d+)|Remote Access error\s+(\d+)");
                var msg = m.Success && int.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var rasCode)
                    ? OsVpnBuilder.DecodeWindowsRasError(rasCode)
                    : $"Windows RAS connection failed (exit {rc}): {combined}";
                throw new InvalidOperationException(msg);
            }
            _activeConnName = connName;
            _running = true;
            return new EngineStartResult("Windows RAS", 0, prefs.FullTunnelMode, $"{(prefs.FullTunnelMode ? "Full Tunnel" : "Split Tunnel")} (Windows {profile.Protocol})", connName);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            if (profile.Protocol == ProtocolId.PPTP)
                throw new PlatformNotSupportedException("Apple removed PPTP from macOS 10.12+. Use WireGuard, OpenVPN, IKEv2, or VLESS.");
            if (profile.Protocol == ProtocolId.SSTP)
                throw new PlatformNotSupportedException("macOS does not include a built-in SSTP client.");

            var (rc, _, err) = await ProcessRunner.RunHiddenAsync("/usr/sbin/scutil", $"--nc start \"{profile.Name}\"", timeoutMs: 25000, ct: ct);
            if (rc != 0)
                throw new InvalidOperationException($"macOS VPN '{profile.Name}' could not start via scutil. Export its .mobileconfig from the config menu (⋮), double-click to install in System Settings → VPN, then reconnect. Detail: {err.Trim()}");
            _activeConnName = profile.Name;
            _running = true;
            return new EngineStartResult("macOS scutil", 0, prefs.FullTunnelMode, $"OS VPN (macOS {profile.Protocol})", profile.Name);
        }

        // Linux: NetworkManager (nmcli)
        var nmcli = ProcessRunner.FindInPath("nmcli")
            ?? throw new PlatformNotSupportedException($"nmcli (NetworkManager) is not installed. Install network-manager and matching plugin for {profile.Protocol}.");
        var vpnType = profile.Protocol switch
        {
            ProtocolId.L2TP_IPSEC or ProtocolId.L2TP => "l2tp",
            ProtocolId.SSTP => "sstp",
            ProtocolId.IKEV2 => "strongswan",
            ProtocolId.PPTP => "pptp",
            _ => throw new NotSupportedException(profile.Protocol)
        };
        var pluginPkg = $"network-manager-{vpnType}";
        await ProcessRunner.RunHiddenAsync(nmcli, $"connection delete \"{connName}\"", ct: ct);
        var (addRc, _, addErr) = await ProcessRunner.RunHiddenAsync(nmcli, $"connection add type vpn vpn-type {vpnType} con-name \"{connName}\" ifname \"*\"", ct: ct);
        if (addRc != 0)
            throw new PlatformNotSupportedException($"NetworkManager plugin missing for {profile.Protocol}. Run: sudo apt install {pluginPkg}. Detail: {addErr.Trim()}");

        var (upRc, _, upErr) = await ProcessRunner.RunHiddenAsync(nmcli, $"connection up \"{connName}\"", timeoutMs: 30000, ct: ct);
        if (upRc != 0)
            throw new InvalidOperationException($"nmcli failed to bring up {profile.Protocol}: {upErr.Trim()}");

        _activeConnName = connName;
        _running = true;
        return new EngineStartResult("Linux nmcli", 0, prefs.FullTunnelMode, $"OS VPN (Linux {profile.Protocol})", connName);
    }

    public Task<EngineStats> GetStatsAsync(CancellationToken ct = default) =>
        Task.FromResult(new EngineStats(0, 0, Detail: _activeConnName));

    public async Task StopAsync()
    {
        if (!_running || string.IsNullOrEmpty(_activeConnName)) { _running = false; return; }
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                await ProcessRunner.RunHiddenAsync("rasdial.exe", $"\"{_activeConnName}\" /disconnect", timeoutMs: 8000);
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                await ProcessRunner.RunHiddenAsync("/usr/sbin/scutil", $"--nc stop \"{_activeConnName}\"", timeoutMs: 8000);
            else
            {
                var nmcli = ProcessRunner.FindInPath("nmcli");
                if (nmcli != null) await ProcessRunner.RunHiddenAsync(nmcli, $"connection down \"{_activeConnName}\"", timeoutMs: 8000);
            }
        }
        catch { }
        _running = false;
        _activeConnName = "";
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
