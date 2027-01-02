package org.omnitunnel.core.model

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import java.util.UUID

/**
 * Shared network/routing/TLS parameters attached to any saved VPN profile.
 */
@Serializable
data class CommonSettings(
    val dnsServers: String = "1.1.1.1,9.9.9.9",
    val dnsIpv6Servers: String = "2606:4700:4700::1111",
    val mtu: Int = 1420,
    val ipv6Mode: Ipv6Mode = Ipv6Mode.BLOCK_LEAK,
    val bypassLan: Boolean = false,
    val includeRoutes: String = "",
    val excludeRoutes: String = "",
    val splitTunnelMode: SplitTunnelMode = SplitTunnelMode.DISABLED,
    val splitTunnelApps: Set<String> = emptySet(),
    val autoReconnect: Boolean = true,
    val killSwitchHold: Boolean = true,
    val bootstrapDns: String = ""
)

@Serializable
enum class LatencyProbeType(val label: String) {
    NONE(""),
    TCP("TCP"),
    SOCKS5("SOCKS5"),
    HTTP("HTTP"),
    TUNNEL("Tunnel"),
    ICMP("ICMP")
}

@Serializable
enum class DataQuotaUnit(val label: String, val bytesPerUnit: Long) {
    GB("GB", 1_000_000_000L),
    GiB("GiB", 1_073_741_824L)
}

/**
 * Independent per-profile data usage quota tracking.
 * Keeps local device consumption strictly separate from server-reported Subscription-Userinfo stats.
 */
@Serializable
data class DataQuotaSettings(
    val enabled: Boolean = false,
    val limitValue: Double = 50.0,
    val unit: DataQuotaUnit = DataQuotaUnit.GB,
    val warningPercent: Int = 80,
    val usedRxBytes: Long = 0L,
    val usedTxBytes: Long = 0L,
    val serverQuotaTotalBytes: Long? = null,
    val serverQuotaUsedBytes: Long? = null,
    val serverQuotaExpireAt: Long? = null,
    val limitReached: Boolean = false,
    val warnedThisCycle: Boolean = false
) {
    val limitBytes: Long
        get() = (limitValue.coerceAtLeast(0.0) * unit.bytesPerUnit).toLong()

    val usedTotalBytes: Long
        get() = (usedRxBytes.coerceAtLeast(0L) + usedTxBytes.coerceAtLeast(0L))

    val remainingBytes: Long
        get() = if (limitBytes > 0L) (limitBytes - usedTotalBytes).coerceAtLeast(0L) else 0L

    val usageFraction: Float
        get() = if (enabled && limitBytes > 0L) (usedTotalBytes.toDouble() / limitBytes.toDouble()).toFloat().coerceIn(0f, 1f) else 0f

    val isNearLimit: Boolean
        get() = enabled && limitBytes > 0L && !limitReached && (usageFraction * 100f) >= warningPercent.coerceIn(10, 99)

    val isExhausted: Boolean
        get() = enabled && limitBytes > 0L && (limitReached || usedTotalBytes >= limitBytes)
}

/**
 * Unified VPN profile persisted inside encrypted storage.
 * Sensitive fields live inside the protocol-specific config and are encrypted at rest by :core-security.
 */
@Serializable
data class VpnProfile(
    val id: String = UUID.randomUUID().toString(),
    val name: String,
    val group: String = "Default",
    val protocol: ProtocolType,
    val server: String,
    val port: Int = protocol.defaultPort,
    val isFavorite: Boolean = false,
    val subscriptionId: String? = null,
    val lastLatencyMs: Long? = null,
    val lastLatencyType: LatencyProbeType = LatencyProbeType.NONE,
    val lastTestFailed: Boolean = false,
    val lastTestDetail: String = "",
    val lastTestedAt: Long? = null,
    val lastUsedAt: Long = 0L,
    val notes: String = "",
    val common: CommonSettings = CommonSettings(),
    val quota: DataQuotaSettings = DataQuotaSettings(),
    val config: ProtocolConfig,
    val createdAt: Long = System.currentTimeMillis(),
    val updatedAt: Long = System.currentTimeMillis()
)

@Serializable
sealed interface ProtocolConfig

@Serializable
@SerialName("vless")
data class VlessConfig(
    val uuid: String = "",
    val flow: String = "", // e.g., xtls-rprx-vision
    val encryption: String = "none",
    val transport: TransportType = TransportType.TCP,
    val security: SecurityType = SecurityType.TLS,
    val sni: String = "",
    val alpn: String = "",
    val fingerprint: TlsFingerprint = TlsFingerprint.CHROME,
    val allowInsecure: Boolean = false,
    val realityPublicKey: String = "",
    val realityShortId: String = "",
    val realitySpiderX: String = "",
    val host: String = "",
    val path: String = "",
    val serviceName: String = "",
    val xhttpMode: String = "auto",
    val kcpSeed: String = "",
    val kcpHeaderType: String = "none",
    val preferXrayCore: Boolean = false
) : ProtocolConfig

@Serializable
@SerialName("vmess")
data class VmessConfig(
    val uuid: String = "",
    val alterId: Int = 0,
    val cipher: String = "auto", // auto, aes-128-gcm, chacha20-poly1305, none, zero
    val transport: TransportType = TransportType.TCP,
    val security: SecurityType = SecurityType.TLS,
    val sni: String = "",
    val alpn: String = "",
    val fingerprint: TlsFingerprint = TlsFingerprint.CHROME,
    val allowInsecure: Boolean = false,
    val host: String = "",
    val path: String = "",
    val serviceName: String = "",
    val xhttpMode: String = "auto",
    val kcpSeed: String = "",
    val kcpHeaderType: String = "none",
    val preferXrayCore: Boolean = false
) : ProtocolConfig

@Serializable
@SerialName("trojan")
data class TrojanConfig(
    val password: String = "",
    val transport: TransportType = TransportType.TCP,
    val security: SecurityType = SecurityType.TLS,
    val sni: String = "",
    val alpn: String = "",
    val fingerprint: TlsFingerprint = TlsFingerprint.CHROME,
    val allowInsecure: Boolean = false,
    val realityPublicKey: String = "",
    val realityShortId: String = "",
    val host: String = "",
    val path: String = "",
    val serviceName: String = "",
    val preferXrayCore: Boolean = false
) : ProtocolConfig

@Serializable
@SerialName("shadowsocks")
data class ShadowsocksConfig(
    val method: String = "2022-blake3-aes-128-gcm",
    val password: String = "",
    val plugin: String = "",
    val pluginOpts: String = "",
    val udpOverTcp: Boolean = false
) : ProtocolConfig

@Serializable
@SerialName("hysteria2")
data class Hysteria2Config(
    val password: String = "",
    val sni: String = "",
    val alpn: String = "h3",
    val allowInsecure: Boolean = false,
    val obfsType: String = "", // "" or "salamander"
    val obfsPassword: String = "",
    val upMbps: Int = 0,
    val downMbps: Int = 0,
    val portHopping: String = "", // e.g., 20000-40000
    val caCertPem: String = ""
) : ProtocolConfig

@Serializable
@SerialName("tuic")
data class TuicConfig(
    val uuid: String = "",
    val password: String = "",
    val sni: String = "",
    val alpn: String = "h3",
    val allowInsecure: Boolean = false,
    val congestionControl: String = "bbr", // bbr, cubic, new_reno
    val udpRelayMode: String = "native", // native, quic
    val zeroRttHandshake: Boolean = false,
    val heartbeatSeconds: Int = 10,
    val caCertPem: String = ""
) : ProtocolConfig

@Serializable
@SerialName("wireguard")
data class WireGuardConfig(
    val privateKey: String = "",
    val address: String = "10.0.0.2/32",
    val peerPublicKey: String = "",
    val presharedKey: String = "",
    val allowedIps: String = "0.0.0.0/0,::/0",
    val persistentKeepalive: Int = 25,
    val reservedBytes: String = ""
) : ProtocolConfig

@Serializable
@SerialName("openvpn")
data class OpenVpnConfig(
    val proto: String = "udp", // udp, tcp
    val username: String = "",
    val password: String = "",
    val caCertPem: String = "",
    val clientCertPem: String = "",
    val clientKeyPem: String = "",
    val tlsAuthKeyPem: String = "",
    val tlsAuthMode: String = "tls-crypt", // "", "tls-auth", "tls-crypt"
    val keyDirection: String = "1",
    val cipher: String = "",
    val authDigest: String = "",
    val verifyServerCert: Boolean = true,
    val rawOvpn: String = ""
) : ProtocolConfig

@Serializable
@SerialName("openconnect")
data class OpenConnectConfig(
    val openConnectProtocol: OpenConnectProtocol = OpenConnectProtocol.ANYCONNECT,
    val urlPath: String = "",
    val group: String = "",
    val username: String = "",
    val password: String = "",
    val tokenOrCookie: String = "",
    val caCertPem: String = "",
    val clientCertPem: String = "",
    val clientKeyPem: String = "",
    val serverCertPinSha256: String = "",
    val disableDtls: Boolean = false,
    val allowInsecure: Boolean = false
) : ProtocolConfig

@Serializable
@SerialName("ikev2")
data class Ikev2Config(
    val authMethod: Ikev2AuthMethod = Ikev2AuthMethod.EAP_USERNAME_PASSWORD,
    val identity: String = "",
    val username: String = "",
    val password: String = "",
    val presharedKey: String = "",
    val serverCaCertPem: String = "",
    val clientPkcs12Base64: String = "",
    val clientPkcs12Password: String = "",
    val bypassable: Boolean = false,
    val localRoutesDisabled: Boolean = true,
    val strictCertCheck: Boolean = true
) : ProtocolConfig

@Serializable
@SerialName("sstp")
data class SstpConfig(
    val username: String = "",
    val password: String = "",
    val sni: String = "",
    val allowInsecure: Boolean = false,
    val caCertPem: String = "",
    val usePap: Boolean = false,
    val useMsChapV2: Boolean = true,
    val useChap: Boolean = false,
    val enableIpv6: Boolean = false,
    val proxyServer: String = "",
    val proxyPort: Int = 0
) : ProtocolConfig

@Serializable
@SerialName("ssh")
data class SshConfig(
    val username: String = "",
    val authMethod: SshAuthMethod = SshAuthMethod.PASSWORD,
    val password: String = "",
    val privateKeyPem: String = "",
    val keyPassphrase: String = "",
    val expectedHostKeyFingerprint: String = "",
    val strictHostKeyChecking: Boolean = true,
    val customPayload: String = "",
    val sniOverTls: Boolean = false,
    val sniHost: String = "",
    val keepAliveSeconds: Int = 20,
    val compression: Boolean = false
) : ProtocolConfig

@Serializable
@SerialName("socks5")
data class Socks5Config(
    val username: String = "",
    val password: String = "",
    val enableUdp: Boolean = true,
    val lastUdpSupported: Boolean? = null,
    val lastTcpSupported: Boolean? = null
) : ProtocolConfig

@Serializable
@SerialName("http_proxy")
data class HttpProxyConfig(
    val username: String = "",
    val password: String = "",
    val useTls: Boolean = false,
    val sni: String = "",
    val allowInsecure: Boolean = false,
    val customPath: String = ""
) : ProtocolConfig

@Serializable
@SerialName("mtproto")
data class MtprotoConfig(
    val secret: String = "",
    val secretType: String = "", // classic, dd, ee (FakeTLS)
    val fakeTlsDomain: String = "",
    val dedicatedTelegramOnly: Boolean = true
) : ProtocolConfig

@Serializable
@SerialName("shadowsocksr")
data class LegacySsrConfig(
    val password: String = "",
    val method: String = "aes-256-cfb",
    val ssrProtocol: String = "origin",
    val ssrProtocolParam: String = "",
    val obfs: String = "plain",
    val obfsParam: String = ""
) : ProtocolConfig

@Serializable
@SerialName("l2tp")
data class LegacyL2tpConfig(
    val username: String = "",
    val password: String = "",
    val ipsecPsk: String = "",
    val ipsecIdentifier: String = "",
    val useIpsec: Boolean = true,
    val l2tpSecret: String = ""
) : ProtocolConfig

@Serializable
@SerialName("pptp")
data class LegacyPptpConfig(
    val username: String = "",
    val password: String = "",
    val requireMppe: Boolean = true
) : ProtocolConfig

@Serializable
data class Subscription(
    val id: String = UUID.randomUUID().toString(),
    val name: String,
    val url: String,
    val autoUpdateHours: Int = 24,
    val lastUpdatedAt: Long = 0L,
    val lastCount: Int = 0,
    val lastError: String? = null
)

fun defaultConfigFor(protocol: ProtocolType): ProtocolConfig = when (protocol) {
    ProtocolType.VLESS -> VlessConfig()
    ProtocolType.VMESS -> VmessConfig()
    ProtocolType.TROJAN -> TrojanConfig()
    ProtocolType.SHADOWSOCKS -> ShadowsocksConfig()
    ProtocolType.HYSTERIA2 -> Hysteria2Config()
    ProtocolType.TUIC -> TuicConfig()
    ProtocolType.WIREGUARD -> WireGuardConfig()
    ProtocolType.OPENVPN -> OpenVpnConfig()
    ProtocolType.OPENCONNECT -> OpenConnectConfig()
    ProtocolType.IKEV2_IPSEC -> Ikev2Config()
    ProtocolType.SSTP -> SstpConfig()
    ProtocolType.SSH -> SshConfig()
    ProtocolType.SOCKS5 -> Socks5Config()
    ProtocolType.HTTP_PROXY -> HttpProxyConfig()
    ProtocolType.MTPROTO -> MtprotoConfig()
    ProtocolType.SHADOWSOCKSR -> LegacySsrConfig()
    ProtocolType.L2TP -> LegacyL2tpConfig(useIpsec = false)
    ProtocolType.L2TP_IPSEC -> LegacyL2tpConfig(useIpsec = true)
    ProtocolType.PPTP -> LegacyPptpConfig()
}
