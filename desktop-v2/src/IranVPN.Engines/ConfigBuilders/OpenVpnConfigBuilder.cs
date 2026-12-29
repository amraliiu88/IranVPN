using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using IranVPN.Core.Domain;

namespace IranVPN.Engines.ConfigBuilders;

public static class OpenVpnConfigBuilder
{
    public static bool NeedsLegacyProvider(string rawConfig) =>
        !string.IsNullOrWhiteSpace(rawConfig) &&
        Regex.IsMatch(rawConfig, @"(?mi)^\s*(cipher\s+(BF-CBC|DES-|CAST5|RC2|IDEA)|auth\s+MD5)\b");

    public static bool NeedsDisableDco(string rawConfig) =>
        !string.IsNullOrWhiteSpace(rawConfig) &&
        Regex.IsMatch(rawConfig, @"(?mi)^\s*(comp-lzo|compress\s+lzo|fragment\b|cipher\s+(BF-CBC|AES-\d+-CBC|DES-)|topology\s+p2p|dev\s+tap)\b");

    public static string Build(
        VpnProfile p,
        bool fullTunnel,
        string? authFilePath,
        int mgmtPort,
        string mgmtPwFilePath,
        string? logFilePath = null)
    {
        var sb = new StringBuilder();
        var raw = (p.RawConfig ?? "").Replace("\r\n", "\n").Trim();

        if (!string.IsNullOrWhiteSpace(raw))
        {
            var inBlock = false;
            foreach (var orig in raw.Split('\n'))
            {
                var tr = orig.Trim();
                if (tr.StartsWith('<') && !tr.StartsWith("</") && tr.EndsWith('>')) inBlock = true;
                else if (tr.StartsWith("</") && tr.EndsWith('>')) inBlock = false;
                if (!inBlock)
                {
                    if (Regex.IsMatch(tr, @"^(management|management-client|management-query-passwords|management-hold|management-log-cache|daemon|log|log-append|status|writepid|askpass)\b", RegexOptions.IgnoreCase))
                        continue;
                    if (Regex.IsMatch(tr, @"^auth-user-pass(\s+.*)?$", RegexOptions.IgnoreCase))
                        continue;
                }
                sb.AppendLine(orig);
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
            sb.AppendLine("verb 3");
            if (p.Mtu is >= 1280 and <= 9000) sb.AppendLine($"tun-mtu {p.Mtu}");
            if (!string.IsNullOrWhiteSpace(p.PublicKey) && p.PublicKey.Contains("BEGIN CERTIFICATE"))
                sb.AppendLine("<ca>").AppendLine(p.PublicKey.Trim()).AppendLine("</ca>");
            if (!string.IsNullOrWhiteSpace(p.ClientCert) && p.ClientCert.Contains("BEGIN CERTIFICATE"))
                sb.AppendLine("<cert>").AppendLine(p.ClientCert.Trim()).AppendLine("</cert>");
            if (!string.IsNullOrWhiteSpace(p.PrivateKey) && p.PrivateKey.Contains("BEGIN"))
                sb.AppendLine("<key>").AppendLine(p.PrivateKey.Trim()).AppendLine("</key>");
        }

        if (!string.IsNullOrEmpty(authFilePath))
        {
            sb.AppendLine($"auth-user-pass \"{EscapePath(authFilePath)}\"");
            sb.AppendLine("auth-nocache");
        }
        if (!fullTunnel && !Regex.IsMatch(raw, @"(?mi)^\s*pull-filter\s+ignore\s+""?redirect-gateway"))
            sb.AppendLine("pull-filter ignore \"redirect-gateway\"");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || NeedsDisableDco(raw))
            sb.AppendLine("disable-dco");
        if (NeedsLegacyProvider(raw))
            sb.AppendLine("providers legacy default");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            sb.AppendLine("block-outside-dns");

        sb.AppendLine($"management 127.0.0.1 {mgmtPort} \"{EscapePath(mgmtPwFilePath)}\"");
        sb.AppendLine("management-log-cache 40");
        if (!string.IsNullOrEmpty(logFilePath))
            sb.AppendLine($"log \"{EscapePath(logFilePath)}\"");
        sb.AppendLine("mute-replay-warnings");
        return sb.ToString();
    }

    private static string EscapePath(string path) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? path.Replace("\\", "\\\\") : path;
}
