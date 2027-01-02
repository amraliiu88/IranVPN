package org.omnitunnel.engine.proxy

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import hev.htproxy.TProxyService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.ProxyProbe
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.model.Base64Compat
import org.omnitunnel.core.model.DnsPolicy
import org.omnitunnel.core.model.Ipv6Mode
import org.omnitunnel.core.model.LogRedactor
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SingBoxConfigBuilder
import org.omnitunnel.core.model.Socks5Config
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.model.XrayConfigBuilder
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.net.ServerSocket
import java.security.SecureRandom
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong

/**
 * Shared VpnService powering:
 *  - sing-box 1.14.11 (`libsingbox.so`)
 *  - Xray-core v26.12.22 (`libxray.so`)
 *  - Direct SOCKS5 via source-built hev-socks5-tunnel (API 24+, 16KB aligned)
 *  - External local SOCKS5 bridge (used by :engine-ssh JSch dynamic forward)
 *
 * Provides uniform Split Tunneling, IPv4/IPv6 routing & leak protection, DNS routing,
 * kill-switch fail-closed hold, auto-reconnect on network changes, and live TUN byte/speed stats.
 */
class OmniTunnelVpnService : VpnService() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val pipelineMutex = Mutex()
    private val pipelineGen = AtomicLong(0L)
    private var tunFd: ParcelFileDescriptor? = null
    private var coreProcess: Process? = null
    private var statsJob: Job? = null
    private var logJob: Job? = null
    private var healthJob: Job? = null
    private var handoffJob: Job? = null
    private var verifyJob: Job? = null
    private var runtimeDir: File? = null
    private var networkCallback: ConnectivityManager.NetworkCallback? = null
    @Volatile
    private var lastNetworkHandle: Long = -1L
    private var currentProfile: VpnProfile? = null
    private var externalSocksHost: String? = null
    private var externalSocksPort: Int = 0
    private var externalSocksUser: String = ""
    private var externalSocksPass: String = ""
    private var externalUdpEnabled: Boolean = true
    private var userRequestedStop = AtomicBoolean(false)
    private var reconnectAttempt = 0

    override fun onCreate() {
        super.onCreate()
        createChannel()
        runtimeDir = File(noBackupFilesDir, "runtime").apply { mkdirs() }
        registerNetworkMonitor()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val action = intent?.action ?: ACTION_START_PENDING
        if (action == ACTION_STOP) {
            userRequestedStop.set(true)
            pipelineGen.incrementAndGet()
            stopTunnel(keepHold = false)
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }
        if (action == ACTION_QUOTA_HOLD) {
            userRequestedStop.set(true)
            pipelineGen.incrementAndGet()
            val hold = currentProfile?.common?.killSwitchHold == true
            if (hold && tunFd == null) {
                currentProfile?.let { tunFd = establishFailClosedHoldTun(it) }
            }
            stopTunnel(keepHold = hold)
            if (hold) {
                TunnelStateBus.setPhase(TunnelPhase.KILL_SWITCH_HOLD, "Data limit reached — Kill Switch blocking traffic")
                updateNotification("Data Limit Reached · Traffic blocked")
            } else {
                TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED, "Data limit reached")
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
            return START_NOT_STICKY
        }

        startForegroundSafely("Connecting...")
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            TunnelStateBus.updateOsVpnFlags(
                alwaysOn = isAlwaysOn,
                lockdown = isLockdownEnabled
            )
        }

        val pending = PendingTunnelSession.consume()
        if (pending == null) {
            DiagnosticLogBuffer.warn(TAG, "No pending tunnel session; stopping service")
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
            return START_NOT_STICKY
        }

        userRequestedStop.set(false)
        currentProfile = pending.profile
        externalSocksHost = pending.socksHost
        externalSocksPort = pending.socksPort
        externalSocksUser = pending.socksUser
        externalSocksPass = pending.socksPass
        externalUdpEnabled = pending.enableUdp
        reconnectAttempt = 0

        val gen = pipelineGen.incrementAndGet()
        scope.launch {
            startPipeline(pending, gen)
        }
        return START_NOT_STICKY
    }

    override fun onRevoke() {
        DiagnosticLogBuffer.warn(TAG, "VPN permission revoked by system")
        userRequestedStop.set(true)
        pipelineGen.incrementAndGet()
        stopTunnel(keepHold = false)
        TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED, "VPN revoked by Android system")
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        unregisterNetworkMonitor()
        pipelineGen.incrementAndGet()
        stopTunnel(keepHold = false)
        cleanupRuntimeFiles()
        scope.cancel()
        super.onDestroy()
    }

    private suspend fun startPipeline(
        session: PendingTunnelSession.Session,
        gen: Long = pipelineGen.incrementAndGet(),
        preserveHoldOnStart: Boolean = false
    ) = pipelineMutex.withLock {
        if (gen != pipelineGen.get() || userRequestedStop.get()) return@withLock
        if (!preserveHoldOnStart) {
            stopTunnel(keepHold = false)
        } else {
            // Stop previous forwarding daemon/process while keeping tunFd blackholing traffic
            stopTunnel(keepHold = true)
        }
        val profile = session.profile
        val engineLabel = session.engineLabel
        TunnelStateBus.setActiveProfile(profile, engineLabel)
        TunnelStateBus.setPhase(if (preserveHoldOnStart) TunnelPhase.RECONNECTING else TunnelPhase.CONNECTING)
        updateNotification("${profile.protocol.shortBadge} · ${profile.name}")

        try {
            val socksHost: String
            val socksPort: Int
            val socksUser: String
            val socksPass: String
            val enableUdp: Boolean

            when (session.mode) {
                PendingTunnelSession.Mode.EXTERNAL_SOCKS -> {
                    socksHost = session.socksHost ?: "127.0.0.1"
                    socksPort = session.socksPort
                    socksUser = session.socksUser
                    socksPass = session.socksPass
                    enableUdp = session.enableUdp
                    DiagnosticLogBuffer.info(TAG, "Bridging TUN to local/remote SOCKS5 (${socksHost}:${socksPort}, udp=$enableUdp)")
                }

                PendingTunnelSession.Mode.SING_BOX -> {
                    val port = findFreePort()
                    val apiPort = findFreePort(exclude = port)
                    val secret = generateRandomToken()
                    val ephUser = generateRandomToken(10)
                    val ephPass = generateRandomToken(16)
                    val configJson = SingBoxConfigBuilder.buildClientConfig(
                        profile = profile,
                        socksPort = port,
                        clashApiPort = apiPort,
                        clashSecret = secret,
                        logLevel = "warn",
                        socksUser = ephUser,
                        socksPass = ephPass
                    )
                    val cfgFile = writePrivateFile("singbox.json", configJson)
                    val bin = resolveNativeBinary("libsingbox.so")
                    val dnsMode = if (DnsPolicy.isNumericIp(profile.server)) "numeric-ip" else if (DnsPolicy.resolveBootstrapIpv4(profile) != null) "explicit-bootstrap" else "system-local"
                    DiagnosticLogBuffer.info(TAG, "Starting sing-box 1.14.11 for ${profile.protocol.displayName} (bootstrap=$dnsMode)")
                    coreProcess = ProcessBuilder(bin.absolutePath, "run", "-c", cfgFile.absolutePath)
                        .redirectErrorStream(true)
                        .start()
                    streamProcessLogs("sing-box", coreProcess!!)
                    waitForLocalPort(port, 10_000L, gen)
                    socksHost = "127.0.0.1"
                    socksPort = port
                    socksUser = ephUser
                    socksPass = ephPass
                    enableUdp = profile.protocol.supportsUdp
                }

                PendingTunnelSession.Mode.XRAY -> {
                    val port = findFreePort()
                    val ephUser = generateRandomToken(10)
                    val ephPass = generateRandomToken(16)
                    val configJson = XrayConfigBuilder.buildClientConfig(
                        profile = profile,
                        socksPort = port,
                        socksUser = ephUser,
                        socksPass = ephPass
                    )
                    val cfgFile = writePrivateFile("xray.json", configJson)
                    val bin = resolveNativeBinary("libxray.so")
                    DiagnosticLogBuffer.info(TAG, "Starting Xray-core v26.12.22 for ${profile.protocol.displayName}")
                    coreProcess = ProcessBuilder(bin.absolutePath, "run", "-c", cfgFile.absolutePath)
                        .redirectErrorStream(true)
                        .start()
                    streamProcessLogs("xray", coreProcess!!)
                    waitForLocalPort(port, 10_000L, gen)
                    socksHost = "127.0.0.1"
                    socksPort = port
                    socksUser = ephUser
                    socksPass = ephPass
                    enableUdp = profile.protocol.supportsUdp
                }
            }

            if (gen != pipelineGen.get() || userRequestedStop.get()) {
                stopTunnel(keepHold = false)
                return@withLock
            }

            // Use hev-socks5-tunnel mapdns (198.18.0.1) ONLY on TCP-only tunnels (SSH/UDP-off SOCKS5)
            // so DNS resolves strictly remotely over ATYP=DOMAIN TCP instead of leaking or failing UDP/53.
            val useMapDns = (session.mode == PendingTunnelSession.Mode.EXTERNAL_SOCKS && !enableUdp)

            // Atomically replace any existing blackhole hold FD without dropping routes (zero leak window!)
            val oldFd = tunFd
            val pfd = buildTunInterface(profile, useMapDns = useMapDns)
                ?: error("VpnService.Builder.establish() returned null (VPN permission missing or revoked)")
            tunFd = pfd
            if (oldFd != null && oldFd != pfd) {
                runCatching { oldFd.close() }
            }

            // Start hev-socks5-tunnel forwarding packets from TUN fd to SOCKS5 endpoint
            val hevYaml = buildHevConfig(
                profile = profile,
                socksHost = socksHost,
                socksPort = socksPort,
                socksUser = socksUser,
                socksPass = socksPass,
                enableUdp = enableUdp,
                useMapDns = useMapDns
            )
            val yamlFile = writePrivateFile("hev-tunnel.yml", hevYaml)
            val started = TProxyService.TProxyStartService(yamlFile.absolutePath, pfd.fd)
            if (!started) {
                error("hev-socks5-tunnel failed to start on TUN fd")
            }

            isServiceRunning = true
            reconnectAttempt = 0
            TunnelStateBus.updateLocalSocks(
                TunnelStateBus.LocalSocksProxy(
                    host = socksHost,
                    port = socksPort,
                    username = socksUser,
                    password = socksPass
                )
            )
            // Transition immediately once local core + TUN + TProxy are live.
            // Never stall one-click connect for 6-18s waiting on external api.ipify.org!
            TunnelStateBus.setPhase(TunnelPhase.CONNECTED, "Tunnel active — verifying exit IP...")
            updateNotification("Connected · ${profile.protocol.shortBadge} · ${profile.name}")
            DiagnosticLogBuffer.info(
                TAG,
                "Tunnel UP FullTunnel=${!profile.common.bypassLan} via $engineLabel (MTU=${profile.common.mtu}, IPv6=${profile.common.ipv6Mode}, UDP=$enableUdp, MapDNS=$useMapDns)"
            )

            // Verify real outbound exit IP asynchronously (non-blocking, bounded timeout, redacted).
            verifyJob?.cancel()
            verifyJob = scope.launch {
                val verifiedIp = fetchExitIpThroughTunnel(socksHost, socksPort, socksUser, socksPass)
                if (gen != pipelineGen.get() || !isServiceRunning || userRequestedStop.get()) return@launch
                if (verifiedIp != null) {
                    TunnelStateBus.updateExitIp(verifiedIp)
                    TunnelStateBus.setPhase(TunnelPhase.CONNECTED)
                    updateNotification("Connected · ${profile.protocol.shortBadge} · ${profile.name}")
                    DiagnosticLogBuffer.info(TAG, "Exit IP verified via tunnel: $verifiedIp")
                } else {
                    TunnelStateBus.setPhase(TunnelPhase.CONNECTED, "Tunnel up — exit IP check unverified")
                    DiagnosticLogBuffer.warn(
                        TAG,
                        "Tunnel active via $engineLabel, but exit IP probe did not respond (may be blocked on exit or server unreachable)."
                    )
                }
            }

            startStatsPolling(socksHost, socksPort, socksUser, socksPass, skipInitialIp = true)
            startHealthMonitor(profile, socksHost, socksPort)
        } catch (ex: Exception) {
            if (gen != pipelineGen.get() || userRequestedStop.get()) return@withLock
            val safeErr = LogRedactor.redact(ex.message ?: ex.javaClass.simpleName)
            DiagnosticLogBuffer.error(TAG, "Tunnel start failed: $safeErr")
            val shouldHold = profile.common.killSwitchHold && !userRequestedStop.get()
            if (shouldHold && tunFd == null) {
                tunFd = establishFailClosedHoldTun(profile)
            }
            stopTunnel(keepHold = shouldHold)
            if (shouldHold) {
                TunnelStateBus.setPhase(TunnelPhase.KILL_SWITCH_HOLD, safeErr)
                updateNotification("Kill Switch Hold · Traffic blocked")
            } else {
                TunnelStateBus.setPhase(TunnelPhase.ERROR, safeErr)
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
        }
    }

    private fun establishFailClosedHoldTun(profile: VpnProfile): ParcelFileDescriptor? = runCatching {
        buildTunInterface(profile.copy(common = profile.common.copy(ipv6Mode = Ipv6Mode.BLOCK_LEAK)), useMapDns = false)
    }.getOrNull()

    private fun buildTunInterface(profile: VpnProfile, useMapDns: Boolean): ParcelFileDescriptor? {
        val builder = Builder()
            .setSession("Iran VPN - ${profile.name}")
            .setMtu(profile.common.mtu.coerceIn(1280, 9000))
            .addAddress("10.88.0.2", 30)
            .addRoute("0.0.0.0", 0)

        // DNS servers inside tunnel (prevents DNS leak to ISP/local resolver)
        if (useMapDns) {
            builder.addDnsServer("198.18.0.1")
        } else {
            val dnsList = DnsPolicy.resolveTunnelIpv4Dns(profile.common.dnsServers)
            dnsList.forEach { dns -> runCatching { builder.addDnsServer(dns) } }
        }

        // IPv6 handling & leak prevention
        when (profile.common.ipv6Mode) {
            Ipv6Mode.ENABLED -> {
                builder.addAddress("fd00:88::2", 126)
                builder.addRoute("::", 0)
                if (!useMapDns) {
                    DnsPolicy.parseIpv6Resolvers(profile.common.dnsIpv6Servers)
                        .forEach { dns -> runCatching { builder.addDnsServer(dns) } }
                }
            }
            Ipv6Mode.BLOCK_LEAK -> {
                // Capture IPv6 default route into TUN so apps cannot leak unencrypted IPv6 bypassing VPN
                builder.addAddress("fd00:88::2", 126)
                builder.addRoute("::", 0)
            }
            Ipv6Mode.DISABLED_ALLOW_BYPASS -> {
                // IPv4 only — IPv6 traffic may bypass VPN
            }
        }

        // Split Tunneling + loop prevention for Iran VPN's own sockets/child processes
        when (profile.common.splitTunnelMode) {
            SplitTunnelMode.DISABLED -> {
                runCatching { builder.addDisallowedApplication(packageName) }
            }
            SplitTunnelMode.BYPASS_SELECTED -> {
                runCatching { builder.addDisallowedApplication(packageName) }
                profile.common.splitTunnelApps.forEach { pkg ->
                    if (pkg != packageName) {
                        runCatching { builder.addDisallowedApplication(pkg) }
                    }
                }
            }
            SplitTunnelMode.ALLOW_ONLY_SELECTED -> {
                profile.common.splitTunnelApps.forEach { pkg ->
                    if (pkg != packageName) {
                        runCatching { builder.addAllowedApplication(pkg) }
                    }
                }
            }
        }

        builder.setBlocking(true)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            builder.setMetered(false)
        }
        return builder.establish()
    }

    private fun buildHevConfig(
        profile: VpnProfile,
        socksHost: String,
        socksPort: Int,
        socksUser: String,
        socksPass: String,
        enableUdp: Boolean,
        useMapDns: Boolean
    ): String {
        val ipv6Enabled = profile.common.ipv6Mode == Ipv6Mode.ENABLED
        val udpMode = if (enableUdp) "udp" else "tcp"
        val isLowRam = runCatching {
            val am = getSystemService(android.app.ActivityManager::class.java)
            val mi = android.app.ActivityManager.MemoryInfo()
            am.getMemoryInfo(mi)
            am.isLowRamDevice || mi.totalMem in 1L..(3_200_000_000L)
        }.getOrDefault(false)
        val stackSize = if (isLowRam) 49152 else 81920
        val tcpBuf = if (isLowRam) 32768 else 65536
        val maxSessions = if (isLowRam) 256 else 1024
        return buildString {
            appendLine("tunnel:")
            appendLine("  name: tun0")
            appendLine("  mtu: ${profile.common.mtu.coerceIn(1280, 9000)}")
            appendLine("  multi-queue: false")
            appendLine("  ipv4: 10.88.0.2")
            if (ipv6Enabled) {
                appendLine("  ipv6: 'fd00:88::2'")
            }
            appendLine("socks5:")
            appendLine("  port: $socksPort")
            appendLine("  address: '$socksHost'")
            appendLine("  udp: '$udpMode'")
            if (socksUser.isNotBlank()) {
                appendLine("  username: '${escapeYaml(socksUser)}'")
                appendLine("  password: '${escapeYaml(socksPass)}'")
            }
            if (useMapDns) {
                appendLine("mapdns:")
                appendLine("  address: 198.18.0.1")
                appendLine("  port: 53")
                appendLine("  network: 198.18.0.0")
                appendLine("  netmask: 255.254.0.0")
                appendLine("  cache-size: ${if (isLowRam) 4096 else 10000}")
            }
            appendLine("misc:")
            appendLine("  task-stack-size: $stackSize")
            appendLine("  tcp-buffer-size: $tcpBuf")
            appendLine("  max-session-count: $maxSessions")
            appendLine("  connect-timeout: 5000")
            appendLine("  read-write-timeout: 60000")
            appendLine("  log-level: warn")
        }
    }

    private fun startStatsPolling(
        socksHost: String,
        socksPort: Int,
        socksUser: String,
        socksPass: String,
        skipInitialIp: Boolean = false
    ) {
        statsJob?.cancel()
        val connectedAt = System.currentTimeMillis()
        statsJob = scope.launch {
            // Query real exit IP strictly THROUGH the local SOCKS5 tunnel if not already verified
            val activeProfile = currentProfile
            if (activeProfile != null && !skipInitialIp) {
                launch {
                    val ip = fetchExitIpThroughTunnel(socksHost, socksPort, socksUser, socksPass)
                    if (ip != null) TunnelStateBus.updateExitIp(ip)
                }
            }
            var tick = 0
            while (isActive && isServiceRunning) {
                runCatching {
                    val raw = TProxyService.TProxyGetStats()
                    // hev-socks5-tunnel returns [tx_packets, tx_bytes, rx_packets, rx_bytes]
                    if (raw != null && raw.size >= 4) {
                        TunnelStateBus.updateTraffic(txTotal = raw[1], rxTotal = raw[3])
                    }
                }
                // Battery-conscious foreground notification update every 2 seconds
                if (tick % 2 == 0) {
                    val st = TunnelStateBus.stats.value
                    val dur = formatCompactDuration((System.currentTimeMillis() - connectedAt) / 1000L)
                    val srvName = st.activeProfileName.ifBlank { "VPN" }
                    updateNotification(
                        "$srvName · $dur\n↓ ${formatCompactRate(st.rxBytesPerSec)}  ↑ ${formatCompactRate(st.txBytesPerSec)}"
                    )
                }
                tick++
                delay(1000L)
            }
        }
    }

    /**
     * Queries https://api.ipify.org strictly via RFC1928/1929 SOCKS5 handshake through the active tunnel
     * with full system TLS certificate verification. Never falls back to direct ISP connection.
     */
    private fun fetchExitIpThroughTunnel(
        socksHost: String,
        socksPort: Int,
        socksUser: String,
        socksPass: String
    ): String? = runCatching {
        val raw = java.net.Socket()
        raw.soTimeout = 4000
        raw.connect(java.net.InetSocketAddress(socksHost, socksPort), 3000)
        try {
            val out = java.io.DataOutputStream(raw.getOutputStream())
            val inp = java.io.DataInputStream(raw.getInputStream())
            val useAuth = socksUser.isNotBlank()
            if (useAuth) {
                out.write(byteArrayOf(0x05, 0x02, 0x00, 0x02))
            } else {
                out.write(byteArrayOf(0x05, 0x01, 0x00))
            }
            out.flush()
            val ver = inp.readUnsignedByte()
            val method = inp.readUnsignedByte()
            if (ver != 0x05 || method == 0xFF) return@runCatching null
            if (method == 0x02) {
                val u = socksUser.toByteArray(Charsets.UTF_8)
                val p = socksPass.toByteArray(Charsets.UTF_8)
                out.writeByte(0x01)
                out.writeByte(u.size)
                out.write(u)
                out.writeByte(p.size)
                out.write(p)
                out.flush()
                inp.readUnsignedByte()
                if (inp.readUnsignedByte() != 0x00) return@runCatching null
            }
            val host = "api.ipify.org"
            val hostBytes = host.toByteArray(Charsets.UTF_8)
            out.write(byteArrayOf(0x05, 0x01, 0x00, 0x03, hostBytes.size.toByte()))
            out.write(hostBytes)
            out.writeShort(443)
            out.flush()
            val rVer = inp.readUnsignedByte()
            val rep = inp.readUnsignedByte()
            inp.readUnsignedByte()
            val atyp = inp.readUnsignedByte()
            if (rVer != 0x05 || rep != 0x00) return@runCatching null
            when (atyp) {
                0x01 -> inp.skipBytes(4)
                0x03 -> inp.skipBytes(inp.readUnsignedByte())
                0x04 -> inp.skipBytes(16)
            }
            inp.skipBytes(2)

            val sf = javax.net.ssl.SSLSocketFactory.getDefault() as javax.net.ssl.SSLSocketFactory
            val tls = sf.createSocket(raw, host, 443, true) as javax.net.ssl.SSLSocket
            tls.soTimeout = 4000
            tls.startHandshake()
            tls.outputStream.write(
                "GET / HTTP/1.1\r\nHost: $host\r\nUser-Agent: IranVPN/1.0\r\nConnection: close\r\n\r\n"
                    .toByteArray(Charsets.US_ASCII)
            )
            tls.outputStream.flush()
            val resp = tls.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
            val body = resp.substringAfter("\r\n\r\n", "").trim()
            body.takeIf { it.length in 7..45 && it.all { c -> c.isDigit() || c == '.' || c == ':' || c in 'a'..'f' || c in 'A'..'F' } }
        } finally {
            runCatching { raw.close() }
        }
    }.getOrNull()

    private fun formatCompactRate(bps: Long): String {
        if (bps < 1024) return "${bps} B/s"
        val kb = bps / 1024.0
        if (kb < 1024) return String.format(java.util.Locale.US, "%.0f KB/s", kb)
        return String.format(java.util.Locale.US, "%.1f MB/s", kb / 1024.0)
    }

    private fun formatCompactDuration(sec: Long): String {
        val h = sec / 3600
        val m = (sec % 3600) / 60
        val s = sec % 60
        return if (h > 0) String.format(java.util.Locale.US, "%d:%02d:%02d", h, m, s)
        else String.format(java.util.Locale.US, "%02d:%02d", m, s)
    }

    private fun startHealthMonitor(profile: VpnProfile, socksHost: String, socksPort: Int) {
        healthJob?.cancel()
        healthJob = scope.launch {
            var failures = 0
            while (isActive && isServiceRunning && !userRequestedStop.get()) {
                delay(8000L)
                val proc = coreProcess
                if (proc != null && !proc.isAlive) {
                    DiagnosticLogBuffer.error(TAG, "Core process exited unexpectedly (code=${proc.exitValue()})")
                    handleUnexpectedDrop(profile)
                    break
                }
                val probe = ProxyProbe.probeTcpConnect(socksHost, socksPort, timeoutMs = 3000)
                if (probe.reachable) {
                    failures = 0
                    TunnelStateBus.updateLatency(probe.latencyMs, org.omnitunnel.core.model.LatencyProbeType.TUNNEL)
                } else {
                    failures++
                    if (failures >= 3) {
                        DiagnosticLogBuffer.warn(TAG, "Local proxy bridge stopped responding")
                        handleUnexpectedDrop(profile)
                        break
                    }
                }
            }
        }
    }

    private suspend fun handleUnexpectedDrop(profile: VpnProfile) {
        if (userRequestedStop.get()) return
        val hold = profile.common.killSwitchHold
        if (hold) {
            // Immediately stop packet forwarding while keeping tunFd open (blackhole) during reconnect attempts
            if (tunFd == null) tunFd = establishFailClosedHoldTun(profile)
            stopTunnel(keepHold = true)
            TunnelStateBus.setPhase(TunnelPhase.KILL_SWITCH_HOLD, "Connection dropped — blocking traffic while reconnecting")
            updateNotification("Kill Switch Hold · Reconnecting...")
        }
        if (profile.common.autoReconnect && reconnectAttempt < 3) {
            reconnectAttempt++
            TunnelStateBus.setPhase(TunnelPhase.RECONNECTING)
            updateNotification("Reconnecting ($reconnectAttempt/3)...")
            delay(1500L * reconnectAttempt)
            val fallback = PendingTunnelSession.lastSession
            if (fallback != null && !userRequestedStop.get()) {
                startPipeline(fallback, preserveHoldOnStart = hold)
                return
            }
        }
        stopTunnel(keepHold = hold)
        if (hold) {
            TunnelStateBus.setPhase(TunnelPhase.KILL_SWITCH_HOLD, "Connection lost — kill switch holding traffic")
            updateNotification("Kill Switch Hold · Traffic blocked")
        } else {
            TunnelStateBus.setPhase(TunnelPhase.ERROR, "Connection lost unexpectedly")
            onUnexpectedFailureCallback?.invoke(profile)
        }
    }

    private fun stopTunnel(keepHold: Boolean) {
        isServiceRunning = false
        TunnelStateBus.updateLocalSocks(null)
        statsJob?.cancel()
        statsJob = null
        verifyJob?.cancel()
        verifyJob = null
        healthJob?.cancel()
        healthJob = null
        logJob?.cancel()
        logJob = null
        runCatching { TProxyService.TProxyStopService() }
        coreProcess?.let { proc ->
            runCatching { proc.destroy() }
            runCatching {
                if (proc.isAlive) proc.destroyForcibly()
            }
        }
        coreProcess = null
        if (!keepHold) {
            runCatching { tunFd?.close() }
            tunFd = null
        }
        cleanupRuntimeFiles()
    }

    private fun streamProcessLogs(tag: String, proc: Process) {
        logJob?.cancel()
        logJob = scope.launch {
            runCatching {
                BufferedReader(InputStreamReader(proc.inputStream)).use { reader ->
                    while (isActive) {
                        val line = reader.readLine() ?: break
                        if (line.isNotBlank()) {
                            DiagnosticLogBuffer.info(tag, line.take(300))
                        }
                    }
                }
            }
        }
    }

    private fun resolveNativeBinary(name: String): File {
        val file = File(applicationInfo.nativeLibraryDir, name)
        require(file.exists()) { "Missing native binary $name in ${applicationInfo.nativeLibraryDir}" }
        return file
    }

    private fun writePrivateFile(name: String, content: String): File {
        val dir = runtimeDir ?: File(noBackupFilesDir, "runtime").apply { mkdirs() }
        val file = File(dir, name)
        file.writeText(content, Charsets.UTF_8)
        file.setReadable(false, false)
        file.setReadable(true, true)
        file.setWritable(false, false)
        file.setWritable(true, true)
        return file
    }

    private fun cleanupRuntimeFiles() {
        runtimeDir?.listFiles()?.forEach { runCatching { it.delete() } }
    }

    private fun registerNetworkMonitor() {
        val cm = getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val req = NetworkRequest.Builder()
            .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
            .build()
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                val caps = cm.getNetworkCapabilities(network)
                val label = when {
                    caps?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true -> "Wi-Fi"
                    caps?.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) == true -> "Cellular"
                    caps?.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) == true -> "Ethernet"
                    else -> "Network"
                }
                TunnelStateBus.updateNetworkLabel(label)
                val handle = network.networkHandle
                val prev = lastNetworkHandle
                lastNetworkHandle = handle
                // Seamless reconnect when switching between Wi-Fi <-> Cellular while connected
                val profile = currentProfile
                val last = PendingTunnelSession.lastSession
                if (prev != -1L && prev != handle && isServiceRunning && !userRequestedStop.get() &&
                    profile?.common?.autoReconnect == true && last != null
                ) {
                    handoffJob?.cancel()
                    handoffJob = scope.launch {
                        delay(1200L)
                        if (isServiceRunning && !userRequestedStop.get()) {
                            DiagnosticLogBuffer.info(TAG, "Network changed to $label — refreshing tunnel sockets")
                            startPipeline(last, preserveHoldOnStart = profile.common.killSwitchHold)
                        }
                    }
                }
            }

            override fun onLost(network: Network) {
                if (network.networkHandle == lastNetworkHandle) {
                    TunnelStateBus.updateNetworkLabel("Offline")
                }
            }
        }
        networkCallback = cb
        runCatching { cm.registerNetworkCallback(req, cb) }
    }

    private fun unregisterNetworkMonitor() {
        handoffJob?.cancel()
        handoffJob = null
        val cm = getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        networkCallback?.let { runCatching { cm.unregisterNetworkCallback(it) } }
        networkCallback = null
    }

    private fun createChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val nm = getSystemService(NotificationManager::class.java)
            val channel = NotificationChannel(
                CHANNEL_ID,
                "Iran VPN Tunnel",
                NotificationManager.IMPORTANCE_LOW
            ).apply {
                description = "Active VPN tunnel status and controls"
                setShowBadge(false)
            }
            nm.createNotificationChannel(channel)
        }
    }

    private fun buildNotification(text: String): Notification {
        val launchIntent = packageManager.getLaunchIntentForPackage(packageName)
        val contentPending = launchIntent?.let {
            PendingIntent.getActivity(this, 0, it, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        }
        val stopIntent = Intent(this, OmniTunnelVpnService::class.java).apply { action = ACTION_STOP }
        val stopPending = PendingIntent.getService(this, 1, stopIntent, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(android.R.drawable.ic_lock_lock)
            .setContentTitle("Iran VPN")
            .setContentText(text.replace("\n", " · "))
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(contentPending)
            .addAction(android.R.drawable.ic_menu_close_clear_cancel, "Disconnect", stopPending)
            .build()
    }

    private fun startForegroundSafely(text: String) {
        val notif = buildNotification(text)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(NOTIF_ID, notif, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIF_ID, notif)
        }
    }

    private fun updateNotification(text: String) {
        val nm = getSystemService(NotificationManager::class.java)
        nm.notify(NOTIF_ID, buildNotification(text))
    }

    private suspend fun waitForLocalPort(port: Int, timeoutMs: Long, gen: Long) {
        val deadline = System.currentTimeMillis() + timeoutMs
        while (System.currentTimeMillis() < deadline) {
            if (gen != pipelineGen.get() || userRequestedStop.get()) {
                error("Connection cancelled")
            }
            val proc = coreProcess
            if (proc != null && !proc.isAlive) {
                error("Core exited during startup with code ${proc.exitValue()}")
            }
            if (ProxyProbe.probeTcpConnect("127.0.0.1", port, timeoutMs = 250).reachable) return
            delay(100L)
        }
        error("Timed out waiting for local engine port $port")
    }

    private fun findFreePort(exclude: Int = -1): Int {
        repeat(5) {
            ServerSocket(0).use { s ->
                val p = s.localPort
                if (p != exclude) return p
            }
        }
        return 10808
    }

    private fun generateRandomToken(byteLen: Int = 18): String {
        val b = ByteArray(byteLen)
        SecureRandom().nextBytes(b)
        return Base64Compat.encodeUrlNoPad(b)
    }

    private fun escapeYaml(value: String): String = value.replace("'", "''")

    companion object {
        private const val TAG = "OmniVpnService"
        private const val CHANNEL_ID = "omnitunnel_vpn_status"
        private const val NOTIF_ID = 41001
        const val ACTION_START_PENDING = "org.omnitunnel.vpn.ACTION_START_PENDING"
        const val ACTION_STOP = "org.omnitunnel.vpn.ACTION_STOP"
        const val ACTION_QUOTA_HOLD = "org.omnitunnel.vpn.ACTION_QUOTA_HOLD"

        @Volatile
        var isServiceRunning: Boolean = false
            private set

        /** Optional hook registered by AppViewModel to trigger automatic failover across saved proxies. */
        var onUnexpectedFailureCallback: ((VpnProfile) -> Unit)? = null

        fun startService(context: Context) {
            val intent = Intent(context, OmniTunnelVpnService::class.java).apply { action = ACTION_START_PENDING }
            ContextCompat.startForegroundService(context, intent)
        }

        fun stopService(context: Context) {
            val intent = Intent(context, OmniTunnelVpnService::class.java).apply { action = ACTION_STOP }
            runCatching { context.startService(intent) }
        }

        fun stopForQuotaHold(context: Context) {
            val intent = Intent(context, OmniTunnelVpnService::class.java).apply { action = ACTION_QUOTA_HOLD }
            runCatching { context.startService(intent) }
        }
    }
}

object PendingTunnelSession {
    enum class Mode { SING_BOX, XRAY, EXTERNAL_SOCKS }

    data class Session(
        val profile: VpnProfile,
        val mode: Mode,
        val engineLabel: String,
        val socksHost: String? = null,
        val socksPort: Int = 0,
        val socksUser: String = "",
        val socksPass: String = "",
        val enableUdp: Boolean = true
    )

    @Volatile
    private var pending: Session? = null

    @Volatile
    var lastSession: Session? = null
        private set

    fun set(session: Session) {
        pending = session
        lastSession = session
    }

    fun consume(): Session? {
        val s = pending
        pending = null
        return s
    }
}
