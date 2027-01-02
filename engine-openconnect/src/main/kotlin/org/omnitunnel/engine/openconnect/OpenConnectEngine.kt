package org.omnitunnel.engine.openconnect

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
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import org.infradead.libopenconnect.LibOpenConnect
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.LogRedactor
import org.omnitunnel.core.model.OpenConnectConfig
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.VpnProfile
import java.io.File
import java.net.InetAddress

/**
 * Cisco AnyConnect / ocserv / GlobalProtect / Pulse / Fortinet / F5 / Array VPN service
 * backed by official OpenConnect 9.12 JNI (`libopenconnect.so`, LGPL-2.1, 16KB aligned).
 */
class OpenConnectVpnService : VpnService() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var oc: LibOpenConnect? = null
    private var tunFd: ParcelFileDescriptor? = null
    private var certFiles = mutableListOf<File>()

    override fun onCreate() {
        super.onCreate()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val nm = getSystemService(NotificationManager::class.java)
            nm.createNotificationChannel(
                NotificationChannel(CHANNEL_ID, "Iran VPN OpenConnect", NotificationManager.IMPORTANCE_LOW)
            )
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopOpenConnect()
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }

        startFg("Connecting (OpenConnect)...")
        val profile = PendingOpenConnectProfile.consume() ?: run {
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }

        scope.launch { runOpenConnect(profile) }
        return START_STICKY
    }

    override fun onRevoke() {
        stopOpenConnect()
        TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED, "VPN permission revoked")
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        stopOpenConnect()
        scope.cancel()
        super.onDestroy()
    }

    private fun runOpenConnect(profile: VpnProfile) {
        val cfg = profile.config as OpenConnectConfig
        TunnelStateBus.setActiveProfile(profile, "OpenConnect 9.12 (JNI)")
        if (!isNativeLoaded) {
            val msg = "OpenConnect native library (libopenconnect.so) is only bundled for 64-bit devices (arm64-v8a / x86_64)."
            DiagnosticLogBuffer.error("OpenConnect", msg)
            TunnelStateBus.setPhase(TunnelPhase.ERROR, msg)
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return
        }
        TunnelStateBus.setPhase(TunnelPhase.CONNECTING)

        try {
            val client = object : LibOpenConnect() {
                private var authSubmitted = false

                override fun onProcessAuthForm(authForm: AuthForm): Int {
                    if (authSubmitted) return OC_FORM_RESULT_ERR
                    authForm.authgroupOpt?.let { grpOpt ->
                        if (cfg.group.isNotBlank()) {
                            grpOpt.value = cfg.group
                        } else if (grpOpt.choices.isNotEmpty() && grpOpt.value.isNullOrBlank()) {
                            grpOpt.value = grpOpt.choices[0].name
                        }
                    }
                    for (opt in authForm.opts) {
                        when (opt.type) {
                            OC_FORM_OPT_TEXT -> if (cfg.username.isNotBlank()) opt.value = cfg.username
                            OC_FORM_OPT_PASSWORD -> if (cfg.password.isNotBlank()) opt.value = cfg.password
                        }
                    }
                    authSubmitted = true
                    return OC_FORM_RESULT_OK
                }

                override fun onProgress(level: Int, msg: String?) {
                    if (!msg.isNullOrBlank()) {
                        DiagnosticLogBuffer.info("OpenConnect", LogRedactor.redact(msg.trim()))
                    }
                }

                override fun onValidatePeerCert(msg: String?): Int {
                    if (cfg.serverCertPinSha256.isNotBlank()) {
                        val match = checkPeerCertHash(cfg.serverCertPinSha256.trim())
                        if (match == 0) return 0
                        DiagnosticLogBuffer.error("OpenConnect", "Server certificate SHA-256 pin mismatch")
                        return -1
                    }
                    if (cfg.allowInsecure) {
                        DiagnosticLogBuffer.warn("OpenConnect", "Allowing untrusted server cert (user opt-in)")
                        return 0
                    }
                    DiagnosticLogBuffer.error("OpenConnect", "Server certificate rejected by strict TLS policy: ${msg.orEmpty()}")
                    return -1
                }

                override fun onProtectSocket(fd: Int) {
                    protect(fd)
                }

                override fun onStatsUpdate(stats: VPNStats?) {
                    if (stats != null) {
                        TunnelStateBus.updateTraffic(txTotal = stats.txBytes, rxTotal = stats.rxBytes)
                    }
                }

                override fun onSetupTun() {
                    val info = getIPInfo() ?: error("Server did not return IPInfo")
                    val builder = Builder()
                        .setSession("Iran VPN OC - ${profile.name}")
                        .setMtu(if (info.MTU >= 1280) info.MTU else profile.common.mtu.coerceIn(1280, 1460))

                    if (!info.addr.isNullOrBlank()) {
                        val prefix = netmaskToPrefix(info.netmask ?: "255.255.255.255")
                        builder.addAddress(info.addr, prefix)
                    }
                    if (!info.addr6.isNullOrBlank()) {
                        builder.addAddress(info.addr6, 128)
                    } else if (profile.common.ipv6Mode == org.omnitunnel.core.model.Ipv6Mode.BLOCK_LEAK) {
                        builder.addAddress("fd00:88::2", 126)
                    }

                    if (!profile.common.bypassLan || info.splitIncludes.isEmpty()) {
                        builder.addRoute("0.0.0.0", 0)
                        if (!info.addr6.isNullOrBlank() || profile.common.ipv6Mode == org.omnitunnel.core.model.Ipv6Mode.BLOCK_LEAK) {
                            builder.addRoute("::", 0)
                        }
                    } else {
                        info.splitIncludes.forEach { cidr ->
                            val parts = cidr.split("/")
                            if (parts.size == 2) {
                                runCatching { builder.addRoute(parts[0], parts[1].toInt()) }
                            }
                        }
                    }

                    val customDns = org.omnitunnel.core.model.DnsPolicy.parseIpv4Resolvers(profile.common.dnsServers)
                    if (customDns.isNotEmpty()) {
                        customDns.forEach { dns -> runCatching { builder.addDnsServer(dns) } }
                        info.DNS.forEach { dns -> if (!dns.isNullOrBlank() && dns !in customDns) runCatching { builder.addDnsServer(dns) } }
                    } else {
                        val serverDns = info.DNS.filterNotNull().filter { it.isNotBlank() }
                        if (serverDns.isNotEmpty()) {
                            serverDns.forEach { dns -> runCatching { builder.addDnsServer(dns) } }
                        } else {
                            org.omnitunnel.core.model.DnsPolicy.resolveTunnelIpv4Dns(profile.common.dnsServers)
                                .forEach { dns -> runCatching { builder.addDnsServer(dns) } }
                        }
                    }

                    when (profile.common.splitTunnelMode) {
                        SplitTunnelMode.BYPASS_SELECTED -> {
                            runCatching { builder.addDisallowedApplication(packageName) }
                            profile.common.splitTunnelApps.forEach { runCatching { builder.addDisallowedApplication(it) } }
                        }
                        SplitTunnelMode.ALLOW_ONLY_SELECTED -> {
                            profile.common.splitTunnelApps.forEach { runCatching { builder.addAllowedApplication(it) } }
                        }
                        SplitTunnelMode.DISABLED -> runCatching { builder.addDisallowedApplication(packageName) }
                    }

                    val pfd = builder.establish() ?: error("VpnService.Builder.establish() returned null")
                    tunFd = pfd
                    setupTunFD(pfd.fd)
                    isServiceRunning = true
                    TunnelStateBus.setPhase(TunnelPhase.CONNECTED)
                    updateFg("Connected · OpenConnect · ${profile.name}")
                }
            }
            oc = client

            client.setProtocol(cfg.openConnectProtocol.id)
            if (cfg.disableDtls) client.disableDTLS()
            if (cfg.caCertPem.isNotBlank()) {
                val caFile = writeTempCert("oc_ca.pem", cfg.caCertPem)
                client.setCAFile(caFile.absolutePath)
            }
            if (cfg.clientCertPem.isNotBlank()) {
                val certFile = writeTempCert("oc_cert.pem", cfg.clientCertPem)
                val keyFile = if (cfg.clientKeyPem.isNotBlank()) writeTempCert("oc_key.pem", cfg.clientKeyPem) else certFile
                client.setClientCert(certFile.absolutePath, keyFile.absolutePath)
            }

            val urlPath = cfg.urlPath.trimStart('/')
            val url = "https://${profile.server.trim()}:${profile.port}${if (urlPath.isNotEmpty()) "/$urlPath" else ""}"
            val parsed = client.parseURL(url)
            if (parsed != 0) error("Invalid OpenConnect URL: $url")

            if (cfg.tokenOrCookie.isNotBlank()) {
                client.setCookie(cfg.tokenOrCookie.trim())
            } else {
                val cookieRes = client.obtainCookie()
                if (cookieRes != 0) error("OpenConnect authentication failed (code=$cookieRes)")
            }

            val cstpRes = client.makeCSTPConnection()
            if (cstpRes != 0) error("OpenConnect CSTP connection failed (code=$cstpRes)")
            if (!cfg.disableDtls) {
                runCatching { client.setupDTLS(60) }
            }
            client.mainloop(60, 10)
            val holdOnDrop = profile.common.killSwitchHold && isServiceRunning && tunFd != null
            stopOpenConnect(keepHold = holdOnDrop)
            if (holdOnDrop) {
                TunnelStateBus.setPhase(TunnelPhase.KILL_SWITCH_HOLD, "OpenConnect dropped — kill switch holding traffic")
                updateFg("Kill Switch Hold · Traffic blocked")
            } else if (TunnelStateBus.phase.value == TunnelPhase.CONNECTED) {
                TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
            }
        } catch (ex: Exception) {
            val safe = LogRedactor.redact(ex.message ?: ex.javaClass.simpleName)
            DiagnosticLogBuffer.error("OpenConnect", "Failed: $safe")
            val hold = profile.common.killSwitchHold && tunFd != null
            stopOpenConnect(keepHold = hold)
            if (hold) {
                TunnelStateBus.setPhase(TunnelPhase.KILL_SWITCH_HOLD, safe)
                updateFg("Kill Switch Hold · Traffic blocked")
            } else {
                TunnelStateBus.setPhase(TunnelPhase.ERROR, safe)
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
        }
    }

    private fun stopOpenConnect(keepHold: Boolean = false) {
        isServiceRunning = false
        runCatching { oc?.cancel() }
        runCatching { oc?.destroy() }
        oc = null
        if (!keepHold) {
            runCatching { tunFd?.close() }
            tunFd = null
        }
        certFiles.forEach { runCatching { it.delete() } }
        certFiles.clear()
    }

    private fun writeTempCert(name: String, pem: String): File {
        val dir = File(noBackupFilesDir, "oc_runtime").apply { mkdirs() }
        val f = File(dir, name)
        f.writeText(pem.trim(), Charsets.UTF_8)
        f.setReadable(false, false)
        f.setReadable(true, true)
        certFiles += f
        return f
    }

    private fun netmaskToPrefix(mask: String): Int = runCatching {
        val bytes = InetAddress.getByName(mask).address
        bytes.sumOf { Integer.bitCount(it.toInt() and 0xFF) }
    }.getOrDefault(24)

    private fun startFg(text: String) {
        val n = buildNotification(text)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(NOTIF_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIF_ID, n)
        }
    }

    private fun updateFg(text: String) {
        getSystemService(NotificationManager::class.java).notify(NOTIF_ID, buildNotification(text))
    }

    private fun buildNotification(text: String): Notification {
        val stopPending = PendingIntent.getService(
            this, 2, Intent(this, OpenConnectVpnService::class.java).apply { action = ACTION_STOP },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.ic_lock_lock)
            .setContentTitle("Iran VPN OpenConnect")
            .setContentText(text)
            .setOngoing(true)
            .addAction(android.R.drawable.ic_menu_close_clear_cancel, "Disconnect", stopPending)
            .build()
    }

    companion object {
        private const val CHANNEL_ID = "omnitunnel_oc"
        private const val NOTIF_ID = 41002
        const val ACTION_STOP = "org.omnitunnel.oc.STOP"

        @Volatile
        var isServiceRunning: Boolean = false
            private set

        @Volatile
        var isNativeLoaded: Boolean = false
            private set

        init {
            isNativeLoaded = Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && runCatching {
                System.loadLibrary("openconnect")
                true
            }.getOrDefault(false)
        }
    }
}

object PendingOpenConnectProfile {
    @Volatile
    private var profile: VpnProfile? = null
    fun set(p: VpnProfile) { profile = p }
    fun consume(): VpnProfile? = profile.also { profile = null }
}

class OpenConnectEngine : VpnEngine {
    override val engineId: String = "openconnect-jni"
    override val engineVersion: String = "OpenConnect 9.12 (LGPL-2.1)"
    override val supportedProtocols: Set<ProtocolType> = setOf(ProtocolType.OPENCONNECT)

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = runCatching {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) {
            error("OpenConnect native library (libopenconnect.so) requires Android 8.0 (API 26) or higher.")
        }
        PendingOpenConnectProfile.set(profile)
        androidx.core.content.ContextCompat.startForegroundService(context, Intent(context, OpenConnectVpnService::class.java))
    }

    override suspend fun stop(context: Context): Result<Unit> = runCatching {
        runCatching {
            context.startService(Intent(context, OpenConnectVpnService::class.java).apply {
                action = OpenConnectVpnService.ACTION_STOP
            })
        }
    }

    override fun isRunning(): Boolean = OpenConnectVpnService.isServiceRunning
}
