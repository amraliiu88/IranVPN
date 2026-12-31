package org.omnitunnel.vpn.update

import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.util.Base64
import androidx.core.content.FileProvider
import kotlinx.coroutines.*
import kotlinx.serialization.decodeFromString
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import org.omnitunnel.vpn.BuildConfig
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.InputStream
import java.net.URI
import java.security.MessageDigest
import javax.net.ssl.HttpsURLConnection

internal enum class UpdateStage { IDLE, CHECKING, AVAILABLE, DOWNLOADING, READY, CURRENT, ERROR }
internal data class UpdateState(val stage: UpdateStage = UpdateStage.IDLE, val version: String = "", val percent: Int = 0)
internal data class UpdateSettings(val enabled: Boolean = true, val autoDownload: Boolean = true, val prerelease: Boolean = false)

internal class UpdateRepository private constructor(private val app: Context) {
    private val prefs = app.getSharedPreferences("verified_updates_v1", Context.MODE_PRIVATE)
    private val settingsFlow = MutableStateFlow(UpdateSettings(prefs.getBoolean("enabled", true), prefs.getBoolean("download", true), prefs.getBoolean("prerelease", false)))
    val settings = settingsFlow.asStateFlow()
    private val statusFlow = MutableStateFlow(UpdateState())
    val status = statusFlow.asStateFlow()
    private val lock = Mutex()
    private data class Candidate(val release: GitRelease, val manifest: UpdateManifest, val asset: SignedAsset)
    private var candidate: Candidate? = null
    private val root get() = File(app.filesDir, "verified_updates")

    fun setSettings(value: UpdateSettings) {
        val old = settingsFlow.value
        settingsFlow.value = value
        prefs.edit().putBoolean("enabled", value.enabled).putBoolean("download", value.autoDownload).putBoolean("prerelease", value.prerelease).apply()
        if (old != value) prefs.edit().remove("last_attempt").apply()
        UpdateCheckJob.schedule(app, value.enabled)
    }
    suspend fun check(automatic: Boolean) = withContext(Dispatchers.IO) {
        lock.withLock {
            if (automatic && (!settingsFlow.value.enabled || (statusFlow.value.stage != UpdateStage.IDLE && System.currentTimeMillis() - prefs.getLong("last_attempt", 0) in 0 until CHECK_INTERVAL))) return@withLock
            prefs.edit().putLong("last_attempt", System.currentTimeMillis()).apply()
            statusFlow.value = UpdateState(UpdateStage.CHECKING)
            try {
                val release = UpdateTrust.selectRelease(UpdateTrust.json.decodeFromString<List<GitRelease>>(read(UpdateTrust.API, false, 8 * 1024 * 1024).decodeToString()), BuildConfig.VERSION_NAME, settingsFlow.value.prerelease)
                if (release == null) { candidate = null; statusFlow.value = UpdateState(UpdateStage.CURRENT); return@withLock }
                val metadata = UpdateTrust.requireGitAsset(release, UpdateTrust.MANIFEST)
                val signature = UpdateTrust.requireGitAsset(release, UpdateTrust.SIGNATURE)
                require(metadata.size <= 262144 && signature.size <= 8192)
                val bytes = read(metadata.browser_download_url, true, 262144)
                val signatureBytes = read(signature.browser_download_url, true, 8192)
                require(bytes.size.toLong() == metadata.size && signatureBytes.size.toLong() == signature.size)
                val manifest = UpdateTrust.validateManifest(bytes, Base64.decode(signatureBytes, Base64.DEFAULT), Base64.decode(UpdateTrust.PUBLIC_KEY, Base64.DEFAULT), release, BuildConfig.VERSION_NAME, installedCode())
                val chosen = Candidate(release, manifest, UpdateTrust.selectAndroidAsset(manifest, release, Build.SUPPORTED_ABIS.toList()))
                require(!manifest.prerelease || settingsFlow.value.prerelease)
                candidate = chosen
                val file = target(chosen)
                if (file.exists() && runCatching { verifyFile(file, chosen) }.getOrDefault(false)) {
                    statusFlow.value = UpdateState(UpdateStage.READY, manifest.version, 100)
                } else {
                    statusFlow.value = UpdateState(UpdateStage.AVAILABLE, manifest.version)
                    val cm = app.getSystemService(ConnectivityManager::class.java)
                    if (settingsFlow.value.enabled && settingsFlow.value.autoDownload && cm?.isActiveNetworkMetered == false) downloadLocked(chosen, automatic = true)
                }
            } catch (e: CancellationException) { statusFlow.value = UpdateState(UpdateStage.IDLE); throw e }
            catch (_: Exception) { candidate = null; statusFlow.value = UpdateState(UpdateStage.ERROR) }
        }
    }
    suspend fun download() = withContext(Dispatchers.IO) {
        lock.withLock {
            val chosen = candidate ?: return@withLock
            if (chosen.manifest.prerelease && !settingsFlow.value.prerelease) { statusFlow.value = UpdateState(UpdateStage.IDLE); return@withLock }
            try { downloadLocked(chosen, automatic = false) } catch(e: CancellationException) { statusFlow.value = UpdateState(UpdateStage.AVAILABLE, chosen.manifest.version); throw e }
            catch(_: Exception) { statusFlow.value = UpdateState(UpdateStage.ERROR, chosen.manifest.version) }
        }
    }
    private fun target(chosen: Candidate): File = File(File(root, chosen.manifest.version), chosen.asset.name)
    private suspend fun downloadLocked(chosen: Candidate, automatic: Boolean) {
        val file = target(chosen)
        file.parentFile!!.mkdirs()
        if (file.exists() && verifyFile(file, chosen)) { statusFlow.value = UpdateState(UpdateStage.READY, chosen.manifest.version, 100); return }
        require(root.usableSpace > chosen.asset.size + 16L * 1024 * 1024)
        val temporary = File.createTempFile("download-", ".part.apk", file.parentFile)
        try {
            statusFlow.value = UpdateState(UpdateStage.DOWNLOADING, chosen.manifest.version)
            val metadata = UpdateTrust.requireGitAsset(chosen.release, chosen.asset.name)
            request(metadata.browser_download_url, true) { input ->
                FileOutputStream(temporary).use { out ->
                    val buf = ByteArray(65536); var total = 0L
                    while (true) {
                        currentCoroutineContext().ensureActive()
                        if (automatic && (!settingsFlow.value.enabled || !settingsFlow.value.autoDownload || app.getSystemService(ConnectivityManager::class.java)?.isActiveNetworkMetered != false)) throw CancellationException("Auto download disabled or metered")
                        if (chosen.manifest.prerelease && !settingsFlow.value.prerelease) throw CancellationException("Prerelease channel disabled")
                        val count = input.read(buf); if (count < 0) break
                        total += count; require(total <= chosen.asset.size)
                        out.write(buf, 0, count)
                        statusFlow.value = UpdateState(UpdateStage.DOWNLOADING, chosen.manifest.version, (total * 100 / chosen.asset.size).toInt())
                    }
                    require(total == chosen.asset.size); out.fd.sync()
                }
            }
            require(verifyFile(temporary, chosen))
            if (file.exists() && !file.delete()) error("Could not replace invalid cached APK")
            require(temporary.renameTo(file)); require(verifyFile(file, chosen))
            statusFlow.value = UpdateState(UpdateStage.READY, chosen.manifest.version, 100)
        } finally { temporary.delete() }
    }
    private fun installedCode(): Long = versionCode(app.packageManager.getPackageInfo(app.packageName, 0))
    @Suppress("DEPRECATION") private fun versionCode(info: PackageInfo): Long = if (Build.VERSION.SDK_INT >= 28) info.longVersionCode else info.versionCode.toLong()
    @Suppress("DEPRECATION") private fun signerSet(info: PackageInfo): Set<String> {
        val signers = if (Build.VERSION.SDK_INT >= 28) info.signingInfo?.apkContentsSigners else info.signatures
        return signers?.map { sha256(it.toByteArray()) }?.toSet().orEmpty()
    }
    private fun sha256(bytes: ByteArray) = hex(MessageDigest.getInstance("SHA-256").digest(bytes))
    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02x".format(it.toInt() and 255) }
    @Suppress("DEPRECATION") private fun verifyFile(file: File, chosen: Candidate): Boolean {
        if (!file.isFile || file.length() != chosen.asset.size) return false
        val hash = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input -> val b = ByteArray(65536); while (true) { val n = input.read(b); if (n < 0) break; hash.update(b, 0, n) } }
        if (!hex(hash.digest()).equals(chosen.asset.sha256, ignoreCase = true)) return false
        val pm = app.packageManager
        val flags = if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else PackageManager.GET_SIGNATURES
        val archive = pm.getPackageArchiveInfo(file.absolutePath, flags) ?: return false
        val installed = pm.getPackageInfo(app.packageName, flags)
        val expected = signerSet(installed)
        return archive.packageName == app.packageName && archive.versionName == chosen.manifest.version &&
                versionCode(archive) == chosen.manifest.versionCode && versionCode(archive) > versionCode(installed) && expected.isNotEmpty() && signerSet(archive) == expected
    }
    suspend fun installIntent(): Intent? = withContext(Dispatchers.IO) {
        lock.withLock {
            val chosen = candidate ?: return@withLock null
            if (chosen.manifest.prerelease && !settingsFlow.value.prerelease) return@withLock null
            val file = target(chosen)
            if (!runCatching { verifyFile(file, chosen) }.getOrDefault(false)) { statusFlow.value = UpdateState(UpdateStage.ERROR); return@withLock null }
            if (Build.VERSION.SDK_INT >= 26 && !app.packageManager.canRequestPackageInstalls()) return@withLock Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + app.packageName))
            Intent(Intent.ACTION_VIEW).setDataAndType(FileProvider.getUriForFile(app, app.packageName + ".verifiedupdates", file), "application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
    }
    private suspend fun read(url: String, asset: Boolean, limit: Int): ByteArray = request(url, asset) { input ->
        val out = ByteArrayOutputStream(); val buf = ByteArray(8192)
        while (true) { currentCoroutineContext().ensureActive(); val n = input.read(buf); if (n < 0) break; require(out.size() + n <= limit); out.write(buf, 0, n) }
        out.toByteArray()
    }
    private suspend fun <T> request(url: String, asset: Boolean, consume: suspend (InputStream) -> T): T {
        val initial = URI(url); var uri = initial
        require(initial.scheme == "https" && (if (asset) initial.host == "github.com" else url == UpdateTrust.API))
        repeat(6) {
            currentCoroutineContext().ensureActive()
            val c = uri.toURL().openConnection() as HttpsURLConnection
            c.instanceFollowRedirects = false; c.connectTimeout = 15000; c.readTimeout = 20000
            c.setRequestProperty("User-Agent", "IranVPN verified updater")
            if (!asset) c.setRequestProperty("Accept", "application/vnd.github+json")
            try {
                val code = c.responseCode
                if (code in listOf(301,302,303,307,308)) {
                    require(asset); val redirect = uri.resolve(requireNotNull(c.getHeaderField("Location")))
                    require(UpdateTrust.isAllowedRedirect(initial, redirect)); uri = redirect
                } else { require(code == 200); return c.inputStream.use { consume(it) } }
            } finally { c.disconnect() }
        }
        error("Too many redirects")
    }
    companion object {
        const val CHECK_INTERVAL = 6L * 60 * 60 * 1000
        @Volatile private var instance: UpdateRepository? = null
        fun get(context: Context): UpdateRepository = instance ?: synchronized(this) { instance ?: UpdateRepository(context.applicationContext).also { instance = it } }
    }
}
