package org.omnitunnel.vpn.state

import android.app.Application
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.net.VpnService
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.ProbeResult
import org.omnitunnel.core.engine.ProxyProbe
import org.omnitunnel.core.engine.SpeedTestEngine
import org.omnitunnel.core.engine.SpeedTestProgress
import org.omnitunnel.core.engine.SpeedTestStage
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.core.engine.VpnEngine
import org.omnitunnel.core.model.BatchImportResult
import org.omnitunnel.core.model.CommonSettings
import org.omnitunnel.core.model.ConfigExporter
import org.omnitunnel.core.model.ConfigParser
import org.omnitunnel.core.model.EngineKind
import org.omnitunnel.core.model.LatencyProbeType
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.Socks5Config
import org.omnitunnel.core.model.SpeedTestResult
import org.omnitunnel.core.model.SpeedTestServer
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.Subscription
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.security.AppPreferences
import org.omnitunnel.core.security.SubscriptionFetcher
import org.omnitunnel.engine.proxy.OmniTunnelVpnService
import org.omnitunnel.vpn.OmniTunnelApp
import org.omnitunnel.vpn.ui.screens.BatchTestProgress
import java.security.MessageDigest
import java.util.UUID

data class InstalledAppInfo(
    val packageName: String,
    val label: String,
    val isSystem: Boolean
)

data class UiEditorState(
    val profile: VpnProfile,
    val missingFields: Set<String> = emptySet(),
    val isNew: Boolean = true,
    val startInAdvanced: Boolean = false
)

class AppViewModel(application: Application) : AndroidViewModel(application) {
    private val app = application as OmniTunnelApp
    private val vault = app.vault

    val profiles: StateFlow<List<VpnProfile>> = app.profilesFlow

    private val _subscriptions = MutableStateFlow<List<Subscription>>(emptyList())
    val subscriptions: StateFlow<List<Subscription>> = _subscriptions.asStateFlow()

    private val _prefs = MutableStateFlow(AppPreferences())
    val prefs: StateFlow<AppPreferences> = _prefs.asStateFlow()

    private val _selectedProfileId = MutableStateFlow<String?>(null)
    val selectedProfileId: StateFlow<String?> = _selectedProfileId.asStateFlow()

    private val _installedApps = MutableStateFlow<List<InstalledAppInfo>>(emptyList())
    val installedApps: StateFlow<List<InstalledAppInfo>> = _installedApps.asStateFlow()

    private val _probeResults = MutableStateFlow<Map<String, ProbeResult>>(emptyMap())
    val probeResults: StateFlow<Map<String, ProbeResult>> = _probeResults.asStateFlow()

    private val _testingIds = MutableStateFlow<Set<String>>(emptySet())
    val testingIds: StateFlow<Set<String>> = _testingIds.asStateFlow()

    private val _batchProgress = MutableStateFlow(BatchTestProgress())
    val batchProgress: StateFlow<BatchTestProgress> = _batchProgress.asStateFlow()

    private val _importReport = MutableStateFlow<BatchImportResult?>(null)
    val importReport: StateFlow<BatchImportResult?> = _importReport.asStateFlow()

    private val _editorState = MutableStateFlow<UiEditorState?>(null)
    val editorState: StateFlow<UiEditorState?> = _editorState.asStateFlow()

    private val _qrExportText = MutableStateFlow<Pair<String, String>?>(null)
    val qrExportText: StateFlow<Pair<String, String>?> = _qrExportText.asStateFlow()

    private val _quotaBlockedProfile = MutableStateFlow<VpnProfile?>(null)
    val quotaBlockedProfile: StateFlow<VpnProfile?> = _quotaBlockedProfile.asStateFlow()

    private val _speedTestProgress = MutableStateFlow(SpeedTestProgress())
    val speedTestProgress: StateFlow<SpeedTestProgress> = _speedTestProgress.asStateFlow()

    private val _speedTestServers = MutableStateFlow<List<SpeedTestServer>>(SpeedTestEngine.BUILTIN_FALLBACK_SERVERS)
    val speedTestServers: StateFlow<List<SpeedTestServer>> = _speedTestServers.asStateFlow()

    private val _selectedSpeedServer = MutableStateFlow<SpeedTestServer?>(null)
    val selectedSpeedServer: StateFlow<SpeedTestServer?> = _selectedSpeedServer.asStateFlow()

    private val _locatingSpeedServers = MutableStateFlow(false)
    val locatingSpeedServers: StateFlow<Boolean> = _locatingSpeedServers.asStateFlow()

    private val _speedTestDirectRoute = MutableStateFlow(false)
    val speedTestDirectRoute: StateFlow<Boolean> = _speedTestDirectRoute.asStateFlow()

    private val _toastMessage = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val toastMessage = _toastMessage.asSharedFlow()

    val tunnelPhase = TunnelStateBus.phase
    val tunnelStats = TunnelStateBus.stats
    val logs = DiagnosticLogBuffer.logs

    private var activeEngine: VpnEngine? = null
    private var pendingConnectProfile: VpnProfile? = null
    private var batchJob: Job? = null
    private var speedTestJob: Job? = null
    private val failedProfileIds = mutableSetOf<String>()

    init {
        viewModelScope.launch {
            val isFirstRun = !app.vaultExists()
            val snap = vault.load()
            val initPrefs = if (isFirstRun && app.isWeakDevice()) {
                snap.preferences.copy(matteLowPowerMode = true, reduceMotion = true).also {
                    vault.savePreferences(it)
                }
            } else snap.preferences
            app.updateProfilesCache(snap.profiles)
            _subscriptions.value = snap.subscriptions
            _prefs.value = initPrefs
            _selectedProfileId.value = initPrefs.selectedProfileId
                ?: snap.profiles.firstOrNull { it.protocol.isConnectable }?.id
                ?: snap.profiles.firstOrNull()?.id

            if (initPrefs.autoConnectOnLaunch) {
                selectedConnectableProfile()?.let { p ->
                    if (!p.quota.isExhausted && VpnService.prepare(app) == null) {
                        connect(p)
                    }
                }
            }
        }

        viewModelScope.launch {
            app.quotaAlerts.collect { _toastMessage.tryEmit(it) }
        }

        OmniTunnelVpnService.onUnexpectedFailureCallback = { failedProfile ->
            viewModelScope.launch {
                if (_prefs.value.autoFailoverProxy) {
                    tryFailoverFrom(failedProfile)
                }
            }
        }
    }

    private fun setProfiles(next: List<VpnProfile>) {
        app.updateProfilesCache(next)
        viewModelScope.launch { vault.saveProfiles(next) }
    }

    fun selectedProfile(): VpnProfile? =
        profiles.value.firstOrNull { it.id == _selectedProfileId.value }

    private fun selectedConnectableProfile(): VpnProfile? =
        selectedProfile()?.takeIf { it.protocol.isConnectable }

    fun selectProfile(id: String) {
        _selectedProfileId.value = id
        updatePrefs { it.copy(selectedProfileId = id) }
    }

    fun updatePrefs(transform: (AppPreferences) -> AppPreferences) {
        val next = transform(_prefs.value)
        _prefs.value = next
        viewModelScope.launch { vault.savePreferences(next) }
    }

    fun setFullTunnel(enabled: Boolean) {
        updatePrefs { cur ->
            if (enabled) {
                cur.copy(
                    bypassLan = false,
                    splitTunnelMode = SplitTunnelMode.DISABLED,
                    ipv6Mode = if (cur.ipv6Mode == org.omnitunnel.core.model.Ipv6Mode.DISABLED_ALLOW_BYPASS)
                        org.omnitunnel.core.model.Ipv6Mode.BLOCK_LEAK else cur.ipv6Mode
                )
            } else {
                cur.copy(bypassLan = true)
            }
        }
    }

    fun prepareVpnPermissionIntent(): Intent? = VpnService.prepare(app)

    fun saveAndConsumePendingConnect(profile: VpnProfile) {
        pendingConnectProfile = profile
    }

    fun resumePendingConnect() {
        val p = pendingConnectProfile ?: return
        pendingConnectProfile = null
        connect(p)
    }

    fun dismissQuotaBlocked() { _quotaBlockedProfile.value = null }

    fun connect(profile: VpnProfile, allowOverQuota: Boolean = false) {
        if (!profile.protocol.isConnectable) {
            if (profile.protocol == ProtocolType.MTPROTO) {
                openInTelegram(profile)
            } else {
                _toastMessage.tryEmit(
                    if (_prefs.value.language == "fa")
                        "پروتکل ${profile.protocol.shortBadge} روی اندروید بدون Root / هسته مدرن قابل اتصال نیست"
                    else
                        "${profile.protocol.displayName} cannot connect on unrooted modern Android"
                )
            }
            return
        }

        // Enforce per-profile quota lock: never reconnect an exhausted config without explicit permission!
        val latest = profiles.value.firstOrNull { it.id == profile.id } ?: profile
        if (latest.quota.isExhausted && !allowOverQuota) {
            _quotaBlockedProfile.value = latest
            return
        }

        val engine = app.engineFor(latest.protocol)
        if (engine == null) {
            _toastMessage.tryEmit("No engine registered for ${latest.protocol.displayName}")
            return
        }

        // Stamp lastUsedAt
        setProfiles(profiles.value.map { if (it.id == latest.id) it.copy(lastUsedAt = System.currentTimeMillis()) else it })

        val currentPrefs = _prefs.value
        val effectiveProfile = latest.copy(
            common = latest.common.copy(
                autoReconnect = currentPrefs.autoReconnect,
                killSwitchHold = currentPrefs.killSwitchHold,
                ipv6Mode = currentPrefs.ipv6Mode,
                bypassLan = currentPrefs.bypassLan,
                splitTunnelMode = if (latest.common.splitTunnelMode != SplitTunnelMode.DISABLED)
                    latest.common.splitTunnelMode else currentPrefs.splitTunnelMode,
                splitTunnelApps = if (latest.common.splitTunnelApps.isNotEmpty())
                    latest.common.splitTunnelApps else currentPrefs.splitTunnelApps,
                dnsServers = latest.common.dnsServers.ifBlank { currentPrefs.globalDns },
                mtu = if (latest.common.mtu > 0) latest.common.mtu else currentPrefs.globalMtu
            )
        )

        selectProfile(latest.id)
        viewModelScope.launch {
            activeEngine?.let { prev ->
                if (prev.isRunning()) prev.stop(app)
            }
            activeEngine = engine
            val res = engine.start(app, effectiveProfile)
            if (res.isFailure) {
                val msg = res.exceptionOrNull()?.message ?: "Failed to start ${engine.engineId}"
                _toastMessage.tryEmit(msg)
            }
        }
    }

    fun disconnect() {
        failedProfileIds.clear()
        viewModelScope.launch {
            app.engines.forEach { e ->
                if (e.isRunning()) e.stop(app)
            }
            OmniTunnelVpnService.stopService(app)
            TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
        }
    }

    fun openInTelegram(profile: VpnProfile) {
        val link = ConfigExporter.toTelegramDeepLink(profile) ?: return
        runCatching {
            val intent = Intent(Intent.ACTION_VIEW, Uri.parse(link)).apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            app.startActivity(intent)
        }.onFailure {
            _toastMessage.tryEmit(
                if (_prefs.value.language == "fa") "برنامه تلگرام یافت نشد" else "Telegram app not installed"
            )
        }
    }

    fun importRawText(rawText: String, sourceLabel: String = "clipboard") {
        if (rawText.isBlank()) {
            _toastMessage.tryEmit(
                if (_prefs.value.language == "fa") "متن ورودی یا کلیپ‌بورد خالی است" else "Clipboard / input text is empty"
            )
            return
        }
        val batch = ConfigParser.parseBatch(rawText, profiles.value)
        applyBatchImport(batch, sourceLabel)
    }

    fun importFileBytes(bytes: ByteArray, fileName: String?) {
        val batch = ConfigParser.parseFileBytes(bytes, fileName, profiles.value)
        applyBatchImport(batch, "file")
    }

    private fun applyBatchImport(batch: BatchImportResult, sourceLabel: String) {
        DiagnosticLogBuffer.info(
            "Import",
            "Parsed $sourceLabel: imported=${batch.imported.size}, incomplete=${batch.incomplete.size}, dup=${batch.duplicates.size}, sub=${batch.subscriptions.size}, invalid=${batch.invalid.size}, incompat=${batch.incompatible.size}"
        )

        if (batch.imported.isNotEmpty()) {
            val updated = batch.imported.map { p ->
                p.copy(
                    common = p.common.copy(
                        dnsServers = p.common.dnsServers.ifBlank { _prefs.value.globalDns },
                        mtu = if (p.common.mtu > 0) p.common.mtu else _prefs.value.globalMtu,
                        bypassLan = _prefs.value.bypassLan,
                        killSwitchHold = _prefs.value.killSwitchHold,
                        ipv6Mode = _prefs.value.ipv6Mode
                    )
                )
            } + profiles.value
            setProfiles(updated)
            if (_selectedProfileId.value == null) {
                selectProfile(batch.imported.first().id)
            }
        }

        if (batch.items.size == 1 && batch.incomplete.size == 1) {
            val item = batch.incomplete.first()
            item.profile?.let { p ->
                _editorState.value = UiEditorState(profile = p, missingFields = item.missingFields, isNew = true, startInAdvanced = true)
                return
            }
        }

        val subUrls = batch.subscriptions.distinct()
        if (subUrls.isNotEmpty()) {
            subUrls.forEach { subUrl ->
                if (subUrl.startsWith("https://", ignoreCase = true) || subUrl.startsWith("http://", ignoreCase = true)) {
                    val existing = _subscriptions.value.firstOrNull { it.url.equals(subUrl, ignoreCase = true) }
                    if (existing != null) {
                        refreshSubscription(existing)
                    } else if (subUrl.startsWith("https://", ignoreCase = true)) {
                        addSubscription("Subscription", subUrl)
                    }
                }
            }
            if (batch.imported.isEmpty() && batch.incomplete.isEmpty() && batch.invalid.isEmpty() && batch.incompatible.isEmpty() && batch.duplicates.isEmpty()) {
                _toastMessage.tryEmit(
                    if (_prefs.value.language == "fa") "در حال دریافت اشتراک از لینک..." else "Fetching subscription URL..."
                )
                return
            }
        }

        _importReport.value = batch
    }

    fun dismissImportReport() { _importReport.value = null }

    fun openEditorForNew(protocol: ProtocolType) {
        val def = VpnProfile(
            name = "${protocol.shortBadge} Server",
            protocol = protocol,
            server = "",
            port = protocol.defaultPort,
            common = CommonSettings(
                dnsServers = _prefs.value.globalDns,
                mtu = _prefs.value.globalMtu,
                ipv6Mode = _prefs.value.ipv6Mode,
                bypassLan = _prefs.value.bypassLan,
                killSwitchHold = _prefs.value.killSwitchHold
            ),
            config = org.omnitunnel.core.model.defaultConfigFor(protocol)
        )
        // Manual add opens directly in Advanced Mode!
        _editorState.value = UiEditorState(profile = def, isNew = true, startInAdvanced = true)
    }

    fun openEditorForEdit(
        profile: VpnProfile,
        missingFields: Set<String> = emptySet(),
        isNew: Boolean = false,
        startInAdvanced: Boolean = false
    ) {
        _importReport.value = null
        val latest = profiles.value.firstOrNull { it.id == profile.id } ?: profile
        _editorState.value = UiEditorState(
            profile = latest,
            missingFields = missingFields,
            isNew = isNew,
            startInAdvanced = startInAdvanced
        )
    }

    fun closeEditor() { _editorState.value = null }

    fun saveProfile(profile: VpnProfile) {
        val stamped = profile.copy(updatedAt = System.currentTimeMillis())
        val current = profiles.value
        val existingIdx = current.indexOfFirst { it.id == stamped.id }
        val next = if (existingIdx >= 0) {
            current.toMutableList().apply { set(existingIdx, stamped) }
        } else {
            listOf(stamped) + current
        }
        setProfiles(next)
        if (_selectedProfileId.value == null) selectProfile(stamped.id)
        _editorState.value = null
        _toastMessage.tryEmit(if (_prefs.value.language == "fa") "ذخیره شد" else "Saved")
    }

    fun resetProfileQuota(id: String) {
        val next = profiles.value.map { p ->
            if (p.id == id) p.copy(
                quota = p.quota.copy(
                    usedRxBytes = 0L,
                    usedTxBytes = 0L,
                    limitReached = false,
                    warnedThisCycle = false
                ),
                updatedAt = System.currentTimeMillis()
            ) else p
        }
        setProfiles(next)
        _toastMessage.tryEmit(if (_prefs.value.language == "fa") "مصرف محلی صفر شد" else "Local quota reset")
    }

    fun deleteProfile(id: String) {
        val next = profiles.value.filterNot { it.id == id }
        setProfiles(next)
        if (_selectedProfileId.value == id) {
            _selectedProfileId.value = next.firstOrNull()?.id
        }
    }

    fun bulkDelete(ids: Set<String>) {
        if (ids.isEmpty()) return
        val next = profiles.value.filterNot { it.id in ids }
        setProfiles(next)
        if (_selectedProfileId.value in ids) {
            _selectedProfileId.value = next.firstOrNull()?.id
        }
        _toastMessage.tryEmit(if (_prefs.value.language == "fa") "${ids.size} کانفیگ حذف شد" else "Deleted ${ids.size} configs")
    }

    fun bulkMoveGroup(ids: Set<String>, groupName: String) {
        val clean = groupName.trim()
        if (ids.isEmpty() || clean.isEmpty()) return
        setProfiles(profiles.value.map { if (it.id in ids) it.copy(group = clean, updatedAt = System.currentTimeMillis()) else it })
        _toastMessage.tryEmit(if (_prefs.value.language == "fa") "به گروه $clean منتقل شد" else "Moved to $clean")
    }

    fun toggleFavorite(id: String) {
        setProfiles(profiles.value.map { p ->
            if (p.id == id) p.copy(isFavorite = !p.isFavorite, updatedAt = System.currentTimeMillis()) else p
        })
    }

    fun renameProfile(id: String, newName: String) {
        val clean = newName.trim()
        if (clean.isEmpty()) return
        setProfiles(profiles.value.map { p ->
            if (p.id == id) p.copy(name = clean, updatedAt = System.currentTimeMillis()) else p
        })
    }

    fun duplicateProfile(id: String) {
        val orig = profiles.value.firstOrNull { it.id == id } ?: return
        val copy = orig.copy(
            id = UUID.randomUUID().toString(),
            name = "${orig.name} (Copy)",
            quota = orig.quota.copy(usedRxBytes = 0L, usedTxBytes = 0L, limitReached = false, warnedThisCycle = false),
            createdAt = System.currentTimeMillis(),
            updatedAt = System.currentTimeMillis()
        )
        setProfiles(listOf(copy) + profiles.value)
        _toastMessage.tryEmit(if (_prefs.value.language == "fa") "کانفیگ تکثیر شد" else "Profile duplicated")
    }

    fun findDuplicates(): List<VpnProfile> {
        val seen = mutableSetOf<String>()
        val dups = mutableListOf<VpnProfile>()
        val md = MessageDigest.getInstance("SHA-256")
        for (p in profiles.value) {
            val raw = "${p.protocol.name}|${p.server.trim().lowercase()}|${p.port}|${p.config}"
            val hash = md.digest(raw.toByteArray(Charsets.UTF_8)).joinToString("") { "%02x".format(it) }
            if (!seen.add(hash)) {
                dups += p
            }
        }
        return dups
    }

    fun deleteDuplicates(ids: List<String>) {
        if (ids.isEmpty()) return
        val set = ids.toSet()
        setProfiles(profiles.value.filterNot { it.id in set })
        if (_selectedProfileId.value in set) {
            _selectedProfileId.value = profiles.value.firstOrNull()?.id
        }
        _toastMessage.tryEmit(if (_prefs.value.language == "fa") "${ids.size} مورد تکراری حذف شد" else "Removed ${ids.size} duplicates")
    }

    fun exportQr(profile: VpnProfile) {
        val link = ConfigExporter.toShareLink(profile)
        if (link.isNullOrBlank()) {
            _toastMessage.tryEmit(
                if (_prefs.value.language == "fa") "فرمت اشتراک‌گذاری برای این پروتکل در دسترس نیست" else "Share format unavailable for this protocol"
            )
            return
        }
        _qrExportText.value = profile.name to link
    }

    fun closeQrExport() { _qrExportText.value = null }

    fun testProfile(profile: VpnProfile) {
        if (profile.id in _testingIds.value) return
        _testingIds.update { it + profile.id }
        viewModelScope.launch {
            val result = ProxyProbe.probe(profile)
            applyProbeResult(profile.id, result)
            _testingIds.update { it - profile.id }
            val msg = if (_prefs.value.language == "fa") result.detailFa else result.detailEn
            if (msg.isNotBlank()) _toastMessage.tryEmit(msg)
        }
    }

    fun testTunnelHealth(profile: VpnProfile) {
        if (profile.id in _testingIds.value) return
        _testingIds.update { it + profile.id }
        viewModelScope.launch {
            val result = ProxyProbe.probeTunnelHealth(profile)
            applyProbeResult(profile.id, result)
            _testingIds.update { it - profile.id }
            val prefix = if (_prefs.value.language == "fa") "سلامت تونل: " else "Tunnel health: "
            val msg = prefix + (if (_prefs.value.language == "fa") result.detailFa else result.detailEn)
            _toastMessage.tryEmit(msg)
        }
    }

    private fun applyProbeResult(profileId: String, result: ProbeResult) {
        _probeResults.update { it + (profileId to result) }
        val failed = !result.reachable || result.authOk == false
        val detail = if (_prefs.value.language == "fa") result.detailFa else result.detailEn
        val updatedList = profiles.value.map { p ->
            if (p.id == profileId) {
                val cfg = if (p.config is Socks5Config && result.tcpSupported != null) {
                    (p.config as Socks5Config).copy(
                        lastTcpSupported = result.tcpSupported,
                        lastUdpSupported = result.udpSupported
                    )
                } else p.config
                p.copy(
                    lastLatencyMs = if (failed) null else result.latencyMs,
                    lastLatencyType = if (!failed && result.latencyMs != null) result.probeType else LatencyProbeType.NONE,
                    lastTestFailed = failed,
                    lastTestDetail = detail,
                    lastTestedAt = System.currentTimeMillis(),
                    config = cfg
                )
            } else p
        }
        setProfiles(updatedList)
    }

    /** Bounded-concurrency Ping All (max 4 simultaneous probes) with live progress & cancel support. */
    fun testAllProfiles(targets: List<VpnProfile>) {
        if (targets.isEmpty()) return
        batchJob?.cancel()
        _batchProgress.value = BatchTestProgress(running = true, total = targets.size, done = 0)
        val sem = Semaphore(4)
        batchJob = viewModelScope.launch {
            try {
                targets.map { p ->
                    async(Dispatchers.IO) {
                        sem.withPermit {
                            _testingIds.update { it + p.id }
                            try {
                                val res = ProxyProbe.probe(p)
                                applyProbeResult(p.id, res)
                            } finally {
                                _testingIds.update { it - p.id }
                                _batchProgress.update { it.copy(done = (it.done + 1).coerceAtMost(it.total)) }
                            }
                        }
                    }
                }.awaitAll()
            } finally {
                _batchProgress.value = BatchTestProgress(running = false, total = 0, done = 0)
            }
        }
    }

    fun stopBatchTest() {
        batchJob?.cancel()
        batchJob = null
        _batchProgress.value = BatchTestProgress(running = false, total = 0, done = 0)
        _testingIds.value = emptySet()
    }

    fun selectFastestHealthy(candidates: List<VpnProfile>) {
        val connectable = candidates.filter { it.protocol.isConnectable || it.protocol == ProtocolType.MTPROTO }
        if (connectable.isEmpty()) return
        batchJob?.cancel()
        _batchProgress.value = BatchTestProgress(running = true, total = connectable.size, done = 0)
        val sem = Semaphore(4)
        batchJob = viewModelScope.launch {
            try {
                val results = connectable.map { p ->
                    async(Dispatchers.IO) {
                        sem.withPermit {
                            _testingIds.update { it + p.id }
                            try {
                                val r = ProxyProbe.probe(p)
                                applyProbeResult(p.id, r)
                                p to r
                            } finally {
                                _testingIds.update { it - p.id }
                                _batchProgress.update { it.copy(done = (it.done + 1).coerceAtMost(it.total)) }
                            }
                        }
                    }
                }.awaitAll()
                val fastest = results
                    .filter { it.second.reachable && it.second.latencyMs != null && it.second.authOk != false && !it.first.quota.isExhausted }
                    .minByOrNull { it.second.latencyMs!! }
                if (fastest != null) {
                    val p = fastest.first
                    val ms = fastest.second.latencyMs
                    if (p.protocol == ProtocolType.MTPROTO) {
                        updatePrefs { it.copy(preferredTelegramProxyId = p.id) }
                        selectProfile(p.id)
                    } else {
                        selectProfile(p.id)
                    }
                    _toastMessage.tryEmit(
                        if (_prefs.value.language == "fa") "سریع‌ترین سرور سالم: ${p.name} (${ms}ms)" else "Fastest healthy: ${p.name} (${ms}ms)"
                    )
                } else {
                    _toastMessage.tryEmit(
                        if (_prefs.value.language == "fa") "هیچ سرور سالمی یافت نشد" else "No healthy reachable servers found"
                    )
                }
            } finally {
                _batchProgress.value = BatchTestProgress(running = false, total = 0, done = 0)
            }
        }
    }

    private suspend fun tryFailoverFrom(failed: VpnProfile) {
        failedProfileIds += failed.id
        val candidates = profiles.value.filter {
            it.id !in failedProfileIds &&
                it.protocol.isConnectable &&
                !it.quota.isExhausted &&
                (it.protocol == failed.protocol || it.protocol == ProtocolType.SOCKS5 || it.protocol == ProtocolType.HTTP_PROXY)
        }.sortedBy { it.lastLatencyMs ?: Long.MAX_VALUE }

        if (candidates.isEmpty()) {
            DiagnosticLogBuffer.warn("Failover", "No healthy fallback profiles remaining")
            return
        }
        TunnelStateBus.setPhase(TunnelPhase.FAILOVER_SWITCHING)
        for (candidate in candidates) {
            val probe = ProxyProbe.probe(candidate)
            if (probe.reachable && probe.authOk != false) {
                DiagnosticLogBuffer.info("Failover", "Switching to healthy server: ${candidate.name} (${probe.latencyMs}ms)")
                connect(candidate)
                return
            }
        }
        TunnelStateBus.setPhase(TunnelPhase.ERROR, "All failover servers unreachable")
    }

    fun addSubscription(name: String, url: String) {
        val cleanUrl = url.trim()
        if (!cleanUrl.startsWith("https://", ignoreCase = true)) {
            _toastMessage.tryEmit(
                if (_prefs.value.language == "fa") "فقط لینک‌های اشتراک HTTPS مجاز هستند" else "Only HTTPS subscription URLs are allowed"
            )
            return
        }
        val sub = Subscription(name = name.ifBlank { "Subscription" }, url = cleanUrl)
        val next = listOf(sub) + _subscriptions.value
        _subscriptions.value = next
        viewModelScope.launch {
            vault.saveSubscriptions(next)
            refreshSubscription(sub)
        }
    }

    fun refreshAllSubscriptions() {
        val subs = _subscriptions.value
        if (subs.isEmpty()) {
            _toastMessage.tryEmit(if (_prefs.value.language == "fa") "هیچ اشتراکی ثبت نشده است" else "No subscriptions saved")
            return
        }
        subs.forEach { refreshSubscription(it) }
    }

    fun refreshSubscription(sub: Subscription) {
        viewModelScope.launch {
            val fetch = SubscriptionFetcher.fetchWithMeta(sub.url)
            if (fetch.isSuccess) {
                val res = fetch.getOrThrow()
                val batch = ConfigParser.parseBatch(res.body, profiles.value.filter { it.subscriptionId != sub.id })
                val serverUsed = if (res.serverUploadBytes != null || res.serverDownloadBytes != null) {
                    (res.serverUploadBytes ?: 0L) + (res.serverDownloadBytes ?: 0L)
                } else null
                val newProfiles = batch.imported.map { p ->
                    p.copy(
                        subscriptionId = sub.id,
                        group = sub.name,
                        quota = p.quota.copy(
                            serverQuotaTotalBytes = res.serverTotalBytes,
                            serverQuotaUsedBytes = serverUsed,
                            serverQuotaExpireAt = res.serverExpireEpochSec
                        )
                    )
                }
                val merged = profiles.value.filterNot { it.subscriptionId == sub.id } + newProfiles
                setProfiles(merged)
                val updatedSubs = _subscriptions.value.map {
                    if (it.id == sub.id) it.copy(lastUpdatedAt = System.currentTimeMillis(), lastCount = newProfiles.size, lastError = null) else it
                }
                _subscriptions.value = updatedSubs
                vault.saveSubscriptions(updatedSubs)
                _toastMessage.tryEmit(
                    if (_prefs.value.language == "fa") "${newProfiles.size} کانفیگ از اشتراک به‌روزرسانی شد" else "Updated ${newProfiles.size} profiles"
                )
            } else {
                val err = fetch.exceptionOrNull()?.message ?: "Fetch failed"
                val updatedSubs = _subscriptions.value.map {
                    if (it.id == sub.id) it.copy(lastError = err) else it
                }
                _subscriptions.value = updatedSubs
                vault.saveSubscriptions(updatedSubs)
                _toastMessage.tryEmit(err)
            }
        }
    }

    fun deleteSubscription(id: String) {
        val current = profiles.value
        val removed = current.filter { it.subscriptionId == id }
        val kept = current.filterNot { it.subscriptionId == id }
        if (removed.isNotEmpty()) {
            setProfiles(kept)
            if (_selectedProfileId.value in removed.map { it.id }) {
                _selectedProfileId.value = kept.firstOrNull()?.id
            }
        }
        val next = _subscriptions.value.filterNot { it.id == id }
        _subscriptions.value = next
        viewModelScope.launch { vault.saveSubscriptions(next) }
        _toastMessage.tryEmit(
            if (_prefs.value.language == "fa")
                "اشتراک حذف شد (${removed.size} کانفیگ اختصاصی حذف، ${kept.size} حفظ شد)"
            else
                "Subscription deleted (${removed.size} removed, ${kept.size} preserved)"
        )
    }

    suspend fun exportBackupJson(): String = vault.exportBackupJson()

    fun restoreBackupJson(rawJson: String) {
        viewModelScope.launch {
            val res = vault.importBackupJson(rawJson)
            if (res.isSuccess) {
                val snap = res.getOrThrow()
                app.updateProfilesCache(snap.profiles)
                _subscriptions.value = snap.subscriptions
                _prefs.value = snap.preferences
                _selectedProfileId.value = snap.preferences.selectedProfileId ?: snap.profiles.firstOrNull()?.id
                _toastMessage.tryEmit(if (_prefs.value.language == "fa") "پشتیبان با موفقیت بازیابی شد (${snap.profiles.size})" else "Restored ${snap.profiles.size} configs")
            } else {
                _toastMessage.tryEmit(if (_prefs.value.language == "fa") "فایل پشتیبان نامعتبر است" else "Invalid backup JSON")
            }
        }
    }

    fun loadInstalledApps() {
        if (_installedApps.value.isNotEmpty()) return
        viewModelScope.launch(Dispatchers.IO) {
            val pm = app.packageManager
            val list = pm.getInstalledApplications(PackageManager.GET_META_DATA)
                .filter { it.packageName != app.packageName }
                .map { info ->
                    InstalledAppInfo(
                        packageName = info.packageName,
                        label = runCatching { pm.getApplicationLabel(info).toString() }.getOrDefault(info.packageName),
                        isSystem = (info.flags and android.content.pm.ApplicationInfo.FLAG_SYSTEM) != 0
                    )
                }
                .sortedWith(compareBy({ it.isSystem }, { it.label.lowercase() }))
            _installedApps.value = list
        }
    }

    // ---------------- Speed Test (M-Lab NDT7) ----------------

    fun grantMlabConsent() {
        updatePrefs { it.copy(mlabConsentGiven = true) }
    }

    fun setSpeedTestDirectRoute(direct: Boolean) {
        _speedTestDirectRoute.value = direct
    }

    fun selectSpeedServer(server: SpeedTestServer?) {
        _selectedSpeedServer.value = server
    }

    fun setCustomSpeedServer(url: String) {
        val clean = url.trim()
        updatePrefs { it.copy(speedTestCustomServer = clean) }
        if (clean.isNotEmpty()) {
            val custom = SpeedTestEngine.customServer(clean)
            if (custom != null) {
                _selectedSpeedServer.value = custom
            } else {
                _toastMessage.tryEmit(
                    if (_prefs.value.language == "fa") "آدرس سرور NDT7 نامعتبر است" else "Invalid NDT7 server URL"
                )
            }
        } else if (_selectedSpeedServer.value?.isCustom == true) {
            _selectedSpeedServer.value = null
        }
    }

    fun discoverSpeedServers() {
        if (_locatingSpeedServers.value) return
        _locatingSpeedServers.value = true
        viewModelScope.launch {
            try {
                val proxy = if (tunnelPhase.value == TunnelPhase.CONNECTED && !_speedTestDirectRoute.value) TunnelStateBus.activeLocalSocks else null
                val res = SpeedTestEngine.discoverServers(socksProxy = proxy)
                if (res.isSuccess) {
                    val mlabList = res.getOrThrow()
                    _speedTestServers.value = mlabList + SpeedTestEngine.BUILTIN_FALLBACK_SERVERS
                } else {
                    _speedTestServers.value = SpeedTestEngine.BUILTIN_FALLBACK_SERVERS
                    _toastMessage.tryEmit(
                        if (_prefs.value.language == "fa")
                            "سرورهای M-Lab در دسترس نبودند؛ سرورهای جایگزین Cloudflare / CDN فعال هستند"
                        else
                            "M-Lab unavailable; Cloudflare / CDN fallback servers are ready"
                    )
                }
            } finally {
                _locatingSpeedServers.value = false
            }
        }
    }

    fun startSpeedTest() {
        speedTestJob?.cancel()
        speedTestJob = viewModelScope.launch {
            val currentPhase = tunnelPhase.value
            if (currentPhase == TunnelPhase.KILL_SWITCH_HOLD) {
                _speedTestProgress.value = SpeedTestProgress(
                    stage = SpeedTestStage.ERROR,
                    error = if (_prefs.value.language == "fa")
                        "Kill Switch فعال است و دسترسی عادی مسدود است. برای تست اینترنت مستقیم، ابتدا Kill Switch / VPN را قطع کنید."
                    else
                        "Kill Switch is holding traffic. Disconnect VPN first to test direct internet."
                )
                return@launch
            }

            val tunnelConnected = currentPhase == TunnelPhase.CONNECTED
            val statsSnap = tunnelStats.value
            val activeId = if (tunnelConnected) statsSnap.activeProfileId else null
            val activeProf = activeId?.let { id -> profiles.value.firstOrNull { it.id == id } }
            val activeSocks = if (tunnelConnected) TunnelStateBus.activeLocalSocks else null
            val wantDirect = _speedTestDirectRoute.value
            val bypassProxy = wantDirect && tunnelConnected && activeSocks != null
            val localSocks = if (bypassProxy) null else activeSocks
            val vpnActive = tunnelConnected && !bypassProxy

            val routeLabel = when {
                bypassProxy -> "Direct (Bypasses VPN Proxy — Real IP Exposed!)"
                wantDirect && tunnelConnected && activeSocks == null -> {
                    val pName = statsSnap.activeProfileName.ifBlank { activeProf?.name.orEmpty() }
                    "VPN TUN · $pName (Disconnect for true Direct)"
                }
                vpnActive -> {
                    val pName = statsSnap.activeProfileName.ifBlank { activeProf?.name.orEmpty() }
                    val via = if (localSocks != null) "SOCKS5 Tunnel" else "System TUN"
                    "VPN · $pName ($via)"
                }
                else -> "Direct (${statsSnap.networkLabel.ifBlank { "Internet" }})"
            }

            // Avoid double-counting bytes for engines whose kernel/TUN counters already emit updateTraffic().
            val engineSelfCounts = activeProf?.protocol?.engineKind in setOf(
                EngineKind.WIREGUARD,
                EngineKind.OPENVPN,
                EngineKind.OPENCONNECT
            )
            val shouldReportQuotaManually = vpnActive && activeId != null && (localSocks != null || !engineSelfCounts)
            val reportDelta: (Long, Long) -> Unit = { dRx, dTx ->
                if (shouldReportQuotaManually && activeId != null) {
                    TunnelStateBus.onTrafficDelta?.invoke(activeId, dRx, dTx)
                }
            }

            val customStr = _prefs.value.speedTestCustomServer.trim()
            val selected = _selectedSpeedServer.value

            val res = when {
                customStr.isNotEmpty() -> {
                    val custom = SpeedTestEngine.customServer(customStr)
                    if (custom == null) {
                        _speedTestProgress.value = SpeedTestProgress(
                            stage = SpeedTestStage.ERROR,
                            error = if (_prefs.value.language == "fa") "آدرس سرور اختصاصی نامعتبر است" else "Invalid custom server URL"
                        )
                        return@launch
                    }
                    SpeedTestEngine.runTest(
                        server = custom,
                        phaseDurationMs = 7_000L,
                        vpnActive = vpnActive,
                        vpnProfileName = statsSnap.activeProfileName.ifBlank { activeProf?.name.orEmpty() },
                        routeLabel = routeLabel,
                        knownExitIp = if (vpnActive) statsSnap.exitIp else null,
                        socksProxy = localSocks,
                        onProgress = { _speedTestProgress.value = it },
                        onTrafficBytes = reportDelta
                    )
                }
                selected != null -> {
                    SpeedTestEngine.runTest(
                        server = selected,
                        phaseDurationMs = 7_000L,
                        vpnActive = vpnActive,
                        vpnProfileName = statsSnap.activeProfileName.ifBlank { activeProf?.name.orEmpty() },
                        routeLabel = routeLabel,
                        knownExitIp = if (vpnActive) statsSnap.exitIp else null,
                        socksProxy = localSocks,
                        onProgress = { _speedTestProgress.value = it },
                        onTrafficBytes = reportDelta
                    )
                }
                else -> {
                    // Auto resilient cascade: M-Lab (if opted in) -> Cloudflare Edge HTTPS -> CacheFly CDN -> OVH Proof
                    SpeedTestEngine.runAutoCascade(
                        mlabConsentGiven = _prefs.value.mlabConsentGiven,
                        phaseDurationMs = 7_000L,
                        vpnActive = vpnActive,
                        vpnProfileName = statsSnap.activeProfileName.ifBlank { activeProf?.name.orEmpty() },
                        routeLabel = routeLabel,
                        knownExitIp = if (vpnActive) statsSnap.exitIp else null,
                        socksProxy = localSocks,
                        onProgress = { _speedTestProgress.value = it },
                        onTrafficBytes = reportDelta
                    )
                }
            }

            if (res.isSuccess) {
                val completed = res.getOrThrow()
                updatePrefs { cur ->
                    cur.copy(speedTestHistory = (listOf(completed) + cur.speedTestHistory).take(50))
                }
                DiagnosticLogBuffer.info(
                    "SpeedTest",
                    "[${completed.engineLabel}] via $routeLabel: DL=${"%.1f".format(completed.downloadMbps)}Mbps UL=${"%.1f".format(completed.uploadMbps)}Mbps Ping=${completed.pingMs?.let { "%.1f".format(it) } ?: "-"}ms Bytes=${completed.totalBytes}"
                )
            }
        }
    }

    fun stopSpeedTest() {
        speedTestJob?.cancel()
        speedTestJob = null
    }

    fun clearSpeedTestHistory() {
        updatePrefs { it.copy(speedTestHistory = emptyList()) }
    }

    fun wipeVault() {
        viewModelScope.launch {
            stopSpeedTest()
            disconnect()
            vault.wipeAll()
            app.updateProfilesCache(emptyList())
            _subscriptions.value = emptyList()
            _selectedProfileId.value = null
            _prefs.value = AppPreferences()
            DiagnosticLogBuffer.clear()
            _toastMessage.tryEmit(if (_prefs.value.language == "fa") "تمام داده‌ها پاک شدند" else "Vault wiped")
        }
    }
}
