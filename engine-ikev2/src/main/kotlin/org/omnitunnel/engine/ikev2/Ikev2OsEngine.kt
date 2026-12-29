package org.omnitunnel.engine.ikev2

import android.content.Context
import android.net.Ikev2VpnProfile
import android.net.VpnManager
import android.os.Build
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.Ikev2AuthMethod
import org.omnitunnel.core.model.Ikev2Config
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.VpnProfile
import java.io.ByteArrayInputStream
import java.security.KeyStore
import java.security.PrivateKey
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate

/**
 * Native Android OS IKEv2/IPsec engine using android.net.Ikev2VpnProfile & VpnManager (API 30+).
 * Note: VpnManager profiles are managed by Android OS; traffic stats and per-app split tunnel
 * controls are enforced by the platform IPsec stack.
 */
class Ikev2OsEngine : VpnEngine {
    override val engineId: String = "ikev2-android-os"
    override val engineVersion: String = "Android VpnManager (API 30+)"
    override val supportedProtocols: Set<ProtocolType> = setOf(ProtocolType.IKEV2_IPSEC)

    @Volatile
    private var running: Boolean = false

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = runCatching {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.R) {
            error("Native Ikev2VpnProfile requires Android 11 (API 30) or higher.")
        }
        val cfg = profile.config as Ikev2Config
        val vm = context.getSystemService(VpnManager::class.java)
            ?: error("Android VpnManager service unavailable")

        TunnelStateBus.setActiveProfile(profile, engineVersion)
        TunnelStateBus.setPhase(TunnelPhase.CONNECTING)

        val serverAddr = profile.server.trim()
        val identity = cfg.identity.ifBlank { serverAddr }
        val builder = Ikev2VpnProfile.Builder(serverAddr, identity)
            .setMaxMtu(profile.common.mtu.coerceIn(1280, 1460))
            .setBypassable(cfg.bypassable)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            builder.setLocalRoutesExcluded(!cfg.localRoutesDisabled)
        }

        val caCert: X509Certificate? = cfg.serverCaCertPem.takeIf { it.isNotBlank() }?.let { pem ->
            CertificateFactory.getInstance("X.509")
                .generateCertificate(ByteArrayInputStream(pem.toByteArray(Charsets.UTF_8))) as X509Certificate
        }

        when (cfg.authMethod) {
            Ikev2AuthMethod.EAP_USERNAME_PASSWORD -> {
                builder.setAuthUsernamePassword(cfg.username, cfg.password, caCert)
            }
            Ikev2AuthMethod.PSK -> {
                builder.setAuthPsk(cfg.presharedKey.toByteArray(Charsets.UTF_8))
            }
            Ikev2AuthMethod.CERTIFICATE -> {
                val p12Bytes = org.omnitunnel.core.model.Base64Compat.decode(cfg.clientPkcs12Base64.trim())
                val ks = KeyStore.getInstance("PKCS12").apply {
                    load(ByteArrayInputStream(p12Bytes), cfg.clientPkcs12Password.toCharArray())
                }
                val alias = ks.aliases().asSequence().firstOrNull { ks.isKeyEntry(it) }
                    ?: error("No private key entry found in PKCS#12 file")
                val privateKey = ks.getKey(alias, cfg.clientPkcs12Password.toCharArray()) as PrivateKey
                val userCert = ks.getCertificate(alias) as X509Certificate
                builder.setAuthDigitalSignature(userCert, privateKey, caCert)
            }
        }

        val vpnProfile = builder.build()
        val consentIntent = vm.provisionVpnProfile(vpnProfile)
        if (consentIntent != null) {
            TunnelStateBus.setPhase(TunnelPhase.PREPARING, "Grant Android VPN permission to continue")
            TunnelStateBus.emitOsConsentIntent(consentIntent)
            return@runCatching
        }
        vm.startProvisionedVpnProfile()
        running = true
        TunnelStateBus.setPhase(TunnelPhase.CONNECTED)
        DiagnosticLogBuffer.info(TAG, "Provisioned and started Android OS IKEv2/IPsec profile for $serverAddr")
    }.onFailure { ex ->
        running = false
        DiagnosticLogBuffer.error(TAG, "IKEv2 failed: ${ex.message}")
        TunnelStateBus.setPhase(TunnelPhase.ERROR, ex.message)
    }

    override suspend fun stop(context: Context): Result<Unit> = runCatching {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            val vm = context.getSystemService(VpnManager::class.java)
            runCatching { vm?.stopProvisionedVpnProfile() }
        }
        running = false
        TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
    }

    override fun isRunning(): Boolean = running

    companion object {
        private const val TAG = "Ikev2OsEngine"
    }
}
