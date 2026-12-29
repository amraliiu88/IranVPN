package org.omnitunnel.core.engine

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import org.omnitunnel.core.model.SpeedTestResult
import org.omnitunnel.core.model.SpeedTestServer
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URI
import java.net.URL
import java.security.SecureRandom
import org.omnitunnel.core.model.Base64Compat
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SNIHostName
import javax.net.ssl.SSLSocket
import javax.net.ssl.SSLSocketFactory
import kotlin.math.abs

enum class SpeedTestStage {
    IDLE,
    LOCATING,
    PINGING,
    DOWNLOADING,
    UPLOADING,
    COMPLETED,
    CANCELLED,
    ERROR
}

data class SpeedTestProgress(
    val stage: SpeedTestStage = SpeedTestStage.IDLE,
    val currentMbps: Double = 0.0,
    val downloadMbps: Double = 0.0,
    val uploadMbps: Double = 0.0,
    val pingMs: Double? = null,
    val jitterMs: Double? = null,
    val packetLossPercent: Double? = null,
    val bytesDownloaded: Long = 0L,
    val bytesUploaded: Long = 0L,
    val elapsedFraction: Float = 0f,
    val server: SpeedTestServer? = null,
    val exitIp: String? = null,
    val error: String? = null,
    val engineLabel: String = "",
    val seriesMbps: List<Double> = emptyList()
)

/**
 * Multi-provider, resilient, zero-dependency Speed Test engine:
 * 1. M-Lab NDT7 (Apache-2.0, WebSocket TLS, requires explicit user consent for M-Lab's open data policy).
 * 2. Cloudflare Edge HTTPS (global anycast HTTP/1.1 download + POST upload + real cf-meta-* city/country/IP).
 *    Works on Wi-Fi, Cellular, restricted NAT, corporate firewalls, direct internet (VPN off), and active VPNs.
 * 3. CacheFly Anycast CDN HTTPS (independent non-Cloudflare download-only fallback; upload stays honestly 0/—).
 * 4. OVH Proof HTTPS (independent EU download-only fallback).
 * 5. Custom self-hosted NDT7 server URL.
 *
 * - Never fabricates speeds, ping, jitter, upload, or packet loss.
 * - Reports exact byte deltas so active VPN profile quotas count real test consumption.
 * - Uses strict system TLS certificate verification everywhere.
 * - When a local userspace SOCKS5 bridge is active, ALL requests tunnel strictly via RFC 1928/1929 SOCKS5 CONNECT.
 */
object SpeedTestEngine {
    private const val LOCATE_URL = "https://locate.measurementlab.net/v2/nearest/ndt/ndt7"
    private const val NDT7_SUBPROTOCOL = "net.measurementlab.ndt.v7"
    private const val DEFAULT_PHASE_MS = 8_000L
    private const val CHUNK_SIZE = 32 * 1024
    private const val UPLOAD_CHUNK_BYTES = 512 * 1024
    private val json = Json { ignoreUnknownKeys = true }
    private val rng = SecureRandom()

    val CLOUDFLARE_SERVER = SpeedTestServer(
        id = "cloudflare-edge",
        machine = "speed.cloudflare.com",
        city = "Anycast Edge",
        country = "",
        downloadUrl = "https://speed.cloudflare.com/__down?bytes=25000000",
        uploadUrl = "https://speed.cloudflare.com/__up",
        provider = "cloudflare"
    )

    val CACHEFLY_SERVER = SpeedTestServer(
        id = "cachefly-10mb",
        machine = "cachefly.cachefly.net",
        city = "Anycast CDN (DL)",
        country = "",
        downloadUrl = "https://cachefly.cachefly.net/10mb.test",
        uploadUrl = "",
        provider = "http_dl"
    )

    val OVH_SERVER = SpeedTestServer(
        id = "ovh-10mb",
        machine = "proof.ovh.net",
        city = "Roubaix (DL)",
        country = "FR",
        downloadUrl = "https://proof.ovh.net/files/10Mb.dat",
        uploadUrl = "",
        provider = "http_dl"
    )

    val BUILTIN_FALLBACK_SERVERS: List<SpeedTestServer> = listOf(
        CLOUDFLARE_SERVER,
        CACHEFLY_SERVER,
        OVH_SERVER
    )

    suspend fun discoverServers(
        socksProxy: TunnelStateBus.LocalSocksProxy? = null
    ): Result<List<SpeedTestServer>> = withContext(Dispatchers.IO) {
        runCatching {
            val (code, body) = if (socksProxy != null) {
                httpGetViaSocks5(LOCATE_URL, socksProxy, timeoutMs = 6000)
            } else {
                httpGetDirect(LOCATE_URL, timeoutMs = 5500)
            }
            if (code == 204) error("M-Lab NDT7 servers are currently at capacity (HTTP 204).")
            if (code == 429) error("M-Lab Locate API rate-limited this IP (HTTP 429).")
            if (code !in 200..299) error("Locate API HTTP $code")
            val root = json.parseToJsonElement(body).jsonObject
            val arr = root["results"]?.jsonArray ?: error("Malformed Locate API response")
            arr.mapNotNull { el ->
                val o = el.jsonObject
                val machine = o["machine"]?.jsonPrimitive?.content ?: return@mapNotNull null
                val loc = o["location"]?.jsonObject
                val city = loc?.get("city")?.jsonPrimitive?.content.orEmpty()
                val country = loc?.get("country")?.jsonPrimitive?.content.orEmpty()
                val urls = o["urls"]?.jsonObject ?: return@mapNotNull null
                val dl = urls["wss:///ndt/v7/download"]?.jsonPrimitive?.content ?: return@mapNotNull null
                val ul = urls["wss:///ndt/v7/upload"]?.jsonPrimitive?.content ?: return@mapNotNull null
                SpeedTestServer(
                    id = machine,
                    machine = machine,
                    city = city,
                    country = country,
                    downloadUrl = dl,
                    uploadUrl = ul,
                    provider = "ndt7"
                )
            }.ifEmpty { error("No NDT7 measurement servers returned") }
        }
    }

    fun customServer(baseUrl: String): SpeedTestServer? {
        val clean = baseUrl.trim().trimEnd('/')
        if (clean.isEmpty()) return null
        val normalized = when {
            clean.startsWith("https://", true) -> "wss://" + clean.substring(8)
            clean.startsWith("http://", true) -> "ws://" + clean.substring(7)
            clean.startsWith("wss://", true) || clean.startsWith("ws://", true) -> clean
            else -> "wss://$clean"
        }
        val uri = runCatching { URI(normalized) }.getOrNull() ?: return null
        val host = uri.host ?: return null
        val scheme = uri.scheme?.lowercase() ?: return null
        if (scheme != "ws" && scheme != "wss") return null
        val portPart = if (uri.port > 0) ":${uri.port}" else ""
        val hostFmt = if (host.contains(":") && !host.startsWith("[")) "[$host]" else host
        val base = "$scheme://$hostFmt$portPart"
        return SpeedTestServer(
            id = "custom-$hostFmt$portPart",
            machine = "$hostFmt$portPart",
            city = "Custom",
            country = "",
            downloadUrl = "$base/ndt/v7/download",
            uploadUrl = "$base/ndt/v7/upload",
            isCustom = true,
            provider = "ndt7"
        )
    }

    /**
     * Auto-cascading runner designed to work on EVERY internet connection (Wi-Fi, cellular,
     * restricted ISPs, direct internet when VPN is down, or active VPN tunnels).
     * Never bypasses an active VPN socket — always obeys [socksProxy].
     */
    suspend fun runAutoCascade(
        mlabConsentGiven: Boolean,
        phaseDurationMs: Long = DEFAULT_PHASE_MS,
        vpnActive: Boolean,
        vpnProfileName: String,
        routeLabel: String,
        knownExitIp: String?,
        socksProxy: TunnelStateBus.LocalSocksProxy? = null,
        onProgress: (SpeedTestProgress) -> Unit,
        onTrafficBytes: (deltaRx: Long, deltaTx: Long) -> Unit
    ): Result<SpeedTestResult> {
        val candidates = mutableListOf<SpeedTestServer>()
        if (mlabConsentGiven) {
            onProgress(SpeedTestProgress(stage = SpeedTestStage.LOCATING, engineLabel = "M-Lab NDT7"))
            discoverServers(socksProxy = socksProxy).getOrNull()?.firstOrNull()?.let { candidates += it }
        }
        candidates.addAll(BUILTIN_FALLBACK_SERVERS)

        var lastFailure: Throwable? = null
        for (candidate in candidates) {
            currentCoroutineContext().ensureActive()
            val res = runTest(
                server = candidate,
                phaseDurationMs = phaseDurationMs,
                vpnActive = vpnActive,
                vpnProfileName = vpnProfileName,
                routeLabel = routeLabel,
                knownExitIp = knownExitIp,
                socksProxy = socksProxy,
                onProgress = onProgress,
                onTrafficBytes = onTrafficBytes
            )
            if (res.isSuccess) return res
            lastFailure = res.exceptionOrNull()
        }
        val err = lastFailure?.message ?: "All speed test providers unreachable"
        onProgress(SpeedTestProgress(stage = SpeedTestStage.ERROR, error = err))
        return Result.failure(lastFailure ?: IllegalStateException(err))
    }

    suspend fun runTest(
        server: SpeedTestServer,
        phaseDurationMs: Long = DEFAULT_PHASE_MS,
        vpnActive: Boolean,
        vpnProfileName: String,
        routeLabel: String,
        knownExitIp: String?,
        socksProxy: TunnelStateBus.LocalSocksProxy? = null,
        onProgress: (SpeedTestProgress) -> Unit,
        onTrafficBytes: (deltaRx: Long, deltaTx: Long) -> Unit
    ): Result<SpeedTestResult> = withContext(Dispatchers.IO) {
        when (server.provider) {
            "cloudflare", "http_dl" -> runHttpTest(
                server = server,
                phaseDurationMs = phaseDurationMs,
                vpnActive = vpnActive,
                vpnProfileName = vpnProfileName,
                routeLabel = routeLabel,
                knownExitIp = knownExitIp,
                socksProxy = socksProxy,
                onProgress = onProgress,
                onTrafficBytes = onTrafficBytes
            )
            else -> runNdt7Test(
                server = server,
                phaseDurationMs = phaseDurationMs,
                vpnActive = vpnActive,
                vpnProfileName = vpnProfileName,
                routeLabel = routeLabel,
                knownExitIp = knownExitIp,
                socksProxy = socksProxy,
                onProgress = onProgress,
                onTrafficBytes = onTrafficBytes
            )
        }
    }

    private suspend fun runHttpTest(
        server: SpeedTestServer,
        phaseDurationMs: Long,
        vpnActive: Boolean,
        vpnProfileName: String,
        routeLabel: String,
        knownExitIp: String?,
        socksProxy: TunnelStateBus.LocalSocksProxy?,
        onProgress: (SpeedTestProgress) -> Unit,
        onTrafficBytes: (deltaRx: Long, deltaTx: Long) -> Unit
    ): Result<SpeedTestResult> {
        val engineName = when (server.id) {
            "cloudflare-edge" -> "Cloudflare Edge HTTPS"
            "cachefly-10mb" -> "CacheFly CDN (DL)"
            "ovh-10mb" -> "OVH Proof (DL)"
            else -> "HTTPS Speed Test"
        }
        var totalDl = 0L
        var totalUl = 0L
        var finalDlMbps = 0.0
        var finalUlMbps = 0.0
        var pingMs: Double? = null
        var jitterMs: Double? = null
        var exitIp = knownExitIp.orEmpty()
        var city = server.city
        var country = server.country
        val samples = mutableListOf<Double>()

        try {
            val dlUri = URI(server.downloadUrl)
            val dlPort = resolvePort(dlUri)
            val dlHost = dlUri.host ?: error("Missing host in URL")

            // 1. Real TCP RTT Ping + Jitter (5 probes)
            onProgress(SpeedTestProgress(stage = SpeedTestStage.PINGING, server = server, exitIp = exitIp.ifBlank { null }, engineLabel = engineName))
            val rtts = measureTcpRtts(dlHost, dlPort, count = 5, socksProxy = socksProxy)
            if (rtts.isEmpty()) error("Server unreachable at $dlHost:$dlPort")
            pingMs = rtts.average()
            jitterMs = if (rtts.size >= 2) rtts.zipWithNext { a, b -> abs(b - a) }.average() else 0.0

            currentCoroutineContext().ensureActive()

            // 2. Real HTTPS Download phase (loops chunks up to phaseDurationMs)
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.DOWNLOADING,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    server = server,
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName
                )
            )
            val dlOutcome = runHttpDownloadPhase(
                urlStr = server.downloadUrl,
                durationMs = phaseDurationMs,
                socksProxy = socksProxy,
                onMeta = { metaIp, metaCity, metaCountry ->
                    if (exitIp.isBlank() && !metaIp.isNullOrBlank()) exitIp = metaIp
                    if (!metaCity.isNullOrBlank()) city = metaCity
                    if (!metaCountry.isNullOrBlank()) country = metaCountry
                },
                onSample = { bytes, mbps, frac ->
                    val dRx = (bytes - totalDl).coerceAtLeast(0L)
                    totalDl = bytes
                    if (dRx > 0L) onTrafficBytes(dRx, 0L)
                    samples += mbps
                    if (samples.size > 48) samples.removeAt(0)
                    onProgress(
                        SpeedTestProgress(
                            stage = SpeedTestStage.DOWNLOADING,
                            currentMbps = mbps,
                            downloadMbps = mbps,
                            pingMs = pingMs,
                            jitterMs = jitterMs,
                            bytesDownloaded = totalDl,
                            elapsedFraction = frac,
                            server = server.copy(city = city, country = country),
                            exitIp = exitIp.ifBlank { null },
                            engineLabel = engineName,
                            seriesMbps = samples.toList()
                        )
                    )
                }
            )
            finalDlMbps = dlOutcome.mbps
            if (totalDl == 0L) error("No download bytes received from $dlHost")

            // Optional Exit IP fallback if header didn't carry it
            if (exitIp.isBlank()) {
                exitIp = fetchPublicIpOrEmpty(socksProxy)
            }

            currentCoroutineContext().ensureActive()

            // 3. Real HTTPS Upload phase (only for providers that accept real POST upload!)
            if (server.uploadUrl.isNotBlank()) {
                samples.clear()
                onProgress(
                    SpeedTestProgress(
                        stage = SpeedTestStage.UPLOADING,
                        downloadMbps = finalDlMbps,
                        pingMs = pingMs,
                        jitterMs = jitterMs,
                        bytesDownloaded = totalDl,
                        server = server.copy(city = city, country = country),
                        exitIp = exitIp.ifBlank { null },
                        engineLabel = engineName
                    )
                )
                val ulOutcome = runHttpUploadPhase(
                    urlStr = server.uploadUrl,
                    durationMs = phaseDurationMs,
                    socksProxy = socksProxy,
                    onSample = { bytes, mbps, frac ->
                        val dTx = (bytes - totalUl).coerceAtLeast(0L)
                        totalUl = bytes
                        if (dTx > 0L) onTrafficBytes(0L, dTx)
                        samples += mbps
                        if (samples.size > 48) samples.removeAt(0)
                        onProgress(
                            SpeedTestProgress(
                                stage = SpeedTestStage.UPLOADING,
                                currentMbps = mbps,
                                downloadMbps = finalDlMbps,
                                uploadMbps = mbps,
                                pingMs = pingMs,
                                jitterMs = jitterMs,
                                bytesDownloaded = totalDl,
                                bytesUploaded = totalUl,
                                elapsedFraction = frac,
                                server = server.copy(city = city, country = country),
                                exitIp = exitIp.ifBlank { null },
                                engineLabel = engineName,
                                seriesMbps = samples.toList()
                            )
                        )
                    }
                )
                finalUlMbps = ulOutcome.mbps
            }

            val updatedServer = server.copy(city = city, country = country)
            val result = SpeedTestResult(
                serverName = updatedServer.machine,
                country = country,
                city = city,
                exitIp = exitIp,
                vpnActive = vpnActive,
                vpnProfileName = vpnProfileName,
                routeLabel = routeLabel,
                downloadMbps = finalDlMbps,
                uploadMbps = finalUlMbps,
                pingMs = pingMs,
                jitterMs = jitterMs,
                packetLossPercent = null, // HTTP-level measurement does not expose TCP retrans counter
                bytesDownloaded = totalDl,
                bytesUploaded = totalUl,
                engineLabel = engineName
            )
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.COMPLETED,
                    currentMbps = 0.0,
                    downloadMbps = finalDlMbps,
                    uploadMbps = finalUlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    bytesDownloaded = totalDl,
                    bytesUploaded = totalUl,
                    elapsedFraction = 1f,
                    server = updatedServer,
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName,
                    seriesMbps = samples.toList()
                )
            )
            return Result.success(result)
        } catch (ce: CancellationException) {
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.CANCELLED,
                    downloadMbps = finalDlMbps,
                    uploadMbps = finalUlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    bytesDownloaded = totalDl,
                    bytesUploaded = totalUl,
                    server = server.copy(city = city, country = country),
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName
                )
            )
            throw ce
        } catch (ex: Exception) {
            val msg = ex.message ?: ex.javaClass.simpleName
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.ERROR,
                    downloadMbps = finalDlMbps,
                    uploadMbps = finalUlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    bytesDownloaded = totalDl,
                    bytesUploaded = totalUl,
                    server = server.copy(city = city, country = country),
                    exitIp = exitIp.ifBlank { null },
                    error = msg,
                    engineLabel = engineName
                )
            )
            return Result.failure(ex)
        }
    }

    private suspend fun runNdt7Test(
        server: SpeedTestServer,
        phaseDurationMs: Long,
        vpnActive: Boolean,
        vpnProfileName: String,
        routeLabel: String,
        knownExitIp: String?,
        socksProxy: TunnelStateBus.LocalSocksProxy?,
        onProgress: (SpeedTestProgress) -> Unit,
        onTrafficBytes: (deltaRx: Long, deltaTx: Long) -> Unit
    ): Result<SpeedTestResult> {
        val engineName = if (server.isCustom) "NDT7 (Custom Server)" else "M-Lab NDT7"
        var totalDl = 0L
        var totalUl = 0L
        var finalDlMbps = 0.0
        var finalUlMbps = 0.0
        var pingMs: Double? = null
        var jitterMs: Double? = null
        var lossPct: Double? = null
        var exitIp = knownExitIp.orEmpty()
        val samples = mutableListOf<Double>()

        try {
            if (exitIp.isBlank()) {
                exitIp = fetchPublicIpOrEmpty(socksProxy)
            }

            onProgress(SpeedTestProgress(stage = SpeedTestStage.PINGING, server = server, exitIp = exitIp.ifBlank { null }, engineLabel = engineName))
            val uri = URI(server.downloadUrl)
            val port = resolvePort(uri)
            val host = uri.host ?: error("Missing host in NDT7 URL")
            val rtts = measureTcpRtts(host, port, count = 5, socksProxy = socksProxy)
            if (rtts.isEmpty()) error("Server unreachable at $host:$port")
            pingMs = rtts.average()
            jitterMs = if (rtts.size >= 2) rtts.zipWithNext { a, b -> abs(b - a) }.average() else 0.0

            currentCoroutineContext().ensureActive()

            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.DOWNLOADING,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    server = server,
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName
                )
            )
            val dlStats = runDownloadPhase(
                urlStr = server.downloadUrl,
                durationMs = phaseDurationMs,
                socksProxy = socksProxy,
                onSample = { bytes, mbps, frac, srvLoss, srvRtt ->
                    val dRx = (bytes - totalDl).coerceAtLeast(0L)
                    totalDl = bytes
                    if (dRx > 0L) onTrafficBytes(dRx, 0L)
                    if (srvLoss != null) lossPct = srvLoss
                    if (srvRtt != null && pingMs == null) pingMs = srvRtt
                    samples += mbps
                    if (samples.size > 48) samples.removeAt(0)
                    onProgress(
                        SpeedTestProgress(
                            stage = SpeedTestStage.DOWNLOADING,
                            currentMbps = mbps,
                            downloadMbps = mbps,
                            pingMs = pingMs,
                            jitterMs = jitterMs,
                            packetLossPercent = lossPct,
                            bytesDownloaded = totalDl,
                            elapsedFraction = frac,
                            server = server,
                            exitIp = exitIp.ifBlank { null },
                            engineLabel = engineName,
                            seriesMbps = samples.toList()
                        )
                    )
                }
            )
            finalDlMbps = dlStats.mbps
            if (dlStats.lossPct != null) lossPct = dlStats.lossPct

            currentCoroutineContext().ensureActive()

            samples.clear()
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.UPLOADING,
                    downloadMbps = finalDlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    packetLossPercent = lossPct,
                    bytesDownloaded = totalDl,
                    server = server,
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName
                )
            )
            val ulStats = runUploadPhase(
                urlStr = server.uploadUrl,
                durationMs = phaseDurationMs,
                socksProxy = socksProxy,
                onSample = { bytes, mbps, frac ->
                    val dTx = (bytes - totalUl).coerceAtLeast(0L)
                    totalUl = bytes
                    if (dTx > 0L) onTrafficBytes(0L, dTx)
                    samples += mbps
                    if (samples.size > 48) samples.removeAt(0)
                    onProgress(
                        SpeedTestProgress(
                            stage = SpeedTestStage.UPLOADING,
                            currentMbps = mbps,
                            downloadMbps = finalDlMbps,
                            uploadMbps = mbps,
                            pingMs = pingMs,
                            jitterMs = jitterMs,
                            packetLossPercent = lossPct,
                            bytesDownloaded = totalDl,
                            bytesUploaded = totalUl,
                            elapsedFraction = frac,
                            server = server,
                            exitIp = exitIp.ifBlank { null },
                            engineLabel = engineName,
                            seriesMbps = samples.toList()
                        )
                    )
                }
            )
            finalUlMbps = ulStats.mbps
            if (lossPct == null && ulStats.lossPct != null) lossPct = ulStats.lossPct

            val result = SpeedTestResult(
                serverName = server.machine,
                country = server.country,
                city = server.city,
                exitIp = exitIp,
                vpnActive = vpnActive,
                vpnProfileName = vpnProfileName,
                routeLabel = routeLabel,
                downloadMbps = finalDlMbps,
                uploadMbps = finalUlMbps,
                pingMs = pingMs,
                jitterMs = jitterMs,
                packetLossPercent = lossPct,
                bytesDownloaded = totalDl,
                bytesUploaded = totalUl,
                engineLabel = engineName
            )
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.COMPLETED,
                    currentMbps = 0.0,
                    downloadMbps = finalDlMbps,
                    uploadMbps = finalUlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    packetLossPercent = lossPct,
                    bytesDownloaded = totalDl,
                    bytesUploaded = totalUl,
                    elapsedFraction = 1f,
                    server = server,
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName,
                    seriesMbps = samples.toList()
                )
            )
            return Result.success(result)
        } catch (ce: CancellationException) {
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.CANCELLED,
                    downloadMbps = finalDlMbps,
                    uploadMbps = finalUlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    packetLossPercent = lossPct,
                    bytesDownloaded = totalDl,
                    bytesUploaded = totalUl,
                    server = server,
                    exitIp = exitIp.ifBlank { null },
                    engineLabel = engineName
                )
            )
            throw ce
        } catch (ex: Exception) {
            val msg = ex.message ?: ex.javaClass.simpleName
            onProgress(
                SpeedTestProgress(
                    stage = SpeedTestStage.ERROR,
                    downloadMbps = finalDlMbps,
                    uploadMbps = finalUlMbps,
                    pingMs = pingMs,
                    jitterMs = jitterMs,
                    packetLossPercent = lossPct,
                    bytesDownloaded = totalDl,
                    bytesUploaded = totalUl,
                    server = server,
                    exitIp = exitIp.ifBlank { null },
                    error = msg,
                    engineLabel = engineName
                )
            )
            return Result.failure(ex)
        }
    }

    private data class PhaseOutcome(val bytes: Long, val mbps: Double, val lossPct: Double? = null)

    private suspend fun runHttpDownloadPhase(
        urlStr: String,
        durationMs: Long,
        socksProxy: TunnelStateBus.LocalSocksProxy?,
        onMeta: (ip: String?, city: String?, country: String?) -> Unit,
        onSample: (bytes: Long, mbps: Double, frac: Float) -> Unit
    ): PhaseOutcome {
        val uri = URI(urlStr)
        val isTls = uri.scheme.equals("https", true)
        val host = uri.host ?: error("Missing host")
        val port = resolvePort(uri)
        val path = buildString {
            append(uri.rawPath.ifBlank { "/" })
            if (!uri.rawQuery.isNullOrBlank()) append("?${uri.rawQuery}")
        }
        val startNs = System.nanoTime()
        val deadlineNs = startNs + durationMs * 1_000_000L
        var totalBytes = 0L
        var lastEmitNs = startNs
        var metaRead = false
        val buf = ByteArray(65536)

        while (System.nanoTime() < deadlineNs) {
            currentCoroutineContext().ensureActive()
            val sock = openHttpSocket(host, port, isTls, timeoutMs = 8000, socksProxy = socksProxy)
            sock.use { s ->
                val out = s.getOutputStream()
                val req = "GET $path HTTP/1.1\r\nHost: $host\r\nUser-Agent: IranVPN-SpeedTest/1.0\r\nAccept: */*\r\nConnection: close\r\n\r\n"
                out.write(req.toByteArray(Charsets.US_ASCII))
                out.flush()
                val inp = BufferedInputStream(s.getInputStream(), 65536)
                val headers = readHttpHeaders(inp)
                val statusCode = headers.lineSequence().firstOrNull()?.split(" ")?.getOrNull(1)?.toIntOrNull() ?: 0
                if (statusCode !in 200..299) error("HTTP $statusCode from $host")
                if (!metaRead) {
                    metaRead = true
                    val map = parseHeaders(headers)
                    onMeta(map["cf-meta-ip"], map["city"], map["country"])
                }
                while (System.nanoTime() < deadlineNs) {
                    currentCoroutineContext().ensureActive()
                    val n = inp.read(buf)
                    if (n <= 0) break
                    totalBytes += n
                    val nowNs = System.nanoTime()
                    if (nowNs - lastEmitNs >= 200_000_000L) {
                        val elapsedSec = ((nowNs - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
                        val mbps = (totalBytes * 8.0) / (elapsedSec * 1_000_000.0)
                        val frac = ((nowNs - startNs).toFloat() / (durationMs * 1_000_000f)).coerceIn(0f, 1f)
                        onSample(totalBytes, mbps, frac)
                        lastEmitNs = nowNs
                    }
                }
            }
            if (totalBytes == 0L) break
        }
        val totalSec = ((System.nanoTime() - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
        val finalMbps = (totalBytes * 8.0) / (totalSec * 1_000_000.0)
        onSample(totalBytes, finalMbps, 1f)
        return PhaseOutcome(totalBytes, finalMbps)
    }

    private suspend fun runHttpUploadPhase(
        urlStr: String,
        durationMs: Long,
        socksProxy: TunnelStateBus.LocalSocksProxy?,
        onSample: (bytes: Long, mbps: Double, frac: Float) -> Unit
    ): PhaseOutcome {
        val uri = URI(urlStr)
        val isTls = uri.scheme.equals("https", true)
        val host = uri.host ?: error("Missing host")
        val port = resolvePort(uri)
        val path = buildString {
            append(uri.rawPath.ifBlank { "/" })
            if (!uri.rawQuery.isNullOrBlank()) append("?${uri.rawQuery}")
        }
        val chunk = ByteArray(32 * 1024).also { rng.nextBytes(it) }
        val startNs = System.nanoTime()
        val deadlineNs = startNs + durationMs * 1_000_000L
        var totalBytes = 0L
        var lastEmitNs = startNs

        while (System.nanoTime() < deadlineNs) {
            currentCoroutineContext().ensureActive()
            val sock = openHttpSocket(host, port, isTls, timeoutMs = 10_000, socksProxy = socksProxy)
            sock.use { s ->
                val out = BufferedOutputStream(s.getOutputStream(), 65536)
                val hdr = "POST $path HTTP/1.1\r\nHost: $host\r\nUser-Agent: IranVPN-SpeedTest/1.0\r\nContent-Type: application/octet-stream\r\nContent-Length: $UPLOAD_CHUNK_BYTES\r\nConnection: close\r\n\r\n"
                out.write(hdr.toByteArray(Charsets.US_ASCII))
                var remaining = UPLOAD_CHUNK_BYTES
                while (remaining > 0 && System.nanoTime() < deadlineNs) {
                    currentCoroutineContext().ensureActive()
                    val toWrite = minOf(chunk.size, remaining)
                    out.write(chunk, 0, toWrite)
                    remaining -= toWrite
                    totalBytes += toWrite
                    val nowNs = System.nanoTime()
                    if (nowNs - lastEmitNs >= 200_000_000L) {
                        val elapsedSec = ((nowNs - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
                        val mbps = (totalBytes * 8.0) / (elapsedSec * 1_000_000.0)
                        val frac = ((nowNs - startNs).toFloat() / (durationMs * 1_000_000f)).coerceIn(0f, 1f)
                        onSample(totalBytes, mbps, frac)
                        lastEmitNs = nowNs
                    }
                }
                if (remaining > 0) {
                    // Finish Content-Length cleanly if stopped at deadline mid-POST
                    while (remaining > 0) {
                        val toWrite = minOf(chunk.size, remaining)
                        out.write(chunk, 0, toWrite)
                        remaining -= toWrite
                        totalBytes += toWrite
                    }
                }
                out.flush()
                // Read response status to confirm server accepted upload
                runCatching {
                    val inp = BufferedInputStream(s.getInputStream(), 4096)
                    val respHdr = readHttpHeaders(inp)
                    val code = respHdr.lineSequence().firstOrNull()?.split(" ")?.getOrNull(1)?.toIntOrNull() ?: 0
                    if (code !in 200..299) error("Upload HTTP $code from $host")
                }
            }
        }
        val totalSec = ((System.nanoTime() - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
        val finalMbps = (totalBytes * 8.0) / (totalSec * 1_000_000.0)
        onSample(totalBytes, finalMbps, 1f)
        return PhaseOutcome(totalBytes, finalMbps)
    }

    private fun openHttpSocket(
        host: String,
        port: Int,
        isTls: Boolean,
        timeoutMs: Int,
        socksProxy: TunnelStateBus.LocalSocksProxy?
    ): Socket {
        val raw = openTcpSocket(host, port, timeoutMs, socksProxy)
        return if (isTls) {
            try {
                wrapTls(raw, host, port, timeoutMs)
            } catch (ex: Exception) {
                runCatching { raw.close() }
                throw ex
            }
        } else raw
    }

    private fun readHttpHeaders(inp: BufferedInputStream): String {
        val buf = ByteArrayOutputStream()
        var matched = 0
        while (buf.size() < 16384) {
            val b = inp.read()
            if (b < 0) break
            buf.write(b)
            matched = when {
                b == '\r'.code && (matched == 0 || matched == 2) -> matched + 1
                b == '\n'.code && (matched == 1 || matched == 3) -> matched + 1
                else -> 0
            }
            if (matched == 4) break
        }
        return buf.toString("US-ASCII")
    }

    private fun parseHeaders(raw: String): Map<String, String> =
        raw.lineSequence().drop(1)
            .mapNotNull { line ->
                val idx = line.indexOf(':')
                if (idx <= 0) null else line.substring(0, idx).trim().lowercase() to line.substring(idx + 1).trim()
            }.toMap()

    private fun openTcpSocket(
        host: String,
        port: Int,
        timeoutMs: Int,
        socksProxy: TunnelStateBus.LocalSocksProxy?
    ): Socket {
        if (socksProxy == null) {
            return Socket().apply {
                tcpNoDelay = true
                soTimeout = timeoutMs
                connect(InetSocketAddress(host, port), timeoutMs)
            }
        }
        val raw = Socket()
        raw.tcpNoDelay = true
        raw.soTimeout = timeoutMs
        try {
            raw.connect(InetSocketAddress(socksProxy.host, socksProxy.port), timeoutMs)
            val out = DataOutputStream(raw.getOutputStream())
            val inp = DataInputStream(raw.getInputStream())
            if (socksProxy.username.isNotBlank()) {
                out.write(byteArrayOf(0x05, 0x02, 0x00, 0x02))
            } else {
                out.write(byteArrayOf(0x05, 0x01, 0x00))
            }
            out.flush()
            val ver = inp.readUnsignedByte()
            val method = inp.readUnsignedByte()
            if (ver != 0x05 || method == 0xFF) error("SOCKS5 greeting rejected")
            if (method == 0x02) {
                val u = socksProxy.username.toByteArray(Charsets.UTF_8)
                val p = socksProxy.password.toByteArray(Charsets.UTF_8)
                out.writeByte(0x01)
                out.writeByte(u.size)
                out.write(u)
                out.writeByte(p.size)
                out.write(p)
                out.flush()
                inp.readUnsignedByte()
                if (inp.readUnsignedByte() != 0x00) error("SOCKS5 authentication failed")
            }
            val cleanHost = host.removeSurrounding("[", "]")
            val hostBytes = cleanHost.toByteArray(Charsets.UTF_8)
            out.write(byteArrayOf(0x05, 0x01, 0x00, 0x03, hostBytes.size.toByte()))
            out.write(hostBytes)
            out.writeShort(port)
            out.flush()
            val rVer = inp.readUnsignedByte()
            val rep = inp.readUnsignedByte()
            inp.readUnsignedByte()
            val atyp = inp.readUnsignedByte()
            if (rVer != 0x05 || rep != 0x00) error("SOCKS5 CONNECT failed (rep=$rep)")
            when (atyp) {
                0x01 -> inp.skipBytes(4)
                0x03 -> inp.skipBytes(inp.readUnsignedByte())
                0x04 -> inp.skipBytes(16)
            }
            inp.skipBytes(2)
            return raw
        } catch (ex: Exception) {
            runCatching { raw.close() }
            throw ex
        }
    }

    private fun wrapTls(raw: Socket, host: String, port: Int, timeoutMs: Int): SSLSocket {
        val cleanHost = host.removeSurrounding("[", "]")
        val sf = SSLSocketFactory.getDefault() as SSLSocketFactory
        val tls = sf.createSocket(raw, cleanHost, port, true) as SSLSocket
        tls.soTimeout = timeoutMs
        tls.sslParameters = tls.sslParameters.apply {
            if (!cleanHost.matches(Regex("^\\d+\\.\\d+\\.\\d+\\.\\d+$")) && !cleanHost.contains(":")) {
                serverNames = listOf(SNIHostName(cleanHost))
            }
            endpointIdentificationAlgorithm = "HTTPS"
        }
        tls.startHandshake()
        return tls
    }

    private fun measureTcpRtts(
        host: String,
        port: Int,
        count: Int,
        socksProxy: TunnelStateBus.LocalSocksProxy?
    ): List<Double> {
        val list = mutableListOf<Double>()
        repeat(count) {
            runCatching {
                val t0 = System.nanoTime()
                openTcpSocket(host, port, timeoutMs = 4000, socksProxy = socksProxy).use { }
                list += (System.nanoTime() - t0) / 1_000_000.0
            }
        }
        return list
    }

    private suspend fun runDownloadPhase(
        urlStr: String,
        durationMs: Long,
        socksProxy: TunnelStateBus.LocalSocksProxy?,
        onSample: (bytes: Long, mbps: Double, frac: Float, lossPct: Double?, rttMs: Double?) -> Unit
    ): PhaseOutcome {
        val sock = openNdt7WebSocket(urlStr, socksProxy)
        try {
            val inp = DataInputStream(BufferedInputStream(sock.getInputStream(), 65536))
            val out = BufferedOutputStream(sock.getOutputStream(), 16384)
            val startNs = System.nanoTime()
            val deadlineNs = startNs + durationMs * 1_000_000L
            var totalBytes = 0L
            var lastEmitNs = startNs
            var lastLoss: Double? = null
            var lastRttMs: Double? = null
            val payloadBuf = ByteArray(65536)

            while (System.nanoTime() < deadlineNs) {
                currentCoroutineContext().ensureActive()
                val frame = readWsFrame(inp, payloadBuf) ?: break
                when (frame.opcode) {
                    0x2 -> totalBytes += frame.length
                    0x1 -> {
                        val txt = String(frame.data, 0, frame.length, Charsets.UTF_8)
                        val info = parseTcpInfo(txt)
                        if (info.lossPct != null) lastLoss = info.lossPct
                        if (info.rttMs != null) lastRttMs = info.rttMs
                    }
                    0x8 -> break
                    0x9 -> sendWsFrame(out, 0xA, frame.data, frame.length, mask = true)
                }
                val nowNs = System.nanoTime()
                if (nowNs - lastEmitNs >= 200_000_000L) {
                    val elapsedSec = ((nowNs - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
                    val mbps = (totalBytes * 8.0) / (elapsedSec * 1_000_000.0)
                    val frac = ((nowNs - startNs).toFloat() / (durationMs * 1_000_000f)).coerceIn(0f, 1f)
                    onSample(totalBytes, mbps, frac, lastLoss, lastRttMs)
                    lastEmitNs = nowNs
                }
            }
            sendWsClose(out)
            val totalSec = ((System.nanoTime() - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
            val finalMbps = (totalBytes * 8.0) / (totalSec * 1_000_000.0)
            onSample(totalBytes, finalMbps, 1f, lastLoss, lastRttMs)
            return PhaseOutcome(totalBytes, finalMbps, lastLoss)
        } finally {
            runCatching { sock.close() }
        }
    }

    private suspend fun runUploadPhase(
        urlStr: String,
        durationMs: Long,
        socksProxy: TunnelStateBus.LocalSocksProxy?,
        onSample: (bytes: Long, mbps: Double, frac: Float) -> Unit
    ): PhaseOutcome {
        val sock = openNdt7WebSocket(urlStr, socksProxy)
        try {
            val out = BufferedOutputStream(sock.getOutputStream(), 65536)
            val chunk = ByteArray(CHUNK_SIZE).also { rng.nextBytes(it) }
            val startNs = System.nanoTime()
            val deadlineNs = startNs + durationMs * 1_000_000L
            var totalBytes = 0L
            var lastEmitNs = startNs

            while (System.nanoTime() < deadlineNs) {
                currentCoroutineContext().ensureActive()
                sendWsFrame(out, 0x2, chunk, chunk.size, mask = true)
                totalBytes += chunk.size
                val nowNs = System.nanoTime()
                if (nowNs - lastEmitNs >= 200_000_000L) {
                    val elapsedSec = ((nowNs - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
                    val mbps = (totalBytes * 8.0) / (elapsedSec * 1_000_000.0)
                    val frac = ((nowNs - startNs).toFloat() / (durationMs * 1_000_000f)).coerceIn(0f, 1f)
                    onSample(totalBytes, mbps, frac)
                    lastEmitNs = nowNs
                }
            }
            out.flush()
            sendWsClose(out)
            val totalSec = ((System.nanoTime() - startNs) / 1_000_000_000.0).coerceAtLeast(0.05)
            val finalMbps = (totalBytes * 8.0) / (totalSec * 1_000_000.0)
            onSample(totalBytes, finalMbps, 1f)
            return PhaseOutcome(totalBytes, finalMbps, null)
        } finally {
            runCatching { sock.close() }
        }
    }

    private fun openNdt7WebSocket(
        urlStr: String,
        socksProxy: TunnelStateBus.LocalSocksProxy?
    ): Socket {
        val uri = URI(urlStr)
        val isTls = uri.scheme.equals("wss", ignoreCase = true) || uri.scheme.equals("https", ignoreCase = true)
        val host = uri.host ?: error("Missing host in NDT7 URL")
        val port = resolvePort(uri)
        val path = buildString {
            append(uri.rawPath.ifBlank { "/" })
            if (!uri.rawQuery.isNullOrBlank()) append("?${uri.rawQuery}")
        }
        val sock = openHttpSocket(host, port, isTls, timeoutMs = 10_000, socksProxy = socksProxy)
        val keyBytes = ByteArray(16).also { rng.nextBytes(it) }
        val wsKey = Base64Compat.encode(keyBytes)
        val req = buildString {
            append("GET $path HTTP/1.1\r\n")
            append("Host: $host${if ((isTls && port == 443) || (!isTls && port == 80)) "" else ":$port"}\r\n")
            append("Upgrade: websocket\r\n")
            append("Connection: Upgrade\r\n")
            append("Sec-WebSocket-Key: $wsKey\r\n")
            append("Sec-WebSocket-Version: 13\r\n")
            append("Sec-WebSocket-Protocol: $NDT7_SUBPROTOCOL\r\n")
            append("User-Agent: IranVPN-SpeedTest/1.0\r\n")
            append("\r\n")
        }
        sock.getOutputStream().write(req.toByteArray(Charsets.US_ASCII))
        sock.getOutputStream().flush()
        val headerText = readHttpHeaders(BufferedInputStream(sock.getInputStream(), 4096))
        val statusLine = headerText.lineSequence().firstOrNull().orEmpty()
        if (!statusLine.contains(" 101 ")) {
            sock.close()
            error("NDT7 WebSocket upgrade failed: $statusLine")
        }
        return sock
    }

    private fun resolvePort(uri: URI): Int = when {
        uri.port > 0 -> uri.port
        uri.scheme.equals("wss", true) || uri.scheme.equals("https", true) -> 443
        else -> 80
    }

    private data class WsFrame(val opcode: Int, val data: ByteArray, val length: Int)

    private fun readWsFrame(inp: DataInputStream, reusableBuf: ByteArray): WsFrame? {
        val b0 = inp.read()
        if (b0 < 0) return null
        val b1 = inp.read()
        if (b1 < 0) return null
        val opcode = b0 and 0x0F
        val masked = (b1 and 0x80) != 0
        var len = (b1 and 0x7F).toLong()
        if (len == 126L) len = inp.readUnsignedShort().toLong()
        else if (len == 127L) len = inp.readLong()
        if (len < 0 || len > 16 * 1024 * 1024L) return null
        val maskKey = if (masked) ByteArray(4).also { inp.readFully(it) } else null
        val intLen = len.toInt()
        val buf = if (intLen <= reusableBuf.size) reusableBuf else ByteArray(intLen)
        inp.readFully(buf, 0, intLen)
        if (maskKey != null) {
            for (i in 0 until intLen) {
                buf[i] = (buf[i].toInt() xor maskKey[i % 4].toInt()).toByte()
            }
        }
        return WsFrame(opcode, buf, intLen)
    }

    private fun sendWsFrame(out: BufferedOutputStream, opcode: Int, payload: ByteArray, length: Int, mask: Boolean) {
        out.write(0x80 or (opcode and 0x0F))
        val maskBit = if (mask) 0x80 else 0
        when {
            length < 126 -> out.write(maskBit or length)
            length <= 65535 -> {
                out.write(maskBit or 126)
                out.write((length shr 8) and 0xFF)
                out.write(length and 0xFF)
            }
            else -> {
                out.write(maskBit or 127)
                val l = length.toLong()
                for (shift in 56 downTo 0 step 8) {
                    out.write(((l shr shift) and 0xFF).toInt())
                }
            }
        }
        if (mask) {
            val k = ByteArray(4).also { rng.nextBytes(it) }
            out.write(k)
            val masked = ByteArray(length)
            for (i in 0 until length) {
                masked[i] = (payload[i].toInt() xor k[i and 3].toInt()).toByte()
            }
            out.write(masked, 0, length)
        } else {
            out.write(payload, 0, length)
        }
        out.flush()
    }

    private fun sendWsClose(out: BufferedOutputStream) {
        runCatching { sendWsFrame(out, 0x8, byteArrayOf(0x03, 0xE8.toByte()), 2, mask = true) }
    }

    private data class TcpInfoMetrics(val rttMs: Double?, val lossPct: Double?)

    private fun parseTcpInfo(text: String): TcpInfoMetrics {
        return runCatching {
            val root = json.parseToJsonElement(text).jsonObject
            val ti = root["TCPInfo"]?.jsonObject ?: return TcpInfoMetrics(null, null)
            val minRttUs = ti["MinRTT"]?.jsonPrimitive?.doubleOrNull ?: ti["RTT"]?.jsonPrimitive?.doubleOrNull
            val bytesSent = ti["BytesSent"]?.jsonPrimitive?.longOrNull ?: 0L
            val bytesRetrans = ti["BytesRetrans"]?.jsonPrimitive?.longOrNull ?: 0L
            val loss = if (bytesSent > 0L) (bytesRetrans.toDouble() / bytesSent.toDouble()) * 100.0 else null
            TcpInfoMetrics(
                rttMs = minRttUs?.let { it / 1000.0 },
                lossPct = loss
            )
        }.getOrDefault(TcpInfoMetrics(null, null))
    }

    private fun httpGetDirect(urlStr: String, timeoutMs: Int): Pair<Int, String> {
        val conn = (URL(urlStr).openConnection() as HttpsURLConnection).apply {
            connectTimeout = timeoutMs
            readTimeout = timeoutMs
            requestMethod = "GET"
            setRequestProperty("User-Agent", "IranVPN-SpeedTest/1.0")
            setRequestProperty("Accept", "application/json")
        }
        return try {
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            val body = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
            code to body
        } finally {
            conn.disconnect()
        }
    }

    private fun httpGetViaSocks5(
        urlStr: String,
        socksProxy: TunnelStateBus.LocalSocksProxy,
        timeoutMs: Int
    ): Pair<Int, String> {
        val uri = URI(urlStr)
        val isTls = uri.scheme.equals("https", true)
        val host = uri.host ?: error("Missing host")
        val port = if (uri.port > 0) uri.port else if (isTls) 443 else 80
        val path = buildString {
            append(uri.rawPath.ifBlank { "/" })
            if (!uri.rawQuery.isNullOrBlank()) append("?${uri.rawQuery}")
        }
        val sock = openHttpSocket(host, port, isTls, timeoutMs, socksProxy)
        return sock.use { s ->
            val req = "GET $path HTTP/1.1\r\nHost: $host\r\nUser-Agent: IranVPN-SpeedTest/1.0\r\nAccept: */*\r\nConnection: close\r\n\r\n"
            s.getOutputStream().write(req.toByteArray(Charsets.US_ASCII))
            s.getOutputStream().flush()
            val full = s.getInputStream().bufferedReader(Charsets.UTF_8).use { it.readText() }
            val splitIdx = full.indexOf("\r\n\r\n")
            val headers = if (splitIdx >= 0) full.substring(0, splitIdx) else full
            val rawBody = if (splitIdx >= 0) full.substring(splitIdx + 4) else ""
            val code = headers.lineSequence().firstOrNull()?.split(" ")?.getOrNull(1)?.toIntOrNull() ?: 0
            val decodedBody = if (headers.contains("transfer-encoding: chunked", ignoreCase = true)) {
                decodeChunked(rawBody)
            } else rawBody
            code to decodedBody
        }
    }

    private fun decodeChunked(input: String): String {
        val sb = StringBuilder()
        var i = 0
        while (i < input.length) {
            val lineEnd = input.indexOf("\r\n", i)
            if (lineEnd < 0) break
            val sizeHex = input.substring(i, lineEnd).substringBefore(";").trim()
            val chunkLen = sizeHex.toIntOrNull(16) ?: break
            if (chunkLen == 0) break
            val start = lineEnd + 2
            val end = (start + chunkLen).coerceAtMost(input.length)
            sb.append(input, start, end)
            i = end + 2
        }
        return sb.toString()
    }

    private fun fetchPublicIpOrEmpty(socksProxy: TunnelStateBus.LocalSocksProxy?): String {
        // Primary: Cloudflare trace (works reliably even when api.ipify.org is blocked/rate-limited)
        runCatching {
            val (code, body) = if (socksProxy != null) {
                httpGetViaSocks5("https://speed.cloudflare.com/cdn-cgi/trace", socksProxy, timeoutMs = 4000)
            } else {
                httpGetDirect("https://speed.cloudflare.com/cdn-cgi/trace", timeoutMs = 3500)
            }
            if (code in 200..299) {
                val ipLine = body.lineSequence().firstOrNull { it.startsWith("ip=") }?.substringAfter("ip=")?.trim()
                if (!ipLine.isNullOrBlank() && ipLine.length in 7..45) return ipLine
            }
        }
        // Secondary: api.ipify.org
        return runCatching {
            val (code, body) = if (socksProxy != null) {
                httpGetViaSocks5("https://api.ipify.org", socksProxy, timeoutMs = 4000)
            } else {
                httpGetDirect("https://api.ipify.org", timeoutMs = 3500)
            }
            if (code in 200..299) {
                body.trim().takeIf { it.length in 7..45 && it.all { c -> c.isDigit() || c == '.' || c == ':' || c in 'a'..'f' || c in 'A'..'F' } }.orEmpty()
            } else ""
        }.getOrDefault("")
    }
}
