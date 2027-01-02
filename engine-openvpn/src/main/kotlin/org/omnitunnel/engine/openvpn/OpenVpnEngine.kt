package org.omnitunnel.engine.openvpn

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.ServiceConnection
import android.os.IBinder
import de.blinkt.openvpn.VpnProfile as BlinktProfile
import de.blinkt.openvpn.core.ConfigParser
import de.blinkt.openvpn.core.ConnectionStatus
import de.blinkt.openvpn.core.IOpenVPNServiceInternal
import de.blinkt.openvpn.core.OpenVPNService
import de.blinkt.openvpn.core.ProfileManager
import de.blinkt.openvpn.core.VPNLaunchHelper
import de.blinkt.openvpn.core.VpnStatus
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.LogRedactor
import org.omnitunnel.core.model.OpenVpnConfig
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.VpnProfile
import java.io.StringReader

/**
 * OpenVPN engine backed by ics-openvpn 0.7.55-myst (OpenVPN3 + OpenSSL, GPLv2).
 * Supports standard .ovpn files, TCP & UDP, inline CA/cert/key/tls-crypt/tls-auth,
 * username/password authentication, split tunneling, and live bytecount updates.
 */
class OpenVpnEngine : VpnEngine {
    override val engineId: String = "ics-openvpn"
    override val engineVersion: String = "0.7.55-myst (OpenVPN3)"
    override val supportedProtocols: Set<ProtocolType> = setOf(ProtocolType.OPENVPN)

    @Volatile
    private var serviceInternal: IOpenVPNServiceInternal? = null
    private var serviceConn: ServiceConnection? = null
    private var activeBlinktProfile: BlinktProfile? = null
    private var listenersRegistered = false

    private val stateListener = object : VpnStatus.StateListener {
        override fun updateState(
            state: String?,
            logmessage: String?,
            localizedResId: Int,
            level: ConnectionStatus?,
            intent: Intent?
        ) {
            if (!logmessage.isNullOrBlank()) {
                DiagnosticLogBuffer.info(TAG, LogRedactor.redact("$state: $logmessage"))
            }
            when (level) {
                ConnectionStatus.LEVEL_CONNECTED -> TunnelStateBus.setPhase(TunnelPhase.CONNECTED)
                ConnectionStatus.LEVEL_CONNECTING_NO_SERVER_REPLY_YET,
                ConnectionStatus.LEVEL_CONNECTING_SERVER_REPLIED,
                ConnectionStatus.LEVEL_START,
                ConnectionStatus.LEVEL_WAITING_FOR_USER_INPUT -> TunnelStateBus.setPhase(TunnelPhase.CONNECTING)
                ConnectionStatus.LEVEL_AUTH_FAILED -> TunnelStateBus.setPhase(TunnelPhase.ERROR, "OpenVPN authentication failed")
                ConnectionStatus.LEVEL_NOTCONNECTED -> {
                    if (TunnelStateBus.phase.value != TunnelPhase.DISCONNECTED &&
                        TunnelStateBus.phase.value != TunnelPhase.ERROR
                    ) {
                        TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
                    }
                }
                else -> Unit
            }
        }

        override fun setConnectedVPN(uuid: String?) = Unit
    }

    private val byteCountListener = VpnStatus.ByteCountListener { ins, outs, _, _ ->
        TunnelStateBus.updateTraffic(txTotal = outs, rxTotal = ins)
    }

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val appCtx = context.applicationContext
            val cfg = profile.config as OpenVpnConfig
            TunnelStateBus.setActiveProfile(profile, "OpenVPN $engineVersion")
            TunnelStateBus.setPhase(TunnelPhase.CONNECTING)

            registerListenersIfNeeded()
            bindOpenVpnService(appCtx)

            val ovpnText = cfg.rawOvpn.ifBlank { synthesizeOvpn(profile, cfg) }
            val parser = ConfigParser()
            parser.parseConfig(StringReader(ovpnText))
            val blinkt = parser.convertProfile()
            blinkt.mName = profile.name
            if (cfg.username.isNotBlank() || cfg.password.isNotBlank()) {
                blinkt.mUsername = cfg.username
                blinkt.mPassword = cfg.password
                if (blinkt.mAuthenticationType == BlinktProfile.TYPE_CERTIFICATES) {
                    blinkt.mAuthenticationType = BlinktProfile.TYPE_USERPASS_CERTIFICATES
                } else if (blinkt.mAuthenticationType == BlinktProfile.TYPE_KEYSTORE) {
                    blinkt.mAuthenticationType = BlinktProfile.TYPE_USERPASS
                }
            }

            // Enforce Full Tunnel, IPv6 leak protection, and persist-tun Kill Switch.
            // Preserve server-pushed DNS when profile/global DNS is "system" or empty.
            if (!org.omnitunnel.core.model.DnsPolicy.isSystemDefault(profile.common.dnsServers)) {
                val dnsList = org.omnitunnel.core.model.DnsPolicy.parseIpv4Resolvers(profile.common.dnsServers)
                if (dnsList.isNotEmpty()) {
                    blinkt.mOverrideDNS = true
                    blinkt.mDNS1 = dnsList[0]
                    if (dnsList.size > 1) blinkt.mDNS2 = dnsList[1]
                }
            }
            blinkt.mUseDefaultRoute = true
            blinkt.mUseDefaultRoutev6 = profile.common.ipv6Mode != org.omnitunnel.core.model.Ipv6Mode.DISABLED_ALLOW_BYPASS
            blinkt.mBlockUnusedAddressFamilies = profile.common.ipv6Mode != org.omnitunnel.core.model.Ipv6Mode.DISABLED_ALLOW_BYPASS
            blinkt.mAllowLocalLAN = profile.common.bypassLan
            blinkt.mPersistTun = profile.common.killSwitchHold

            // Split tunneling
            when (profile.common.splitTunnelMode) {
                SplitTunnelMode.BYPASS_SELECTED -> {
                    blinkt.mAllowedAppsVpnAreDisallowed = true
                    blinkt.mAllowedAppsVpn = HashSet(profile.common.splitTunnelApps)
                }
                SplitTunnelMode.ALLOW_ONLY_SELECTED -> {
                    blinkt.mAllowedAppsVpnAreDisallowed = false
                    blinkt.mAllowedAppsVpn = HashSet(profile.common.splitTunnelApps)
                }
                SplitTunnelMode.DISABLED -> {
                    blinkt.mAllowedAppsVpn = HashSet()
                    blinkt.mAllowedAppsVpnAreDisallowed = true
                }
            }

            val pm = ProfileManager.getInstance(appCtx)
            pm.addProfile(blinkt)
            ProfileManager.saveProfile(appCtx, blinkt)
            pm.saveProfileList(appCtx)
            activeBlinktProfile = blinkt

            DiagnosticLogBuffer.info(TAG, "Starting OpenVPN (${cfg.proto.uppercase()}) to ${profile.server}:${profile.port}")
            VPNLaunchHelper.startOpenVpn(blinkt, appCtx, "Iran VPN", true)
        }.onFailure { ex ->
            DiagnosticLogBuffer.error(TAG, "OpenVPN start failed: ${LogRedactor.redact(ex.message.orEmpty())}")
            TunnelStateBus.setPhase(TunnelPhase.ERROR, ex.message)
        }
    }

    override suspend fun stop(context: Context): Result<Unit> = withContext(Dispatchers.IO) {
        runCatching {
            val appCtx = context.applicationContext
            runCatching { serviceInternal?.stopVPN(false) }
            activeBlinktProfile?.let { bp ->
                runCatching { ProfileManager.getInstance(appCtx).removeProfile(appCtx, bp) }
            }
            activeBlinktProfile = null
            serviceConn?.let { runCatching { appCtx.unbindService(it) } }
            serviceConn = null
            serviceInternal = null
            TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
        }
    }

    override fun isRunning(): Boolean = VpnStatus.isVPNActive()

    private fun registerListenersIfNeeded() {
        if (!listenersRegistered) {
            VpnStatus.addStateListener(stateListener)
            VpnStatus.addByteCountListener(byteCountListener)
            listenersRegistered = true
        }
    }

    private fun bindOpenVpnService(context: Context) {
        if (serviceConn != null) return
        val conn = object : ServiceConnection {
            override fun onServiceConnected(name: ComponentName?, service: IBinder?) {
                serviceInternal = IOpenVPNServiceInternal.Stub.asInterface(service)
            }
            override fun onServiceDisconnected(name: ComponentName?) {
                serviceInternal = null
            }
        }
        serviceConn = conn
        val intent = Intent(context, OpenVPNService::class.java).apply {
            action = OpenVPNService.START_SERVICE
        }
        runCatching { context.bindService(intent, conn, Context.BIND_AUTO_CREATE) }
    }

    private fun synthesizeOvpn(profile: VpnProfile, cfg: OpenVpnConfig): String = buildString {
        appendLine("client")
        appendLine("dev tun")
        appendLine("proto ${cfg.proto.lowercase().ifBlank { "udp" }}")
        appendLine("remote ${profile.server.trim()} ${profile.port}")
        appendLine("resolv-retry 15")
        appendLine("connect-timeout 15")
        appendLine("connect-retry-max 3")
        appendLine("nobind")
        appendLine("persist-key")
        appendLine("persist-tun")
        if (!profile.common.bypassLan) {
            if (profile.common.ipv6Mode != org.omnitunnel.core.model.Ipv6Mode.DISABLED_ALLOW_BYPASS) {
                appendLine("redirect-gateway def1 ipv6")
            } else {
                appendLine("redirect-gateway def1")
            }
        }
        if (cfg.verifyServerCert) appendLine("remote-cert-tls server")
        if (cfg.cipher.isNotBlank()) appendLine("cipher ${cfg.cipher}")
        if (cfg.authDigest.isNotBlank()) appendLine("auth ${cfg.authDigest}")
        if (cfg.username.isNotBlank()) appendLine("auth-user-pass")
        if (cfg.caCertPem.isNotBlank()) {
            appendLine("<ca>")
            appendLine(cfg.caCertPem.trim())
            appendLine("</ca>")
        }
        if (cfg.clientCertPem.isNotBlank()) {
            appendLine("<cert>")
            appendLine(cfg.clientCertPem.trim())
            appendLine("</cert>")
        }
        if (cfg.clientKeyPem.isNotBlank()) {
            appendLine("<key>")
            appendLine(cfg.clientKeyPem.trim())
            appendLine("</key>")
        }
        if (cfg.tlsAuthKeyPem.isNotBlank()) {
            val tag = if (cfg.tlsAuthMode == "tls-auth") "tls-auth" else "tls-crypt"
            if (tag == "tls-auth") appendLine("key-direction ${cfg.keyDirection.ifBlank { "1" }}")
            appendLine("<$tag>")
            appendLine(cfg.tlsAuthKeyPem.trim())
            appendLine("</$tag>")
        }
    }

    companion object {
        private const val TAG = "OpenVpnEngine"
    }
}
