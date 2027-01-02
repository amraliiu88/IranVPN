package org.omnitunnel.core.model

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonObjectBuilder
import kotlinx.serialization.json.add
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

/**
 * Generates validated sing-box v1.14.x JSON client configurations.
 * Uses a local mixed (SOCKS5 + HTTP) inbound bridged to Android VpnService via hev-socks5-tunnel,
 * plus Clash API on 127.0.0.1 for live traffic stats and delay checks.
 */
object SingBoxConfigBuilder {

    fun buildClientConfig(
        profile: VpnProfile,
        socksPort: Int,
        clashApiPort: Int = 0,
        clashSecret: String = "",
        logLevel: String = "warn",
        socksUser: String = "",
        socksPass: String = ""
    ): String {
        val outbound = buildOutbound(profile, tag = "proxy")
        val isIpv6Enabled = profile.common.ipv6Mode == Ipv6Mode.ENABLED
        val tunnelIpv4Dns = DnsPolicy.resolveTunnelIpv4Dns(profile.common.dnsServers)
        val tunnelIpv6Dns = if (isIpv6Enabled) {
            DnsPolicy.parseIpv6Resolvers(profile.common.dnsIpv6Servers)
        } else emptyList()
        val remoteDnsPrimary = tunnelIpv4Dns.first()
        val bootstrapIpv4 = DnsPolicy.resolveBootstrapIpv4(profile)

        val root = buildJsonObject {
            put("log", buildJsonObject {
                put("disabled", false)
                put("level", logLevel)
                put("timestamp", true)
            })
            put("dns", buildJsonObject {
                put("servers", buildJsonArray {
                    add(buildJsonObject {
                        put("tag", "remote-dns")
                        put("type", "tcp")
                        put("server", remoteDnsPrimary)
                        put("server_port", 53)
                        put("detour", "proxy")
                    })
                    if (tunnelIpv6Dns.isNotEmpty()) {
                        add(buildJsonObject {
                            put("tag", "remote-dns-v6")
                            put("type", "tcp")
                            put("server", tunnelIpv6Dns.first())
                            put("server_port", 53)
                            put("detour", "proxy")
                        })
                    }
                    // Endpoint bootstrap DNS: default to native OS/provider resolver ("local")
                    // so normal connections, relay/Starlink bridges, and Iranian ISPs work
                    // without forcing a foreign UDP/53 lookup or replacing server hostnames.
                    if (bootstrapIpv4 != null) {
                        add(buildJsonObject {
                            put("tag", "local-dns")
                            put("type", "udp")
                            put("server", bootstrapIpv4)
                            put("server_port", 53)
                        })
                    } else {
                        add(buildJsonObject {
                            put("tag", "local-dns")
                            put("type", "local")
                        })
                    }
                })
                put("strategy", if (isIpv6Enabled) "prefer_ipv4" else "ipv4_only")
                put("final", "remote-dns")
            })
            put("inbounds", buildJsonArray {
                add(buildJsonObject {
                    put("type", "mixed")
                    put("tag", "mixed-in")
                    put("listen", "127.0.0.1")
                    put("listen_port", socksPort)
                    if (socksUser.isNotBlank() && socksPass.isNotBlank()) {
                        put("users", buildJsonArray {
                            add(buildJsonObject {
                                put("username", socksUser)
                                put("password", socksPass)
                            })
                        })
                    }
                })
            })
            put("outbounds", buildJsonArray {
                add(outbound)
                add(buildJsonObject {
                    put("type", "direct")
                    put("tag", "direct")
                })
            })
            put("route", buildJsonObject {
                put("rules", buildJsonArray {
                    add(buildJsonObject {
                        put("action", "sniff")
                    })
                    add(buildJsonObject {
                        put("protocol", "dns")
                        put("action", "hijack-dns")
                    })
                    if (profile.common.ipv6Mode == Ipv6Mode.BLOCK_LEAK) {
                        add(buildJsonObject {
                            put("ip_cidr", buildJsonArray { add("::/0") })
                            put("action", "reject")
                        })
                    }
                    if (!profile.protocol.supportsUdp) {
                        // TCP-only tunnels (HTTP Proxy, SSH): block non-DNS UDP (STUN/WebRTC/QUIC)
                        // rather than letting packets leak or stall outside the tunnel
                        add(buildJsonObject {
                            put("network", buildJsonArray { add("udp") })
                            put("action", "reject")
                        })
                    }
                    if (profile.common.bypassLan) {
                        add(buildJsonObject {
                            put("ip_is_private", true)
                            put("outbound", "direct")
                        })
                    }
                    val excludes = parseCidrs(profile.common.excludeRoutes)
                    if (excludes.isNotEmpty()) {
                        add(buildJsonObject {
                            put("ip_cidr", buildJsonArray { excludes.forEach { add(it) } })
                            put("outbound", "direct")
                        })
                    }
                })
                put("final", "proxy")
                put("auto_detect_interface", false)
                put("default_domain_resolver", "local-dns")
            })
            if (clashApiPort > 0) {
                put("experimental", buildJsonObject {
                    put("clash_api", buildJsonObject {
                        put("external_controller", "127.0.0.1:$clashApiPort")
                        if (clashSecret.isNotBlank()) {
                            put("secret", clashSecret)
                        }
                    })
                })
            }
        }
        return root.toString()
    }

    fun buildOutbound(profile: VpnProfile, tag: String = "proxy"): JsonObject = when (val c = profile.config) {
        is VlessConfig -> buildJsonObject {
            put("type", "vless")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("uuid", c.uuid.trim())
            if (c.flow.isNotBlank()) put("flow", c.flow.trim())
            if (c.security != SecurityType.NONE) {
                put("tls", buildTlsObject(
                    enabled = true,
                    sni = c.sni.ifBlank { profile.server },
                    alpn = c.alpn,
                    fingerprint = c.fingerprint,
                    allowInsecure = c.allowInsecure,
                    realityPubKey = if (c.security == SecurityType.REALITY) c.realityPublicKey else "",
                    realityShortId = if (c.security == SecurityType.REALITY) c.realityShortId else ""
                ))
            }
            buildTransportObject(c.transport, c.host, c.path, c.serviceName)?.let { put("transport", it) }
        }

        is VmessConfig -> buildJsonObject {
            put("type", "vmess")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("uuid", c.uuid.trim())
            put("security", c.cipher.ifBlank { "auto" })
            put("alter_id", c.alterId)
            if (c.security != SecurityType.NONE) {
                put("tls", buildTlsObject(
                    enabled = true,
                    sni = c.sni.ifBlank { profile.server },
                    alpn = c.alpn,
                    fingerprint = c.fingerprint,
                    allowInsecure = c.allowInsecure
                ))
            }
            buildTransportObject(c.transport, c.host, c.path, c.serviceName)?.let { put("transport", it) }
        }

        is TrojanConfig -> buildJsonObject {
            put("type", "trojan")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("password", c.password)
            if (c.security != SecurityType.NONE) {
                put("tls", buildTlsObject(
                    enabled = true,
                    sni = c.sni.ifBlank { profile.server },
                    alpn = c.alpn,
                    fingerprint = c.fingerprint,
                    allowInsecure = c.allowInsecure,
                    realityPubKey = if (c.security == SecurityType.REALITY) c.realityPublicKey else "",
                    realityShortId = if (c.security == SecurityType.REALITY) c.realityShortId else ""
                ))
            }
            buildTransportObject(c.transport, c.host, c.path, c.serviceName)?.let { put("transport", it) }
        }

        is ShadowsocksConfig -> buildJsonObject {
            put("type", "shadowsocks")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("method", c.method.trim())
            put("password", c.password)
            if (c.plugin.isNotBlank()) put("plugin", c.plugin.trim())
            if (c.pluginOpts.isNotBlank()) put("plugin_opts", c.pluginOpts.trim())
            if (c.udpOverTcp) put("udp_over_tcp", true)
        }

        is Hysteria2Config -> buildJsonObject {
            put("type", "hysteria2")
            put("tag", tag)
            put("server", profile.server.trim())
            if (c.portHopping.isNotBlank()) {
                put("server_ports", buildJsonArray {
                    c.portHopping.split(",").map { it.trim() }.filter { it.isNotEmpty() }.forEach {
                        add(it.replace("-", ":"))
                    }
                })
            } else {
                put("server_port", profile.port)
            }
            put("password", c.password)
            if (c.upMbps > 0) put("up_mbps", c.upMbps)
            if (c.downMbps > 0) put("down_mbps", c.downMbps)
            if (c.obfsType == "salamander" && c.obfsPassword.isNotBlank()) {
                put("obfs", buildJsonObject {
                    put("type", "salamander")
                    put("password", c.obfsPassword)
                })
            }
            put("tls", buildJsonObject {
                put("enabled", true)
                put("server_name", c.sni.ifBlank { profile.server })
                put("insecure", c.allowInsecure)
                if (c.alpn.isNotBlank()) {
                    put("alpn", buildAlpn(c.alpn))
                }
                if (c.caCertPem.isNotBlank()) {
                    put("certificate", c.caCertPem.trim())
                }
            })
        }

        is TuicConfig -> buildJsonObject {
            put("type", "tuic")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("uuid", c.uuid.trim())
            put("password", c.password)
            put("congestion_control", c.congestionControl.ifBlank { "bbr" })
            put("udp_relay_mode", c.udpRelayMode.ifBlank { "native" })
            put("zero_rtt_handshake", c.zeroRttHandshake)
            put("heartbeat", "${c.heartbeatSeconds.coerceAtLeast(3)}s")
            put("tls", buildJsonObject {
                put("enabled", true)
                put("server_name", c.sni.ifBlank { profile.server })
                put("insecure", c.allowInsecure)
                put("alpn", buildAlpn(c.alpn.ifBlank { "h3" }))
                if (c.caCertPem.isNotBlank()) {
                    put("certificate", c.caCertPem.trim())
                }
            })
        }

        is Socks5Config -> buildJsonObject {
            put("type", "socks")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("version", "5")
            if (c.username.isNotBlank()) put("username", c.username)
            if (c.password.isNotBlank()) put("password", c.password)
        }

        is HttpProxyConfig -> buildJsonObject {
            put("type", "http")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            if (c.username.isNotBlank()) put("username", c.username)
            if (c.password.isNotBlank()) put("password", c.password)
            if (c.customPath.isNotBlank()) put("path", c.customPath)
            if (c.useTls) {
                put("tls", buildJsonObject {
                    put("enabled", true)
                    put("server_name", c.sni.ifBlank { profile.server })
                    put("insecure", c.allowInsecure)
                })
            }
        }

        is SshConfig -> buildJsonObject {
            put("type", "ssh")
            put("tag", tag)
            put("server", profile.server.trim())
            put("server_port", profile.port)
            put("user", c.username)
            if (c.authMethod == SshAuthMethod.PRIVATE_KEY && c.privateKeyPem.isNotBlank()) {
                put("private_key", c.privateKeyPem)
                if (c.keyPassphrase.isNotBlank()) put("private_key_passphrase", c.keyPassphrase)
            } else {
                put("password", c.password)
            }
            if (c.expectedHostKeyFingerprint.isNotBlank()) {
                put("host_key", buildJsonArray { add(c.expectedHostKeyFingerprint.trim()) })
            }
        }

        else -> throw IllegalArgumentException("Protocol ${profile.protocol} is not handled by sing-box")
    }

    private fun buildTlsObject(
        enabled: Boolean,
        sni: String,
        alpn: String,
        fingerprint: TlsFingerprint,
        allowInsecure: Boolean,
        realityPubKey: String = "",
        realityShortId: String = ""
    ): JsonObject = buildJsonObject {
        put("enabled", enabled)
        if (sni.isNotBlank()) put("server_name", sni.trim())
        put("insecure", allowInsecure)
        if (alpn.isNotBlank()) put("alpn", buildAlpn(alpn))
        if (fingerprint != TlsFingerprint.NONE && fingerprint.id.isNotBlank()) {
            put("utls", buildJsonObject {
                put("enabled", true)
                put("fingerprint", fingerprint.id)
            })
        }
        if (realityPubKey.isNotBlank()) {
            put("reality", buildJsonObject {
                put("enabled", true)
                put("public_key", realityPubKey.trim())
                if (realityShortId.isNotBlank()) put("short_id", realityShortId.trim())
            })
        }
    }

    private fun buildTransportObject(
        transport: TransportType,
        host: String,
        path: String,
        serviceName: String
    ): JsonObject? = when (transport) {
        TransportType.TCP -> null
        TransportType.WS -> buildJsonObject {
            put("type", "ws")
            put("path", path.ifBlank { "/" })
            if (host.isNotBlank()) {
                put("headers", buildJsonObject {
                    put("Host", host.trim())
                })
            }
        }
        TransportType.GRPC -> buildJsonObject {
            put("type", "grpc")
            put("service_name", serviceName.ifBlank { path.trimStart('/') })
        }
        TransportType.HTTP_UPGRADE -> buildJsonObject {
            put("type", "httpupgrade")
            if (host.isNotBlank()) put("host", host.trim())
            put("path", path.ifBlank { "/" })
        }
        TransportType.HTTP -> buildJsonObject {
            put("type", "http")
            if (host.isNotBlank()) put("host", buildJsonArray { add(host.trim()) })
            put("path", path.ifBlank { "/" })
        }
        TransportType.QUIC -> buildJsonObject {
            put("type", "quic")
        }
        TransportType.XHTTP, TransportType.KCP -> null // routed to Xray-core!
    }

    private fun buildAlpn(raw: String): JsonArray = buildJsonArray {
        raw.split(",").map { it.trim() }.filter { it.isNotEmpty() }.forEach { add(it) }
    }

    private fun parseCidrs(raw: String): List<String> =
        raw.split(",", "\n", " ").map { it.trim() }.filter { it.isNotEmpty() }
}
