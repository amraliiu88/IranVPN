using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace IranVPN.Platform;

/// <summary>
/// Safely enables and restores OS system HTTP/SOCKS proxy when running in Proxy-Only mode
/// (e.g. non-admin desktop session or Full Tunnel OFF). Always restores original values on exit.
/// </summary>
public sealed class SystemProxyManager
{
    private bool _active;
    private int _prevWinEnable;
    private string _prevWinServer = "";
    private string _prevWinOverride = "";
    private readonly List<string> _macServices = [];
    private string _prevGnomeMode = "none";

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    public bool IsActive => _active;

    public async Task<bool> EnableAsync(string host, int port, bool bypassLan)
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                if (key == null) return false;
                _prevWinEnable = Convert.ToInt32(key.GetValue("ProxyEnable", 0));
                _prevWinServer = key.GetValue("ProxyServer", "")?.ToString() ?? "";
                _prevWinOverride = key.GetValue("ProxyOverride", "")?.ToString() ?? "";
                key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
                key.SetValue("ProxyServer", $"{host}:{port}", RegistryValueKind.String);
                if (bypassLan)
                    key.SetValue("ProxyOverride", "localhost;127.*;10.*;172.16.*;192.168.*;<local>", RegistryValueKind.String);
                InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                _active = true;
                return true;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                var (rc, stdout, _) = await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", "-listallnetworkservices");
                if (rc != 0) return false;
                _macServices.Clear();
                foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (line.StartsWith("An asterisk", StringComparison.OrdinalIgnoreCase) || line.StartsWith('*')) continue;
                    _macServices.Add(line);
                    await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", $"-setwebproxy \"{line}\" {host} {port}");
                    await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", $"-setsecurewebproxy \"{line}\" {host} {port}");
                    await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", $"-setsocksfirewallproxy \"{line}\" {host} {port}");
                }
                _active = _macServices.Count > 0;
                return _active;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var gsettings = ProcessRunner.FindInPath("gsettings");
                if (gsettings == null) return false;
                var (_, modeOut, _) = await ProcessRunner.RunHiddenAsync(gsettings, "get org.gnome.system.proxy mode");
                _prevGnomeMode = modeOut.Trim().Trim('\'');
                await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy.http host '{host}'");
                await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy.http port {port}");
                await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy.https host '{host}'");
                await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy.https port {port}");
                await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy.socks host '{host}'");
                await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy.socks port {port}");
                await ProcessRunner.RunHiddenAsync(gsettings, "set org.gnome.system.proxy mode 'manual'");
                _active = true;
                return true;
            }
        }
        catch { }
        return false;
    }

    public async Task DisableAsync()
    {
        if (!_active) return;
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                if (key != null)
                {
                    key.SetValue("ProxyEnable", _prevWinEnable, RegistryValueKind.DWord);
                    key.SetValue("ProxyServer", _prevWinServer, RegistryValueKind.String);
                    key.SetValue("ProxyOverride", _prevWinOverride, RegistryValueKind.String);
                    InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                    InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                foreach (var svc in _macServices)
                {
                    await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", $"-setwebproxystate \"{svc}\" off");
                    await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", $"-setsecurewebproxystate \"{svc}\" off");
                    await ProcessRunner.RunHiddenAsync("/usr/sbin/networksetup", $"-setsocksfirewallproxystate \"{svc}\" off");
                }
                _macServices.Clear();
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                var gsettings = ProcessRunner.FindInPath("gsettings");
                if (gsettings != null)
                {
                    var restore = string.IsNullOrEmpty(_prevGnomeMode) ? "none" : _prevGnomeMode;
                    await ProcessRunner.RunHiddenAsync(gsettings, $"set org.gnome.system.proxy mode '{restore}'");
                }
            }
        }
        catch { }
        _active = false;
    }
}
