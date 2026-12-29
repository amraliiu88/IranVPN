using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using IranVPN.Core.Domain;
using IranVPN.Core.Storage;
using IranVPN.Engines.ConfigBuilders;
using IranVPN.Engines.Implementations;
using IranVPN.Platform;

namespace IranVPN.Engines.Services;

public sealed record DependencyHealthItem(string Name, string Status, string Detail, string PathOrHint);

public static class DependencyVerifier
{
    public static List<DependencyHealthItem> InspectAll()
    {
        var list = new List<DependencyHealthItem>();
        var osArch = BinaryHeaderInspector.ExpectedOsArchString();

        // 1. sing-box 1.14.11 (primary unified engine incl. built-in OpenVPN + OpenConnect + WireGuard!)
        var sb = SingBoxEngine.FindBinary();
        if (sb == null)
            list.Add(new("sing-box", "MISSING", "Bundled sing-box binary not found", AppPaths.CoreDir));
        else if (!BinaryHeaderInspector.MatchesOsArch(sb, out var sbArch))
            list.Add(new("sing-box", "MISSING", $"ARCH MISMATCH: binary={sbArch}, OS={osArch}", sb));
        else
            list.Add(new("sing-box", "OK", $"v{AppMeta.SingBoxVersion} ({sbArch}) — VLESS/VMess/Trojan/SS/Hy1/Hy2/TUIC/WG/OpenVPN/OpenConnect/SSH/SOCKS/HTTP", sb));

        // 2. Xray-core v26.12.22
        var xr = XrayEngine.FindBinary();
        if (xr == null)
            list.Add(new("Xray-core", "WARN", "Not found (sing-box handles VLESS/VMess/REALITY)", "Optional fallback"));
        else if (!BinaryHeaderInspector.MatchesOsArch(xr, out var xrArch))
            list.Add(new("Xray-core", "WARN", $"ARCH MISMATCH: binary={xrArch}, OS={osArch}", xr));
        else
            list.Add(new("Xray-core", "OK", $"v{AppMeta.XrayVersion} ({xrArch}) — REALITY/XTLS/XHTTP", xr));

        // 3. Windows Wintun 0.14.1
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var wt = AppPaths.WintunDllPath;
            if (File.Exists(wt) && BinaryHeaderInspector.MatchesOsArch(wt, out var wtArch))
                list.Add(new("Wintun Driver DLL", "OK", $"v{AppMeta.WintunVersion} ({wtArch}) ready for TUN mode", wt));
            else
                list.Add(new("Wintun Driver DLL", "WARN", File.Exists(wt) ? "Architecture mismatch" : "wintun.dll missing (Proxy-Only still works)", wt));
        }

        // 4. Optional Native OpenVPN
        var ovpn = OpenVpnNativeEngine.FindBinary();
        if (ovpn == null)
        {
            list.Add(new("OpenVPN (Native Optional)", "WARN", "Not installed — default OpenVPN uses built-in sing-box 1.14.11!", "No driver required for default mode"));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var binDir = Path.GetDirectoryName(ovpn)!;
            var hasCrypto = Directory.EnumerateFiles(binDir, "libcrypto-*.dll").Any();
            var hasSsl = Directory.EnumerateFiles(binDir, "libssl-*.dll").Any();
            var archOk = BinaryHeaderInspector.MatchesOsArch(ovpn, out var ovArch);
            list.Add(new("OpenVPN (Native Optional)", (archOk && hasCrypto && hasSsl) ? "OK" : "WARN",
                !archOk ? $"ARCH MISMATCH: {ovArch} vs OS {osArch}" : (hasCrypto && hasSsl) ? $"v{AppMeta.OpenVpnVersion} ({ovArch}, OpenSSL DLLs OK)" : "OpenSSL DLL missing", ovpn));
        }
        else
        {
            list.Add(new("OpenVPN (Native Optional)", "OK", "System binary available", ovpn));
        }

        // 5. Windows TAP-Windows6 / ovpn-dco adapter (ONLY needed for OpenVPN Native mode!)
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var (drvOk, drvDetail) = CheckWindowsTapOrDco();
            list.Add(new("TAP-Windows6 / DCO Adapter", drvOk ? "OK" : "WARN",
                drvOk ? drvDetail : "Not present (only needed if switching to OpenVPN Native; default sing-box OpenVPN needs NO driver!)",
                Path.Combine(AppPaths.CoreDir, "openvpn", "tap-windows6", "OemVista.inf")));
        }

        // 6. Optional Native OpenConnect
        var oc = OpenConnectNativeEngine.FindBinary();
        if (oc == null)
            list.Add(new("OpenConnect (Native Optional)", "WARN", "Not installed — default OpenConnect uses built-in sing-box 1.14.11!", "No external DLL needed"));
        else
        {
            var archOk = !RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || BinaryHeaderInspector.MatchesOsArch(oc, out _, allowEmulatedX64OnArm64: true);
            list.Add(new("OpenConnect (Native Optional)", archOk ? "OK" : "WARN", archOk ? "Binary available" : "Architecture mismatch", oc));
        }

        // 7. Native OS VPN
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            list.Add(new("Windows OS VPN (RAS)", "OK", "L2TP/IPsec, SSTP, IKEv2, PPTP via RasMan/PowerShell", "Built into Windows"));
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            list.Add(new("macOS OS VPN (scutil)", File.Exists("/usr/sbin/scutil") ? "OK" : "WARN", "L2TP/IKEv2 (+ .mobileconfig export). No PPTP/SSTP.", "/usr/sbin/scutil"));
        else
        {
            var nm = ProcessRunner.FindInPath("nmcli");
            list.Add(new("Linux OS VPN (nmcli)", nm != null ? "OK" : "WARN", nm != null ? "NetworkManager present" : "Install network-manager + vpn plugins for L2TP/SSTP/IKEv2/PPTP", nm ?? "nmcli"));
        }

        return list;
    }

    public static (bool ok, string detail) CheckWindowsTapOrDco()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                var d = ni.Description ?? "";
                if (d.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase) ||
                    d.Contains("ovpn-dco", StringComparison.OrdinalIgnoreCase) ||
                    d.Contains("OpenVPN", StringComparison.OrdinalIgnoreCase))
                    return (true, $"Adapter ready: {d}");
            }
        }
        catch { }
        return (false, "No TAP/DCO adapter found");
    }

    public static async Task<(bool ok, string message)> RepairWindowsDriversAsync()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return (false, "Driver repair applies only to Windows. On Linux/macOS default engines need zero drivers.");

        var tapDir = Path.Combine(AppPaths.CoreDir, "openvpn", "tap-windows6");
        var tapInf = Path.Combine(tapDir, "OemVista.inf");
        var devcon = Path.Combine(tapDir, "devcon.exe");
        var dcoFolder = Environment.OSVersion.Version.Build >= 22000 ? "Win11" : "Win10";
        var dcoInf = Path.Combine(AppPaths.CoreDir, "openvpn", "ovpn-dco", dcoFolder, "ovpn-dco.inf");
        var tapctl = Path.Combine(AppPaths.CoreDir, "openvpn", "bin", "tapctl.exe");
        var logPath = Path.Combine(AppPaths.DataDir, "driver-repair.log");
        var pnputil = ProcessRunner.GetWindowsSystemExe("pnputil.exe");
        var ps = ProcessRunner.GetWindowsSystemExe(@"WindowsPowerShell\v1.0\powershell.exe");

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Continue'");
        sb.AppendLine($"$log = {OsVpnBuilder.PsQuote(logPath)}");
        sb.AppendLine($"'Iran VPN v2.0.0 Driver Repair (OSArch={RuntimeInformation.OSArchitecture}, ProcArch={RuntimeInformation.ProcessArchitecture})' | Out-File -FilePath $log -Encoding UTF8");
        if (File.Exists(tapInf)) sb.AppendLine($"& {OsVpnBuilder.PsQuote(pnputil)} /add-driver {OsVpnBuilder.PsQuote(tapInf)} /install *>> $log");
        if (File.Exists(dcoInf)) sb.AppendLine($"& {OsVpnBuilder.PsQuote(pnputil)} /add-driver {OsVpnBuilder.PsQuote(dcoInf)} /install *>> $log");
        if (File.Exists(tapctl))
        {
            sb.AppendLine($"$tc = {OsVpnBuilder.PsQuote(tapctl)}");
            sb.AppendLine("$list = & $tc list 2>&1 | Out-String");
            sb.AppendLine("if ([string]::IsNullOrWhiteSpace($list)) {");
            sb.AppendLine("  & $tc create --hwid 'root\\tap0901' --name 'IranVPN TAP' *>> $log");
            sb.AppendLine("  if ($LASTEXITCODE -ne 0) { & $tc create --hwid tap0901 --name 'IranVPN TAP' *>> $log }");
            sb.AppendLine("}");
        }
        if (File.Exists(devcon) && File.Exists(tapInf))
            sb.AppendLine($"& {OsVpnBuilder.PsQuote(devcon)} install {OsVpnBuilder.PsQuote(tapInf)} tap0901 *>> $log");

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(sb.ToString()));
        try
        {
            var psi = new ProcessStartInfo(ps, $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}")
            {
                UseShellExecute = !Environment.IsPrivilegedProcess,
                CreateNoWindow = Environment.IsPrivilegedProcess,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            if (!Environment.IsPrivilegedProcess) psi.Verb = "runas";
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch driver repair.");
            await p.WaitForExitAsync();
            var (ok, detail) = CheckWindowsTapOrDco();
            return (ok, ok ? $"Drivers repaired: {detail}" : $"Completed; check {logPath}. Note: default OpenVPN uses built-in sing-box 1.14.11 and requires NO driver!");
        }
        catch (Exception ex)
        {
            return (false, $"Repair canceled or failed: {ex.Message}");
        }
    }

    public static void WriteReport()
    {
        try
        {
            var payload = new
            {
                version = AppMeta.Version,
                utc = DateTime.UtcNow.ToString("O"),
                os = RuntimeInformation.OSDescription,
                osArch = RuntimeInformation.OSArchitecture.ToString(),
                processArch = RuntimeInformation.ProcessArchitecture.ToString(),
                storageDir = AppPaths.DataDir,
                storageNote = AppPaths.StorageNote,
                items = InspectAll()
            };
            File.WriteAllText(
                Path.Combine(AppPaths.DataDir, "dependency-status.json"),
                JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
