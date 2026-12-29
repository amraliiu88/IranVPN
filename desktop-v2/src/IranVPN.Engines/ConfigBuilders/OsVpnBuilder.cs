using System.Security;
using System.Text;
using IranVPN.Core.Domain;

namespace IranVPN.Engines.ConfigBuilders;

/// <summary>
/// Builds native OS VPN commands with strict escaping, Windows RAS error decoding,
/// and macOS .mobileconfig export for L2TP/IPsec, IKEv2/IPsec, SSTP, and PPTP.
/// </summary>
public static class OsVpnBuilder
{
    public static string PsQuote(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

    public static string BuildWindowsRasCreateAndDialScript(VpnProfile p, string connName, bool fullTunnel)
    {
        var tunnelType = p.Protocol switch
        {
            ProtocolId.L2TP_IPSEC or ProtocolId.L2TP => "L2tp",
            ProtocolId.SSTP => "Sstp",
            ProtocolId.IKEV2 => "Ikev2",
            ProtocolId.PPTP => "Pptp",
            _ => throw new NotSupportedException($"Protocol {p.Protocol} is not a Windows RAS VPN.")
        };

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$name = {PsQuote(connName)}");
        sb.AppendLine("Remove-VpnConnection -Name $name -Force -PassThru -ErrorAction SilentlyContinue | Out-Null");
        var extra = p.Protocol == ProtocolId.L2TP_IPSEC
            ? $"-L2tpPsk {PsQuote(p.PresharedKey)} -AuthenticationMethod MSChapv2 -EncryptionLevel Optional"
            : p.Protocol == ProtocolId.IKEV2
                ? "-AuthenticationMethod Eap -EncryptionLevel Maximum"
                : p.Protocol == ProtocolId.SSTP
                    ? "-AuthenticationMethod MSChapv2,Eap -EncryptionLevel Required"
                    : "-AuthenticationMethod MSChapv2 -EncryptionLevel Optional";
        var split = fullTunnel ? "$false" : "$true";
        sb.AppendLine($"Add-VpnConnection -Name $name -ServerAddress {PsQuote(p.Server.Trim())} -TunnelType {tunnelType} {extra} -SplitTunneling:{split} -RememberCredential:$false -Force");
        sb.AppendLine($"& rasdial.exe $name {PsQuote(p.Username)} {PsQuote(p.Password)}");
        sb.AppendLine("if ($LASTEXITCODE -ne 0) { throw \"rasdial exited with code $LASTEXITCODE\" }");
        return sb.ToString();
    }

    public static string DecodeWindowsRasError(int code) => code switch
    {
        619 => "Error 619: Connection could not be established (check firewall/NAT, GRE for PPTP, or router VPN passthrough).",
        628 => "Error 628: Remote server terminated the connection before completion.",
        691 => "Error 691: Access denied — invalid username, password, or authentication method.",
        789 => "Error 789: L2TP/IPsec negotiation failed — verify PSK and Windows UDP 500/4500 NAT-T.",
        800 => "Error 800: VPN server unreachable or firewall blocking tunnel protocol.",
        809 => "Error 809: Network connection could not be established (server behind NAT or blocked UDP 4500).",
        868 => "Error 868: Server hostname could not be resolved via DNS.",
        13801 => "Error 13801: IKEv2 authentication credentials/certificate invalid.",
        _ => $"Windows RAS error {code}."
    };

    public static string BuildMacMobileConfig(VpnProfile p)
    {
        var esc = SecurityElement.Escape;
        var vpnType = p.Protocol == ProtocolId.IKEV2 ? "IKEv2" : "L2TP";
        var uuid1 = Guid.NewGuid().ToString().ToUpperInvariant();
        var uuid2 = Guid.NewGuid().ToString().ToUpperInvariant();

        var inner = p.Protocol == ProtocolId.IKEV2
            ? $"""
              <key>VPNType</key><string>IKEv2</string>
              <key>IKEv2</key>
              <dict>
                <key>RemoteAddress</key><string>{esc(p.Server)}</string>
                <key>RemoteIdentifier</key><string>{esc(string.IsNullOrWhiteSpace(p.Sni) ? p.Server : p.Sni)}</string>
                <key>AuthenticationMethod</key><string>{(string.IsNullOrWhiteSpace(p.PresharedKey) ? "None" : "SharedSecret")}</string>
                {(string.IsNullOrWhiteSpace(p.PresharedKey) ? "" : $"<key>SharedSecret</key><string>{esc(p.PresharedKey)}</string>")}
                <key>ExtendedAuthEnabled</key><integer>1</integer>
                <key>AuthName</key><string>{esc(p.Username)}</string>
                <key>AuthPassword</key><string>{esc(p.Password)}</string>
              </dict>
              """
            : $"""
              <key>VPNType</key><string>L2TP</string>
              <key>PPP</key>
              <dict>
                <key>CommRemoteAddress</key><string>{esc(p.Server)}</string>
                <key>AuthName</key><string>{esc(p.Username)}</string>
                <key>AuthPassword</key><string>{esc(p.Password)}</string>
              </dict>
              <key>IPSec</key>
              <dict>
                <key>AuthenticationMethod</key><string>SharedSecret</string>
                <key>SharedSecret</key><data>{Convert.ToBase64String(Encoding.UTF8.GetBytes(p.PresharedKey))}</data>
              </dict>
              """;

        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>PayloadContent</key>
              <array>
                <dict>
                  <key>UserDefinedName</key><string>{esc(p.Name)}</string>
                  <key>PayloadDisplayName</key><string>{esc(p.Name)} ({vpnType})</string>
                  <key>PayloadIdentifier</key><string>org.omnitunnel.iranvpn.{uuid1}</string>
                  <key>PayloadType</key><string>com.apple.vpn.managed</string>
                  <key>PayloadUUID</key><string>{uuid1}</string>
                  <key>PayloadVersion</key><integer>1</integer>
                  {inner}
                </dict>
              </array>
              <key>PayloadDisplayName</key><string>Iran VPN — {esc(p.Name)}</string>
              <key>PayloadIdentifier</key><string>org.omnitunnel.iranvpn.profile.{uuid2}</string>
              <key>PayloadType</key><string>Configuration</string>
              <key>PayloadUUID</key><string>{uuid2}</string>
              <key>PayloadVersion</key><integer>1</integer>
            </dict>
            </plist>
            """;
    }
}
