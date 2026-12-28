package org.omnitunnel.core.model

import kotlinx.serialization.Serializable
import java.util.UUID

@Serializable
data class SpeedTestServer(
    val id: String,
    val machine: String,
    val city: String = "",
    val country: String = "",
    val downloadUrl: String,
    val uploadUrl: String,
    val isCustom: Boolean = false,
    val provider: String = "ndt7" // "ndt7", "cloudflare", or "http_dl" (download-only fallback)
) {
    val displayLabel: String
        get() = listOf(city, country).filter { it.isNotBlank() }.joinToString(", ").ifBlank { machine }
}

@Serializable
data class SpeedTestResult(
    val id: String = UUID.randomUUID().toString(),
    val timestampMs: Long = System.currentTimeMillis(),
    val serverName: String,
    val country: String = "",
    val city: String = "",
    val exitIp: String = "",
    val vpnActive: Boolean = false,
    val vpnProfileName: String = "",
    val routeLabel: String = "",
    val downloadMbps: Double = 0.0,
    val uploadMbps: Double = 0.0,
    val pingMs: Double? = null,
    val jitterMs: Double? = null,
    val packetLossPercent: Double? = null,
    val bytesDownloaded: Long = 0L,
    val bytesUploaded: Long = 0L,
    val engineLabel: String = "M-Lab NDT7"
) {
    val totalBytes: Long get() = bytesDownloaded + bytesUploaded
}
