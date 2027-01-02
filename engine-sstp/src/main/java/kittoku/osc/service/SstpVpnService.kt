package kittoku.osc.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import androidx.core.app.NotificationCompat
import androidx.preference.PreferenceManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kittoku.osc.SharedBridge
import kittoku.osc.control.Controller
import kittoku.osc.control.LogWriter
import kittoku.osc.preference.AUTH_PROTOCOL_MSCHAPv2
import kittoku.osc.preference.AUTH_PROTOCOl_PAP
import kittoku.osc.preference.OscPrefKey
import kittoku.osc.preference.accessor.setBooleanPrefValue
import kittoku.osc.preference.accessor.setIntPrefValue
import kittoku.osc.preference.accessor.setSetPrefValue
import kittoku.osc.preference.accessor.setStringPrefValue
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.model.LogRedactor
import org.omnitunnel.core.model.SstpConfig
import org.omnitunnel.core.model.VpnProfile
import java.io.ByteArrayOutputStream

internal const val NOTIFICATION_CERTIFICATE_CHANNEL = "omnitunnel_sstp_cert"
internal const val NOTIFICATION_CERTIFICATE_ID = 41004
private const val NOTIFICATION_CHANNEL_ID = "omnitunnel_sstp"
private const val NOTIFICATION_ID = 41003

/**
 * MS-SSTP VpnService bridging MIT-licensed Open-SSTP-Client protocol core to OmniTunnel TunnelStateBus.
 * Clears temporary credentials from SharedPreferences immediately on stop/disconnect.
 */
internal class SstpVpnService : VpnService() {
    internal lateinit var scope: CoroutineScope
    internal var logWriter: LogWriter? = null
    internal var controller: Controller? = null
    private var lastProfile: VpnProfile? = null

    override fun onCreate() {
        super.onCreate()
        scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val nm = getSystemService(NotificationManager::class.java)
            nm.createNotificationChannel(
                NotificationChannel(NOTIFICATION_CHANNEL_ID, "Iran VPN SSTP", NotificationManager.IMPORTANCE_LOW)
            )
            nm.createNotificationChannel(
                NotificationChannel(NOTIFICATION_CERTIFICATE_CHANNEL, "Iran VPN SSTP Cert", NotificationManager.IMPORTANCE_LOW)
            )
        }
        logWriter = LogWriter(object : ByteArrayOutputStream() {
            override fun write(b: ByteArray, off: Int, len: Int) {
                val msg = String(b, off, len, Charsets.UTF_8).trim()
                if (msg.isNotEmpty()) DiagnosticLogBuffer.info("SSTP", LogRedactor.redact(msg))
            }
        })
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_DISCONNECT) {
            close()
            return START_NOT_STICKY
        }

        val profile = PendingSstpProfile.consume() ?: run {
            stopSelf()
            return START_NOT_STICKY
        }
        lastProfile = profile
        startFg("Connecting (SSTP) · ${profile.name}")
        TunnelStateBus.setActiveProfile(profile, "Open-SSTP-Client (MIT)")
        TunnelStateBus.setPhase(TunnelPhase.CONNECTING)

        applyPreferences(profile)
        isServiceRunning = true
        controller = Controller(SharedBridge(this)).also {
            it.launchJobMain()
        }
        return START_STICKY
    }

    override fun onRevoke() {
        close()
    }

    override fun onDestroy() {
        clearSensitivePrefs()
        isServiceRunning = false
        scope.cancel()
        super.onDestroy()
    }

    internal fun launchJobReconnect() {
        val profile = lastProfile ?: return close()
        TunnelStateBus.setPhase(TunnelPhase.RECONNECTING)
        controller?.disconnect()
        scope.launch {
            controller = Controller(SharedBridge(this@SstpVpnService)).also {
                it.launchJobMain()
            }
        }
    }

    internal fun close() {
        isServiceRunning = false
        runCatching { controller?.disconnect() }
        controller = null
        clearSensitivePrefs()
        if (TunnelStateBus.phase.value != TunnelPhase.ERROR) {
            TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
        }
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    internal fun notifyError(message: String) {
        val safe = LogRedactor.redact(message)
        DiagnosticLogBuffer.error("SSTP", safe)
        TunnelStateBus.setPhase(TunnelPhase.ERROR, safe)
    }

    internal fun tryNotify(notification: Notification, id: Int) {
        runCatching {
            getSystemService(NotificationManager::class.java).notify(id, notification)
        }
    }

    internal fun setRootState(enabled: Boolean) {
        if (enabled && isServiceRunning) {
            TunnelStateBus.setPhase(TunnelPhase.CONNECTED)
        }
    }

    private fun applyPreferences(profile: VpnProfile) {
        val cfg = profile.config as SstpConfig
        val prefs = PreferenceManager.getDefaultSharedPreferences(this)
        setStringPrefValue(profile.server.trim(), OscPrefKey.HOME_HOSTNAME, prefs)
        setStringPrefValue(cfg.username, OscPrefKey.HOME_USERNAME, prefs)
        setStringPrefValue(cfg.password, OscPrefKey.HOME_PASSWORD, prefs)
        setIntPrefValue(profile.port, OscPrefKey.SSL_PORT, prefs)
        setBooleanPrefValue(!cfg.allowInsecure, OscPrefKey.SSL_DO_VERIFY, prefs)
        setBooleanPrefValue(cfg.sni.isNotBlank(), OscPrefKey.SSL_DO_USE_CUSTOM_SNI, prefs)
        setStringPrefValue(cfg.sni, OscPrefKey.SSL_CUSTOM_SNI, prefs)
        setBooleanPrefValue(false, OscPrefKey.SSL_DO_SPECIFY_CERT, prefs)
        setBooleanPrefValue(cfg.proxyServer.isNotBlank(), OscPrefKey.PROXY_DO_USE_PROXY, prefs)
        setStringPrefValue(cfg.proxyServer, OscPrefKey.PROXY_HOSTNAME, prefs)
        setIntPrefValue(if (cfg.proxyPort > 0) cfg.proxyPort else 8080, OscPrefKey.PROXY_PORT, prefs)
        setIntPrefValue(profile.common.mtu.coerceIn(1280, 1460), OscPrefKey.PPP_MTU, prefs)
        setIntPrefValue(profile.common.mtu.coerceIn(1280, 1460), OscPrefKey.PPP_MRU, prefs)
        val auths = mutableSetOf<String>()
        if (cfg.useMsChapV2) auths += AUTH_PROTOCOL_MSCHAPv2
        if (cfg.usePap) auths += AUTH_PROTOCOl_PAP
        if (auths.isEmpty()) auths += AUTH_PROTOCOL_MSCHAPv2
        setSetPrefValue(auths, OscPrefKey.PPP_AUTH_PROTOCOLS, prefs)
        setBooleanPrefValue(true, OscPrefKey.PPP_IPv4_ENABLED, prefs)
        setBooleanPrefValue(cfg.enableIpv6 || profile.common.ipv6Mode == org.omnitunnel.core.model.Ipv6Mode.ENABLED, OscPrefKey.PPP_IPv6_ENABLED, prefs)
        setBooleanPrefValue(true, OscPrefKey.ROUTE_DO_ADD_DEFAULT_ROUTE, prefs)
        setBooleanPrefValue(!profile.common.bypassLan, OscPrefKey.ROUTE_DO_ROUTE_PRIVATE_ADDRESSES, prefs)
        val dnsList = org.omnitunnel.core.model.DnsPolicy.parseIpv4Resolvers(profile.common.dnsServers)
        if (dnsList.isNotEmpty()) {
            setBooleanPrefValue(true, OscPrefKey.DNS_DO_USE_CUSTOM_SERVER, prefs)
            setStringPrefValue(dnsList.first(), OscPrefKey.DNS_CUSTOM_ADDRESS, prefs)
        } else {
            setBooleanPrefValue(false, OscPrefKey.DNS_DO_USE_CUSTOM_SERVER, prefs)
            setStringPrefValue("", OscPrefKey.DNS_CUSTOM_ADDRESS, prefs)
        }
        setBooleanPrefValue(profile.common.autoReconnect, OscPrefKey.RECONNECTION_ENABLED, prefs)
        setIntPrefValue(if (profile.common.autoReconnect) 3 else 0, OscPrefKey.RECONNECTION_COUNT, prefs)
        setBooleanPrefValue(false, OscPrefKey.LOG_DO_SAVE_LOG, prefs)
        setBooleanPrefValue(false, OscPrefKey.ROUTE_DO_ENABLE_APP_BASED_RULE, prefs)
    }

    private fun clearSensitivePrefs() {
        runCatching {
            val prefs = PreferenceManager.getDefaultSharedPreferences(this)
            prefs.edit()
                .remove(OscPrefKey.HOME_PASSWORD.name)
                .remove(OscPrefKey.HOME_USERNAME.name)
                .remove(OscPrefKey.PROXY_PASSWORD.name)
                .remove(OscPrefKey.PROXY_USERNAME.name)
                .apply()
        }
    }

    private fun startFg(text: String) {
        val stopPending = PendingIntent.getService(
            this, 3, Intent(this, SstpVpnService::class.java).apply { action = ACTION_DISCONNECT },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val notif = NotificationCompat.Builder(this, NOTIFICATION_CHANNEL_ID)
            .setSmallIcon(android.R.drawable.ic_lock_lock)
            .setContentTitle("Iran VPN SSTP")
            .setContentText(text)
            .setOngoing(true)
            .addAction(android.R.drawable.ic_menu_close_clear_cancel, "Disconnect", stopPending)
            .build()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(NOTIFICATION_ID, notif, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIFICATION_ID, notif)
        }
    }

    companion object {
        const val ACTION_CONNECT = "org.omnitunnel.sstp.CONNECT"
        const val ACTION_DISCONNECT = "org.omnitunnel.sstp.DISCONNECT"

        @Volatile
        var isServiceRunning: Boolean = false
            private set
    }
}

object PendingSstpProfile {
    @Volatile
    private var profile: VpnProfile? = null
    fun set(p: VpnProfile) { profile = p }
    fun consume(): VpnProfile? = profile.also { profile = null }
}
