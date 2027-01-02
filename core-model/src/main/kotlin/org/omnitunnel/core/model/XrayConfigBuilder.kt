package org.omnitunnel.core.model

import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.add
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/**
 * Generates validated Xray-core v26.x JSON client configurations.
 * Used automatically when a profile requires Xray-specific transports (XHTTP/SplitHTTP, mKCP)
 * or when the user enables preferXrayCore.
 */
object XrayConfigBuilder {

    fun shouldUseXray(profile: VpnProfile): Boolean = when (val c = profile.config) {
        is VlessConfig -> c.preferXrayCore || c.transport == TransportType.XHTTP || c.transport == TransportType.KCP
        is VmessConfig -> c.preferXrayCore || c.transport == TransportType.XHTTP || c.transport == TransportType.KCP
        is TrojanConfig -> c.preferXrayCore
        else -> false
    }

    fun buildClientConfig(
        profile: VpnProfile,
        socksPort: Int,
        httpPort: Int = 0,
        socksUser: String = "",
        socksPass: String = ""
    ): String {
        val outbound = buildOutbound(profile)
        val isIpv6Enabled = profile.common.ipv6Mode == Ipv6Mode.ENABLED
        val tunnelDns = DnsPolicy.resolveTunnelIpv4Dns(profile.common.dnsServers)
        val excludes = profile.common.excludeRoutes
            .split(",", "\n", " ")
            .map { it.trim() }
            .filter { it.isNotEmpty() }

        val root = buildJsonObject {
            put("log", buildJsonObject { put("loglevel", "warning") })
            put("dns", buildJsonObject {
                put("queryStrategy", if (isIpv6Enabled) "UseIP" else "UseIPv4")
                put("servers", buildJsonArray {
                    tunnelDns.take(2).forEach { add(it) }
                })
            })
            put("inbounds", buildJsonArray {
                add(buildJsonObject {
                    put("tag", "socks-in")
                    put("listen", "127.0.0.1")
                    put("port", socksPort)
                    put("protocol", "socks")
                    put("settings", buildJsonObject {
                        if (socksUser.isNotBlank() && socksPass.isNotBlank()) {
                            put("auth", "password")
                            put("accounts", buildJsonArray {
                                add(buildJsonObject {
                                    put("user", socksUser)
                                    put("pass", socksPass)
                                })
                            })
                        } else {
                            put("auth", "noauth")
                        }
                        put("udp", true)
                    })
                    put("sniffing", buildJsonObject {
                        put("enabled", true)
                        put("destOverride", buildJsonArray { add("http"); add("tls"); add("quic") })
                    })
                })
                if (httpPort > 0) {
                    add(buildJsonObject {
                        put("tag", "http-in")
                        put("listen", "127.0.0.1")
                        put("port", httpPort)
                        put("protocol", "http")
                    })
                }
            })
            put("outbounds", buildJsonArray {
                add(outbound)
                add(buildJsonObject {
                    put("tag", "direct")
                    put("protocol", "freedom")
                })
                add(buildJsonObject {
                    put("tag", "block")
                    put("protocol", "blackhole")
                })
            })
            put("routing", buildJsonObject {
                put("domainStrategy", "AsIs")
                put("rules", buildJsonArray {
                    if (profile.common.ipv6Mode == Ipv6Mode.BLOCK_LEAK) {
                        add(buildJsonObject {
                            put("type", "field")
                            put("ip", buildJsonArray { add("::/0") })
                            put("outboundTag", "block")
                        })
                    }
                    if (profile.common.bypassLan) {
                        add(buildJsonObject {
                            put("type", "field")
                            put("ip", buildJsonArray {
                                add("10.0.0.0/8")
                                add("172.16.0.0/12")
                                add("192.168.0.0/16")
                                add("127.0.0.0/8")
                            })
                            put("outboundTag", "direct")
                        })
                    }
                    if (excludes.isNotEmpty()) {
                        add(buildJsonObject {
                            put("type", "field")
                            put("ip", buildJsonArray { excludes.forEach { add(it) } })
                            put("outboundTag", "direct")
                        })
                    }
                })
            })
        }
        return root.toString()
    }

    private fun buildOutbound(profile: VpnProfile): JsonObject = when (val c = profile.config) {
        is VlessConfig -> buildJsonObject {
            put("tag", "proxy")
            put("protocol", "vless")
            put("settings", buildJsonObject {
                put("address", profile.server.trim())
                put("port", profile.port)
                put("id", c.uuid.trim())
                put("encryption", c.encryption.ifBlank { "none" })
                if (c.flow.isNotBlank()) put("flow", c.flow.trim())
            })
            put("streamSettings", buildStreamSettings(
                transport = c.transport,
                security = c.security,
                sni = c.sni.ifBlank { profile.server },
                alpn = c.alpn,
                fingerprint = c.fingerprint,
                allowInsecure = c.allowInsecure,
                host = c.host,
                path = c.path,
                serviceName = c.serviceName,
                realityPubKey = c.realityPublicKey,
                realityShortId = c.realityShortId,
                realitySpiderX = c.realitySpiderX,
                xhttpMode = c.xhttpMode,
                kcpSeed = c.kcpSeed,
                kcpHeader = c.kcpHeaderType
            ))
        }

        is VmessConfig -> buildJsonObject {
            put("tag", "proxy")
            put("protocol", "vmess")
            put("settings", buildJsonObject {
                put("address", profile.server.trim())
                put("port", profile.port)
                put("id", c.uuid.trim())
                put("security", c.cipher.ifBlank { "auto" })
            })
            put("streamSettings", buildStreamSettings(
                transport = c.transport,
                security = c.security,
                sni = c.sni.ifBlank { profile.server },
                alpn = c.alpn,
                fingerprint = c.fingerprint,
                allowInsecure = c.allowInsecure,
                host = c.host,
                path = c.path,
                serviceName = c.serviceName,
                xhttpMode = c.xhttpMode,
                kcpSeed = c.kcpSeed,
                kcpHeader = c.kcpHeaderType
            ))
        }

        is TrojanConfig -> buildJsonObject {
            put("tag", "proxy")
            put("protocol", "trojan")
            put("settings", buildJsonObject {
                put("address", profile.server.trim())
                put("port", profile.port)
                put("password", c.password)
            })
            put("streamSettings", buildStreamSettings(
                transport = c.transport,
                security = c.security,
                sni = c.sni.ifBlank { profile.server },
                alpn = c.alpn,
                fingerprint = c.fingerprint,
                allowInsecure = c.allowInsecure,
                host = c.host,
                path = c.path,
                serviceName = c.serviceName,
                realityPubKey = c.realityPublicKey,
                realityShortId = c.realityShortId
            ))
        }

        else -> throw IllegalArgumentException("Protocol ${profile.protocol} is not routed to Xray-core")
    }

    private fun buildStreamSettings(
        transport: TransportType,
        security: SecurityType,
        sni: String,
        alpn: String,
        fingerprint: TlsFingerprint,
        allowInsecure: Boolean,
        host: String,
        path: String,
        serviceName: String,
        realityPubKey: String = "",
        realityShortId: String = "",
        realitySpiderX: String = "",
        xhttpMode: String = "auto",
        kcpSeed: String = "",
        kcpHeader: String = "none"
    ): JsonObject = buildJsonObject {
        put("network", when (transport) {
            TransportType.HTTP_UPGRADE -> "httpupgrade"
            TransportType.XHTTP -> "xhttp"
            TransportType.KCP -> "kcp"
            TransportType.HTTP -> "http"
            else -> transport.id
        })
        put("security", security.id)
        when (security) {
            SecurityType.TLS -> put("tlsSettings", buildJsonObject {
                put("serverName", sni.trim())
                if (allowInsecure) put("allowInsecure", true)
                if (fingerprint != TlsFingerprint.NONE && fingerprint.id.isNotBlank()) {
                    put("fingerprint", fingerprint.id)
                }
                if (alpn.isNotBlank()) {
                    put("alpn", buildJsonArray {
                        alpn.split(",").map { it.trim() }.filter { it.isNotEmpty() }.forEach { add(it) }
                    })
                }
            })
            SecurityType.REALITY -> put("realitySettings", buildJsonObject {
                put("serverName", sni.trim())
                put("publicKey", realityPubKey.trim())
                put("shortId", realityShortId.trim())
                if (realitySpiderX.isNotBlank()) put("spiderX", realitySpiderX.trim())
                put("fingerprint", if (fingerprint != TlsFingerprint.NONE && fingerprint.id.isNotBlank()) fingerprint.id else "chrome")
            })
            SecurityType.NONE -> Unit
        }
        when (transport) {
            TransportType.WS -> put("wsSettings", buildJsonObject {
                put("path", path.ifBlank { "/" })
                if (host.isNotBlank()) put("headers", buildJsonObject { put("Host", host.trim()) })
            })
            TransportType.GRPC -> put("grpcSettings", buildJsonObject {
                put("serviceName", serviceName.ifBlank { path.trimStart('/') })
            })
            TransportType.HTTP_UPGRADE -> put("httpupgradeSettings", buildJsonObject {
                put("path", path.ifBlank { "/" })
                if (host.isNotBlank()) put("host", host.trim())
            })
            TransportType.XHTTP -> put("xhttpSettings", buildJsonObject {
                put("path", path.ifBlank { "/" })
                put("mode", xhttpMode.ifBlank { "auto" })
                if (host.isNotBlank()) put("host", host.trim())
            })
            TransportType.KCP -> put("kcpSettings", buildJsonObject {
                put("header", buildJsonObject { put("type", kcpHeader.ifBlank { "none" }) })
                if (kcpSeed.isNotBlank()) put("seed", kcpSeed)
            })
            else -> Unit
        }
    }
}
