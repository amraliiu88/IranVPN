package org.omnitunnel.engine.sstp

import android.content.Context
import android.content.Intent
import kittoku.osc.service.PendingSstpProfile
import kittoku.osc.service.SstpVpnService
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.VpnProfile

class SstpEngine : VpnEngine {
    override val engineId: String = "open-sstp-client"
    override val engineVersion: String = "Open-SSTP-Client 1.10.x (MIT)"
    override val supportedProtocols: Set<ProtocolType> = setOf(ProtocolType.SSTP)

    override suspend fun start(context: Context, profile: VpnProfile): Result<Unit> = runCatching {
        PendingSstpProfile.set(profile)
        val intent = Intent(context, SstpVpnService::class.java).apply {
            action = SstpVpnService.ACTION_CONNECT
        }
        androidx.core.content.ContextCompat.startForegroundService(context, intent)
    }

    override suspend fun stop(context: Context): Result<Unit> = runCatching {
        val intent = Intent(context, SstpVpnService::class.java).apply {
            action = SstpVpnService.ACTION_DISCONNECT
        }
        runCatching { context.startService(intent) }
    }

    override fun isRunning(): Boolean = SstpVpnService.isServiceRunning
}
