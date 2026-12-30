package org.omnitunnel.core.engine

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import org.omnitunnel.core.model.LatencyProbeType
import org.omnitunnel.core.model.LogRedactor
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.VpnProfile
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

enum class TunnelPhase {
    DISCONNECTED,
    PREPARING,
    CONNECTING,
    CONNECTED,
    RECONNECTING,
    FAILOVER_SWITCHING,
    KILL_SWITCH_HOLD,
    DISCONNECTING,
    ERROR
}

data class TunnelStats(
    val txBytes: Long = 0L,
    val rxBytes: Long = 0L,
    val txBytesPerSec: Long = 0L,
    val rxBytesPerSec: Long = 0L,
    val rxHistory: List<Long> = emptyList(),
    val txHistory: List<Long> = emptyList(),
    val connectedSinceMs: Long = 0L,
    val latencyMs: Long? = null,
    val latencyType: LatencyProbeType = LatencyProbeType.NONE,
    val exitIp: String? = null,
    val activeEngineLabel: String = "",
    val activeProtocol: ProtocolType? = null,
    val activeProfileId: String? = null,
    val activeProfileName: String = "",
    val activeServer: String = "",
    val isAlwaysOn: Boolean = false,
    val isLockdownEnabled: Boolean = false,
    val lastError: String? = null,
    val networkLabel: String = ""
)

data class LogEntry(
    val timestamp: String,
    val level: String,
    val tag: String,
    val message: String
)

/**
 * In-memory bounded ring buffer for redacted diagnostic logs.
 * Secrets are stripped by LogRedactor before insertion.
 */
object DiagnosticLogBuffer {
    private const val MAX_ENTRIES = 400
    private val fmt = SimpleDateFormat("HH:mm:ss", Locale.US)
    private val _logs = MutableStateFlow<List<LogEntry>>(emptyList())
    val logs: StateFlow<List<LogEntry>> = _logs.asStateFlow()

    fun add(level: String, tag: String, message: String) {
        val safeMsg = LogRedactor.redact(message)
        val entry = LogEntry(
            timestamp = synchronized(fmt) { fmt.format(Date()) },
            level = level,
            tag = tag,
            message = safeMsg
        )
        _logs.update { current ->
            val next = if (current.size >= MAX_ENTRIES) current.drop(1) + entry else current + entry
            next
        }
    }

    fun info(tag: String, message: String) = add("INFO", tag, message)
    fun warn(tag: String, message: String) = add("WARN", tag, message)
    fun error(tag: String, message: String) = add("ERROR", tag, message)
    fun clear() { _logs.value = emptyList() }
}

/**
 * Central state bus connecting background VpnService/engines and Jetpack Compose UI.
 */
object TunnelStateBus {
    private const val MAX_SPARKLINE = 32
    private val _phase = MutableStateFlow(TunnelPhase.DISCONNECTED)
    val phase: StateFlow<TunnelPhase> = _phase.asStateFlow()

    private val _stats = MutableStateFlow(TunnelStats())
    val stats: StateFlow<TunnelStats> = _stats.asStateFlow()

    private var prevTx = 0L
    private var prevRx = 0L
    private var prevAt = 0L

    /** Active local SOCKS5 endpoint when a userspace bridge (sing-box / Xray / SSH / SOCKS5) runs. */
    data class LocalSocksProxy(
        val host: String,
        val port: Int,
        val username: String = "",
        val password: String = ""
    )

    @Volatile
    var activeLocalSocks: LocalSocksProxy? = null
        private set

    fun updateLocalSocks(proxy: LocalSocksProxy?) {
        activeLocalSocks = proxy
    }

    /** Optional OS VPN consent Intent emitted by Ikev2OsEngine (API 30+) for MainActivity to launch. */
    private val _osConsentIntent = MutableStateFlow<android.content.Intent?>(null)
    val osConsentIntent: StateFlow<android.content.Intent?> = _osConsentIntent.asStateFlow()

    fun emitOsConsentIntent(intent: android.content.Intent?) {
        _osConsentIntent.value = intent
    }

    /** Invoked on every positive byte delta with (profileId, deltaRxBytes, deltaTxBytes) for persistent quota tracking. */
    @Volatile
    var onTrafficDelta: ((String, Long, Long) -> Unit)? = null

    fun setPhase(phase: TunnelPhase, error: String? = null) {
        _phase.value = phase
        if (error != null) {
            val safe = LogRedactor.redact(error)
            _stats.update { it.copy(lastError = safe) }
        } else if (phase == TunnelPhase.CONNECTED || phase == TunnelPhase.CONNECTING) {
            _stats.update { it.copy(lastError = null) }
        }
        if (phase == TunnelPhase.DISCONNECTED || phase == TunnelPhase.KILL_SWITCH_HOLD) {
            activeLocalSocks = null
        }
        if (phase == TunnelPhase.DISCONNECTED) {
            prevTx = 0L
            prevRx = 0L
            prevAt = 0L
            _stats.update {
                TunnelStats(
                    isAlwaysOn = it.isAlwaysOn,
                    isLockdownEnabled = it.isLockdownEnabled,
                    lastError = it.lastError,
                    networkLabel = it.networkLabel
                )
            }
        }
    }

    fun setActiveProfile(profile: VpnProfile, engineLabel: String) {
        prevTx = 0L
        prevRx = 0L
        prevAt = System.currentTimeMillis()
        _stats.update {
            it.copy(
                activeProfileId = profile.id,
                activeProfileName = profile.name,
                activeProtocol = profile.protocol,
                activeServer = "${profile.server}:${profile.port}",
                activeEngineLabel = engineLabel,
                connectedSinceMs = System.currentTimeMillis(),
                txBytes = 0L,
                rxBytes = 0L,
                txBytesPerSec = 0L,
                rxBytesPerSec = 0L,
                rxHistory = emptyList(),
                txHistory = emptyList(),
                exitIp = null,
                lastError = null
            )
        }
    }

    fun updateTraffic(txTotal: Long, rxTotal: Long) {
        val now = System.currentTimeMillis()
        val dtSec = ((now - prevAt).coerceAtLeast(250L)) / 1000.0
        val dTx = if (prevAt > 0 && txTotal >= prevTx) txTotal - prevTx else 0L
        val dRx = if (prevAt > 0 && rxTotal >= prevRx) rxTotal - prevRx else 0L
        val txRate = if (prevAt > 0) (dTx / dtSec).toLong() else 0L
        val rxRate = if (prevAt > 0) (dRx / dtSec).toLong() else 0L
        prevTx = txTotal
        prevRx = rxTotal
        prevAt = now
        val profileId = _stats.value.activeProfileId
        _stats.update {
            val nextRx = (it.rxHistory + rxRate).takeLast(MAX_SPARKLINE)
            val nextTx = (it.txHistory + txRate).takeLast(MAX_SPARKLINE)
            it.copy(
                txBytes = txTotal,
                rxBytes = rxTotal,
                txBytesPerSec = txRate,
                rxBytesPerSec = rxRate,
                rxHistory = nextRx,
                txHistory = nextTx
            )
        }
        if ((dRx > 0L || dTx > 0L) && profileId != null) {
            onTrafficDelta?.invoke(profileId, dRx, dTx)
        }
    }

    fun updateLatency(ms: Long?, type: LatencyProbeType = LatencyProbeType.TUNNEL) {
        _stats.update { it.copy(latencyMs = ms, latencyType = if (ms != null) type else LatencyProbeType.NONE) }
    }

    fun updateExitIp(ip: String?) {
        _stats.update { it.copy(exitIp = ip) }
    }

    fun updateOsVpnFlags(alwaysOn: Boolean, lockdown: Boolean) {
        _stats.update { it.copy(isAlwaysOn = alwaysOn, isLockdownEnabled = lockdown) }
    }

    fun updateNetworkLabel(label: String) {
        _stats.update { it.copy(networkLabel = label) }
    }
}

/**
 * Contract implemented by every protocol engine module (:engine-proxy, :engine-wireguard, etc.).
 */
interface VpnEngine {
    val engineId: String
    val engineVersion: String
    val supportedProtocols: Set<ProtocolType>

    suspend fun start(context: Context, profile: VpnProfile): Result<Unit>
    suspend fun stop(context: Context): Result<Unit>
    fun isRunning(): Boolean
}
