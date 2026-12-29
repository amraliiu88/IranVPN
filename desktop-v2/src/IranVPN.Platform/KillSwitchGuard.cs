using System.Runtime.InteropServices;

namespace IranVPN.Platform;

/// <summary>
/// Manages Kill Switch Hold semantics transparently across OSes.
/// Never disables Windows Defender/Firewall or alters third-party VPN rules.
/// In Proxy-Only mode, holding keeps the local OS proxy pointed at a closed loopback port so apps fail closed instead of silently leaking direct.
/// In elevated TUN mode, sing-box strict_route + route rules handle kernel-level leak blocking.
/// </summary>
public sealed class KillSwitchGuard
{
    public bool IsHolding { get; private set; }
    public string HoldReason { get; private set; } = "";

    public void EngageHold(string reason)
    {
        IsHolding = true;
        HoldReason = reason;
    }

    public void ReleaseHold()
    {
        IsHolding = false;
        HoldReason = "";
    }

    public static string PlatformNote()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return "Full Tunnel TUN uses sing-box strict_route + Wintun 0.14.1 (requires Admin). In Proxy-Only mode, Kill Switch Hold keeps System Proxy locked to a closed loopback port so proxy-aware apps cannot silently fall back to direct traffic.";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return "Full Tunnel TUN requires elevated privileges (utun). In Proxy-Only mode, Kill Switch Hold keeps macOS HTTP/SOCKS proxy locked until you explicitly disconnect.";
        return "Full Tunnel TUN uses strict_route + hijack-dns (requires root/CAP_NET_ADMIN). In Proxy-Only mode, Kill Switch Hold keeps GNOME system proxy locked until you disconnect.";
    }
}
