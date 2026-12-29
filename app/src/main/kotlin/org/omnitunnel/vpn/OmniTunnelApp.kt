package org.omnitunnel.vpn

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import androidx.core.app.NotificationCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.security.EncryptedVaultStore
import org.omnitunnel.engine.ikev2.Ikev2OsEngine
import org.omnitunnel.engine.openconnect.OpenConnectEngine
import org.omnitunnel.engine.openvpn.OpenVpnEngine
import org.omnitunnel.engine.proxy.OmniTunnelVpnService
import org.omnitunnel.engine.proxy.UnifiedProxyEngine
import org.omnitunnel.engine.ssh.SshTunnelEngine
import org.omnitunnel.engine.sstp.SstpEngine
import org.omnitunnel.engine.wireguard.WireGuardEngine

class OmniTunnelApp : Application() {

    lateinit var engines: List<VpnEngine>
        private set

    lateinit var vault: EncryptedVaultStore
        private set

    val appScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    private val _profilesFlow = MutableStateFlow<List<VpnProfile>>(emptyList())
    val profilesFlow: StateFlow<List<VpnProfile>> = _profilesFlow.asStateFlow()

    private val _quotaAlerts = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val quotaAlerts = _quotaAlerts.asSharedFlow()

    @Volatile
    private var lastQuotaFlushMs: Long = 0L

    override fun onCreate() {
        super.onCreate()
        vault = EncryptedVaultStore(this)
        engines = listOf(
            UnifiedProxyEngine(),
            WireGuardEngine(),
            OpenVpnEngine(),
            OpenConnectEngine(),
            Ikev2OsEngine(),
            SstpEngine(),
            SshTunnelEngine()
        )
        createQuotaChannel()
        registerTrafficQuotaTracker()
        appScope.launch {
            TunnelStateBus.phase.collect {
                org.omnitunnel.vpn.widget.IranVpnWidgetProvider.updateAllWidgets(this@OmniTunnelApp)
            }
        }
        DiagnosticLogBuffer.info("App", "Iran VPN initialized with ${engines.size} protocol engines")
    }

    fun updateProfilesCache(list: List<VpnProfile>) {
        _profilesFlow.value = list
    }

    fun engineFor(protocol: ProtocolType): VpnEngine? =
        engines.firstOrNull { protocol in it.supportedProtocols }

    private fun registerTrafficQuotaTracker() {
        TunnelStateBus.onTrafficDelta = { profileId, dRx, dTx ->
            val current = _profilesFlow.value
            val idx = current.indexOfFirst { it.id == profileId }
            if (idx >= 0) {
                val p = current[idx]
                val nextRx = p.quota.usedRxBytes + dRx
                val nextTx = p.quota.usedTxBytes + dTx
                var nextQ = p.quota.copy(usedRxBytes = nextRx, usedTxBytes = nextTx)
                var forcePersist = false
                var hitLimitNow = false
                var warnNow = false

                if (nextQ.enabled && nextQ.limitBytes > 0L) {
                    if (!nextQ.warnedThisCycle && nextQ.isNearLimit) {
                        nextQ = nextQ.copy(warnedThisCycle = true)
                        warnNow = true
                        forcePersist = true
                    }
                    if (!nextQ.limitReached && nextQ.usedTotalBytes >= nextQ.limitBytes) {
                        nextQ = nextQ.copy(limitReached = true)
                        hitLimitNow = true
                        forcePersist = true
                    }
                }

                val updated = current.toMutableList().apply { set(idx, p.copy(quota = nextQ)) }
                _profilesFlow.value = updated

                val now = System.currentTimeMillis()
                if (forcePersist || (now - lastQuotaFlushMs) >= 4000L) {
                    lastQuotaFlushMs = now
                    appScope.launch { vault.saveProfiles(updated) }
                }

                if (warnNow) {
                    val pct = (nextQ.usageFraction * 100f).toInt()
                    val msg = "Data warning (${p.name}): $pct% of ${nextQ.limitValue} ${nextQ.unit.label} used"
                    DiagnosticLogBuffer.warn("Quota", msg)
                    _quotaAlerts.tryEmit(msg)
                    notifyQuota("Iran VPN · Data Warning", msg)
                }

                if (hitLimitNow) {
                    val msg = "Data limit reached (${p.name}): ${nextQ.limitValue} ${nextQ.unit.label}. Stopped automatically."
                    DiagnosticLogBuffer.error("Quota", msg)
                    _quotaAlerts.tryEmit(msg)
                    notifyQuota("Iran VPN · Data Limit Reached", msg)
                    appScope.launch {
                        if (p.protocol.engineKind == org.omnitunnel.core.model.EngineKind.SING_BOX ||
                            p.protocol.engineKind == org.omnitunnel.core.model.EngineKind.XRAY ||
                            p.protocol.engineKind == org.omnitunnel.core.model.EngineKind.HEV_SOCKS5 ||
                            p.protocol.engineKind == org.omnitunnel.core.model.EngineKind.SSH_JSCH
                        ) {
                            OmniTunnelVpnService.stopForQuotaHold(this@OmniTunnelApp)
                        } else {
                            engines.forEach { e -> if (e.isRunning()) e.stop(this@OmniTunnelApp) }
                            TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED, msg)
                        }
                    }
                }
            }
        }
    }

    private fun createQuotaChannel() {
        if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.O) {
            val nm = getSystemService(NotificationManager::class.java)
            nm.createNotificationChannel(
                NotificationChannel(QUOTA_CHANNEL_ID, "Iran VPN Quota Alerts", NotificationManager.IMPORTANCE_DEFAULT)
            )
        }
    }

    private fun notifyQuota(title: String, text: String) {
        runCatching {
            val notif = NotificationCompat.Builder(this, QUOTA_CHANNEL_ID)
                .setSmallIcon(android.R.drawable.ic_dialog_alert)
                .setContentTitle(title)
                .setContentText(text)
                .setAutoCancel(true)
                .build()
            getSystemService(NotificationManager::class.java).notify(QUOTA_NOTIF_ID, notif)
        }
    }

    fun vaultExists(): Boolean = vault.exists()

    fun isWeakDevice(): Boolean = runCatching {
        val am = getSystemService(android.app.ActivityManager::class.java)
        val memInfo = android.app.ActivityManager.MemoryInfo()
        am.getMemoryInfo(memInfo)
        am.isLowRamDevice || memInfo.totalMem in 1L..(3_200_000_000L)
    }.getOrDefault(false)

    companion object {
        private const val QUOTA_CHANNEL_ID = "iranvpn_quota_alerts"
        private const val QUOTA_NOTIF_ID = 41009

        /** Tracks cold-process launch so MemorialSplashScreen runs once until the app process is killed. */
        @Volatile
        var splashShownThisProcess: Boolean = false
    }
}
