package org.omnitunnel.engine.proxy

import android.content.Context
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.Socks5Config
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.model.XrayConfigBuilder

/**
 * Unified VpnEngine facade for sing-box 1.14.11, Xray-core v26.12.22, and direct hev-socks5-tunnel v2.21.0.
 */
class UnifiedProxyEngine : VpnEngine {
    override val engineId: String = "unified-proxy"
    override val engineVersion: String = "sing-box 1.14.11 / Xray 26.12.22 / hev-tun 2.21.0"
    override val supportedProtocols: Set<ProtocolType> = setOf(
        ProtocolType.VLESS,
        ProtocolType.VMESS,
        ProtocolType.TROJAN,
        ProtocolType.SHADOWSOCKS,
        ProtocolType.HYSTERIA2,
        ProtocolType.TUIC,
        ProtocolType.SOCKS5,
        ProtocolType.HTTP_PROXY
    )

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = runCatching {
        val session = when {
            profile.protocol == ProtocolType.SOCKS5 -> {
                val sc = profile.config as Socks5Config
                PendingTunnelSession.Session(
                    profile = profile,
                    mode = PendingTunnelSession.Mode.EXTERNAL_SOCKS,
                    engineLabel = "hev-socks5-tunnel 2.21.0",
                    socksHost = profile.server.trim(),
                    socksPort = profile.port,
                    socksUser = sc.username,
                    socksPass = sc.password,
                    enableUdp = sc.enableUdp
                )
            }
            XrayConfigBuilder.shouldUseXray(profile) -> {
                val hasXray = java.io.File(context.applicationInfo.nativeLibraryDir, "libxray.so").exists()
                val xrayOnlyTransport = when (val c = profile.config) {
                    is org.omnitunnel.core.model.VlessConfig -> c.transport == org.omnitunnel.core.model.TransportType.XHTTP || c.transport == org.omnitunnel.core.model.TransportType.KCP
                    is org.omnitunnel.core.model.VmessConfig -> c.transport == org.omnitunnel.core.model.TransportType.XHTTP || c.transport == org.omnitunnel.core.model.TransportType.KCP
                    else -> false
                }
                if (hasXray) {
                    PendingTunnelSession.Session(
                        profile = profile,
                        mode = PendingTunnelSession.Mode.XRAY,
                        engineLabel = "Xray-core v26.12.22 + hev-tun"
                    )
                } else if (xrayOnlyTransport) {
                    error("Xray-core (required for XHTTP / mKCP) is only bundled for 64-bit Android devices (arm64-v8a / x86_64).")
                } else {
                    PendingTunnelSession.Session(
                        profile = profile,
                        mode = PendingTunnelSession.Mode.SING_BOX,
                        engineLabel = "sing-box 1.14.11 + hev-tun (32-bit fallback)"
                    )
                }
            }
            else -> {
                PendingTunnelSession.Session(
                    profile = profile,
                    mode = PendingTunnelSession.Mode.SING_BOX,
                    engineLabel = "sing-box 1.14.11 + hev-tun"
                )
            }
        }
        PendingTunnelSession.set(session)
        OmniTunnelVpnService.startService(context)
    }

    override suspend fun stop(context: Context): Result<Unit> = runCatching {
        OmniTunnelVpnService.stopService(context)
    }

    override fun isRunning(): Boolean = OmniTunnelVpnService.isServiceRunning
}
