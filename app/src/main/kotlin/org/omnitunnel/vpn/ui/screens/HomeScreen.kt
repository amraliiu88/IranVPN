package org.omnitunnel.vpn.ui.screens

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ArrowDownward
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.ExpandMore
import androidx.compose.material.icons.rounded.PowerSettingsNew
import androidx.compose.material.icons.rounded.Public
import androidx.compose.material.icons.rounded.Route
import androidx.compose.material.icons.rounded.Shield
import androidx.compose.material.icons.rounded.Speed
import androidx.compose.material.icons.rounded.Timer
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStats
import org.omnitunnel.core.model.LatencyProbeType
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.SupportLevel
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.vpn.R
import org.omnitunnel.vpn.ui.components.LiquidGlassSurface
import org.omnitunnel.vpn.ui.components.ProtocolIcon
import org.omnitunnel.vpn.ui.components.ThroughputSparkline
import org.omnitunnel.vpn.ui.components.liquidPressBounce
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.GlassBlueConnecting
import org.omnitunnel.vpn.ui.theme.GlassGrayDisconnected
import org.omnitunnel.vpn.ui.theme.GlassGreenConnected
import org.omnitunnel.vpn.ui.theme.LocalGlassConfig
import org.omnitunnel.vpn.ui.theme.MotionPolicy
import java.util.Locale

/**
 * Single-page, fixed, non-scrolling OLED Liquid Glass Home screen.
 * Houses logo, connect orb, Full Tunnel switch + active route readout, active config,
 * protocol, real ping, live download/upload speed, total data volume (+ quota bar if set),
 * connection duration, exit IP, and dual-line sparkline all on one static screen.
 */
@Composable
fun HomeScreen(
    phase: TunnelPhase,
    stats: TunnelStats,
    profiles: List<VpnProfile>,
    selectedProfile: VpnProfile?,
    fullTunnelEnabled: Boolean,
    splitTunnelMode: SplitTunnelMode,
    onToggleFullTunnel: (Boolean) -> Unit,
    onSelectProfile: (String) -> Unit,
    onToggleConnect: () -> Unit,
    onOpenProfiles: () -> Unit
) {
    val s = LocalAppStrings.current
    val glassCfg = LocalGlassConfig.current
    var nowMs by remember { mutableLongStateOf(System.currentTimeMillis()) }
    var showQuickPicker by remember { mutableStateOf(false) }

    LaunchedEffect(phase, stats.connectedSinceMs) {
        while (phase == TunnelPhase.CONNECTED && stats.connectedSinceMs > 0L) {
            nowMs = System.currentTimeMillis()
            delay(1000L)
        }
    }

    val statusColor by animateColorAsState(
        targetValue = when (phase) {
            TunnelPhase.CONNECTED -> GlassGreenConnected
            TunnelPhase.CONNECTING, TunnelPhase.PREPARING, TunnelPhase.RECONNECTING, TunnelPhase.FAILOVER_SWITCHING -> GlassBlueConnecting
            TunnelPhase.KILL_SWITCH_HOLD -> AmberWarn
            TunnelPhase.ERROR -> CrimsonError
            else -> GlassGrayDisconnected
        },
        animationSpec = tween(MotionPolicy.duration(!glassCfg.reduceMotion, 210)),
        label = "statusColor"
    )

    val isConnecting = phase == TunnelPhase.CONNECTING || phase == TunnelPhase.PREPARING ||
        phase == TunnelPhase.RECONNECTING || phase == TunnelPhase.FAILOVER_SWITCHING
    // A finite state-derived response. No steady-state pulse loop or fake progress.
    val haloScale by animateFloatAsState(
        targetValue = if (glassCfg.reduceMotion) 1f else when {
            isConnecting -> 1.055f
            phase == TunnelPhase.CONNECTED -> 1.025f
            else -> 1f
        },
        animationSpec = tween(MotionPolicy.duration(!glassCfg.reduceMotion, 220)),
        label = "connectionHalo"
    )

    val statusText = when (phase) {
        TunnelPhase.DISCONNECTED -> s.disconnected
        TunnelPhase.PREPARING, TunnelPhase.CONNECTING -> s.connecting
        TunnelPhase.CONNECTED -> s.connected
        TunnelPhase.RECONNECTING -> s.reconnecting
        TunnelPhase.FAILOVER_SWITCHING -> s.failoverSwitching
        TunnelPhase.KILL_SWITCH_HOLD -> s.killSwitchHold
        TunnelPhase.DISCONNECTING -> s.disconnected
        TunnelPhase.ERROR -> s.error
    }

    val elapsedSec = if (phase == TunnelPhase.CONNECTED && stats.connectedSinceMs > 0L) {
        ((nowMs - stats.connectedSinceMs) / 1000L).coerceAtLeast(0L)
    } else 0L

    val activeLatencyMs = stats.latencyMs ?: selectedProfile?.lastLatencyMs
    val activeLatencyType = if (stats.latencyMs != null) stats.latencyType else (selectedProfile?.lastLatencyType ?: LatencyProbeType.NONE)
    val activeFailed = selectedProfile?.lastTestFailed == true && activeLatencyMs == null

    // Honest traffic route readout reflecting real protocol capability + Full Tunnel switch
    val routeDescription = when {
        selectedProfile?.protocol == ProtocolType.MTPROTO ->
            if (s.isFa) "Proxy Only (فقط تلگرام)" else "Proxy Only (Telegram only)"
        fullTunnelEnabled && splitTunnelMode == SplitTunnelMode.DISABLED ->
            if (s.isFa) "Full Tunnel (همه ترافیک)" else "Full Tunnel (All traffic)"
        splitTunnelMode == SplitTunnelMode.ALLOW_ONLY_SELECTED ->
            if (s.isFa) "Split Tunnel (فقط برنامه‌های منتخب)" else "Split Tunnel (Selected apps)"
        splitTunnelMode == SplitTunnelMode.BYPASS_SELECTED ->
            if (s.isFa) "Split Tunnel (دورزدن برنامه‌های منتخب)" else "Split Tunnel (Bypass selected)"
        selectedProfile?.protocol == ProtocolType.SOCKS5 || selectedProfile?.protocol == ProtocolType.HTTP_PROXY ->
            if (s.isFa) "Proxy / LAN Bypass" else "Proxy / LAN Bypass"
        else ->
            if (s.isFa) "Split / LAN Bypass" else "Split / LAN Bypass"
    }

    // Strictly non-scrolling responsive layout:
    // - Compact phones (< 600.dp): single-page fixed vertical layout
    // - Tablets / foldables / landscape (>= 600.dp): balanced 2-column full-width dashboard
    androidx.compose.foundation.layout.BoxWithConstraints(
        modifier = Modifier
            .fillMaxSize()
            .padding(start = 16.dp, end = 16.dp, top = 10.dp, bottom = 94.dp)
    ) {
        val isWide = maxWidth >= 600.dp
        val isCompactH = maxHeight < 650.dp
        val orbOuter = when {
            isWide -> 208.dp
            isCompactH -> 136.dp
            else -> 182.dp
        }
        val orbInner = when {
            isWide -> 160.dp
            isCompactH -> 112.dp
            else -> 142.dp
        }
        val uriHandler = LocalUriHandler.current

        val headerBlock: @Composable () -> Unit = {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Image(
                        painter = painterResource(id = R.drawable.iran_vpn_mark),
                        contentDescription = s.appName,
                        contentScale = ContentScale.Fit,
                        modifier = Modifier
                            .size(38.dp)
                            .clip(RoundedCornerShape(10.dp))
                    )
                    Spacer(Modifier.width(10.dp))
                    Column {
                        Text(
                            text = if (s.isFa) "ایران وی‌پی‌ان · Iran VPN" else "Iran VPN",
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.Bold,
                            color = MaterialTheme.colorScheme.onBackground,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Text(
                            text = "Created by Amirali Jebelli",
                            fontSize = 11.sp,
                            fontWeight = FontWeight.Medium,
                            textDecoration = TextDecoration.Underline,
                            color = GlassBlueConnecting,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.clickable {
                                runCatching { uriHandler.openUri("https://github.com/amraliiu88") }
                            }
                        )
                    }
                }
                if (stats.networkLabel.isNotBlank()) {
                    LiquidGlassSurface(shape = RoundedCornerShape(50), elevated = false) {
                        Text(
                            text = stats.networkLabel,
                            style = MaterialTheme.typography.labelSmall,
                            fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                            color = MaterialTheme.colorScheme.onSurface
                        )
                    }
                }
            }
        }

        val orbBlock: @Composable (Modifier) -> Unit = { orbMod ->
            Box(contentAlignment = Alignment.Center, modifier = orbMod) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Box(contentAlignment = Alignment.Center, modifier = Modifier.size(orbOuter)) {
                        if (!glassCfg.matteLowPowerMode) {
                            Box(
                                modifier = Modifier
                                    .size(orbOuter - 6.dp)
                                    .scale(haloScale)
                                    .clip(CircleShape)
                                    .background(
                                        Brush.radialGradient(
                                            listOf(statusColor.copy(alpha = 0.28f), statusColor.copy(alpha = 0.06f), Color.Transparent)
                                        )
                                    )
                                    .border(1.1.dp, statusColor.copy(alpha = 0.34f), CircleShape)
                            )
                        }
                        if (isConnecting && !glassCfg.reduceMotion && !glassCfg.matteLowPowerMode) {
                            // Only a genuine connecting state owns an indeterminate arc; disposal stops it.
                            val arc = rememberInfiniteTransition(label = "connectArc")
                            val arcAngle by arc.animateFloat(
                                initialValue = 0f, targetValue = 360f,
                                animationSpec = infiniteRepeatable(tween(1450, easing = androidx.compose.animation.core.LinearEasing), RepeatMode.Restart),
                                label = "connectingAngle"
                            )
                            androidx.compose.foundation.Canvas(modifier = Modifier.size(orbOuter - 14.dp)) {
                                drawArc(
                                    color = statusColor,
                                    startAngle = arcAngle,
                                    sweepAngle = 92f,
                                    useCenter = false,
                                    style = androidx.compose.ui.graphics.drawscope.Stroke(
                                        width = 4.dp.toPx(),
                                        cap = androidx.compose.ui.graphics.StrokeCap.Round
                                    )
                                )
                            }
                        }
                        LiquidGlassSurface(
                            shape = CircleShape,
                            tint = statusColor,
                            modifier = Modifier
                                .size(orbInner)
                                .liquidPressBounce()
                                .clickable(onClick = onToggleConnect)
                        ) {
                            Box(contentAlignment = Alignment.Center, modifier = Modifier.fillMaxSize()) {
                                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                                    Icon(
                                        imageVector = Icons.Rounded.PowerSettingsNew,
                                        contentDescription = statusText,
                                        tint = statusColor,
                                        modifier = Modifier.size(if (isCompactH) 38.dp else 48.dp)
                                    )
                                    Spacer(Modifier.height(if (isCompactH) 2.dp else 4.dp))
                                    Text(
                                        text = when (phase) {
                                            TunnelPhase.CONNECTED, TunnelPhase.KILL_SWITCH_HOLD -> s.disconnect
                                            TunnelPhase.CONNECTING, TunnelPhase.PREPARING, TunnelPhase.RECONNECTING, TunnelPhase.FAILOVER_SWITCHING -> s.connecting
                                            else -> s.connect
                                        },
                                        style = if (isCompactH) MaterialTheme.typography.labelLarge else MaterialTheme.typography.titleSmall,
                                        fontWeight = FontWeight.Bold,
                                        color = statusColor
                                    )
                                }
                            }
                        }
                    }
                    Spacer(Modifier.height(if (isCompactH) 2.dp else 6.dp))
                    LiquidGlassSurface(shape = RoundedCornerShape(50), tint = statusColor, elevated = false) {
                        Text(
                            text = buildString {
                                append(statusText)
                                if (phase == TunnelPhase.CONNECTED && stats.activeEngineLabel.isNotBlank()) {
                                    append(" · ")
                                    append(stats.activeEngineLabel.substringBefore(" "))
                                }
                            },
                            style = MaterialTheme.typography.labelSmall,
                            fontWeight = FontWeight.SemiBold,
                            color = statusColor,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp)
                        )
                    }
                    if (!stats.lastError.isNullOrBlank()) {
                        Text(
                            text = stats.lastError.orEmpty(),
                            style = MaterialTheme.typography.labelSmall,
                            color = if (phase == TunnelPhase.KILL_SWITCH_HOLD) AmberWarn else if (phase == TunnelPhase.CONNECTED) AmberWarn else CrimsonError,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(horizontal = 8.dp, vertical = 2.dp)
                        )
                    }
                }
            }
        }

        if (isWide) {
            Column(modifier = Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                headerBlock()
                Row(
                    modifier = Modifier.weight(1f).fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(16.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    LiquidGlassSurface(
                        shape = RoundedCornerShape(24.dp),
                        modifier = Modifier.weight(0.95f).fillMaxSize()
                    ) {
                        orbBlock(Modifier.fillMaxSize())
                    }
                    Column(
                        modifier = Modifier.weight(1.15f).fillMaxSize(),
                        verticalArrangement = Arrangement.spacedBy(10.dp, Alignment.CenterVertically)
                    ) {
                        HomeTelemetryCluster(
                            phase = phase, stats = stats, selectedProfile = selectedProfile,
                            fullTunnelEnabled = fullTunnelEnabled, routeDescription = routeDescription,
                            elapsedSec = elapsedSec, activeLatencyMs = activeLatencyMs,
                            activeLatencyType = activeLatencyType, activeFailed = activeFailed,
                            onToggleFullTunnel = onToggleFullTunnel,
                            onOpenPicker = { if (profiles.isNotEmpty()) showQuickPicker = true else onOpenProfiles() }
                        )
                    }
                }
            }
        } else {
            Column(
                modifier = Modifier.fillMaxSize(),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.SpaceBetween
            ) {
                headerBlock()
                orbBlock(Modifier.weight(1f).fillMaxWidth())
                Column(modifier = Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    HomeTelemetryCluster(
                        phase = phase, stats = stats, selectedProfile = selectedProfile,
                        fullTunnelEnabled = fullTunnelEnabled, routeDescription = routeDescription,
                        elapsedSec = elapsedSec, activeLatencyMs = activeLatencyMs,
                        activeLatencyType = activeLatencyType, activeFailed = activeFailed,
                        onToggleFullTunnel = onToggleFullTunnel,
                        onOpenPicker = { if (profiles.isNotEmpty()) showQuickPicker = true else onOpenProfiles() }
                    )
                }
            }
        }
        if (showQuickPicker) {
            HomeQuickPickerDialog(
                profiles = profiles,
                selectedProfile = selectedProfile,
                onSelectProfile = onSelectProfile,
                onDismiss = { showQuickPicker = false }
            )
        }
    }
}

@Composable
private fun HomeTelemetryCluster(
    phase: TunnelPhase,
    stats: TunnelStats,
    selectedProfile: VpnProfile?,
    fullTunnelEnabled: Boolean,
    routeDescription: String,
    elapsedSec: Long,
    activeLatencyMs: Long?,
    activeLatencyType: LatencyProbeType,
    activeFailed: Boolean,
    onToggleFullTunnel: (Boolean) -> Unit,
    onOpenPicker: () -> Unit
) {
    val s = LocalAppStrings.current
    Column(
        modifier = Modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(8.dp)
    ) {
            // Full Tunnel Switch directly on Home (ON by default)
            Surface(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(16.dp),
                color = MaterialTheme.colorScheme.surface
            ) {
                Row(
                    modifier = Modifier
                        .border(
                            0.75.dp,
                            if (fullTunnelEnabled) GlassGreenConnected.copy(alpha = 0.4f) else AmberWarn.copy(alpha = 0.4f),
                            RoundedCornerShape(16.dp)
                        )
                        .padding(horizontal = 12.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                        Icon(
                            imageVector = Icons.Rounded.Route,
                            contentDescription = null,
                            tint = if (fullTunnelEnabled && selectedProfile?.protocol != ProtocolType.MTPROTO) GlassGreenConnected else AmberWarn,
                            modifier = Modifier.size(18.dp)
                        )
                        Spacer(Modifier.width(8.dp))
                        Column {
                            Text(
                                text = "Full Tunnel",
                                style = MaterialTheme.typography.labelLarge,
                                fontWeight = FontWeight.Bold
                            )
                            Text(
                                text = routeDescription,
                                style = MaterialTheme.typography.labelSmall,
                                color = if (fullTunnelEnabled && selectedProfile?.protocol != ProtocolType.MTPROTO)
                                    GlassGreenConnected else AmberWarn,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                    Switch(
                        checked = fullTunnelEnabled && selectedProfile?.protocol != ProtocolType.MTPROTO,
                        enabled = selectedProfile?.protocol != ProtocolType.MTPROTO,
                        onCheckedChange = onToggleFullTunnel,
                        colors = SwitchDefaults.colors(checkedTrackColor = GlassGreenConnected)
                    )
                }
            }

            // Active Config Switcher + Exit IP + Ping compact card
            Surface(
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(16.dp))
                    .clickable(onClick = onOpenPicker),
                shape = RoundedCornerShape(16.dp),
                color = MaterialTheme.colorScheme.surface
            ) {
                Column(
                    modifier = Modifier
                        .border(0.75.dp, MaterialTheme.colorScheme.outline.copy(alpha = 0.5f), RoundedCornerShape(16.dp))
                        .padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                            if (selectedProfile != null) {
                                ProtocolIcon(selectedProfile.protocol, size = 32.dp)
                                Spacer(Modifier.width(8.dp))
                            }
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = selectedProfile?.name ?: s.noProfileSelected,
                                    style = MaterialTheme.typography.titleSmall,
                                    fontWeight = FontWeight.SemiBold,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis
                                )
                                Text(
                                    text = selectedProfile?.protocol?.shortBadge ?: (if (s.isFa) "لمس برای انتخاب سرور" else "Tap to choose server"),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    maxLines = 1
                                )
                            }
                        }
                        Icon(Icons.Rounded.ExpandMore, null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Icon(Icons.Rounded.Public, null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(14.dp))
                            Spacer(Modifier.width(4.dp))
                            Text(
                                text = if (phase == TunnelPhase.CONNECTED) (stats.exitIp ?: "—") else "—",
                                style = MaterialTheme.typography.labelMedium.copy(fontFeatureSettings = "tnum"),
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1
                            )
                        }
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Icon(Icons.Rounded.Speed, null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(14.dp))
                            Spacer(Modifier.width(4.dp))
                            val pingColor = when {
                                activeFailed -> CrimsonError
                                activeLatencyMs != null && activeLatencyMs < 180 -> GlassGreenConnected
                                activeLatencyMs != null && activeLatencyMs < 350 -> AmberWarn
                                activeLatencyMs != null -> CrimsonError
                                else -> MaterialTheme.colorScheme.onSurfaceVariant
                            }
                            Text(
                                text = when {
                                    activeFailed -> if (s.isFa) "ناموفق" else "Failed"
                                    activeLatencyMs != null && activeLatencyType != LatencyProbeType.NONE -> "${activeLatencyMs}ms (${activeLatencyType.label})"
                                    activeLatencyMs != null -> "${activeLatencyMs}ms"
                                    else -> "—"
                                },
                                style = MaterialTheme.typography.labelMedium.copy(fontFeatureSettings = "tnum"),
                                color = pingColor,
                                fontWeight = FontWeight.Bold
                            )
                        }
                    }
                }
            }

            // Live Speed + Volume + Duration + Minimal Sparkline (+ optional Quota Bar)
            Surface(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(16.dp),
                color = MaterialTheme.colorScheme.surface
            ) {
                Column(
                    modifier = Modifier
                        .border(0.75.dp, MaterialTheme.colorScheme.outline.copy(alpha = 0.5f), RoundedCornerShape(16.dp))
                        .padding(horizontal = 12.dp, vertical = 10.dp)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Icon(Icons.Rounded.ArrowDownward, null, tint = GlassGreenConnected, modifier = Modifier.size(13.dp))
                                Spacer(Modifier.width(3.dp))
                                Text(s.download, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Text(
                                text = formatRate(stats.rxBytesPerSec),
                                style = MaterialTheme.typography.titleSmall.copy(fontFeatureSettings = "tnum"),
                                fontWeight = FontWeight.Bold
                            )
                            Text(
                                text = formatBytes(stats.rxBytes),
                                style = MaterialTheme.typography.labelSmall.copy(fontFeatureSettings = "tnum"),
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                        Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Icon(Icons.Rounded.Timer, null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(13.dp))
                                Spacer(Modifier.width(3.dp))
                                Text(s.duration, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Text(
                                text = formatDuration(elapsedSec),
                                style = MaterialTheme.typography.titleSmall.copy(fontFeatureSettings = "tnum"),
                                fontWeight = FontWeight.Bold
                            )
                            Text(
                                text = formatBytes(stats.rxBytes + stats.txBytes),
                                style = MaterialTheme.typography.labelSmall.copy(fontFeatureSettings = "tnum"),
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                        Column(horizontalAlignment = Alignment.End) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Icon(Icons.Rounded.ArrowUpward, null, tint = GlassBlueConnecting, modifier = Modifier.size(13.dp))
                                Spacer(Modifier.width(3.dp))
                                Text(s.upload, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Text(
                                text = formatRate(stats.txBytesPerSec),
                                style = MaterialTheme.typography.titleSmall.copy(fontFeatureSettings = "tnum"),
                                fontWeight = FontWeight.Bold
                            )
                            Text(
                                text = formatBytes(stats.txBytes),
                                style = MaterialTheme.typography.labelSmall.copy(fontFeatureSettings = "tnum"),
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                    }
                    Spacer(Modifier.height(6.dp))
                    ThroughputSparkline(
                        rxHistory = stats.rxHistory,
                        txHistory = stats.txHistory,
                        downloadColor = GlassGreenConnected,
                        uploadColor = GlassBlueConnecting,
                        modifier = Modifier.height(34.dp)
                    )
                    if (selectedProfile?.quota?.enabled == true && selectedProfile.quota.limitBytes > 0L) {
                        val q = selectedProfile.quota
                        Spacer(Modifier.height(6.dp))
                        LinearProgressIndicator(
                            progress = { q.usageFraction },
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(4.dp)
                                .clip(RoundedCornerShape(2.dp)),
                            color = when {
                                q.isExhausted -> CrimsonError
                                q.isNearLimit -> AmberWarn
                                else -> GlassBlueConnecting
                            }
                        )
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(top = 2.dp),
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Text(
                                text = "${if (s.isFa) "مصرف محلی:" else "Local:"} ${formatBytes(q.usedTotalBytes)}",
                                style = MaterialTheme.typography.labelSmall.copy(fontFeatureSettings = "tnum"),
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                            Text(
                                text = "${if (s.isFa) "باقی‌مانده:" else "Left:"} ${formatBytes(q.remainingBytes)}",
                                style = MaterialTheme.typography.labelSmall.copy(fontFeatureSettings = "tnum"),
                                color = if (q.isExhausted) CrimsonError else MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                    }
                }
            }
        }
    }

@Composable
private fun HomeQuickPickerDialog(
    profiles: List<VpnProfile>,
    selectedProfile: VpnProfile?,
    onSelectProfile: (String) -> Unit,
    onDismiss: () -> Unit
) {
    val s = LocalAppStrings.current
    AlertDialog(
        onDismissRequest = onDismiss,
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "انتخاب سریع سرور" else "Quick Server Switch") },
            text = {
                LazyColumn(modifier = Modifier.heightIn(max = 360.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    items(profiles.sortedWith(compareByDescending<VpnProfile> { it.isFavorite }.thenBy { it.lastLatencyMs ?: Long.MAX_VALUE }), key = { it.id }) { p ->
                        val isSel = p.id == selectedProfile?.id
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(12.dp))
                                .background(if (isSel) MaterialTheme.colorScheme.primaryContainer else Color.Transparent)
                                .clickable {
                                    onSelectProfile(p.id)
                                    onDismiss()
                                }
                                .padding(horizontal = 10.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                                if (isSel) {
                                    Icon(Icons.Rounded.CheckCircle, null, tint = GlassGreenConnected, modifier = Modifier.size(18.dp))
                                    Spacer(Modifier.width(6.dp))
                                }
                                Column {
                                    Text(p.name, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    Text(p.protocol.shortBadge, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                            }
                            Text(
                                text = when {
                                    p.lastTestFailed && p.lastLatencyMs == null -> if (s.isFa) "ناموفق" else "Fail"
                                    p.lastLatencyMs != null -> "${p.lastLatencyMs}ms"
                                    else -> "—"
                                },
                                style = MaterialTheme.typography.labelMedium.copy(fontFeatureSettings = "tnum"),
                                color = if (p.lastLatencyMs != null) GlassGreenConnected else if (p.lastTestFailed) CrimsonError else MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }
                    }
                }
            },
            confirmButton = {
                OutlinedButton(onClick = onDismiss) { Text(s.cancel) }
            }
        )
}

@Composable
fun ProtocolBadge(label: String, level: SupportLevel) {
    val bg = when (level) {
        SupportLevel.FULL -> GlassGreenConnected.copy(alpha = 0.16f)
        SupportLevel.PARTIAL -> AmberWarn.copy(alpha = 0.16f)
        SupportLevel.LIMITED_OS, SupportLevel.LEGACY_UNSUPPORTED -> CrimsonError.copy(alpha = 0.16f)
    }
    val fg = when (level) {
        SupportLevel.FULL -> GlassGreenConnected
        SupportLevel.PARTIAL -> AmberWarn
        SupportLevel.LIMITED_OS, SupportLevel.LEGACY_UNSUPPORTED -> CrimsonError
    }
    Surface(shape = RoundedCornerShape(8.dp), color = bg) {
        Text(
            text = label,
            color = fg,
            style = MaterialTheme.typography.labelSmall,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(horizontal = 7.dp, vertical = 3.dp)
        )
    }
}

fun formatBytes(bytes: Long): String {
    if (bytes < 1024) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024) return String.format(Locale.US, "%.1f KB", kb)
    val mb = kb / 1024.0
    if (mb < 1024) return String.format(Locale.US, "%.2f MB", mb)
    return String.format(Locale.US, "%.2f GB", mb / 1024.0)
}

fun formatRate(bytesPerSec: Long): String = "${formatBytes(bytesPerSec)}/s"

fun formatDuration(seconds: Long): String {
    val h = seconds / 3600
    val m = (seconds % 3600) / 60
    val sec = seconds % 60
    return String.format(Locale.US, "%02d:%02d:%02d", h, m, sec)
}
