package org.omnitunnel.core.security

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import org.omnitunnel.core.model.Ipv6Mode
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.Subscription
import org.omnitunnel.core.model.VpnProfile
import java.io.File
import java.io.FileOutputStream

@Serializable
data class AppPreferences(
    val language: String = "en", // "en" default, "fa" selectable in Settings
    val themeMode: String = "dark", // "dark" (OLED #000000 default), "system", "light"
    val matteLowPowerMode: Boolean = false,
    val reduceMotion: Boolean = false,
    val autoConnectOnLaunch: Boolean = false,
    val autoReconnect: Boolean = true,
    val autoFailoverProxy: Boolean = true,
    val killSwitchHold: Boolean = true,
    val globalDns: String = "1.1.1.1,9.9.9.9",
    val globalMtu: Int = 1420,
    val ipv6Mode: Ipv6Mode = Ipv6Mode.BLOCK_LEAK,
    val bypassLan: Boolean = false,
    val splitTunnelMode: SplitTunnelMode = SplitTunnelMode.DISABLED,
    val splitTunnelApps: Set<String> = emptySet(),
    val selectedProfileId: String? = null,
    val preferredTelegramProxyId: String? = null,
    val strictTlsDefault: Boolean = true,
    val redactDiagnostics: Boolean = true,
    val mlabConsentGiven: Boolean = false,
    val speedTestCustomServer: String = "",
    val speedTestHistory: List<org.omnitunnel.core.model.SpeedTestResult> = emptyList()
)

@Serializable
private data class EncryptedVault(
    val version: Int = 1,
    val profiles: List<VpnProfile> = emptyList(),
    val subscriptions: List<Subscription> = emptyList(),
    val preferences: AppPreferences = AppPreferences()
)

/**
 * Stores all profiles, subscriptions, and preferences inside noBackupFilesDir encrypted with
 * Android Keystore AES-256-GCM. Writes atomically via temp file + fsync + rename.
 */
class EncryptedVaultStore(
    context: Context,
    private val crypto: KeystoreCrypto = KeystoreCrypto()
) {
    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    private val vaultDir = File(context.noBackupFilesDir, "vault").apply { mkdirs() }
    private val vaultFile = File(vaultDir, "omnitunnel.enc")
    private val backupFile = File(vaultDir, "omnitunnel.enc.bak")

    private var cached: EncryptedVault? = null

    fun exists(): Boolean = vaultFile.exists() || backupFile.exists()

    suspend fun load(): VaultSnapshot = withContext(Dispatchers.IO) {
        synchronized(this@EncryptedVaultStore) {
            cached?.let { return@withContext it.toSnapshot() }
            if (!vaultFile.exists() && !backupFile.exists()) {
                val empty = EncryptedVault()
                cached = empty
                return@withContext empty.toSnapshot()
            }
            val primaryLoaded = if (vaultFile.exists()) {
                runCatching {
                    val plain = crypto.decrypt(vaultFile.readBytes())
                    json.decodeFromString<EncryptedVault>(String(plain, Charsets.UTF_8))
                }.getOrNull()
            } else null

            val loaded = primaryLoaded ?: if (backupFile.exists()) {
                runCatching {
                    val plain = crypto.decrypt(backupFile.readBytes())
                    json.decodeFromString<EncryptedVault>(String(plain, Charsets.UTF_8))
                }.getOrNull()
            } else null

            val resolved = if (loaded != null) {
                loaded
            } else {
                // Preserve unreadable vault aside rather than silently overwriting user data!
                if (vaultFile.exists()) {
                    val aside = File(vaultDir, "omnitunnel.enc.corrupt.${System.currentTimeMillis()}")
                    runCatching { vaultFile.copyTo(aside, overwrite = true) }
                }
                EncryptedVault()
            }
            cached = resolved
            resolved.toSnapshot()
        }
    }

    suspend fun saveProfiles(profiles: List<VpnProfile>) = update { it.copy(profiles = profiles) }

    suspend fun saveSubscriptions(subs: List<Subscription>) = update { it.copy(subscriptions = subs) }

    suspend fun savePreferences(prefs: AppPreferences) = update { it.copy(preferences = prefs) }

    suspend fun wipeAll() = withContext(Dispatchers.IO) {
        synchronized(this@EncryptedVaultStore) {
            cached = EncryptedVault()
            if (vaultFile.exists()) vaultFile.delete()
        }
    }

    suspend fun exportBackupJson(): String = withContext(Dispatchers.IO) {
        synchronized(this@EncryptedVaultStore) {
            val current = cached ?: EncryptedVault()
            Json { prettyPrint = true; encodeDefaults = true }.encodeToString(current)
        }
    }

    suspend fun importBackupJson(rawJson: String): Result<VaultSnapshot> = withContext(Dispatchers.IO) {
        runCatching {
            val decoded = json.decodeFromString<EncryptedVault>(rawJson)
            synchronized(this@EncryptedVaultStore) {
                val plain = json.encodeToString(decoded).toByteArray(Charsets.UTF_8)
                val encrypted = crypto.encrypt(plain)
                val tmp = File(vaultDir, "omnitunnel.enc.tmp")
                FileOutputStream(tmp).use { out ->
                    out.write(encrypted)
                    out.fd.sync()
                }
                tmp.setReadable(false, false)
                tmp.setReadable(true, true)
                tmp.setWritable(false, false)
                tmp.setWritable(true, true)
                if (vaultFile.exists()) {
                    runCatching { vaultFile.copyTo(backupFile, overwrite = true) }
                }
                if (!tmp.renameTo(vaultFile)) {
                    vaultFile.writeBytes(encrypted)
                    tmp.delete()
                }
                cached = decoded
                decoded.toSnapshot()
            }
        }
    }

    private suspend fun update(transform: (EncryptedVault) -> EncryptedVault) = withContext(Dispatchers.IO) {
        synchronized(this@EncryptedVaultStore) {
            val current = cached ?: EncryptedVault()
            val next = transform(current)
            val plain = json.encodeToString(next).toByteArray(Charsets.UTF_8)
            val encrypted = crypto.encrypt(plain)
            val tmp = File(vaultDir, "omnitunnel.enc.tmp")
            FileOutputStream(tmp).use { out ->
                out.write(encrypted)
                out.fd.sync()
            }
            tmp.setReadable(false, false)
            tmp.setReadable(true, true)
            tmp.setWritable(false, false)
            tmp.setWritable(true, true)
            if (vaultFile.exists()) {
                runCatching { vaultFile.copyTo(backupFile, overwrite = true) }
            }
            if (!tmp.renameTo(vaultFile)) {
                vaultFile.writeBytes(encrypted)
                tmp.delete()
            }
            cached = next
        }
    }

    private fun EncryptedVault.toSnapshot() = VaultSnapshot(
        profiles = profiles,
        subscriptions = subscriptions,
        preferences = preferences
    )
}

data class VaultSnapshot(
    val profiles: List<VpnProfile>,
    val subscriptions: List<Subscription>,
    val preferences: AppPreferences
)
