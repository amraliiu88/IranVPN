package org.omnitunnel.engine.ssh

import android.content.Context
import com.jcraft.jsch.ChannelDirectTCPIP
import com.jcraft.jsch.HostKey
import com.jcraft.jsch.JSch
import com.jcraft.jsch.Session
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.LogRedactor
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SshAuthMethod
import org.omnitunnel.core.model.SshConfig
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.engine.proxy.OmniTunnelVpnService
import org.omnitunnel.engine.proxy.PendingTunnelSession
import java.io.DataInputStream
import java.io.DataOutputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import org.omnitunnel.core.model.Base64Compat
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Properties

/**
 * Real SSH2 Tunnel engine using maintained mwiede/jsch 2.28.10 (CVE-2026-86231 patched).
 * Opens an authenticated SSH session, hosts a local RFC1928 SOCKS5 dynamic port-forward server,
 * and bridges it into Android VpnService via hev-socks5-tunnel (TCP tunneling).
 */
class SshTunnelEngine : VpnEngine {
    override val engineId: String = "ssh-jsch"
    override val engineVersion: String = "JSch 2.28.10"
    override val supportedProtocols: Set<ProtocolType> = setOf(ProtocolType.SSH)

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var sshSession: Session? = null
    private var localSocks: ServerSocket? = null
    private var acceptJob: Job? = null

    @Volatile
    private var running: Boolean = false

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val cfg = profile.config as SshConfig
            TunnelStateBus.setActiveProfile(profile, "SSH ($engineVersion) + hev-tun")
            TunnelStateBus.setPhase(TunnelPhase.CONNECTING)

            val jsch = JSch()
            if (cfg.authMethod == SshAuthMethod.PRIVATE_KEY && cfg.privateKeyPem.isNotBlank()) {
                val keyBytes = cfg.privateKeyPem.toByteArray(Charsets.UTF_8)
                val passBytes = cfg.keyPassphrase.takeIf { it.isNotEmpty() }?.toByteArray(Charsets.UTF_8)
                jsch.addIdentity("omnitunnel_key", keyBytes, null, passBytes)
            }

            val session = jsch.getSession(cfg.username.trim(), profile.server.trim(), profile.port)
            if (cfg.authMethod == SshAuthMethod.PASSWORD) {
                session.setPassword(cfg.password)
            }

            val props = Properties()
            if (cfg.compression) {
                props["compression.s2c"] = "zlib@openssh.com,zlib,none"
                props["compression.c2s"] = "zlib@openssh.com,zlib,none"
            }
            if (cfg.expectedHostKeyFingerprint.isNotBlank()) {
                // Enforce strict pinned host key check (SHA256 fingerprint)
                props["StrictHostKeyChecking"] = "yes"
                jsch.hostKeyRepository = PinnedFingerprintRepo(cfg.expectedHostKeyFingerprint.trim())
            } else if (cfg.strictHostKeyChecking) {
                // Require host key fingerprint on first connect to prevent MITM — reject unknown key!
                DiagnosticLogBuffer.warn(
                    TAG,
                    "No expected SSH host-key fingerprint pinned; provide SHA256 fingerprint or disable strict checking explicitly."
                )
                props["StrictHostKeyChecking"] = "yes"
                jsch.hostKeyRepository = PinnedFingerprintRepo("")
            } else {
                DiagnosticLogBuffer.warn(TAG, "StrictHostKeyChecking disabled by user preference for this SSH profile")
                props["StrictHostKeyChecking"] = "no"
            }
            session.setConfig(props)
            session.serverAliveInterval = (cfg.keepAliveSeconds.coerceAtLeast(10)) * 1000
            session.serverAliveCountMax = 3
            session.connect(12_000)
            sshSession = session

            val rng = SecureRandom()
            val userBytes = ByteArray(12).also { rng.nextBytes(it) }
            val passBytes = ByteArray(18).also { rng.nextBytes(it) }
            val ephUser = Base64Compat.encodeUrlNoPad(userBytes)
            val ephPass = Base64Compat.encodeUrlNoPad(passBytes)

            val serverSock = ServerSocket()
            serverSock.bind(InetSocketAddress("127.0.0.1", 0))
            localSocks = serverSock
            val localPort = serverSock.localPort
            running = true

            DiagnosticLogBuffer.info(TAG, "SSH connected (${profile.server}:${profile.port}); authenticated local SOCKS5 on 127.0.0.1:$localPort")
            startSocksAcceptLoop(serverSock, session, ephUser, ephPass)

            PendingTunnelSession.set(
                PendingTunnelSession.Session(
                    profile = profile,
                    mode = PendingTunnelSession.Mode.EXTERNAL_SOCKS,
                    engineLabel = "SSH ($engineVersion) + hev-tun",
                    socksHost = "127.0.0.1",
                    socksPort = localPort,
                    socksUser = ephUser,
                    socksPass = ephPass,
                    enableUdp = false // Standard SSH direct-tcpip tunnels TCP only
                )
            )
            OmniTunnelVpnService.startService(context)
        }.onFailure { ex ->
            stopInternal()
            val safe = LogRedactor.redact(ex.message ?: ex.javaClass.simpleName)
            DiagnosticLogBuffer.error(TAG, "SSH tunnel failed: $safe")
            TunnelStateBus.setPhase(TunnelPhase.ERROR, safe)
        }
    }

    override suspend fun stop(context: Context): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            stopInternal()
            OmniTunnelVpnService.stopService(context)
            TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
        }
    }

    override fun isRunning(): Boolean = running && sshSession?.isConnected == true

    private fun stopInternal() {
        running = false
        acceptJob?.cancel()
        acceptJob = null
        runCatching { localSocks?.close() }
        localSocks = null
        runCatching { sshSession?.disconnect() }
        sshSession = null
    }

    private fun startSocksAcceptLoop(serverSock: ServerSocket, session: Session, ephUser: String, ephPass: String) {
        acceptJob = scope.launch {
            while (isActive && running && session.isConnected) {
                val client = runCatching { serverSock.accept() }.getOrNull() ?: break
                launch(Dispatchers.IO) { handleSocksClient(client, session, ephUser, ephPass) }
            }
        }
    }

    private fun handleSocksClient(client: Socket, session: Session, ephUser: String, ephPass: String) {
        var channel: ChannelDirectTCPIP? = null
        try {
            client.soTimeout = 30_000
            val inp = DataInputStream(client.getInputStream())
            val out = DataOutputStream(client.getOutputStream())

            val ver = inp.readUnsignedByte()
            val nMethods = inp.readUnsignedByte()
            val methods = ByteArray(nMethods)
            inp.readFully(methods)
            if (ver != 0x05 || !methods.contains(0x02)) {
                out.write(byteArrayOf(0x05, 0xFF.toByte()))
                out.flush()
                return
            }
            out.write(byteArrayOf(0x05, 0x02)) // Require ephemeral RFC 1929 auth
            out.flush()

            val authVer = inp.readUnsignedByte()
            val uLen = inp.readUnsignedByte()
            val uBytes = ByteArray(uLen)
            inp.readFully(uBytes)
            val pLen = inp.readUnsignedByte()
            val pBytes = ByteArray(pLen)
            inp.readFully(pBytes)
            val userOk = MessageDigest.isEqual(uBytes, ephUser.toByteArray(Charsets.UTF_8))
            val passOk = MessageDigest.isEqual(pBytes, ephPass.toByteArray(Charsets.UTF_8))
            if (authVer != 0x01 || !userOk || !passOk) {
                out.write(byteArrayOf(0x01, 0x01))
                out.flush()
                return
            }
            out.write(byteArrayOf(0x01, 0x00))
            out.flush()

            val reqVer = inp.readUnsignedByte()
            val cmd = inp.readUnsignedByte()
            inp.readUnsignedByte() // reserved
            val atyp = inp.readUnsignedByte()
            if (reqVer != 0x05 || cmd != 0x01) {
                out.write(byteArrayOf(0x05, 0x07, 0x00, 0x01, 0, 0, 0, 0, 0, 0))
                out.flush()
                return
            }

            val destHost = when (atyp) {
                0x01 -> {
                    val b = ByteArray(4)
                    inp.readFully(b)
                    InetAddress.getByAddress(b).hostAddress ?: return
                }
                0x03 -> {
                    val len = inp.readUnsignedByte()
                    val b = ByteArray(len)
                    inp.readFully(b)
                    String(b, Charsets.UTF_8)
                }
                0x04 -> {
                    val b = ByteArray(16)
                    inp.readFully(b)
                    InetAddress.getByAddress(b).hostAddress ?: return
                }
                else -> return
            }
            val destPort = inp.readUnsignedShort()

            channel = (session.openChannel("direct-tcpip") as ChannelDirectTCPIP).apply {
                setHost(destHost)
                setPort(destPort)
                setOrgIPAddress("127.0.0.1")
                setOrgPort(client.port)
                connect(10_000)
            }

            out.write(byteArrayOf(0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0))
            out.flush()

            val cIn = channel.inputStream
            val cOut = channel.outputStream
            val up = Thread {
                runCatching { client.getInputStream().copyTo(cOut, 16384); cOut.flush() }
            }
            up.isDaemon = true
            up.start()
            runCatching { cIn.copyTo(client.getOutputStream(), 16384); client.getOutputStream().flush() }
            up.join(1000)
        } catch (_: Exception) {
        } finally {
            runCatching { channel?.disconnect() }
            runCatching { client.close() }
        }
    }

    private class PinnedFingerprintRepo(private val expectedSha256: String) : com.jcraft.jsch.HostKeyRepository {
        override fun check(host: String?, key: ByteArray?): Int {
            if (key == null || expectedSha256.isBlank()) return com.jcraft.jsch.HostKeyRepository.NOT_INCLUDED
            val hash = MessageDigest.getInstance("SHA-256").digest(key)
            val rawB64 = Base64Compat.encodeNoPad(hash)
            val b64 = "SHA256:$rawB64"
            return if (b64.equals(expectedSha256, ignoreCase = false) || rawB64 == expectedSha256) {
                com.jcraft.jsch.HostKeyRepository.OK
            } else {
                com.jcraft.jsch.HostKeyRepository.CHANGED
            }
        }
        override fun add(hostkey: HostKey?, ui: com.jcraft.jsch.UserInfo?) = Unit
        override fun remove(host: String?, type: String?) = Unit
        override fun remove(host: String?, type: String?, key: ByteArray?) = Unit
        override fun getKnownHostsRepositoryID(): String = "pinned-fingerprint"
        override fun getHostKey(): Array<HostKey> = emptyArray()
        override fun getHostKey(host: String?, type: String?): Array<HostKey> = emptyArray()
    }

    companion object {
        private const val TAG = "SshTunnelEngine"
    }
}
