package org.omnitunnel.core.model

import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.net.URLEncoder
import java.util.Base64

object ConfigExporter {
    fun toShareLink(profile: VpnProfile): String? {
        val remark = enc(profile.name)
        val host = formatHostForUri(profile.server)
        return when (val c = profile.config) {
            is VlessConfig -> {
                val params = mutableListOf<String>()
                params += "type=${c.transport.id}"
                params += "security=${c.security.id}"
                if (c.encryption.isNotBlank()) params += "encryption=${enc(c.encryption)}"
                if (c.flow.isNotBlank()) params += "flow=${enc(c.flow)}"
                if (c.sni.isNotBlank()) params += "sni=${enc(c.sni)}"
                if (c.alpn.isNotBlank()) params += "alpn=${enc(c.alpn)}"
                if (c.fingerprint != TlsFingerprint.NONE) params += "fp=${c.fingerprint.id}"
                if (c.allowInsecure) params += "allowInsecure=1"
                if (c.security == SecurityType.REALITY) {
                    if (c.realityPublicKey.isNotBlank()) params += "pbk=${enc(c.realityPublicKey)}"
                    if (c.realityShortId.isNotBlank()) params += "sid=${enc(c.realityShortId)}"
                    if (c.realitySpiderX.isNotBlank()) params += "spx=${enc(c.realitySpiderX)}"
                }
                if (c.host.isNotBlank()) params += "host=${enc(c.host)}"
                if (c.path.isNotBlank()) params += "path=${enc(c.path)}"
                if (c.serviceName.isNotBlank()) params += "serviceName=${enc(c.serviceName)}"
                if (c.transport == TransportType.XHTTP) params += "mode=${enc(c.xhttpMode)}"
                "vless://${enc(c.uuid)}@$host:${profile.port}?${params.joinToString("&")}#$remark"
            }

            is VmessConfig -> {
                val obj = buildJsonObject {
                    put("v", "2")
                    put("ps", profile.name)
                    put("add", profile.server)
                    put("port", profile.port.toString())
                    put("id", c.uuid)
                    put("aid", c.alterId.toString())
                    put("scy", c.cipher)
                    put("net", c.transport.id)
                    put("type", if (c.transport == TransportType.KCP) c.kcpHeaderType else "none")
                    put("host", c.host)
                    put("path", if (c.transport == TransportType.GRPC) c.serviceName else c.path)
                    put("tls", if (c.security == SecurityType.TLS) "tls" else "")
                    put("sni", c.sni)
                    put("alpn", c.alpn)
                    put("fp", c.fingerprint.id)
                }.toString()
                "vmess://" + Base64.getEncoder().withoutPadding().encodeToString(obj.toByteArray(Charsets.UTF_8))
            }

            is TrojanConfig -> {
                val params = mutableListOf("type=${c.transport.id}", "security=${c.security.id}")
                if (c.sni.isNotBlank()) params += "sni=${enc(c.sni)}"
                if (c.alpn.isNotBlank()) params += "alpn=${enc(c.alpn)}"
                if (c.fingerprint != TlsFingerprint.NONE) params += "fp=${c.fingerprint.id}"
                if (c.allowInsecure) params += "allowInsecure=1"
                if (c.host.isNotBlank()) params += "host=${enc(c.host)}"
                if (c.path.isNotBlank()) params += "path=${enc(c.path)}"
                if (c.serviceName.isNotBlank()) params += "serviceName=${enc(c.serviceName)}"
                "trojan://${enc(c.password)}@$host:${profile.port}?${params.joinToString("&")}#$remark"
            }

            is ShadowsocksConfig -> {
                val userInfo = Base64.getUrlEncoder().withoutPadding()
                    .encodeToString("${c.method}:${c.password}".toByteArray(Charsets.UTF_8))
                val q = buildList {
                    if (c.plugin.isNotBlank()) {
                        val p = if (c.pluginOpts.isNotBlank()) "${c.plugin};${c.pluginOpts}" else c.plugin
                        add("plugin=${enc(p)}")
                    }
                    if (c.udpOverTcp) add("uot=1")
                }.joinToString("&")
                val qPart = if (q.isNotEmpty()) "?$q" else ""
                "ss://$userInfo@$host:${profile.port}$qPart#$remark"
            }

            is Hysteria2Config -> {
                val params = mutableListOf<String>()
                if (c.sni.isNotBlank()) params += "sni=${enc(c.sni)}"
                if (c.allowInsecure) params += "insecure=1"
                if (c.obfsType.isNotBlank()) params += "obfs=${enc(c.obfsType)}"
                if (c.obfsPassword.isNotBlank()) params += "obfs-password=${enc(c.obfsPassword)}"
                if (c.portHopping.isNotBlank()) params += "mport=${enc(c.portHopping)}"
                val qPart = if (params.isNotEmpty()) "?${params.joinToString("&")}" else ""
                "hy2://${enc(c.password)}@$host:${profile.port}$qPart#$remark"
            }

            is TuicConfig -> {
                val params = mutableListOf(
                    "congestion_control=${enc(c.congestionControl)}",
                    "udp_relay_mode=${enc(c.udpRelayMode)}",
                    "alpn=${enc(c.alpn)}"
                )
                if (c.sni.isNotBlank()) params += "sni=${enc(c.sni)}"
                if (c.allowInsecure) params += "allow_insecure=1"
                "tuic://${enc(c.uuid)}:${enc(c.password)}@$host:${profile.port}?${params.joinToString("&")}#$remark"
            }

            is WireGuardConfig -> WireGuardConfigBuilder.build(profile)

            is OpenVpnConfig -> c.rawOvpn.ifBlank { null }

            is SshConfig -> {
                val params = buildList {
                    if (c.sniHost.isNotBlank()) add("sni=${enc(c.sniHost)}")
                    if (c.expectedHostKeyFingerprint.isNotBlank()) add("hostKey=${enc(c.expectedHostKeyFingerprint)}")
                }.joinToString("&")
                val qPart = if (params.isNotEmpty()) "?$params" else ""
                val auth = if (c.authMethod == SshAuthMethod.PASSWORD && c.password.isNotBlank()) {
                    "${enc(c.username)}:${enc(c.password)}"
                } else enc(c.username)
                "ssh://$auth@$host:${profile.port}$qPart#$remark"
            }

            is Socks5Config -> {
                val auth = if (c.username.isNotBlank()) "${enc(c.username)}:${enc(c.password)}@" else ""
                "socks5://$auth$host:${profile.port}#$remark"
            }

            is HttpProxyConfig -> {
                val scheme = if (c.useTls) "https" else "http"
                val auth = if (c.username.isNotBlank()) "${enc(c.username)}:${enc(c.password)}@" else ""
                "$scheme://$auth$host:${profile.port}#$remark"
            }

            is MtprotoConfig ->
                "https://t.me/proxy?server=${enc(profile.server)}&port=${profile.port}&secret=${enc(c.secret)}"

            is OpenConnectConfig ->
                "openconnect://${if (c.username.isNotBlank()) "${enc(c.username)}@" else ""}$host:${profile.port}/${c.urlPath}?protocol=${c.openConnectProtocol.id}${if (c.group.isNotBlank()) "&group=${enc(c.group)}" else ""}#$remark"

            is Ikev2Config ->
                "ikev2://$host:${profile.port}?identity=${enc(c.identity)}&auth=${c.authMethod.name.lowercase()}#$remark"

            is SstpConfig ->
                "sstp://$host:${profile.port}?sni=${enc(c.sni)}#$remark"

            else -> null
        }
    }

    fun toTelegramDeepLink(profile: VpnProfile): String? = when (val c = profile.config) {
        is MtprotoConfig ->
            "tg://proxy?server=${enc(profile.server)}&port=${profile.port}&secret=${enc(c.secret)}"
        is Socks5Config -> buildString {
            append("tg://socks?server=${enc(profile.server)}&port=${profile.port}")
            if (c.username.isNotBlank()) append("&user=${enc(c.username)}")
            if (c.password.isNotBlank()) append("&pass=${enc(c.password)}")
        }
        else -> null
    }

    private fun enc(value: String): String = URLEncoder.encode(value, "UTF-8").replace("+", "%20")

    private fun formatHostForUri(host: String): String =
        if (host.contains(":") && !host.startsWith("[")) "[$host]" else host
}

object WireGuardConfigBuilder {
    fun build(profile: VpnProfile): String {
        val c = profile.config as WireGuardConfig
        return buildString {
            appendLine("[Interface]")
            appendLine("PrivateKey = ${c.privateKey.trim()}")
            appendLine("Address = ${c.address.trim()}")
            if (profile.common.dnsServers.isNotBlank()) {
                appendLine("DNS = ${profile.common.dnsServers.trim()}")
            }
            if (profile.common.mtu > 0) {
                appendLine("MTU = ${profile.common.mtu}")
            }
            appendLine()
            appendLine("[Peer]")
            appendLine("PublicKey = ${c.peerPublicKey.trim()}")
            if (c.presharedKey.isNotBlank()) {
                appendLine("PresharedKey = ${c.presharedKey.trim()}")
            }
            val rawAllowed = c.allowedIps.trim().ifBlank { "0.0.0.0/0,::/0" }
            val effectiveAllowed = if (!profile.common.bypassLan) {
                val parts = rawAllowed.split(",").map { it.trim() }.filter { it.isNotEmpty() }.toMutableSet()
                parts += "0.0.0.0/0"
                if (profile.common.ipv6Mode != Ipv6Mode.DISABLED_ALLOW_BYPASS) parts += "::/0"
                parts.joinToString(",")
            } else {
                rawAllowed
            }
            appendLine("AllowedIPs = $effectiveAllowed")
            val host = if (profile.server.contains(":") && !profile.server.startsWith("[")) "[${profile.server}]" else profile.server
            appendLine("Endpoint = $host:${profile.port}")
            if (c.persistentKeepalive > 0) {
                appendLine("PersistentKeepalive = ${c.persistentKeepalive}")
            }
        }
    }
}
