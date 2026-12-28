package org.omnitunnel.core.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable

/**
 * Honest runtime support level reported in UI and documentation for every protocol.
 */
@Serializable
enum class SupportLevel {
    /** Full in-app runtime backed by a maintained open-source engine. */
    FULL,

    /** Supported with specific documented scope limits (e.g. OS version or auth flow). */
    PARTIAL,

    /** Config/validation/warning supported; Android OS blocks unrooted VpnService execution. */
    LIMITED_OS,

    /** Legacy/deprecated protocol parsed for awareness only; no maintained core available. */
    LEGACY_UNSUPPORTED
}

/**
 * Target runtime engine module responsible for executing a protocol.
 */
@Serializable
enum class EngineKind {
    SING_BOX,
    XRAY,
    WIREGUARD,
    OPENVPN,
    OPENCONNECT,
    IKEV2_OS,
    SSTP,
    SSH_JSCH,
    HEV_SOCKS5,
    NONE
}

/**
 * Complete catalog of VPN and proxy protocols requested for OmniTunnel.
 */
@Serializable
enum class ProtocolType(
    val displayName: String,
    val shortBadge: String,
    val defaultPort: Int,
    val supportLevel: SupportLevel,
    val engineKind: EngineKind,
    val isLegacyInsecure: Boolean = false,
    val supportsUdp: Boolean = true,
    val supportsIpv6: Boolean = true
) {
    @SerialName("vless")
    VLESS("VLESS (Xray / REALITY / XTLS)", "VLESS", 443, SupportLevel.FULL, EngineKind.SING_BOX),

    @SerialName("vmess")
    VMESS("VMess (V2Ray / Xray)", "VMess", 443, SupportLevel.FULL, EngineKind.SING_BOX),

    @SerialName("trojan")
    TROJAN("Trojan", "Trojan", 443, SupportLevel.FULL, EngineKind.SING_BOX),

    @SerialName("shadowsocks")
    SHADOWSOCKS("Shadowsocks (AEAD / 2022)", "SS", 8388, SupportLevel.FULL, EngineKind.SING_BOX),

    @SerialName("hysteria2")
    HYSTERIA2("Hysteria 2", "Hy2", 443, SupportLevel.FULL, EngineKind.SING_BOX),

    @SerialName("tuic")
    TUIC("TUIC v5", "TUIC", 443, SupportLevel.FULL, EngineKind.SING_BOX),

    @SerialName("wireguard")
    WIREGUARD("WireGuard", "WG", 51820, SupportLevel.FULL, EngineKind.WIREGUARD),

    @SerialName("openvpn")
    OPENVPN("OpenVPN (TCP / UDP)", "OVPN", 1194, SupportLevel.FULL, EngineKind.OPENVPN),

    @SerialName("openconnect")
    OPENCONNECT("Cisco AnyConnect / OpenConnect", "OC", 443, SupportLevel.PARTIAL, EngineKind.OPENCONNECT),

    @SerialName("ikev2")
    IKEV2_IPSEC("IKEv2 / IPsec", "IKEv2", 500, SupportLevel.PARTIAL, EngineKind.IKEV2_OS),

    @SerialName("sstp")
    SSTP("SSTP (MS-SSTP)", "SSTP", 443, SupportLevel.PARTIAL, EngineKind.SSTP, supportsUdp = false),

    @SerialName("ssh")
    SSH("SSH Tunnel", "SSH", 22, SupportLevel.FULL, EngineKind.SSH_JSCH, supportsUdp = false),

    @SerialName("socks5")
    SOCKS5("SOCKS5 Proxy", "SOCKS5", 1080, SupportLevel.FULL, EngineKind.HEV_SOCKS5),

    @SerialName("http_proxy")
    HTTP_PROXY("HTTP / HTTPS Proxy", "HTTP", 8080, SupportLevel.FULL, EngineKind.SING_BOX, supportsUdp = false),

    @SerialName("mtproto")
    MTPROTO("MTProto (Telegram Proxy)", "MTProto", 443, SupportLevel.PARTIAL, EngineKind.NONE, supportsUdp = false, supportsIpv6 = true),

    @SerialName("shadowsocksr")
    SHADOWSOCKSR("ShadowsocksR (Legacy)", "SSR", 8388, SupportLevel.LEGACY_UNSUPPORTED, EngineKind.NONE, isLegacyInsecure = true),

    @SerialName("l2tp")
    L2TP("L2TP (Legacy)", "L2TP", 1701, SupportLevel.LIMITED_OS, EngineKind.NONE, isLegacyInsecure = true),

    @SerialName("l2tp_ipsec")
    L2TP_IPSEC("L2TP / IPsec (Legacy)", "L2TP/IPsec", 1701, SupportLevel.LIMITED_OS, EngineKind.NONE),

    @SerialName("pptp")
    PPTP("PPTP (Insecure / Deprecated)", "PPTP", 1723, SupportLevel.LIMITED_OS, EngineKind.NONE, isLegacyInsecure = true, supportsUdp = false, supportsIpv6 = false);

    val isConnectable: Boolean
        get() = engineKind != EngineKind.NONE &&
            (supportLevel == SupportLevel.FULL || supportLevel == SupportLevel.PARTIAL)
}

@Serializable
enum class SplitTunnelMode {
    DISABLED,
    BYPASS_SELECTED,
    ALLOW_ONLY_SELECTED
}

@Serializable
enum class Ipv6Mode {
    ENABLED,
    DISABLED_ALLOW_BYPASS,
    BLOCK_LEAK
}

@Serializable
enum class TlsFingerprint(val id: String) {
    CHROME("chrome"),
    FIREFOX("firefox"),
    SAFARI("safari"),
    IOS("ios"),
    ANDROID("android"),
    EDGE("edge"),
    RANDOM("random"),
    NONE("")
}

@Serializable
enum class TransportType(val id: String) {
    TCP("tcp"),
    WS("ws"),
    GRPC("grpc"),
    HTTP_UPGRADE("httpupgrade"),
    XHTTP("xhttp"),
    KCP("kcp"),
    HTTP("h2"),
    QUIC("quic")
}

@Serializable
enum class SecurityType(val id: String) {
    NONE("none"),
    TLS("tls"),
    REALITY("reality")
}

@Serializable
enum class Ikev2AuthMethod {
    EAP_USERNAME_PASSWORD,
    PSK,
    CERTIFICATE
}

@Serializable
enum class SshAuthMethod {
    PASSWORD,
    PRIVATE_KEY
}

@Serializable
enum class OpenConnectProtocol(val id: String, val label: String) {
    ANYCONNECT("anyconnect", "Cisco AnyConnect / ocserv"),
    GP("gp", "GlobalProtect"),
    PULSE("pulse", "Pulse Connect Secure"),
    FORTINET("fortinet", "Fortinet FortiGate"),
    F5("f5", "F5 BIG-IP"),
    ARRAY("array", "Array Networks")
}
