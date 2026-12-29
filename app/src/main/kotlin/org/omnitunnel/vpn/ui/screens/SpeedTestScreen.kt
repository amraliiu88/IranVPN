package org.omnitunnel.vpn.ui.screens

import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.CompareArrows
import androidx.compose.material.icons.rounded.ArrowDownward
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.NetworkCheck
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Public
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Security
import androidx.compose.material.icons.rounded.Speed
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material.icons.rounded.WarningAmber
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import org.omnitunnel.core.engine.SpeedTestProgress
import org.omnitunnel.core.engine.SpeedTestStage
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStats
import org.omnitunnel.core.model.SpeedTestResult
import org.omnitunnel.core.model.SpeedTestServer
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.security.AppPreferences
import org.omnitunnel.vpn.ui.components.LiquidGlassSurface
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.GlassBlueConnecting
import org.omnitunnel.vpn.ui.theme.GlassGreenConnected
import org.omnitunnel.vpn.ui.theme.LocalGlassConfig
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.log10
import kotlin.math.sin

@Composable
fun SpeedTestScreen(
    prefs: AppPreferences,
    phase: TunnelPhase,
    stats: TunnelStats,
    activeProfile: VpnProfile?,
    progress: SpeedTestProgress,
    servers: List<SpeedTestServer>,
    selectedServer: SpeedTestServer?,
    locatingServers: Boolean,
    isMeteredNetwork: Boolean,
    directRouteRequested: Boolean = false,
    onSetDirectRoute: (Boolean) -> Unit = {},
    onDiscoverServers: () -> Unit,
    onSelectServer: (SpeedTestServer?) -> Unit,
    onSetCustomServer: (String) -> Unit,
    onGrantMlabConsent: () -> Unit,
    onStartTest: () -> Unit,
    onStopTest: () -> Unit,
    onDisconnectForDirectCompare: () -> Unit,
    onClearHistory: () -> Unit
) {
    val s = LocalAppStrings.current
    val isRunning = progress.stage == SpeedTestStage.LOCATING ||
        progress.stage == SpeedTestStage.PINGING ||
        progress.stage == SpeedTestStage.DOWNLOADING ||
        progress.stage == SpeedTestStage.UPLOADING
    val vpnConnected = phase == TunnelPhase.CONNECTED

    var advancedMode by remember { mutableStateOf(false) }
    var showServerDialog by remember { mutableStateOf(false) }
    var showConsentDialog by remember { mutableStateOf(false) }
    var showDataWarningDialog by remember { mutableStateOf(false) }
    var showCompareDialog by remember { mutableStateOf(false) }
    var showClearConfirm by remember { mutableStateOf(false) }

    val customUrlActive = prefs.speedTestCustomServer.isNotBlank()
    val hasActiveQuota = vpnConnected && activeProfile?.quota?.enabled == true
    val selectedNeedsMlabConsent = selectedServer?.provider == "ndt7" && selectedServer.isCustom.not() && !prefs.mlabConsentGiven

    val launchWithChecks: () -> Unit = {
        when {
            selectedNeedsMlabConsent -> showConsentDialog = true
            isMeteredNetwork || hasActiveQuota -> showDataWarningDialog = true
            else -> onStartTest()
        }
    }

    val routeTitle = when {
        phase == TunnelPhase.KILL_SWITCH_HOLD -> if (s.isFa) "Kill Switch فعال (مسدود)" else "Kill Switch Hold (Blocked)"
        directRouteRequested && vpnConnected -> if (s.isFa) "درخواست مسیر مستقیم (هشدار افشای IP)" else "Direct Route Requested (Real IP Exposed!)"
        vpnConnected -> if (s.isFa) "از طریق VPN: ${stats.activeProfileName.ifBlank { activeProfile?.name.orEmpty() }}"
                        else "Via VPN: ${stats.activeProfileName.ifBlank { activeProfile?.name.orEmpty() }}"
        else -> if (s.isFa) "اتصال مستقیم (بدون VPN)" else "Direct Internet (VPN Off)"
    }

    val stageLabel = when (progress.stage) {
        SpeedTestStage.IDLE -> if (s.isFa) "آماده تست سرعت روی هر اینترنتی (مستقیم یا VPN)" else "Ready on any internet (Direct or VPN)"
        SpeedTestStage.LOCATING -> if (s.isFa) "در حال یافتن سریع‌ترین سرور در دسترس..." else "Finding best reachable server..."
        SpeedTestStage.PINGING -> if (s.isFa) "اندازه‌گیری پینگ..." else "Measuring latency..."
        SpeedTestStage.DOWNLOADING -> if (s.isFa) "در حال تست سرعت دانلود..." else "Testing download speed..."
        SpeedTestStage.UPLOADING -> if (s.isFa) "در حال تست سرعت آپلود..." else "Testing upload speed..."
        SpeedTestStage.COMPLETED -> if (s.isFa) "تست تکمیل شد" else "Test completed"
        SpeedTestStage.CANCELLED -> if (s.isFa) "تست متوقف شد" else "Test stopped"
        SpeedTestStage.ERROR -> progress.error ?: (if (s.isFa) "خطا در اجرای تست" else "Test failed")
    }

    val activeEngineText = when {
        progress.engineLabel.isNotBlank() -> progress.engineLabel
        selectedServer?.provider == "cloudflare" -> "Cloudflare Edge HTTPS"
        selectedServer?.provider == "http_dl" -> selectedServer.machine
        selectedServer?.isCustom == true || customUrlActive -> "NDT7 · Custom Server"
        selectedServer?.provider == "ndt7" -> "M-Lab NDT7"
        else -> if (s.isFa) "خودکار (Cloudflare / NDT7 / CDN)" else "Auto (Cloudflare / NDT7 / CDN)"
    }

    val gaugeAccent = when (progress.stage) {
        SpeedTestStage.DOWNLOADING -> GlassBlueConnecting
        SpeedTestStage.UPLOADING -> GlassGreenConnected
        SpeedTestStage.ERROR -> CrimsonError
        SpeedTestStage.COMPLETED -> if (vpnConnected && !directRouteRequested) GlassGreenConnected else GlassBlueConnecting
        else -> if (vpnConnected && !directRouteRequested) GlassGreenConnected else GlassBlueConnecting
    }

    Box(modifier = Modifier.fillMaxSize(), contentAlignment = Alignment.TopCenter) {
        LazyColumn(
            modifier = Modifier.widthIn(max = 720.dp).fillMaxWidth(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 120.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
        // Header with compact Advanced Mode toggle (default OFF for minimal Speedtest.net feel)
        item {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Rounded.Speed, contentDescription = null, tint = gaugeAccent, modifier = Modifier.size(26.dp))
                    Spacer(Modifier.width(8.dp))
                    Column {
                        Text(
                            text = s.tabSpeedTest,
                            style = MaterialTheme.typography.titleLarge,
                            fontWeight = FontWeight.Bold
                        )
                        Text(
                            text = activeEngineText,
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    LiquidGlassSurface(
                        shape = RoundedCornerShape(14.dp),
                        tint = if (advancedMode) GlassBlueConnecting else null,
                        elevated = false,
                        modifier = Modifier.clickable { advancedMode = !advancedMode }
                    ) {
                        Text(
                            text = if (s.isFa) "پیشرفته" else "Advanced",
                            style = MaterialTheme.typography.labelSmall,
                            fontWeight = FontWeight.SemiBold,
                            color = if (advancedMode) GlassBlueConnecting else MaterialTheme.colorScheme.onSurface,
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp)
                        )
                    }
                    if (advancedMode) {
                        LiquidGlassSurface(
                            shape = RoundedCornerShape(14.dp),
                            elevated = false,
                            modifier = Modifier.clickable(enabled = !isRunning) { showCompareDialog = true }
                        ) {
                            Icon(
                                Icons.AutoMirrored.Rounded.CompareArrows,
                                contentDescription = "Compare",
                                modifier = Modifier.padding(7.dp).size(16.dp),
                                tint = GlassBlueConnecting
                            )
                        }
                    }
                }
            }
        }

        // Route & network banner
        item {
            LiquidGlassSurface(
                shape = RoundedCornerShape(18.dp),
                tint = when {
                    directRouteRequested && vpnConnected -> AmberWarn
                    vpnConnected -> GlassGreenConnected
                    else -> GlassBlueConnecting
                },
                elevated = false
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                        Icon(
                            imageVector = when {
                                directRouteRequested && vpnConnected -> Icons.Rounded.WarningAmber
                                vpnConnected -> Icons.Rounded.Security
                                else -> Icons.Rounded.Public
                            },
                            contentDescription = null,
                            tint = when {
                                directRouteRequested && vpnConnected -> AmberWarn
                                vpnConnected -> GlassGreenConnected
                                else -> GlassBlueConnecting
                            },
                            modifier = Modifier.size(20.dp)
                        )
                        Spacer(Modifier.width(10.dp))
                        Column {
                            Text(
                                text = routeTitle,
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                            val netLabel = buildString {
                                append(stats.networkLabel.ifBlank { if (isMeteredNetwork) "Cellular" else "Network" })
                                if (isMeteredNetwork) append(if (s.isFa) " · محدود" else " · Metered")
                                val exit = progress.exitIp ?: stats.exitIp
                                if (!exit.isNullOrBlank()) append(" · IP: $exit")
                            }
                            Text(
                                text = netLabel,
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                    if (hasActiveQuota) {
                        Text(
                            text = if (s.isFa) "ثبت در سقف" else "Quota ON",
                            style = MaterialTheme.typography.labelSmall,
                            color = AmberWarn,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }
            }
        }

        // Main Gauge + Start/Stop Glass Card
        item {
            LiquidGlassSurface(
                shape = RoundedCornerShape(28.dp),
                tint = gaugeAccent
            ) {
                Column(
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 18.dp),
                    horizontalAlignment = Alignment.CenterHorizontally
                ) {
                    SpeedometerGauge(
                        currentMbps = progress.currentMbps,
                        stage = progress.stage,
                        accent = gaugeAccent,
                        elapsedFraction = progress.elapsedFraction
                    )

                    Text(
                        text = stageLabel,
                        style = MaterialTheme.typography.bodySmall,
                        color = if (progress.stage == SpeedTestStage.ERROR) CrimsonError else MaterialTheme.colorScheme.onSurfaceVariant,
                        textAlign = TextAlign.Center,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.padding(top = 2.dp, bottom = 14.dp)
                    )

                    // Big Start / Stop button
                    Button(
                        onClick = { if (isRunning) onStopTest() else launchWithChecks() },
                        colors = ButtonDefaults.buttonColors(
                            containerColor = if (isRunning) CrimsonError else gaugeAccent,
                            contentColor = Color.White
                        ),
                        shape = RoundedCornerShape(22.dp),
                        modifier = Modifier.fillMaxWidth(0.72f).height(52.dp)
                    ) {
                        Icon(
                            imageVector = if (isRunning) Icons.Rounded.Stop else Icons.Rounded.PlayArrow,
                            contentDescription = null,
                            modifier = Modifier.size(22.dp)
                        )
                        Spacer(Modifier.width(8.dp))
                        Text(
                            text = when {
                                isRunning -> if (s.isFa) "توقف تست" else "Stop Test"
                                progress.stage == SpeedTestStage.COMPLETED || progress.stage == SpeedTestStage.ERROR ->
                                    if (s.isFa) "تکرار تست" else "Run Again"
                                else -> if (s.isFa) "شروع تست سرعت" else "Start Test"
                            },
                            fontWeight = FontWeight.Bold,
                            fontSize = 15.sp
                        )
                    }

                    if (!isRunning && progress.stage == SpeedTestStage.ERROR && (vpnConnected || phase == TunnelPhase.KILL_SWITCH_HOLD)) {
                        Spacer(Modifier.height(8.dp))
                        OutlinedButton(
                            onClick = onDisconnectForDirectCompare,
                            shape = RoundedCornerShape(16.dp)
                        ) {
                            Text(
                                text = if (s.isFa) "قطع VPN و تست مستقیم اینترنت" else "Disconnect VPN & Test Direct",
                                style = MaterialTheme.typography.labelMedium,
                                color = AmberWarn,
                                fontWeight = FontWeight.SemiBold
                            )
                        }
                    }

                    Spacer(Modifier.height(16.dp))

                    // Primary Download / Upload metrics
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(10.dp)
                    ) {
                        SpeedMetricTile(
                            label = s.download,
                            value = if (progress.downloadMbps > 0.0) formatMbps(progress.downloadMbps) else "—",
                            unit = "Mbps",
                            icon = Icons.Rounded.ArrowDownward,
                            accent = GlassBlueConnecting,
                            modifier = Modifier.weight(1f)
                        )
                        SpeedMetricTile(
                            label = s.upload,
                            value = if (progress.uploadMbps > 0.0) formatMbps(progress.uploadMbps) else "—",
                            unit = "Mbps",
                            icon = Icons.Rounded.ArrowUpward,
                            accent = GlassGreenConnected,
                            modifier = Modifier.weight(1f)
                        )
                    }

                    Spacer(Modifier.height(10.dp))

                    // Primary Ping metric (always visible for minimal Speedtest.net feel)
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        SmallMetricChip(
                            label = if (s.isFa) "پینگ" else "Ping",
                            value = progress.pingMs?.let { String.format(Locale.US, "%.1f ms", it) } ?: "—",
                            modifier = Modifier.weight(1f)
                        )
                        if (advancedMode && progress.jitterMs != null) {
                            SmallMetricChip(
                                label = "Jitter",
                                value = String.format(Locale.US, "%.1f ms", progress.jitterMs!!),
                                modifier = Modifier.weight(1f)
                            )
                        }
                        if (advancedMode && progress.packetLossPercent != null) {
                            SmallMetricChip(
                                label = if (s.isFa) "افت/Retrans" else "Loss",
                                value = String.format(Locale.US, "%.2f%%", progress.packetLossPercent!!),
                                modifier = Modifier.weight(1f)
                            )
                        }
                    }

                    val totalBytes = progress.bytesDownloaded + progress.bytesUploaded
                    if (totalBytes > 0L) {
                        Text(
                            text = (if (s.isFa) "حجم واقعی مصرف‌شده در این تست: " else "Actual test data used: ") +
                                formatBytesCompact(totalBytes),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.padding(top = 10.dp)
                        )
                    }
                }
            }
        }

        if (advancedMode) {
            // Route selector (default VPN active; Direct shows explicit real-IP exposure warning)
            item {
                LiquidGlassSurface(
                    shape = RoundedCornerShape(18.dp),
                    tint = if (directRouteRequested) AmberWarn else GlassGreenConnected,
                    elevated = false
                ) {
                    Column(modifier = Modifier.fillMaxWidth().padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Text(
                            text = if (s.isFa) "مسیر تست سرعت" else "Test Route",
                            style = MaterialTheme.typography.labelMedium,
                            fontWeight = FontWeight.SemiBold
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                            OutlinedButton(
                                onClick = { onSetDirectRoute(false) },
                                enabled = !isRunning,
                                modifier = Modifier.weight(1f),
                                colors = if (!directRouteRequested) ButtonDefaults.outlinedButtonColors(containerColor = GlassGreenConnected.copy(alpha = 0.16f)) else ButtonDefaults.outlinedButtonColors()
                            ) {
                                Text(if (s.isFa) "VPN (پیش‌فرض)" else "VPN (Default)", maxLines = 1, style = MaterialTheme.typography.labelSmall)
                            }
                            OutlinedButton(
                                onClick = { onSetDirectRoute(true) },
                                enabled = !isRunning,
                                modifier = Modifier.weight(1f),
                                colors = if (directRouteRequested) ButtonDefaults.outlinedButtonColors(containerColor = AmberWarn.copy(alpha = 0.2f)) else ButtonDefaults.outlinedButtonColors()
                            ) {
                                Text(if (s.isFa) "مستقیم (Direct)" else "Direct", maxLines = 1, style = MaterialTheme.typography.labelSmall, color = if (directRouteRequested) AmberWarn else MaterialTheme.colorScheme.onSurface)
                            }
                        }
                        if (directRouteRequested) {
                            val activeViaTun = vpnConnected && org.omnitunnel.core.engine.TunnelStateBus.activeLocalSocks == null
                            Text(
                                text = if (activeViaTun) {
                                    if (s.isFa) "تونل سیستم (Full Tunnel/TUN) فعال است؛ برای تست مستقیم واقعی باید VPN را قطع کنید."
                                    else "Full Tunnel (TUN) is active at OS level; disconnect VPN for a true Direct test."
                                } else {
                                    if (s.isFa) "هشدار: مسیر Direct پراکسی VPN را دور می‌زند و IP واقعی شما را برای سرور تست آشکار می‌کند."
                                    else "Warning: Direct route bypasses the VPN proxy and exposes your real IP address to the test server."
                                },
                                style = MaterialTheme.typography.labelSmall,
                                color = AmberWarn
                            )
                        }
                    }
                }
            }

            // Server Selector Card
            item {
                LiquidGlassSurface(
                    shape = RoundedCornerShape(20.dp),
                    elevated = false,
                    modifier = Modifier.clickable(enabled = !isRunning) { showServerDialog = true }
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                            Icon(Icons.Rounded.NetworkCheck, contentDescription = null, tint = GlassBlueConnecting, modifier = Modifier.size(20.dp))
                            Spacer(Modifier.width(10.dp))
                            Column {
                                Text(
                                    text = if (s.isFa) "سرور تست سرعت" else "Test Server",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                                val activeSrv = progress.server ?: selectedServer
                                Text(
                                    text = when {
                                        activeSrv != null -> activeSrv.displayLabel
                                        customUrlActive -> prefs.speedTestCustomServer
                                        else -> if (s.isFa) "خودکار (Cloudflare / NDT7 / CDN)" else "Auto (Cloudflare / NDT7 / CDN)"
                                    },
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.SemiBold,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                            }
                        }
                        if (locatingServers) {
                            CircularProgressIndicator(modifier = Modifier.size(18.dp), strokeWidth = 2.dp)
                        } else {
                            Text(
                                text = if (s.isFa) "تغییر" else "Change",
                                style = MaterialTheme.typography.labelMedium,
                                color = GlassBlueConnecting,
                                fontWeight = FontWeight.SemiBold
                            )
                        }
                    }
                }
            }

            // History Header
            item {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(top = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Text(
                        text = if (s.isFa) "تاریخچه تست‌ها (${prefs.speedTestHistory.size})" else "Test History (${prefs.speedTestHistory.size})",
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold
                    )
                    if (prefs.speedTestHistory.isNotEmpty()) {
                        TextButton(onClick = { showClearConfirm = true }) {
                            Icon(Icons.Rounded.DeleteOutline, contentDescription = null, modifier = Modifier.size(16.dp), tint = CrimsonError)
                            Spacer(Modifier.width(4.dp))
                            Text(if (s.isFa) "پاک کردن" else "Clear", color = CrimsonError, style = MaterialTheme.typography.labelSmall)
                        }
                    }
                }
            }

            if (prefs.speedTestHistory.isEmpty()) {
                item {
                    LiquidGlassSurface(shape = RoundedCornerShape(18.dp), elevated = false) {
                        Text(
                            text = if (s.isFa)
                                "هنوز تستی انجام نشده است. تمام نتایج از اندازه‌گیری واقعی ثبت می‌شوند."
                            else
                                "No tests yet. All results are saved from real measurements.",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            modifier = Modifier.padding(16.dp)
                        )
                    }
                }
            } else {
                items(prefs.speedTestHistory, key = { it.id }) { item ->
                    HistoryCard(item)
                }
            }
        }
    }
    }

    // Server Picker Dialog
    if (showServerDialog) {
        var customInput by remember { mutableStateOf(prefs.speedTestCustomServer) }
        AlertDialog(
            onDismissRequest = { showServerDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "انتخاب سرور تست سرعت" else "Select Speed Test Server") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = if (s.isFa) "سرورهای در دسترس:" else "Available Servers:",
                            style = MaterialTheme.typography.labelMedium,
                            fontWeight = FontWeight.SemiBold
                        )
                        IconButton(onClick = {
                            if (!prefs.mlabConsentGiven) {
                                showServerDialog = false
                                showConsentDialog = true
                            } else {
                                onDiscoverServers()
                            }
                        }) {
                            Icon(Icons.Rounded.Refresh, contentDescription = "Refresh M-Lab")
                        }
                    }

                    // Auto mode
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(10.dp))
                            .background(if (selectedServer == null && prefs.speedTestCustomServer.isBlank()) GlassBlueConnecting.copy(alpha = 0.2f) else Color.Transparent)
                            .clickable {
                                onSetCustomServer("")
                                onSelectServer(null)
                                showServerDialog = false
                            }
                            .padding(10.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = if (s.isFa) "خودکار — بهترین سرور (Cloudflare / NDT7 / CDN)" else "Auto — Best reachable (Cloudflare / NDT7 / CDN)",
                            style = MaterialTheme.typography.bodySmall,
                            fontWeight = FontWeight.SemiBold
                        )
                    }

                    servers.take(6).forEach { srv ->
                        val isSel = selectedServer?.id == srv.id
                        val tag = when (srv.provider) {
                            "cloudflare" -> "HTTPS"
                            "http_dl" -> "DL"
                            else -> "NDT7"
                        }
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(10.dp))
                                .background(if (isSel) GlassGreenConnected.copy(alpha = 0.2f) else Color.Transparent)
                                .clickable {
                                    onSetCustomServer("")
                                    onSelectServer(srv)
                                    showServerDialog = false
                                }
                                .padding(10.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Text(srv.displayLabel, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Spacer(Modifier.width(6.dp))
                            Text(
                                listOf(srv.country, tag).filter { it.isNotBlank() }.joinToString(" · "),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                    }

                    HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                    Text(
                        text = if (s.isFa) "یا سرور NDT7 اختصاصی / خودمیزبان:" else "Or custom self-hosted NDT7 server:",
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                    OutlinedTextField(
                        value = customInput,
                        onValueChange = { customInput = it },
                        placeholder = { Text("wss://ndt.example.com:443") },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth()
                    )
                }
            },
            confirmButton = {
                Button(onClick = {
                    onSetCustomServer(customInput.trim())
                    showServerDialog = false
                }) { Text(s.save) }
            },
            dismissButton = {
                OutlinedButton(onClick = { showServerDialog = false }) { Text(s.cancel) }
            }
        )
    }

    // M-Lab Open Data Policy Consent Dialog
    if (showConsentDialog) {
        AlertDialog(
            onDismissRequest = { showConsentDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            icon = { Icon(Icons.Rounded.WarningAmber, contentDescription = null, tint = AmberWarn) },
            title = { Text(if (s.isFa) "رضایت سیاست داده M-Lab NDT7" else "M-Lab NDT7 Data Policy") },
            text = {
                Text(
                    if (s.isFa)
                        "این تست از زیرساخت متن‌باز M-Lab NDT7 (Apache-2.0) استفاده می‌کند و از Ookla Speedtest.net بدون مجوز تجاری استفاده نمی‌کند. طبق سیاست شفاف M-Lab، نتایج تست شامل IP خروجی جهت پژوهش عمومی منتشر می‌شوند. در صورت عدم تمایل می‌توانید در بخش سرور، آدرس سرور NDT7 اختصاصی خودتان را وارد کنید."
                    else
                        "Iran VPN uses open-source M-Lab NDT7 (Apache-2.0), never unauthorized commercial Speedtest.net APIs. Under M-Lab's open data policy, test results including your exit IP are published for public research. If you prefer privacy, configure your own self-hosted NDT7 server instead."
                )
            },
            confirmButton = {
                Button(onClick = {
                    showConsentDialog = false
                    onGrantMlabConsent()
                    if (isMeteredNetwork || hasActiveQuota) showDataWarningDialog = true else onStartTest()
                }) { Text(if (s.isFa) "موافقم و شروع تست" else "Agree & Start") }
            },
            dismissButton = {
                OutlinedButton(onClick = {
                    showConsentDialog = false
                    showServerDialog = true
                }) { Text(if (s.isFa) "سرور اختصاصی" else "Custom Server") }
            }
        )
    }

    // Pre-test Data Usage Warning Dialog (Metered / Quota-limited config)
    if (showDataWarningDialog) {
        AlertDialog(
            onDismissRequest = { showDataWarningDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            icon = { Icon(Icons.Rounded.WarningAmber, contentDescription = null, tint = AmberWarn) },
            title = { Text(if (s.isFa) "هشدار مصرف اینترنت" else "Data Usage Warning") },
            text = {
                val reasons = buildList {
                    if (isMeteredNetwork) add(if (s.isFa) "اینترنت سیم‌کارت/محدود فعال است" else "You are on a metered / cellular connection")
                    if (hasActiveQuota) add(if (s.isFa) "کانفیگ فعال دارای سقف مصرف است و حجم تست از آن کم می‌شود" else "Active VPN config has a Data Usage Limit; test bytes will count toward it")
                }.joinToString(" • ")
                Text(
                    if (s.isFa)
                        "$reasons. تست سرعت می‌تواند بسته به سرعت خط، ۱۰ تا بیش از ۱۵۰ مگابایت داده مصرف کند. ادامه می‌دهید؟"
                    else
                        "$reasons. A speed test may consume 10–150+ MB depending on line speed. Continue?"
                )
            },
            confirmButton = {
                Button(onClick = {
                    showDataWarningDialog = false
                    onStartTest()
                }) { Text(if (s.isFa) "ادامه و شروع" else "Continue") }
            },
            dismissButton = {
                OutlinedButton(onClick = { showDataWarningDialog = false }) { Text(s.cancel) }
            }
        )
    }

    // Explicit VPN vs Direct Compare Dialog (never auto-disconnects!)
    if (showCompareDialog) {
        val lastVpn = prefs.speedTestHistory.firstOrNull { it.vpnActive }
        val lastDirect = prefs.speedTestHistory.firstOrNull { !it.vpnActive }
        AlertDialog(
            onDismissRequest = { showCompareDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "مقایسه VPN با اینترنت مستقیم" else "Compare VPN vs Direct") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        if (s.isFa)
                            "برنامه هرگز VPN را به‌صورت خودکار قطع نمی‌کند. مقایسه بر اساس آخرین نتایج ثبت‌شده انجام می‌شود:"
                        else
                            "Iran VPN never auto-disconnects your VPN. Comparison uses your latest saved real results:",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                    CompareRow(
                        label = if (s.isFa) "با VPN" else "With VPN",
                        res = lastVpn,
                        accent = GlassGreenConnected
                    )
                    CompareRow(
                        label = if (s.isFa) "مستقیم" else "Direct",
                        res = lastDirect,
                        accent = GlassBlueConnecting
                    )
                    if (lastVpn != null && lastDirect != null) {
                        val dlDiff = lastVpn.downloadMbps - lastDirect.downloadMbps
                        val sign = if (dlDiff >= 0) "+" else ""
                        Text(
                            text = (if (s.isFa) "تفاوت دانلود (VPN − مستقیم): " else "Download delta (VPN − Direct): ") +
                                String.format(Locale.US, "%s%.1f Mbps", sign, dlDiff),
                            style = MaterialTheme.typography.labelMedium,
                            fontWeight = FontWeight.Bold,
                            color = if (dlDiff >= 0) GlassGreenConnected else AmberWarn
                        )
                    }
                }
            },
            confirmButton = {
                if (vpnConnected) {
                    Button(
                        colors = ButtonDefaults.buttonColors(containerColor = AmberWarn),
                        onClick = {
                            showCompareDialog = false
                            onDisconnectForDirectCompare()
                        }
                    ) { Text(if (s.isFa) "قطع VPN برای تست مستقیم" else "Disconnect for Direct Test") }
                } else {
                    Button(onClick = { showCompareDialog = false }) { Text(if (s.isFa) "باشه" else "OK") }
                }
            },
            dismissButton = {
                if (vpnConnected) {
                    OutlinedButton(onClick = { showCompareDialog = false }) { Text(s.cancel) }
                }
            }
        )
    }

    if (showClearConfirm) {
        AlertDialog(
            onDismissRequest = { showClearConfirm = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "پاک کردن تاریخچه" else "Clear History") },
            text = { Text(if (s.isFa) "همه نتایج ذخیره‌شده تست سرعت حذف شوند؟" else "Delete all saved speed test history?") },
            confirmButton = {
                Button(
                    colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                    onClick = {
                        showClearConfirm = false
                        onClearHistory()
                    }
                ) { Text(s.delete) }
            },
            dismissButton = {
                OutlinedButton(onClick = { showClearConfirm = false }) { Text(s.cancel) }
            }
        )
    }
}

@Composable
private fun SpeedometerGauge(
    currentMbps: Double,
    stage: SpeedTestStage,
    accent: Color,
    elapsedFraction: Float
) {
    val cfg = LocalGlassConfig.current
    // Adaptive logarithmic scale 0..1000 Mbps so 5 Mbps, 50 Mbps, and 500 Mbps all read crisply
    val normalizedTarget = if (currentMbps <= 0.0) 0f else (log10(currentMbps + 1.0) / 3.0).toFloat().coerceIn(0f, 1f)
    val sweepFrac by animateFloatAsState(
        targetValue = normalizedTarget,
        animationSpec = if (cfg.reduceMotion) spring(stiffness = Spring.StiffnessHigh) else spring(dampingRatio = 0.78f, stiffness = Spring.StiffnessLow),
        label = "gaugeNeedle"
    )
    val trackColor = if (cfg.isDark) Color.White.copy(alpha = 0.12f) else Color.Black.copy(alpha = 0.10f)

    Box(
        modifier = Modifier.size(216.dp),
        contentAlignment = Alignment.Center
    ) {
        Canvas(modifier = Modifier.fillMaxSize().padding(10.dp)) {
            val stroke = 16.dp.toPx()
            val arcSize = Size(size.width - stroke, size.height - stroke)
            val topLeft = Offset(stroke / 2f, stroke / 2f)
            val startAngle = 140f
            val totalSweep = 260f

            // Background track
            drawArc(
                color = trackColor,
                startAngle = startAngle,
                sweepAngle = totalSweep,
                useCenter = false,
                topLeft = topLeft,
                size = arcSize,
                style = Stroke(width = stroke, cap = StrokeCap.Round)
            )
            // Active arc driven strictly by real Mbps
            if (sweepFrac > 0.005f) {
                drawArc(
                    brush = Brush.sweepGradient(
                        0f to GlassBlueConnecting,
                        0.5f to accent,
                        1f to GlassGreenConnected
                    ),
                    startAngle = startAngle,
                    sweepAngle = totalSweep * sweepFrac,
                    useCenter = false,
                    topLeft = topLeft,
                    size = arcSize,
                    style = Stroke(width = stroke, cap = StrokeCap.Round)
                )
            }
            // Subtle inner progress ring during test phase
            if (elapsedFraction > 0f && elapsedFraction < 1f) {
                val inset = stroke * 1.45f
                drawArc(
                    color = accent.copy(alpha = 0.45f),
                    startAngle = startAngle,
                    sweepAngle = totalSweep * elapsedFraction,
                    useCenter = false,
                    topLeft = Offset(inset, inset),
                    size = Size(size.width - inset * 2, size.height - inset * 2),
                    style = Stroke(width = 3.dp.toPx(), cap = StrokeCap.Round)
                )
            }
            // Tick dot at current value
            val angleDeg = startAngle + totalSweep * sweepFrac
            val rad = angleDeg * PI / 180.0
            val r = arcSize.width / 2f
            val cx = size.width / 2f + (r * cos(rad)).toFloat()
            val cy = size.height / 2f + (r * sin(rad)).toFloat()
            drawCircle(color = Color.White, radius = 6.dp.toPx(), center = Offset(cx, cy))
        }

        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            Column(horizontalAlignment = Alignment.CenterHorizontally) {
                val headline = when (stage) {
                    SpeedTestStage.DOWNLOADING, SpeedTestStage.UPLOADING -> formatMbps(currentMbps)
                    SpeedTestStage.COMPLETED -> "OK"
                    else -> "—"
                }
                Text(
                    text = headline,
                    fontSize = 36.sp,
                    fontWeight = FontWeight.Bold,
                    color = if (stage == SpeedTestStage.COMPLETED) accent else MaterialTheme.colorScheme.onBackground
                )
                Text(
                    text = if (stage == SpeedTestStage.COMPLETED) "DONE" else "Mbps",
                    style = MaterialTheme.typography.labelMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }
    }
}

@Composable
private fun SpeedMetricTile(
    label: String,
    value: String,
    unit: String,
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    accent: Color,
    modifier: Modifier = Modifier
) {
    Column(
        modifier = modifier
            .clip(RoundedCornerShape(16.dp))
            .background(accent.copy(alpha = 0.12f))
            .padding(horizontal = 12.dp, vertical = 10.dp),
        horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, contentDescription = null, tint = accent, modifier = Modifier.size(16.dp))
            Spacer(Modifier.width(4.dp))
            Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Spacer(Modifier.height(4.dp))
        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            Row(verticalAlignment = Alignment.Bottom) {
                Text(value, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
                Spacer(Modifier.width(4.dp))
                Text(unit, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 3.dp))
            }
        }
    }
}

@Composable
private fun SmallMetricChip(
    label: String,
    value: String,
    modifier: Modifier = Modifier
) {
    Column(
        modifier = modifier
            .clip(RoundedCornerShape(14.dp))
            .background(MaterialTheme.colorScheme.onSurface.copy(alpha = 0.06f))
            .padding(vertical = 8.dp, horizontal = 6.dp),
        horizontalAlignment = Alignment.CenterHorizontally
    ) {
        Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            Text(value, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.SemiBold, maxLines = 1)
        }
    }
}

@Composable
private fun CompareRow(label: String, res: SpeedTestResult?, accent: Color) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(12.dp))
            .background(accent.copy(alpha = 0.12f))
            .padding(horizontal = 10.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(label, style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.SemiBold, color = accent)
        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            if (res == null) {
                Text("—", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            } else {
                val pingTxt = res.pingMs?.let { "${String.format(Locale.US, "%.0f", it)}ms" } ?: "—"
                Text(
                    "↓${formatMbps(res.downloadMbps)}  ↑${formatMbps(res.uploadMbps)}  $pingTxt",
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.SemiBold
                )
            }
        }
    }
}

@Composable
private fun HistoryCard(item: SpeedTestResult) {
    val dateFmt = remember { SimpleDateFormat("yyyy-MM-dd HH:mm", Locale.US) }
    val stamp = remember(item.timestampMs) { dateFmt.format(Date(item.timestampMs)) }
    val routeColor = if (item.vpnActive) GlassGreenConnected else GlassBlueConnecting
    LiquidGlassSurface(shape = RoundedCornerShape(18.dp), elevated = false) {
        Column(modifier = Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 10.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = item.routeLabel.ifBlank { if (item.vpnActive) "VPN" else "Direct" },
                    style = MaterialTheme.typography.labelMedium,
                    color = routeColor,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f)
                )
                CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                    Text(stamp, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            Spacer(Modifier.height(6.dp))
            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text("↓ ${formatMbps(item.downloadMbps)} Mbps", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Bold, color = GlassBlueConnecting)
                    Text("↑ ${formatMbps(item.uploadMbps)} Mbps", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Bold, color = GlassGreenConnected)
                    Text(
                        item.pingMs?.let { String.format(Locale.US, "%.0f ms", it) } ?: "—",
                        style = MaterialTheme.typography.labelMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                }
            }
            Spacer(Modifier.height(4.dp))
            val meta = buildString {
                append(listOf(item.city, item.country).filter { it.isNotBlank() }.joinToString(", ").ifBlank { item.serverName })
                if (item.exitIp.isNotBlank()) append(" · ${item.exitIp}")
                if (item.totalBytes > 0L) append(" · ${formatBytesCompact(item.totalBytes)}")
            }
            Text(meta, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

private fun formatMbps(v: Double): String = when {
    v >= 100.0 -> String.format(Locale.US, "%.0f", v)
    v >= 10.0 -> String.format(Locale.US, "%.1f", v)
    else -> String.format(Locale.US, "%.2f", v)
}

private fun formatBytesCompact(bytes: Long): String {
    if (bytes < 1024L) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.0f KB", kb)
    val mb = kb / 1024.0
    if (mb < 1024.0) return String.format(Locale.US, "%.1f MB", mb)
    return String.format(Locale.US, "%.2f GB", mb / 1024.0)
}
