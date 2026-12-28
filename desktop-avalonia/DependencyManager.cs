using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace IranVPN;

public sealed record DependencyItem(
    string Name,
    string Status,   // "OK", "WARN", "MISSING"
    string VersionOrDetail,
    string PathOrHint);

public sealed class DependencyManager
{
    public static string? FindXrayBinary()
    {
        var exe = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "xray.exe" : "xray";
        var candidates = new[]
        {
            Path.Combine(AppPaths.CoreDir, "xray", exe),
            Path.Combine(AppPaths.CoreDir, exe),
            Path.Combine(AppPaths.DataDir, "core", "xray", exe),
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        return OpenVpnEngine.FindInPath(exe);
    }

    public static string? FindBundledOpenVpnMsi()
    {
        var p = Path.Combine(AppPaths.CoreDir, "installers", "openvpn-setup.msi");
        return File.Exists(p) ? p : null;
    }

    public static string? FindTapCtlBinary()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return null;
        var ovpn = OpenVpnEngine.FindBinary();
        if (!string.IsNullOrEmpty(ovpn))
        {
            var beside = Path.Combine(Path.GetDirectoryName(ovpn)!, "tapctl.exe");
            if (File.Exists(beside)) return beside;
        }
        var bundled = Path.Combine(AppPaths.CoreDir, "openvpn", "bin", "tapctl.exe");
        return File.Exists(bundled) ? bundled : null;
    }

    public static List<DependencyItem> InspectAll()
    {
        var list = new List<DependencyItem>();

        // 1. sing-box
        var sb = AppPaths.SingBoxBinaryPath;
        if (!File.Exists(sb))
            list.Add(new("sing-box", "MISSING", "Bundled sing-box binary not found", sb));
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !MatchesOsArch(sb, out var sbArch, allowEmulatedX64OnArm64: false))
            list.Add(new("sing-box", "MISSING", $"Architecture mismatch: binary is {sbArch}, OS is {RuntimeInformation.OSArchitecture}", sb));
        else
            list.Add(new("sing-box", "OK", $"v{AppMeta.SingBoxVersion} ({(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ReadPeArch(sb) : RuntimeInformation.OSArchitecture.ToString())})", sb));

        // 2. Xray-core
        var xr = FindXrayBinary();
        if (xr == null)
            list.Add(new("Xray-core", "WARN", "Optional fallback engine not present", "VLESS/VMess/REALITY run via sing-box 1.14.11"));
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !MatchesOsArch(xr, out var xrArch, allowEmulatedX64OnArm64: false))
            list.Add(new("Xray-core", "WARN", $"Architecture mismatch: binary is {xrArch}, OS is {RuntimeInformation.OSArchitecture}", xr));
        else
            list.Add(new("Xray-core", "OK", $"v{AppMeta.XrayVersion} ({(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ReadPeArch(xr) : RuntimeInformation.OSArchitecture.ToString())})", xr));

        // 3. OpenVPN binary + OpenSSL DLL + PE arch check on Windows
        var ovpn = OpenVpnEngine.FindBinary();
        if (ovpn == null)
        {
            var hint = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "Click Repair Dependencies or re-run IranVPN-Windows-Setup.exe"
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? "Run: brew install openvpn"
                    : "Run: sudo apt install openvpn";
            list.Add(new("OpenVPN", "MISSING", "openvpn binary not found", hint));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var binDir = Path.GetDirectoryName(ovpn)!;
            var hasCrypto = Directory.EnumerateFiles(binDir, "libcrypto-*.dll").Any();
            var hasSsl = Directory.EnumerateFiles(binDir, "libssl-*.dll").Any();
            var archOk = MatchesOsArch(ovpn, out var ovpnArch, allowEmulatedX64OnArm64: false);
            var status = (!archOk || !hasCrypto || !hasSsl) ? "WARN" : "OK";
            var detail = !archOk
                ? $"Architecture mismatch: openvpn.exe is {ovpnArch}, OS is {RuntimeInformation.OSArchitecture} — re-run v1.0.4 installer!"
                : (hasCrypto && hasSsl)
                    ? $"v{AppMeta.OpenVpnVersion} ({ovpnArch}, OpenSSL DLLs OK)"
                    : "openvpn.exe found but libcrypto/libssl DLL missing";
            list.Add(new("OpenVPN", status, detail, ovpn));
        }
        else
        {
            list.Add(new("OpenVPN", "OK", "System binary available", ovpn));
        }

        // 4. OpenVPN virtual driver (Windows TAP-Windows6 9.27.0 / ovpn-dco 2.8.15.0)
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var (drvOk, drvDetail) = CheckWindowsTapDriver();
            var tapInf = Path.Combine(AppPaths.CoreDir, "openvpn", "tap-windows6", "OemVista.inf");
            list.Add(new(
                "OpenVPN Driver (TAP/DCO)",
                drvOk ? "OK" : "MISSING",
                drvDetail,
                File.Exists(tapInf) ? tapInf : "Bundled TAP-Windows6 driver not found"));
        }

        // 5. OpenConnect (Cisco AnyConnect)
        var oc = OpenConnectEngine.FindBinary();
        if (oc == null)
        {
            var hint = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "Optional — not bundled on this architecture"
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? "Run: brew install openconnect"
                    : "Run: sudo apt install openconnect";
            list.Add(new("Cisco OpenConnect", "WARN", "openconnect binary not found", hint));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var script = Path.Combine(Path.GetDirectoryName(oc)!, "vpnc-script-win.js");
            var ocArchOk = MatchesOsArch(oc, out var ocArch, allowEmulatedX64OnArm64: true);
            var emu = (RuntimeInformation.OSArchitecture == Architecture.Arm64 && ocArch == "x64") ? " (x64 emulated)" : "";
            list.Add((File.Exists(script) && ocArchOk)
                ? new("Cisco OpenConnect", "OK", $"v{AppMeta.OpenConnectVersion} ({ocArch}{emu}) + vpnc-script-win.js OK", oc)
                : new("Cisco OpenConnect", "WARN", !ocArchOk ? $"Arch mismatch: {ocArch} vs OS {RuntimeInformation.OSArchitecture}" : "vpnc-script-win.js missing beside openconnect.exe", oc));
        }
        else
        {
            list.Add(new("Cisco OpenConnect", "OK", "CLI available", oc));
        }

        // 6. Native OS VPN (L2TP/IPsec, SSTP, IKEv2, PPTP)
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var rasOk = CheckWindowsRasService(out var rasDetail);
            list.Add(new("Windows OS VPN (RAS)", rasOk ? "OK" : "WARN", rasDetail, "L2TP/IPsec, SSTP, IKEv2, PPTP"));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            var nm = OpenVpnEngine.FindInPath("nmcli");
            list.Add(nm != null
                ? new("Linux OS VPN (nmcli)", "OK", "NetworkManager available (plugins checked per protocol)", nm)
                : new("Linux OS VPN (nmcli)", "WARN", "nmcli missing", "sudo apt install network-manager network-manager-l2tp network-manager-sstp network-manager-strongswan"));
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            list.Add(new("macOS OS VPN (scutil)", File.Exists("/usr/sbin/scutil") ? "OK" : "WARN", "L2TP/IKEv2 via System Settings (PPTP removed in macOS 10.12+, no built-in SSTP)", "/usr/sbin/scutil"));
        }

        return list;
    }

    public static (bool ok, string detail) CheckWindowsTapDriver()
    {
        var tapctl = FindTapCtlBinary();
        if (tapctl != null)
        {
            try
            {
                var psi = new ProcessStartInfo(tapctl, "list")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var p = Process.Start(psi)!;
                var stdout = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                if (p.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
                {
                    var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    return (true, $"{lines.Length} virtual adapter(s) ready");
                }
            }
            catch { }
        }

        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                var desc = ni.Description ?? "";
                if (desc.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("OpenVPN", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("ovpn-dco", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Wintun", StringComparison.OrdinalIgnoreCase))
                {
                    return (true, $"Adapter detected: {desc}");
                }
            }
        }
        catch { }

        return (false, "No TAP-Windows6 or ovpn-dco adapter detected (run Repair Dependencies)");
    }

    private static bool CheckWindowsRasService(out string detail)
    {
        try
        {
            var psi = new ProcessStartInfo("sc.exe", "query RasMan")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            if (output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase))
            {
                detail = "RasMan service running";
                return true;
            }
            detail = output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase)
                ? "RasMan stopped (auto-starts when dialing)"
                : "RasMan service status unknown";
            return true;
        }
        catch (Exception ex)
        {
            detail = $"Could not query RasMan: {ex.Message}";
            return false;
        }
    }

    public static void WriteStatusReport()
    {
        try
        {
            var report = new
            {
                version = AppMeta.Version,
                timestampUtc = DateTime.UtcNow.ToString("O"),
                os = RuntimeInformation.OSDescription,
                osArch = RuntimeInformation.OSArchitecture.ToString(),
                processArch = RuntimeInformation.ProcessArchitecture.ToString(),
                items = InspectAll()
            };
            var path = Path.Combine(AppPaths.DataDir, "dependency-status.json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        catch { }
    }

    public static string ReadPeArch(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            using var br = new BinaryReader(fs);
            if (fs.Length < 64 || br.ReadUInt16() != 0x5A4D) return "unknown"; // MZ
            fs.Seek(0x3C, SeekOrigin.Begin);
            var peOff = br.ReadInt32();
            if (peOff <= 0 || peOff + 6 > fs.Length) return "unknown";
            fs.Seek(peOff, SeekOrigin.Begin);
            if (br.ReadUInt32() != 0x00004550) return "unknown"; // PE\0\0
            var machine = br.ReadUInt16();
            return machine switch
            {
                0x8664 => "x64",
                0x014C => "x86",
                0xAA64 => "arm64",
                _ => $"0x{machine:X4}"
            };
        }
        catch { return "unknown"; }
    }

    public static bool MatchesOsArch(string filePath, out string peArch, bool allowEmulatedX64OnArm64)
    {
        peArch = ReadPeArch(filePath);
        if (peArch == "unknown") return true;
        var expected = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => peArch
        };
        if (peArch == expected) return true;
        if (allowEmulatedX64OnArm64 && expected == "arm64" && peArch == "x64") return true;
        return false;
    }

    public static async Task<(bool ok, string message)> RepairDependenciesAsync()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? (false, "On macOS, install optional engines via Homebrew:\nbrew install openvpn openconnect")
                : (false, "On Linux, install optional engines with:\nsudo apt install openvpn openconnect network-manager-l2tp network-manager-sstp network-manager-strongswan");
        }

        var tapDir = Path.Combine(AppPaths.CoreDir, "openvpn", "tap-windows6");
        var tapInf = Path.Combine(tapDir, "OemVista.inf");
        var devcon = Path.Combine(tapDir, "devcon.exe");
        var dcoFolder = Environment.OSVersion.Version.Build >= 22000 ? "Win11" : "Win10";
        var dcoInf = Path.Combine(AppPaths.CoreDir, "openvpn", "ovpn-dco", dcoFolder, "ovpn-dco.inf");
        var tapctl = FindTapCtlBinary() ?? "";
        var logPath = Path.Combine(AppPaths.DataDir, "driver-repair.log");
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sysNativePnp = Path.Combine(winDir, "Sysnative", "pnputil.exe");
        var pnputil = (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess && File.Exists(sysNativePnp))
            ? sysNativePnp
            : Path.Combine(winDir, "System32", "pnputil.exe");
        if (!File.Exists(pnputil)) pnputil = "pnputil.exe";
        var psExe = (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess && File.Exists(Path.Combine(winDir, "Sysnative", "WindowsPowerShell", "v1.0", "powershell.exe")))
            ? Path.Combine(winDir, "Sysnative", "WindowsPowerShell", "v1.0", "powershell.exe")
            : "powershell.exe";

        if (!File.Exists(tapInf) && !File.Exists(dcoInf))
            return (false, "Bundled TAP-Windows6/ovpn-dco driver files are missing. Re-run IranVPN-Windows-Setup.exe.");

        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Continue'");
        script.AppendLine($"$log = {OsVpnEngine.PsQuote(logPath)}");
        script.AppendLine($"'Iran VPN Driver Repair (OSArch={RuntimeInformation.OSArchitecture}, ProcArch={RuntimeInformation.ProcessArchitecture})' | Out-File -FilePath $log -Encoding UTF8");
        if (File.Exists(tapInf))
            script.AppendLine($"& {OsVpnEngine.PsQuote(pnputil)} /add-driver {OsVpnEngine.PsQuote(tapInf)} /install *>> $log");
        if (File.Exists(dcoInf))
            script.AppendLine($"& {OsVpnEngine.PsQuote(pnputil)} /add-driver {OsVpnEngine.PsQuote(dcoInf)} /install *>> $log");
        if (!string.IsNullOrEmpty(tapctl))
        {
            script.AppendLine($"$tc = {OsVpnEngine.PsQuote(tapctl)}");
            script.AppendLine("$list = & $tc list 2>&1 | Out-String");
            script.AppendLine("if ([string]::IsNullOrWhiteSpace($list)) {");
            script.AppendLine("  & $tc create --hwid 'root\\tap0901' --name 'IranVPN TAP' *>> $log");
            script.AppendLine("  if ($LASTEXITCODE -ne 0) { & $tc create --hwid tap0901 --name 'IranVPN TAP' *>> $log }");
            script.AppendLine("}");
        }
        if (File.Exists(devcon) && File.Exists(tapInf))
        {
            script.AppendLine($"$tcList = if ({OsVpnEngine.PsQuote(tapctl)} -ne '' -and (Test-Path {OsVpnEngine.PsQuote(tapctl)})) {{ & {OsVpnEngine.PsQuote(tapctl)} list 2>&1 | Out-String }} else {{ '' }}");
            script.AppendLine("if ([string]::IsNullOrWhiteSpace($tcList)) {");
            script.AppendLine($"  & {OsVpnEngine.PsQuote(devcon)} install {OsVpnEngine.PsQuote(tapInf)} tap0901 *>> $log");
            script.AppendLine("}");
        }
        script.AppendLine("exit 0");

        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script.ToString()));
        try
        {
            var psi = new ProcessStartInfo(psExe, $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}")
            {
                UseShellExecute = !Environment.IsPrivilegedProcess,
                CreateNoWindow = Environment.IsPrivilegedProcess,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            if (!Environment.IsPrivilegedProcess) psi.Verb = "runas";
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start elevated driver repair.");
            await proc.WaitForExitAsync();
            WriteStatusReport();
            var (drvOk, drvDetail) = CheckWindowsTapDriver();
            if (drvOk)
                return (true, $"Driver repair succeeded. {drvDetail}");
            var tail = "";
            try { if (File.Exists(logPath)) tail = " | " + string.Join(" ", File.ReadAllLines(logPath).TakeLast(4)); } catch { }
            return (false, $"Driver repair completed but no adapter detected yet. Check {logPath}{tail}");
        }
        catch (Exception ex)
        {
            return (false, $"Repair failed or UAC prompt was canceled: {ex.Message}");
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
}
