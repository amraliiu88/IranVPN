package org.omnitunnel.engine.wireguard

import android.content.Context
import com.wireguard.android.backend.GoBackend
import com.wireguard.android.backend.Tunnel
import com.wireguard.config.Config
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.model.WireGuardConfigBuilder
import java.io.ByteArrayInputStream

/**
 * Official WireGuard Android GoBackend engine (com.wireguard.android:tunnel:1.0.20260102).
 * Supports IPv4/IPv6, MTU, DNS, PresharedKey, PersistentKeepalive, Split Tunneling, and live Rx/Tx stats.
 */
class WireGuardEngine : VpnEngine {
    override val engineId: String = "wireguard-go"
    override val engineVersion: String = "1.0.20260102"
    override val supportedProtocols: Set<ProtocolType> = setOf(ProtocolType.WIREGUARD)

    private var backend: GoBackend? = null
    private var activeTunnel: Tunnel? = null
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var statsJob: Job? = null

    @Volatile
    private var running: Boolean = false

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val appCtx = context.applicationContext
            val wgBackend = backend ?: GoBackend(appCtx).also { backend = it }
            TunnelStateBus.setActiveProfile(profile, "WireGuard Go $engineVersion")
            TunnelStateBus.setPhase(TunnelPhase.CONNECTING)

            val confText = buildConfigWithSplitTunnel(profile)
            val parsed = Config.parse(ByteArrayInputStream(confText.toByteArray(Charsets.UTF_8)))
            val tunnel = object : Tunnel {
                override fun getName(): String = "omnitunnel_wg"
                override fun onStateChange(newState: Tunnel.State) {
                    val isUp = newState == Tunnel.State.UP
                    running = isUp
                    if (isUp) {
                        TunnelStateBus.setPhase(TunnelPhase.CONNECTED)
                        DiagnosticLogBuffer.info(TAG, "WireGuard tunnel UP (${profile.server}:${profile.port})")
                    } else if (TunnelStateBus.phase.value == TunnelPhase.CONNECTED) {
                        TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
                    }
                }
            }
            activeTunnel = tunnel
            wgBackend.setState(tunnel, Tunnel.State.UP, parsed)
            running = true
            startStatsLoop(wgBackend, tunnel)
        }.onFailure { ex ->
            running = false
            val safe = org.omnitunnel.core.model.LogRedactor.redact(ex.message ?: ex.javaClass.simpleName)
            DiagnosticLogBuffer.error(TAG, "WireGuard start failed: $safe")
            TunnelStateBus.setPhase(TunnelPhase.ERROR, safe)
        }
    }

    override suspend fun stop(context: Context): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            statsJob?.cancel()
            statsJob = null
            val b = backend
            val t = activeTunnel
            if (b != null && t != null) {
                runCatching { b.setState(t, Tunnel.State.DOWN, null) }
            }
            activeTunnel = null
            running = false
            TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
        }
    }

    override fun isRunning(): Boolean = running

    private fun startStatsLoop(wgBackend: GoBackend, tunnel: Tunnel) {
        statsJob?.cancel()
        statsJob = scope.launch {
            while (isActive && running) {
                runCatching {
                    val st = wgBackend.getStatistics(tunnel)
                    TunnelStateBus.updateTraffic(txTotal = st.totalTx(), rxTotal = st.totalRx())
                }
                delay(1000L)
            }
        }
    }

    private fun buildConfigWithSplitTunnel(profile: VpnProfile): String {
        val base = WireGuardConfigBuilder.build(profile)
        val extra = when (profile.common.splitTunnelMode) {
            SplitTunnelMode.BYPASS_SELECTED -> {
                if (profile.common.splitTunnelApps.isNotEmpty()) {
                    "ExcludedApplications = ${profile.common.splitTunnelApps.joinToString(", ")}\n"
                } else ""
            }
            SplitTunnelMode.ALLOW_ONLY_SELECTED -> {
                if (profile.common.splitTunnelApps.isNotEmpty()) {
                    "IncludedApplications = ${profile.common.splitTunnelApps.joinToString(", ")}\n"
                } else ""
            }
            SplitTunnelMode.DISABLED -> ""
        }
        if (extra.isEmpty()) return base
        // Insert under [Interface] section
        return base.replace("[Interface]\n", "[Interface]\n$extra")
    }

    companion object {
        private const val TAG = "WireGuardEngine"
    }
}
