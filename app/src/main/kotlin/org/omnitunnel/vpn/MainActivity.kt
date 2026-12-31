package org.omnitunnel.vpn

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Dns
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Speed
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import kotlinx.coroutines.launch
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.vpn.state.AppViewModel
import org.omnitunnel.vpn.update.UpdateRepository
import org.omnitunnel.vpn.update.UpdateCheckJob
import org.omnitunnel.vpn.update.UpdatePanel
import org.omnitunnel.vpn.ui.components.AmbientOledBackdrop
import org.omnitunnel.vpn.ui.components.FloatingTabItem
import org.omnitunnel.vpn.ui.components.LiquidGlassTabBar
import org.omnitunnel.vpn.ui.components.QrExportDialog
import org.omnitunnel.vpn.ui.components.QrScannerDialog
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.i18n.StringsEn
import org.omnitunnel.vpn.ui.i18n.StringsFa
import org.omnitunnel.vpn.ui.screens.AddConfigDialog
import org.omnitunnel.vpn.ui.screens.HomeScreen
import org.omnitunnel.vpn.ui.screens.ImportReportDialog
import org.omnitunnel.vpn.ui.screens.MemorialSplashScreen
import org.omnitunnel.vpn.ui.screens.ProfileEditorScreen
import org.omnitunnel.vpn.ui.screens.ProfilesScreen
import org.omnitunnel.vpn.ui.screens.SettingsScreen
import org.omnitunnel.vpn.ui.screens.SpeedTestScreen
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.GlassBlueConnecting
import org.omnitunnel.vpn.ui.theme.GlassGrayDisconnected
import org.omnitunnel.vpn.ui.theme.GlassGreenConnected
import org.omnitunnel.vpn.ui.theme.OmniTunnelTheme
import org.omnitunnel.vpn.ui.theme.MotionPolicy
import org.omnitunnel.vpn.ui.theme.rememberSystemAnimationsEnabled

class MainActivity : ComponentActivity() {
    private val vm: AppViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()

        setContent {
            val prefs by vm.prefs.collectAsState()
            val profiles by vm.profiles.collectAsState()
            val subscriptions by vm.subscriptions.collectAsState()
            val selectedId by vm.selectedProfileId.collectAsState()
            val phase by vm.tunnelPhase.collectAsState()
            val stats by vm.tunnelStats.collectAsState()
            val probeResults by vm.probeResults.collectAsState()
            val testingIds by vm.testingIds.collectAsState()
            val batchProgress by vm.batchProgress.collectAsState()
            val logs by vm.logs.collectAsState()
            val installedApps by vm.installedApps.collectAsState()
            val importReport by vm.importReport.collectAsState()
            val editorState by vm.editorState.collectAsState()
            val qrExport by vm.qrExportText.collectAsState()
            val quotaBlocked by vm.quotaBlockedProfile.collectAsState()
            val speedProgress by vm.speedTestProgress.collectAsState()
            val speedServers by vm.speedTestServers.collectAsState()
            val selectedSpeedServer by vm.selectedSpeedServer.collectAsState()
            val locatingSpeedServers by vm.locatingSpeedServers.collectAsState()
            val speedTestDirectRoute by vm.speedTestDirectRoute.collectAsState()

            val cm = remember { getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager }
            val isMeteredNetwork = remember(stats.networkLabel, phase) {
                runCatching { cm.isActiveNetworkMetered }.getOrDefault(false) ||
                    stats.networkLabel.equals("Cellular", ignoreCase = true)
            }

            val strings = if (prefs.language == "fa") StringsFa else StringsEn
            val layoutDir = if (prefs.language == "fa") LayoutDirection.Rtl else LayoutDirection.Ltr
            val uiScope = rememberCoroutineScope()
            val updates = remember { UpdateRepository.get(applicationContext) }
            LaunchedEffect(Unit) {
                UpdateCheckJob.schedule(applicationContext, updates.settings.value.enabled)
                updates.check(automatic = true)
            }

            var tab by remember { mutableIntStateOf(0) }
            var showSplash by remember { mutableStateOf(!OmniTunnelApp.splashShownThisProcess) }
            var showQrScanner by remember { mutableStateOf(false) }
            var showAddConfigDialog by remember { mutableStateOf(false) }
            var showSubUrlPrompt by remember { mutableStateOf(false) }
            var shareConfirmTarget by remember { mutableStateOf<VpnProfile?>(null) }
            val snackbarHostState = remember { SnackbarHostState() }

            val accentColor = when (phase) {
                TunnelPhase.CONNECTED -> GlassGreenConnected
                TunnelPhase.CONNECTING, TunnelPhase.PREPARING, TunnelPhase.RECONNECTING, TunnelPhase.FAILOVER_SWITCHING -> GlassBlueConnecting
                TunnelPhase.KILL_SWITCH_HOLD -> AmberWarn
                TunnelPhase.ERROR -> CrimsonError
                else -> GlassGrayDisconnected
            }

            LaunchedEffect(Unit) {
                vm.toastMessage.collect { msg ->
                    snackbarHostState.showSnackbar(msg)
                }
            }

            val vpnPermissionLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.StartActivityForResult()
            ) { result ->
                if (result.resultCode == RESULT_OK) {
                    vm.resumePendingConnect()
                }
            }

            val ikev2ConsentLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.StartActivityForResult()
            ) { result ->
                org.omnitunnel.core.engine.TunnelStateBus.emitOsConsentIntent(null)
                if (result.resultCode == RESULT_OK) {
                    val sel = profiles.firstOrNull { it.id == selectedId }
                    if (sel != null) vm.connect(sel)
                }
            }

            val osConsentIntent by org.omnitunnel.core.engine.TunnelStateBus.osConsentIntent.collectAsState()
            LaunchedEffect(osConsentIntent) {
                osConsentIntent?.let { intent ->
                    ikev2ConsentLauncher.launch(intent)
                }
            }

            val notifLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.RequestPermission()
            ) { }

            val cameraLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.RequestPermission()
            ) { granted ->
                if (granted) showQrScanner = true
                else Toast.makeText(this, if (strings.isFa) "مجوز دوربین رد شد" else "Camera permission denied", Toast.LENGTH_SHORT).show()
            }

            val filePickerLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.OpenDocument()
            ) { uri ->
                if (uri != null) {
                    val fileName = runCatching {
                        contentResolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                            if (c.moveToFirst()) c.getString(0) else null
                        }
                    }.getOrNull() ?: uri.lastPathSegment
                    val maxBytes = 5 * 1024 * 1024
                    val bytesResult = runCatching {
                        contentResolver.openInputStream(uri)?.use { stream ->
                            val out = java.io.ByteArrayOutputStream()
                            val buf = ByteArray(8192)
                            var total = 0
                            while (true) {
                                val read = stream.read(buf)
                                if (read <= 0) break
                                total += read
                                if (total > maxBytes + 1) break
                                out.write(buf, 0, read)
                            }
                            out.toByteArray()
                        } ?: throw java.io.IOException("Unable to open file stream")
                    }
                    bytesResult.onSuccess { bytes ->
                        vm.importFileBytes(bytes, fileName)
                    }.onFailure { err ->
                        Toast.makeText(
                            this@MainActivity,
                            if (strings.isFa) "خطا در خواندن فایل: ${err.message ?: "نامشخص"}" else "Could not read file: ${err.message ?: "unknown"}",
                            Toast.LENGTH_LONG
                        ).show()
                    }
                }
            }

            val backupExportLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.CreateDocument("application/json")
            ) { uri ->
                if (uri != null) {
                    uiScope.launch {
                        val json = vm.exportBackupJson()
                        runCatching {
                            contentResolver.openOutputStream(uri)?.use { it.write(json.toByteArray(Charsets.UTF_8)) }
                        }.onSuccess {
                            Toast.makeText(this@MainActivity, if (strings.isFa) "پشتیبان ذخیره شد" else "Backup saved", Toast.LENGTH_SHORT).show()
                        }.onFailure {
                            Toast.makeText(this@MainActivity, if (strings.isFa) "خطا در ذخیره پشتیبان" else "Backup failed", Toast.LENGTH_SHORT).show()
                        }
                    }
                }
            }

            val backupImportLauncher = rememberLauncherForActivityResult(
                ActivityResultContracts.OpenDocument()
            ) { uri ->
                if (uri != null) {
                    runCatching {
                        contentResolver.openInputStream(uri)?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }
                    }.getOrNull()?.let { content ->
                        vm.restoreBackupJson(content)
                    }
                }
            }

            val triggerConnect: (VpnProfile, Boolean) -> Unit = { p, allowOverQuota ->
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
                    ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
                ) {
                    val permPrefs = getSharedPreferences("iranvpn_perms", Context.MODE_PRIVATE)
                    if (!permPrefs.getBoolean("asked_notif_once", false)) {
                        permPrefs.edit().putBoolean("asked_notif_once", true).apply()
                        notifLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
                    }
                }
                val prep = vm.prepareVpnPermissionIntent()
                if (prep != null && p.protocol.isConnectable) {
                    vm.saveAndConsumePendingConnect(p)
                    vpnPermissionLauncher.launch(prep)
                } else {
                    vm.connect(p, allowOverQuota = allowOverQuota)
                }
            }

            // Strictly explicit user-initiated clipboard read (never automatic in background!)
            val importFromClipboard: () -> Unit = {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                val text = cm.primaryClip?.getItemAt(0)?.coerceToText(this)?.toString().orEmpty()
                vm.importRawText(text, sourceLabel = "clipboard")
            }

            val copyText: (String) -> Unit = { value ->
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("Iran VPN", value))
                Toast.makeText(this, if (strings.isFa) "کپی شد" else "Copied", Toast.LENGTH_SHORT).show()
            }

            // 4-tab Floating Liquid Glass Bar: Home / Configs / Speed Test / Settings
            val tabItems = listOf(
                FloatingTabItem(strings.tabHome, Icons.Rounded.Home),
                FloatingTabItem(strings.tabProfiles, Icons.Rounded.Dns),
                FloatingTabItem(strings.tabSpeedTest, Icons.Rounded.Speed),
                FloatingTabItem(strings.tabSettings, Icons.Rounded.Settings)
            )

            val systemMotion = rememberSystemAnimationsEnabled()
            val motionEnabled = MotionPolicy.enabled(prefs.reduceMotion, prefs.matteLowPowerMode, systemMotion)
            OmniTunnelTheme(
                themeMode = prefs.themeMode,
                matteLowPowerMode = prefs.matteLowPowerMode,
                reduceMotion = !motionEnabled
            ) {
                CompositionLocalProvider(
                    LocalAppStrings provides strings,
                    LocalLayoutDirection provides layoutDir
                ) {
                    Box(modifier = Modifier.fillMaxSize()) {
                        AmbientOledBackdrop(accentColor = if (phase == TunnelPhase.DISCONNECTED) Color(0xFF475569) else accentColor)

                        val activeEditor = editorState
                        if (activeEditor != null) {
                            Box(modifier = Modifier.fillMaxSize().statusBarsPadding().navigationBarsPadding()) {
                                ProfileEditorScreen(
                                    initialProfile = activeEditor.profile,
                                    missingFields = activeEditor.missingFields,
                                    startInAdvanced = activeEditor.startInAdvanced,
                                    onSave = vm::saveProfile,
                                    onResetQuota = vm::resetProfileQuota,
                                    onCancel = vm::closeEditor
                                )
                            }
                        } else {
                            Box(modifier = Modifier.fillMaxSize().statusBarsPadding()) {
                                AnimatedContent(
                                    targetState = tab,
                                    modifier = Modifier.fillMaxSize(),
                                    transitionSpec = {
                                        if (!motionEnabled) {
                                            fadeIn(tween(0)) togetherWith fadeOut(tween(0))
                                        } else {
                                            val direction = (if (targetState > initialState) 1 else -1) *
                                                (if (layoutDir == LayoutDirection.Rtl) -1 else 1)
                                            (fadeIn(tween(190)) + scaleIn(initialScale = 0.988f, animationSpec = tween(220)) +
                                                slideInHorizontally(tween(220)) { width -> width * direction / 24 }) togetherWith fadeOut(tween(110))
                                        }
                                    },
                                    label = "tabMorph"
                                ) { currentTab ->
                                    when (currentTab) {
                                        0 -> HomeScreen(
                                            phase = phase,
                                            stats = stats,
                                            profiles = profiles,
                                            selectedProfile = profiles.firstOrNull { it.id == selectedId },
                                            fullTunnelEnabled = !prefs.bypassLan && prefs.splitTunnelMode == SplitTunnelMode.DISABLED,
                                            splitTunnelMode = prefs.splitTunnelMode,
                                            onToggleFullTunnel = vm::setFullTunnel,
                                            onSelectProfile = vm::selectProfile,
                                            onToggleConnect = {
                                                if (phase == TunnelPhase.CONNECTED || phase == TunnelPhase.CONNECTING ||
                                                    phase == TunnelPhase.RECONNECTING || phase == TunnelPhase.KILL_SWITCH_HOLD
                                                ) {
                                                    vm.disconnect()
                                                } else {
                                                    val sel = profiles.firstOrNull { it.id == selectedId }
                                                    if (sel != null) triggerConnect(sel, false) else tab = 1
                                                }
                                            },
                                            onOpenProfiles = { tab = 1 }
                                        )

                                        1 -> ProfilesScreen(
                                            profiles = profiles,
                                            subscriptions = subscriptions,
                                            selectedProfileId = selectedId,
                                            activeProfileId = stats.activeProfileId,
                                            tunnelPhase = phase,
                                            probeResults = probeResults,
                                            testingIds = testingIds,
                                            batchProgress = batchProgress,
                                            onSelect = vm::selectProfile,
                                            onConnectProfile = { p -> triggerConnect(p, false) },
                                            onDisconnect = vm::disconnect,
                                            onOpenTelegram = vm::openInTelegram,
                                            onOpenAddMenu = { showAddConfigDialog = true },
                                            onEdit = { p, adv -> vm.openEditorForEdit(p, startInAdvanced = adv) },
                                            onRename = vm::renameProfile,
                                            onDuplicate = vm::duplicateProfile,
                                            onToggleFavorite = vm::toggleFavorite,
                                            onTest = vm::testProfile,
                                            onTestTunnelHealth = vm::testTunnelHealth,
                                            onTestAll = vm::testAllProfiles,
                                            onStopBatchTest = vm::stopBatchTest,
                                            onSelectFastest = vm::selectFastestHealthy,
                                            onShareSafe = { p -> shareConfirmTarget = p },
                                            onDelete = vm::deleteProfile,
                                            onBulkDelete = vm::bulkDelete,
                                            onBulkMoveGroup = vm::bulkMoveGroup,
                                            onFindDuplicates = vm::findDuplicates,
                                            onDeleteDuplicates = vm::deleteDuplicates,
                                            onAddSubscription = vm::addSubscription,
                                            onRefreshSubscription = vm::refreshSubscription,
                                            onRefreshAllSubscriptions = vm::refreshAllSubscriptions,
                                            onDeleteSubscription = vm::deleteSubscription,
                                            onBackup = { backupExportLauncher.launch("iran-vpn-backup.json") },
                                            onRestore = { backupImportLauncher.launch(arrayOf("application/json", "*/*")) }
                                        )

                                        2 -> SpeedTestScreen(
                                            prefs = prefs,
                                            phase = phase,
                                            stats = stats,
                                            activeProfile = profiles.firstOrNull { it.id == stats.activeProfileId },
                                            progress = speedProgress,
                                            servers = speedServers,
                                            selectedServer = selectedSpeedServer,
                                            locatingServers = locatingSpeedServers,
                                            isMeteredNetwork = isMeteredNetwork,
                                            directRouteRequested = speedTestDirectRoute,
                                            onSetDirectRoute = vm::setSpeedTestDirectRoute,
                                            onDiscoverServers = vm::discoverSpeedServers,
                                            onSelectServer = vm::selectSpeedServer,
                                            onSetCustomServer = vm::setCustomSpeedServer,
                                            onGrantMlabConsent = vm::grantMlabConsent,
                                            onStartTest = vm::startSpeedTest,
                                            onStopTest = vm::stopSpeedTest,
                                            onDisconnectForDirectCompare = vm::disconnect,
                                            onClearHistory = vm::clearSpeedTestHistory
                                        )

                                        3 -> SettingsScreen(
                                            prefs = prefs,
                                            logs = logs,
                                            installedApps = installedApps,
                                            onUpdatePrefs = vm::updatePrefs,
                                            onOpenSystemVpnSettings = {
                                                runCatching { startActivity(Intent(Settings.ACTION_VPN_SETTINGS)) }
                                            },
                                            onLoadApps = vm::loadInstalledApps,
                                            onCopyLogs = copyText,
                                            onWipeVault = vm::wipeVault,
                                            updatePanel = {
                                                UpdatePanel(updates, phase == TunnelPhase.DISCONNECTED,
                                                    onCheck = { uiScope.launch { updates.check(automatic = false) } },
                                                    onDownload = { uiScope.launch { updates.download() } },
                                                    onInstall = { uiScope.launch {
                                                        if (vm.tunnelPhase.value == TunnelPhase.DISCONNECTED) {
                                                            val intent = updates.installIntent()
                                                            if (intent != null && vm.tunnelPhase.value == TunnelPhase.DISCONNECTED) {
                                                                runCatching { startActivity(intent) }.onFailure { Toast.makeText(this@MainActivity, if (strings.isFa) "نصب‌کننده در دسترس نیست" else "Package installer unavailable", Toast.LENGTH_LONG).show() }
                                                            }
                                                        }
                                                    } })
                                            }
                                        )
                                    }
                                }

                                // Protective fade scrim beneath floating frosted tab bar
                                val scrimBg = MaterialTheme.colorScheme.background
                                Column(
                                    modifier = Modifier
                                        .align(Alignment.BottomCenter)
                                        .fillMaxWidth()
                                ) {
                                    Box(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .height(106.dp)
                                            .background(
                                                Brush.verticalGradient(
                                                    colors = listOf(
                                                        Color.Transparent,
                                                        scrimBg.copy(alpha = 0.88f),
                                                        scrimBg
                                                    )
                                                )
                                            )
                                    )
                                    Box(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .background(scrimBg)
                                            .navigationBarsPadding()
                                    )
                                }

                                LiquidGlassTabBar(
                                    items = tabItems,
                                    selectedIndex = tab,
                                    accentColor = if (phase == TunnelPhase.CONNECTED) GlassGreenConnected else GlassBlueConnecting,
                                    onSelect = { tab = it },
                                    modifier = Modifier
                                        .align(Alignment.BottomCenter)
                                        .navigationBarsPadding()
                                )

                                SnackbarHost(
                                    hostState = snackbarHostState,
                                    modifier = Modifier
                                        .align(Alignment.BottomCenter)
                                        .navigationBarsPadding()
                                        .padding(bottom = 96.dp)
                                )
                            }
                        }

                        if (showAddConfigDialog) {
                            AddConfigDialog(
                                onPickClipboard = { importFromClipboard() },
                                onPickQr = {
                                    if (ContextCompat.checkSelfPermission(this@MainActivity, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                                        showQrScanner = true
                                    } else {
                                        cameraLauncher.launch(Manifest.permission.CAMERA)
                                    }
                                },
                                onPickFile = { filePickerLauncher.launch(arrayOf("*/*")) },
                                onPickSubscription = { showSubUrlPrompt = true },
                                onPickManual = { proto -> vm.openEditorForNew(proto) },
                                onDismiss = { showAddConfigDialog = false }
                            )
                        }

                        if (showSubUrlPrompt) {
                            var subName by remember { mutableStateOf("") }
                            var subUrl by remember { mutableStateOf("") }
                            AlertDialog(
                                onDismissRequest = { showSubUrlPrompt = false },
                                containerColor = MaterialTheme.colorScheme.surface,
                                title = { Text(strings.subscriptions) },
                                text = {
                                    Column {
                                        OutlinedTextField(
                                            value = subName,
                                            onValueChange = { subName = it },
                                            label = { Text(if (strings.isFa) "نام اشتراک" else "Name") },
                                            singleLine = true,
                                            modifier = Modifier.fillMaxWidth()
                                        )
                                        OutlinedTextField(
                                            value = subUrl,
                                            onValueChange = { subUrl = it },
                                            label = { Text("HTTPS Subscription URL") },
                                            singleLine = true,
                                            modifier = Modifier.fillMaxWidth().padding(top = 8.dp)
                                        )
                                    }
                                },
                                confirmButton = {
                                    Button(onClick = {
                                        if (subUrl.isNotBlank()) vm.addSubscription(subName, subUrl)
                                        showSubUrlPrompt = false
                                    }) { Text(strings.save) }
                                },
                                dismissButton = {
                                    OutlinedButton(onClick = { showSubUrlPrompt = false }) { Text(strings.cancel) }
                                }
                            )
                        }

                        quotaBlocked?.let { p ->
                            AlertDialog(
                                onDismissRequest = vm::dismissQuotaBlocked,
                                containerColor = MaterialTheme.colorScheme.surface,
                                title = { Text(if (strings.isFa) "سقف مصرف تکمیل شده است" else "Data Limit Reached") },
                                text = {
                                    Text(
                                        if (strings.isFa)
                                            "کانفیگ «${p.name}» به سقف ${p.quota.limitValue} ${p.quota.unit.label} رسیده است. برای اتصال مجدد می‌توانید مصرف محلی را بازنشانی کنید یا با اجازه خودتان ادامه دهید."
                                        else
                                            "\"${p.name}\" has reached its ${p.quota.limitValue} ${p.quota.unit.label} local limit. Reset usage or confirm to connect over quota."
                                    )
                                },
                                confirmButton = {
                                    Button(
                                        onClick = {
                                            vm.dismissQuotaBlocked()
                                            vm.resetProfileQuota(p.id)
                                            triggerConnect(p.copy(quota = p.quota.copy(usedRxBytes = 0L, usedTxBytes = 0L, limitReached = false)), true)
                                        }
                                    ) { Text(if (strings.isFa) "بازنشانی و اتصال" else "Reset & Connect") }
                                },
                                dismissButton = {
                                    OutlinedButton(
                                        onClick = {
                                            vm.dismissQuotaBlocked()
                                            triggerConnect(p, true)
                                        }
                                    ) { Text(if (strings.isFa) "اتصال با اجازه" else "Allow Once") }
                                }
                            )
                        }

                        shareConfirmTarget?.let { p ->
                            AlertDialog(
                                onDismissRequest = { shareConfirmTarget = null },
                                containerColor = MaterialTheme.colorScheme.surface,
                                title = { Text(if (strings.isFa) "اشتراک‌گذاری امن" else "Safe Share Warning") },
                                text = {
                                    Text(
                                        if (strings.isFa)
                                            "لینک یا کد QR این کانفیگ شامل اطلاعات حساس (UUID/رمز/کلید) است. فقط با افراد مورد اعتماد به اشتراک بگذارید."
                                        else
                                            "This share link/QR contains sensitive credentials (UUID, password, or key). Share only with trusted recipients."
                                    )
                                },
                                confirmButton = {
                                    Button(
                                        colors = ButtonDefaults.buttonColors(containerColor = AmberWarn),
                                        onClick = {
                                            shareConfirmTarget = null
                                            vm.exportQr(p)
                                        }
                                    ) { Text(if (strings.isFa) "نمایش QR / لینک" else "Show QR / Link") }
                                },
                                dismissButton = {
                                    OutlinedButton(onClick = { shareConfirmTarget = null }) { Text(strings.cancel) }
                                }
                            )
                        }

                        importReport?.let { rep ->
                            ImportReportDialog(
                                report = rep,
                                onAddSubscription = { url ->
                                    vm.dismissImportReport()
                                    vm.addSubscription("Subscription", url)
                                },
                                onCompleteIncomplete = { item ->
                                    item.profile?.let { p ->
                                        vm.openEditorForEdit(p, missingFields = item.missingFields, isNew = true, startInAdvanced = true)
                                    }
                                },
                                onDismiss = vm::dismissImportReport
                            )
                        }

                        qrExport?.let { (title, payload) ->
                            QrExportDialog(
                                title = title,
                                payload = payload,
                                onCopy = copyText,
                                onDismiss = vm::closeQrExport
                            )
                        }

                        if (showQrScanner) {
                            QrScannerDialog(
                                onResult = { text ->
                                    showQrScanner = false
                                    vm.importRawText(text, sourceLabel = "qr")
                                },
                                onDismiss = { showQrScanner = false }
                            )
                        }

                        if (showSplash) {
                            MemorialSplashScreen(
                                onFinished = {
                                    OmniTunnelApp.splashShownThisProcess = true
                                    showSplash = false
                                }
                            )
                        }
                    }
                }
            }
        }
    }
}
