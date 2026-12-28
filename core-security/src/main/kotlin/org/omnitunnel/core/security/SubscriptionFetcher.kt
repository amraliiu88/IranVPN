package org.omnitunnel.core.security

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL
import javax.net.ssl.HttpsURLConnection

/**
 * Fetches subscription URLs securely. Enforces HTTPS and standard system TLS verification;
 * never installs trust-all TrustManagers or permissive HostnameVerifiers.
 */
data class SubscriptionResponse(
    val body: String,
    val serverUploadBytes: Long? = null,
    val serverDownloadBytes: Long? = null,
    val serverTotalBytes: Long? = null,
    val serverExpireEpochSec: Long? = null
)

object SubscriptionFetcher {
    private const val MAX_BYTES = 2 * 1024 * 1024 // 2 MiB cap
    private const val TIMEOUT_MS = 15_000

    suspend fun fetch(rawUrl: String): Result<String> = fetchWithMeta(rawUrl).map { it.body }

    suspend fun fetchWithMeta(rawUrl: String): Result<SubscriptionResponse> = withContext(Dispatchers.IO) {
        runCatching {
            val trimmed = rawUrl.trim()
            val url = URL(trimmed)
            require(url.protocol.equals("https", ignoreCase = true)) {
                "Only HTTPS subscription URLs are permitted for security"
            }
            val conn = (url.openConnection() as HttpsURLConnection).apply {
                connectTimeout = TIMEOUT_MS
                readTimeout = TIMEOUT_MS
                instanceFollowRedirects = true
                requestMethod = "GET"
                setRequestProperty("User-Agent", "IranVPN/1.0")
                setRequestProperty("Accept", "text/plain,*/*")
            }
            try {
                val code = conn.responseCode
                if (code !in 200..299) {
                    error("HTTP $code from subscription endpoint")
                }
                val userInfo = parseUserInfo(conn.getHeaderField("Subscription-Userinfo"))
                val out = ByteArrayOutputStream()
                conn.inputStream.use { input ->
                    val buf = ByteArray(8192)
                    var total = 0
                    while (true) {
                        val n = input.read(buf)
                        if (n <= 0) break
                        total += n
                        if (total > MAX_BYTES) error("Subscription response exceeds 2 MiB limit")
                        out.write(buf, 0, n)
                    }
                }
                SubscriptionResponse(
                    body = String(out.toByteArray(), Charsets.UTF_8),
                    serverUploadBytes = userInfo["upload"],
                    serverDownloadBytes = userInfo["download"],
                    serverTotalBytes = userInfo["total"],
                    serverExpireEpochSec = userInfo["expire"]
                )
            } finally {
                conn.disconnect()
            }
        }
    }

    private fun parseUserInfo(header: String?): Map<String, Long> {
        if (header.isNullOrBlank()) return emptyMap()
        return header.split(";").mapNotNull { part ->
            val kv = part.trim().split("=", limit = 2)
            if (kv.size == 2) {
                val k = kv[0].trim().lowercase()
                val v = kv[1].trim().toLongOrNull()
                if (v != null && v >= 0L) k to v else null
            } else null
        }.toMap()
    }
}
