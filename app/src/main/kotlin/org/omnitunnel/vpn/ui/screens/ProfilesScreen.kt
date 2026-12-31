package org.omnitunnel.vpn.ui.screens

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.EnterTransition
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Backup
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.CheckCircle
import androidx.compose.material.icons.rounded.Checklist
import androidx.compose.material.icons.rounded.ClearAll
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.ContentCopy
import androidx.compose.material.icons.rounded.DataUsage
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.DeleteSweep
import androidx.compose.material.icons.rounded.DriveFileRenameOutline
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.FilterList
import androidx.compose.material.icons.rounded.SelectAll
import androidx.compose.material.icons.rounded.HealthAndSafety
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.Menu
import androidx.compose.material.icons.rounded.MoreVert
import androidx.compose.material.icons.rounded.NetworkCheck
import androidx.compose.material.icons.rounded.PowerSettingsNew
import androidx.compose.material.icons.rounded.QrCode2
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Restore
import androidx.compose.material.icons.rounded.RssFeed
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.Star
import androidx.compose.material.icons.rounded.StarOutline
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import org.omnitunnel.core.engine.ProbeResult
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.model.BatchImportResult
import org.omnitunnel.core.model.ImportItem
import org.omnitunnel.core.model.LatencyProbeType
import org.omnitunnel.core.model.ProtocolFamily
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.Socks5Config
import org.omnitunnel.core.model.Subscription
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.vpn.ui.components.LiquidGlassSurface
import org.omnitunnel.vpn.ui.components.ProtocolIcon
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.GlassBlueConnecting
import org.omnitunnel.vpn.ui.theme.GlassGreenConnected
import org.omnitunnel.vpn.ui.theme.LocalGlassConfig
import org.omnitunnel.vpn.ui.theme.TealConnected
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

enum class ConfigSortMode { PING, NAME, PROTOCOL, LAST_USED }
enum class ConfigHealthFilter { ALL, REACHABLE, FAILED, UNTESTED, FAVORITES, QUOTA_EXCEEDED }

data class BatchTestProgress(
    val running: Boolean = false,
    val total: Int = 0,
    val done: Int = 0
)

/**
 * Unified «کانفیگ‌ها» / Configs screen holding ALL VPN and proxy configs (incl. SOCKS5/HTTP/MTProto).
 *
 * Header (strict physical LTR): Hamburger menu (☰) on LEFT, Title centered, Add (+) on RIGHT.
 * NO horizontal scrolling import bars; compact low-height cards with protocol icon LEFT and 3-dot menu RIGHT.
 */
@Composable
fun ProfilesScreen(
    profiles: List<VpnProfile>,
    subscriptions: List<Subscription>,
    selectedProfileId: String?,
    activeProfileId: String?,
    tunnelPhase: TunnelPhase,
    probeResults: Map<String, ProbeResult>,
    testingIds: Set<String>,
    batchProgress: BatchTestProgress,
    onSelect: (String) -> Unit,
    onConnectProfile: (VpnProfile) -> Unit,
    onDisconnect: () -> Unit,
    onOpenTelegram: (VpnProfile) -> Unit,
    onOpenAddMenu: () -> Unit,
    onEdit: (VpnProfile, Boolean) -> Unit,
    onRename: (String, String) -> Unit,
    onDuplicate: (String) -> Unit,
    onToggleFavorite: (String) -> Unit,
    onTest: (VpnProfile) -> Unit,
    onTestTunnelHealth: (VpnProfile) -> Unit,
    onTestAll: (List<VpnProfile>) -> Unit,
    onStopBatchTest: () -> Unit,
    onSelectFastest: (List<VpnProfile>) -> Unit,
    onShareSafe: (VpnProfile) -> Unit,
    onDelete: (String) -> Unit,
    onBulkDelete: (Set<String>) -> Unit,
    onBulkMoveGroup: (Set<String>, String) -> Unit,
    onFindDuplicates: () -> List<VpnProfile>,
    onDeleteDuplicates: (List<String>) -> Unit,
    onAddSubscription: (String, String) -> Unit,
    onRefreshSubscription: (Subscription) -> Unit,
    onRefreshAllSubscriptions: () -> Unit,
    onDeleteSubscription: (String) -> Unit,
    onBackup: () -> Unit,
    onRestore: () -> Unit
) {
    val s = LocalAppStrings.current
    val glassCfg = LocalGlassConfig.current

    var query by remember { mutableStateOf("") }
    var searchExpanded by remember { mutableStateOf(false) }
    var sortMode by remember { mutableStateOf(ConfigSortMode.PING) }
    var healthFilter by remember { mutableStateOf(ConfigHealthFilter.ALL) }
    var familyFilter by remember { mutableStateOf<ProtocolFamily?>(null) }

    var showDrawer by remember { mutableStateOf(false) }
    var showSortDialog by remember { mutableStateOf(false) }
    var showFilterDialog by remember { mutableStateOf(false) }
    var showSubDialog by remember { mutableStateOf(false) }
    var showDupDialog by remember { mutableStateOf(false) }
    var showBulkDeleteConfirm by remember { mutableStateOf(false) }
    var dupPreview by remember { mutableStateOf<List<VpnProfile>>(emptyList()) }

    var multiSelectMode by remember { mutableStateOf(false) }
    var selectedIds by remember { mutableStateOf<Set<String>>(emptySet()) }
    var showMoveGroupDialog by remember { mutableStateOf(false) }

    var renameTarget by remember { mutableStateOf<VpnProfile?>(null) }
    var infoTarget by remember { mutableStateOf<VpnProfile?>(null) }

    val filtered = remember(profiles, query, sortMode, healthFilter, familyFilter, probeResults) {
        val base = profiles.filter { p ->
            val probe = probeResults[p.id]
            val failed = (probe != null && (!probe.reachable || probe.authOk == false)) || (p.lastTestFailed && p.lastLatencyMs == null)
            val reachable = (probe?.reachable == true && probe.authOk != false) || (p.lastLatencyMs != null && !failed)
            val matchesHealth = when (healthFilter) {
                ConfigHealthFilter.ALL -> true
                ConfigHealthFilter.REACHABLE -> reachable
                ConfigHealthFilter.FAILED -> failed
                ConfigHealthFilter.UNTESTED -> !reachable && !failed
                ConfigHealthFilter.FAVORITES -> p.isFavorite
                ConfigHealthFilter.QUOTA_EXCEEDED -> p.quota.isExhausted
            }
            val matchesFamily = familyFilter == null || ProtocolFamily.forProtocol(p.protocol) == familyFilter
            val matchesQuery = query.isBlank() ||
                p.name.contains(query, true) ||
                p.server.contains(query, true) ||
                p.protocol.displayName.contains(query, true) ||
                p.group.contains(query, true)
            matchesHealth && matchesFamily && matchesQuery
        }
        when (sortMode) {
            ConfigSortMode.PING -> base.sortedWith(
                compareByDescending<VpnProfile> { it.isFavorite }
                    .thenBy { it.lastLatencyMs == null }
                    .thenBy { it.lastLatencyMs ?: Long.MAX_VALUE }
            )
            ConfigSortMode.NAME -> base.sortedBy { it.name.lowercase(Locale.ROOT) }
            ConfigSortMode.PROTOCOL -> base.sortedWith(compareBy({ ProtocolFamily.forProtocol(it.protocol).ordinal }, { it.name.lowercase(Locale.ROOT) }))
            ConfigSortMode.LAST_USED -> base.sortedByDescending { it.lastUsedAt }
        }
    }

    Box(modifier = Modifier.fillMaxSize()) {
        Column(modifier = Modifier.fillMaxSize()) {
            // Top bar: strictly physical LTR -> Hamburger LEFT, Title CENTER, Add (+) RIGHT
            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    LiquidGlassSurface(
                        shape = RoundedCornerShape(14.dp),
                        elevated = false,
                        modifier = Modifier.size(42.dp)
                    ) {
                        IconButton(onClick = { showDrawer = true }) {
                            Icon(Icons.Rounded.Menu, contentDescription = "Menu")
                        }
                    }

                    Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Text(
                            text = if (s.isFa) "کانفیگ‌ها" else "Configs",
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.Bold
                        )
                        Text(
                            text = "${filtered.size} / ${profiles.size}",
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }

                    // Search magnifying glass right next to + (strictly physical RIGHT pair)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                        LiquidGlassSurface(
                            shape = RoundedCornerShape(14.dp),
                            tint = if (searchExpanded || query.isNotEmpty()) GlassBlueConnecting else null,
                            elevated = false,
                            modifier = Modifier.size(42.dp)
                        ) {
                            IconButton(onClick = {
                                searchExpanded = !searchExpanded
                                if (!searchExpanded) query = ""
                            }) {
                                Icon(
                                    Icons.Rounded.Search,
                                    contentDescription = "Search",
                                    tint = if (searchExpanded || query.isNotEmpty()) GlassBlueConnecting else MaterialTheme.colorScheme.onSurface
                                )
                            }
                        }
                        // + button strictly for adding a config
                        LiquidGlassSurface(
                            shape = RoundedCornerShape(14.dp),
                            tint = GlassBlueConnecting,
                            elevated = false,
                            modifier = Modifier.size(42.dp)
                        ) {
                            IconButton(onClick = onOpenAddMenu) {
                                Icon(Icons.Rounded.Add, contentDescription = "Add Config", tint = GlassBlueConnecting)
                            }
                        }
                    }
                }
            }

            // Expandable Inline Search Field (hidden until magnifying glass tapped)
            AnimatedVisibility(
                visible = searchExpanded || query.isNotEmpty(),
                enter = if (glassCfg.reduceMotion) EnterTransition.None else fadeIn(tween(150)) + expandVertically(tween(180)),
                exit = if (glassCfg.reduceMotion) ExitTransition.None else fadeOut(tween(100)) + shrinkVertically(tween(150))
            ) {
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    placeholder = { Text(s.searchHint, maxLines = 1) },
                    leadingIcon = { Icon(Icons.Rounded.Search, null, modifier = Modifier.size(18.dp)) },
                    trailingIcon = {
                        IconButton(onClick = { query = ""; searchExpanded = false }) {
                            Icon(Icons.Rounded.Close, null, modifier = Modifier.size(18.dp))
                        }
                    },
                    singleLine = true,
                    shape = RoundedCornerShape(14.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp)
                )
            }

            Spacer(Modifier.height(6.dp))

            // Batch Ping All Progress Banner
            if (batchProgress.running) {
                Card(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 4.dp),
                    shape = RoundedCornerShape(12.dp),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant)
                ) {
                    Column(modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Text(
                                text = if (s.isFa) "در حال تست پینگ: ${batchProgress.done} از ${batchProgress.total}"
                                else "Ping All: ${batchProgress.done} / ${batchProgress.total}",
                                style = MaterialTheme.typography.labelMedium,
                                fontWeight = FontWeight.SemiBold
                            )
                            OutlinedButton(
                                onClick = onStopBatchTest,
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 2.dp),
                                modifier = Modifier.height(28.dp)
                            ) {
                                Icon(Icons.Rounded.Stop, null, modifier = Modifier.size(14.dp), tint = CrimsonError)
                                Spacer(Modifier.width(4.dp))
                                Text(if (s.isFa) "توقف" else "Stop", style = MaterialTheme.typography.labelSmall, color = CrimsonError)
                            }
                        }
                        Spacer(Modifier.height(4.dp))
                        LinearProgressIndicator(
                            progress = { if (batchProgress.total > 0) batchProgress.done.toFloat() / batchProgress.total else 0f },
                            modifier = Modifier.fillMaxWidth().height(4.dp).clip(RoundedCornerShape(2.dp))
                        )
                    }
                }
            }

            // Active Filter badge (clearable)
            if (healthFilter != ConfigHealthFilter.ALL || familyFilter != null) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 2.dp),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    if (familyFilter != null) {
                        FilterChip(
                            selected = true,
                            onClick = { familyFilter = null },
                            label = { Text(if (s.isFa) familyFilter!!.displayNameFa else familyFilter!!.displayNameEn, maxLines = 1) },
                            trailingIcon = { Icon(Icons.Rounded.Close, null, modifier = Modifier.size(14.dp)) }
                        )
                    }
                    if (healthFilter != ConfigHealthFilter.ALL) {
                        FilterChip(
                            selected = true,
                            onClick = { healthFilter = ConfigHealthFilter.ALL },
                            label = { Text(healthFilter.name, maxLines = 1) },
                            trailingIcon = { Icon(Icons.Rounded.Close, null, modifier = Modifier.size(14.dp)) }
                        )
                    }
                }
            }

            // Multi-select bulk toolbar (Long-press any card or open via menu)
            if (multiSelectMode) {
                Card(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 4.dp),
                    shape = RoundedCornerShape(12.dp),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text(
                            text = if (s.isFa) "${selectedIds.size} انتخاب" else "${selectedIds.size} sel",
                            fontWeight = FontWeight.Bold,
                            style = MaterialTheme.typography.labelMedium,
                            modifier = Modifier.padding(start = 4.dp)
                        )
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            IconButton(
                                onClick = { selectedIds = filtered.map { it.id }.toSet() },
                                modifier = Modifier.size(34.dp)
                            ) {
                                Icon(Icons.Rounded.SelectAll, "Select All", modifier = Modifier.size(19.dp))
                            }
                            IconButton(
                                onClick = { selectedIds = emptySet() },
                                modifier = Modifier.size(34.dp)
                            ) {
                                Icon(Icons.Rounded.ClearAll, "Clear Selection", modifier = Modifier.size(19.dp))
                            }
                            IconButton(
                                onClick = { onTestAll(profiles.filter { it.id in selectedIds }) },
                                modifier = Modifier.size(34.dp)
                            ) {
                                Icon(Icons.Rounded.NetworkCheck, "Ping Selected", modifier = Modifier.size(19.dp))
                            }
                            IconButton(
                                onClick = { dupPreview = onFindDuplicates(); showDupDialog = true },
                                modifier = Modifier.size(34.dp)
                            ) {
                                Icon(Icons.Rounded.DeleteSweep, "Remove Duplicates", modifier = Modifier.size(19.dp))
                            }
                            IconButton(
                                onClick = { if (selectedIds.isNotEmpty()) showBulkDeleteConfirm = true },
                                modifier = Modifier.size(34.dp)
                            ) {
                                Icon(Icons.Rounded.Delete, "Delete Selected", tint = CrimsonError, modifier = Modifier.size(19.dp))
                            }
                            IconButton(
                                onClick = { multiSelectMode = false; selectedIds = emptySet() },
                                modifier = Modifier.size(34.dp)
                            ) {
                                Icon(Icons.Rounded.Close, "Exit Multi-Select", modifier = Modifier.size(19.dp))
                            }
                        }
                    }
                }
            }

            // Responsive Config Cards Grid (1 col phones, 2-3 cols tablets/landscape!)
            androidx.compose.foundation.lazy.grid.LazyVerticalGrid(
                columns = androidx.compose.foundation.lazy.grid.GridCells.Adaptive(minSize = 310.dp),
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(start = 14.dp, end = 14.dp, top = 6.dp, bottom = 124.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                if (filtered.isEmpty()) {
                    item(span = { androidx.compose.foundation.lazy.grid.GridItemSpan(maxLineSpan) }) {
                        Card(
                            shape = RoundedCornerShape(16.dp),
                            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)
                        ) {
                            Column(
                                modifier = Modifier.fillMaxWidth().padding(24.dp),
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                Text(
                                    text = s.noProfilesYet,
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                                Button(onClick = onOpenAddMenu) {
                                    Icon(Icons.Rounded.Add, null)
                                    Spacer(Modifier.width(6.dp))
                                    Text(if (s.isFa) "افزودن کانفیگ" else "Add Config")
                                }
                            }
                        }
                    }
                } else {
                    items(filtered.size, key = { filtered[it].id }) { idx ->
                        val profile = filtered[idx]
                        CompactConfigCard(
                            profile = profile,
                            isSelected = profile.id == selectedProfileId,
                            isActiveConnected = profile.id == activeProfileId && tunnelPhase == TunnelPhase.CONNECTED,
                            probe = probeResults[profile.id],
                            testing = profile.id in testingIds,
                            multiSelectMode = multiSelectMode,
                            checked = profile.id in selectedIds,
                            onCardClick = {
                                if (multiSelectMode) {
                                    selectedIds = if (profile.id in selectedIds) selectedIds - profile.id else selectedIds + profile.id
                                } else {
                                    onSelect(profile.id)
                                }
                            },
                            onCardLongClick = {
                                multiSelectMode = true
                                selectedIds = selectedIds + profile.id
                            },
                            onConnect = { onConnectProfile(profile) },
                            onDisconnect = onDisconnect,
                            onOpenTelegram = { onOpenTelegram(profile) },
                            onEdit = { onEdit(profile, false) },
                            onEditQuota = { onEdit(profile, true) },
                            onTest = { onTest(profile) },
                            onTestTunnelHealth = { onTestTunnelHealth(profile) },
                            onRename = { renameTarget = profile },
                            onDuplicate = { onDuplicate(profile.id) },
                            onToggleFavorite = { onToggleFavorite(profile.id) },
                            onShareSafe = { onShareSafe(profile) },
                            onInfo = { infoTarget = profile },
                            onDelete = { onDelete(profile.id) }
                        )
                    }
                }
            }
        }

        // Frosted Matte Liquid Glass Hamburger Drawer (physical LEFT side, 100% opaque matte backing!)
        AnimatedVisibility(
            visible = showDrawer,
            enter = if (glassCfg.reduceMotion) EnterTransition.None else fadeIn(tween(150)),
            exit = if (glassCfg.reduceMotion) ExitTransition.None else fadeOut(tween(110))
        ) {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .background(Color.Black.copy(alpha = 0.58f))
                    .clickable { showDrawer = false }
            )
        }
        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            AnimatedVisibility(
                visible = showDrawer,
                enter = if (glassCfg.reduceMotion) EnterTransition.None else slideInHorizontally(tween(220), initialOffsetX = { -it }),
                exit = if (glassCfg.reduceMotion) ExitTransition.None else slideOutHorizontally(tween(180), targetOffsetX = { -it }),
                modifier = Modifier.align(Alignment.CenterStart)
            ) {
                CompositionLocalProvider(LocalLayoutDirection provides if (s.isFa) LayoutDirection.Rtl else LayoutDirection.Ltr) {
                    LiquidGlassSurface(
                        shape = RoundedCornerShape(topEnd = 26.dp, bottomEnd = 26.dp),
                        elevated = true,
                        modifier = Modifier
                            .fillMaxHeight()
                            .width(292.dp)
                            .padding(bottom = 86.dp)
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxSize()
                                .verticalScroll(rememberScrollState())
                                .padding(horizontal = 14.dp, vertical = 16.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp)
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth().padding(bottom = 6.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Text(
                                    if (s.isFa) "مدیریت همه کانفیگ‌ها" else "Manage Configs",
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.Bold
                                )
                                IconButton(onClick = { showDrawer = false }, modifier = Modifier.size(32.dp)) {
                                    Icon(Icons.Rounded.Close, "Close")
                                }
                            }
                            HorizontalDivider()
                            Spacer(Modifier.height(4.dp))

                            DrawerItem(Icons.Rounded.NetworkCheck, if (s.isFa) "تست پینگ همه (Ping All)" else "Ping All") {
                                showDrawer = false
                                onTestAll(filtered)
                            }
                            if (batchProgress.running) {
                                DrawerItem(Icons.Rounded.Stop, if (s.isFa) "توقف تست گروهی" else "Stop Batch Test", tint = CrimsonError) {
                                    showDrawer = false
                                    onStopBatchTest()
                                }
                            }
                            DrawerItem(Icons.Rounded.Bolt, if (s.isFa) "انتخاب خودکار سریع‌ترین سرور سالم" else "Select Fastest Healthy") {
                                showDrawer = false
                                onSelectFastest(filtered)
                            }
                            DrawerItem(Icons.Rounded.FilterList, if (s.isFa) "مرتب‌سازی (${sortMode.name})" else "Sort (${sortMode.name})") {
                                showDrawer = false
                                showSortDialog = true
                            }
                            DrawerItem(Icons.Rounded.FilterList, if (s.isFa) "فیلتر پروتکل / سلامت" else "Filter Protocol / Health") {
                                showDrawer = false
                                showFilterDialog = true
                            }
                            DrawerItem(Icons.Rounded.Checklist, if (s.isFa) "انتخاب چندتایی و مدیریت گروهی" else "Multi-Select & Bulk Manage") {
                                showDrawer = false
                                multiSelectMode = !multiSelectMode
                                selectedIds = emptySet()
                            }
                            HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                            DrawerItem(Icons.Rounded.RssFeed, if (s.isFa) "مدیریت اشتراک‌ها (Subscriptions)" else "Subscriptions (${subscriptions.size})") {
                                showDrawer = false
                                showSubDialog = true
                            }
                            DrawerItem(Icons.Rounded.Refresh, if (s.isFa) "به‌روزرسانی همه اشتراک‌ها" else "Refresh All Subscriptions") {
                                showDrawer = false
                                onRefreshAllSubscriptions()
                            }
                            DrawerItem(Icons.Rounded.Backup, if (s.isFa) "پشتیبان‌گیری (Backup JSON)" else "Backup Configs (JSON)") {
                                showDrawer = false
                                onBackup()
                            }
                            DrawerItem(Icons.Rounded.Restore, if (s.isFa) "بازیابی نسخه پشتیبان (Restore)" else "Restore Backup") {
                                showDrawer = false
                                onRestore()
                            }
                            DrawerItem(Icons.Rounded.DeleteSweep, if (s.isFa) "حذف موارد تکراری (با پیش‌نمایش)" else "Remove Duplicates (Preview)", tint = AmberWarn) {
                                showDrawer = false
                                dupPreview = onFindDuplicates()
                                showDupDialog = true
                            }
                        }
                    }
                }
            }
        }
    }

    // Dialogs
    if (showSortDialog) {
        AlertDialog(
            onDismissRequest = { showSortDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "مرتب‌سازی کانفیگ‌ها" else "Sort Configs") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(
                        ConfigSortMode.PING to (if (s.isFa) "بر اساس پینگ" else "By Ping"),
                        ConfigSortMode.NAME to (if (s.isFa) "بر اساس نام" else "By Name"),
                        ConfigSortMode.PROTOCOL to (if (s.isFa) "بر اساس نوع پروتکل" else "By Protocol"),
                        ConfigSortMode.LAST_USED to (if (s.isFa) "بر اساس آخرین استفاده" else "By Last Used")
                    ).forEach { (mode, label) ->
                        FilterChip(
                            selected = sortMode == mode,
                            onClick = { sortMode = mode; showSortDialog = false },
                            label = { Text(label) },
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                }
            },
            confirmButton = { OutlinedButton(onClick = { showSortDialog = false }) { Text(s.cancel) } }
        )
    }

    if (showFilterDialog) {
        AlertDialog(
            onDismissRequest = { showFilterDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "فیلتر کانفیگ‌ها" else "Filter Configs") },
            text = {
                LazyColumn(modifier = Modifier.heightIn(max = 380.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    item { Text(if (s.isFa) "وضعیت سلامت:" else "Health:", style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold) }
                    items(ConfigHealthFilter.entries) { f ->
                        FilterChip(
                            selected = healthFilter == f,
                            onClick = { healthFilter = f },
                            label = { Text(f.name) },
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                    item {
                        Spacer(Modifier.height(6.dp))
                        Text(if (s.isFa) "خانواده پروتکل:" else "Protocol Family:", style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.Bold)
                    }
                    item {
                        FilterChip(
                            selected = familyFilter == null,
                            onClick = { familyFilter = null },
                            label = { Text(s.allGroups) },
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                    items(ProtocolFamily.entries) { fam ->
                        FilterChip(
                            selected = familyFilter == fam,
                            onClick = { familyFilter = fam },
                            label = { Text(if (s.isFa) fam.displayNameFa else fam.displayNameEn) },
                            modifier = Modifier.fillMaxWidth()
                        )
                    }
                }
            },
            confirmButton = { Button(onClick = { showFilterDialog = false }) { Text("OK") } }
        )
    }

    if (showDupDialog) {
        AlertDialog(
            onDismissRequest = { showDupDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "پیش‌نمایش موارد تکراری" else "Duplicate Preview") },
            text = {
                if (dupPreview.isEmpty()) {
                    Text(if (s.isFa) "هیچ کانفیگ تکراری یافت نشد." else "No duplicate configs found.")
                } else {
                    LazyColumn(modifier = Modifier.heightIn(max = 260.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        item {
                            Text(
                                if (s.isFa) "${dupPreview.size} کانفیگ تکراری برای حذف شناسایی شد:" else "${dupPreview.size} duplicates will be removed:",
                                style = MaterialTheme.typography.bodySmall,
                                color = AmberWarn
                            )
                        }
                        items(dupPreview, key = { it.id }) { d ->
                            Text("• ${d.name} (${d.protocol.shortBadge} · ${d.server}:${d.port})", style = MaterialTheme.typography.labelSmall)
                        }
                    }
                }
            },
            confirmButton = {
                if (dupPreview.isNotEmpty()) {
                    Button(
                        colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                        onClick = {
                            onDeleteDuplicates(dupPreview.map { it.id })
                            showDupDialog = false
                        }
                    ) { Text(if (s.isFa) "تأیید و حذف" else "Remove Duplicates") }
                } else {
                    Button(onClick = { showDupDialog = false }) { Text("OK") }
                }
            },
            dismissButton = { OutlinedButton(onClick = { showDupDialog = false }) { Text(s.cancel) } }
        )
    }

    if (showMoveGroupDialog) {
        var groupName by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showMoveGroupDialog = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "انتقال به گروه جدید" else "Move to Group") },
            text = {
                OutlinedTextField(
                    value = groupName,
                    onValueChange = { groupName = it },
                    label = { Text(if (s.isFa) "نام گروه" else "Group Name") },
                    singleLine = true
                )
            },
            confirmButton = {
                Button(onClick = {
                    if (groupName.isNotBlank()) {
                        onBulkMoveGroup(selectedIds, groupName.trim())
                        selectedIds = emptySet()
                        multiSelectMode = false
                    }
                    showMoveGroupDialog = false
                }) { Text(s.save) }
            },
            dismissButton = { OutlinedButton(onClick = { showMoveGroupDialog = false }) { Text(s.cancel) } }
        )
    }

    if (showBulkDeleteConfirm) {
        val count = selectedIds.size
        AlertDialog(
            onDismissRequest = { showBulkDeleteConfirm = false },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "تأیید حذف گروهی" else "Delete Selected") },
            text = {
                Text(
                    if (s.isFa) "آیا از حذف $count کانفیگ انتخاب‌شده مطمئن هستید؟ این عمل قابل بازگشت نیست."
                    else "Delete $count selected config(s)? This cannot be undone."
                )
            },
            confirmButton = {
                Button(
                    colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                    onClick = {
                        onBulkDelete(selectedIds)
                        selectedIds = emptySet()
                        multiSelectMode = false
                        showBulkDeleteConfirm = false
                    }
                ) { Text(if (s.isFa) "تأیید حذف" else "Delete") }
            },
            dismissButton = { OutlinedButton(onClick = { showBulkDeleteConfirm = false }) { Text(s.cancel) } }
        )
    }

    if (showSubDialog) {
        SubscriptionsDialog(
            subscriptions = subscriptions,
            profiles = profiles,
            onAdd = onAddSubscription,
            onRefresh = onRefreshSubscription,
            onDelete = onDeleteSubscription,
            onDismiss = { showSubDialog = false }
        )
    }

    renameTarget?.let { target ->
        var newName by remember(target.id) { mutableStateOf(target.name) }
        AlertDialog(
            onDismissRequest = { renameTarget = null },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "تغییر نام کانفیگ" else "Rename Config") },
            text = {
                OutlinedTextField(value = newName, onValueChange = { newName = it }, singleLine = true, modifier = Modifier.fillMaxWidth())
            },
            confirmButton = {
                Button(onClick = { onRename(target.id, newName); renameTarget = null }) { Text(s.save) }
            },
            dismissButton = { OutlinedButton(onClick = { renameTarget = null }) { Text(s.cancel) } }
        )
    }

    infoTarget?.let { p ->
        val fmt = remember { SimpleDateFormat("yyyy-MM-dd HH:mm", Locale.US) }
        val testedStr = p.lastTestedAt?.let { fmt.format(Date(it)) } ?: "—"
        val usedStr = if (p.lastUsedAt > 0L) fmt.format(Date(p.lastUsedAt)) else "—"
        AlertDialog(
            onDismissRequest = { infoTarget = null },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(p.name) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text("${if (s.isFa) "پروتکل:" else "Protocol:"} ${p.protocol.displayName}", style = MaterialTheme.typography.bodySmall)
                    Text("${if (s.isFa) "آدرس:" else "Server:"} ${p.server}:${p.port}", style = MaterialTheme.typography.bodySmall)
                    Text("${if (s.isFa) "گروه:" else "Group:"} ${p.group}", style = MaterialTheme.typography.bodySmall)
                    Text("${if (s.isFa) "موتور:" else "Engine:"} ${p.protocol.engineKind.name} (${p.protocol.supportLevel.name})", style = MaterialTheme.typography.bodySmall)
                    Text(
                        "${if (s.isFa) "پینگ:" else "Ping:"} ${if (p.lastLatencyMs != null) "${p.lastLatencyMs}ms (${p.lastLatencyType.label})" else if (p.lastTestFailed) (if (s.isFa) "ناموفق/Timeout" else "Failed/Timeout") else "—"}",
                        style = MaterialTheme.typography.bodySmall
                    )
                    Text("${if (s.isFa) "آخرین تست:" else "Last tested:"} $testedStr", style = MaterialTheme.typography.bodySmall)
                    Text("${if (s.isFa) "آخرین استفاده:" else "Last used:"} $usedStr", style = MaterialTheme.typography.bodySmall)
                    if (p.lastTestDetail.isNotBlank()) {
                        Text(p.lastTestDetail, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                    Text(
                        "${if (s.isFa) "مصرف محلی دستگاه:" else "Local usage:"} ↓ ${formatBytes(p.quota.usedRxBytes)} · ↑ ${formatBytes(p.quota.usedTxBytes)}",
                        style = MaterialTheme.typography.bodySmall
                    )
                    if (p.quota.enabled) {
                        Text(
                            "${if (s.isFa) "سقف:" else "Limit:"} ${p.quota.limitValue} ${p.quota.unit.label} · ${if (s.isFa) "باقی‌مانده:" else "Left:"} ${formatBytes(p.quota.remainingBytes)}",
                            style = MaterialTheme.typography.bodySmall
                        )
                    }
                    if (p.quota.serverQuotaTotalBytes != null && p.quota.serverQuotaTotalBytes!! > 0L) {
                        Text(
                            "${if (s.isFa) "سهمیه اعلام‌شده سرور:" else "Server quota:"} ${formatBytes(p.quota.serverQuotaUsedBytes ?: 0L)} / ${formatBytes(p.quota.serverQuotaTotalBytes!!)}",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.primary
                        )
                    }
                    if (p.config is Socks5Config) {
                        val sc = p.config as Socks5Config
                        Text("TCP: ${sc.lastTcpSupported ?: "?"} · UDP: ${sc.lastUdpSupported ?: "?"}", style = MaterialTheme.typography.labelSmall)
                    }
                }
            },
            confirmButton = { Button(onClick = { infoTarget = null }) { Text("OK") } }
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun CompactConfigCard(
    profile: VpnProfile,
    isSelected: Boolean,
    isActiveConnected: Boolean,
    probe: ProbeResult?,
    testing: Boolean,
    multiSelectMode: Boolean,
    checked: Boolean,
    onCardClick: () -> Unit,
    onCardLongClick: () -> Unit = {},
    onConnect: () -> Unit,
    onDisconnect: () -> Unit,
    onOpenTelegram: () -> Unit,
    onEdit: () -> Unit,
    onEditQuota: () -> Unit,
    onTest: () -> Unit,
    onTestTunnelHealth: () -> Unit,
    onRename: () -> Unit,
    onDuplicate: () -> Unit,
    onToggleFavorite: () -> Unit,
    onShareSafe: () -> Unit,
    onInfo: () -> Unit,
    onDelete: () -> Unit
) {
    val s = LocalAppStrings.current
    var menuExpanded by remember { mutableStateOf(false) }

    val ms = probe?.latencyMs ?: profile.lastLatencyMs
    val failed = (probe != null && (!probe.reachable || probe.authOk == false)) || (profile.lastTestFailed && ms == null)
    val isTimeout = probe?.isTimeout == true || profile.lastTestDetail.contains("Timeout", ignoreCase = true)
    val pingText = when {
        failed -> if (isTimeout) "Timeout" else (if (s.isFa) "ناموفق" else "Fail")
        ms != null -> "${ms} ms"
        else -> "—"
    }
    val pingColor = when {
        failed -> CrimsonError
        ms != null && ms < 180 -> GlassGreenConnected
        ms != null && ms < 350 -> AmberWarn
        ms != null -> CrimsonError
        else -> MaterialTheme.colorScheme.onSurfaceVariant
    }

    val borderColor = when {
        isActiveConnected -> GlassGreenConnected
        isSelected -> GlassBlueConnecting.copy(alpha = 0.7f)
        profile.quota.isExhausted -> CrimsonError.copy(alpha = 0.5f)
        else -> MaterialTheme.colorScheme.outline.copy(alpha = 0.35f)
    }

    // Strict physical LTR card layout: Protocol Icon LEFT, Name/Sub/Ping CENTER, 3-dot Menu RIGHT
    CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
        Card(
            modifier = Modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(14.dp))
                .border(if (isSelected || isActiveConnected) 1.dp else 0.6.dp, borderColor, RoundedCornerShape(14.dp))
                .combinedClickable(onClick = onCardClick, onLongClick = onCardLongClick),
            shape = RoundedCornerShape(14.dp),
            colors = CardDefaults.cardColors(
                containerColor = if (isSelected) MaterialTheme.colorScheme.primaryContainer
                else MaterialTheme.colorScheme.surface
            )
        ) {
            Column(modifier = Modifier.fillMaxWidth().padding(start = 10.dp, end = 2.dp, top = 7.dp, bottom = 7.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    if (multiSelectMode) {
                        Checkbox(checked = checked, onCheckedChange = { onCardClick() }, modifier = Modifier.size(34.dp))
                        Spacer(Modifier.width(4.dp))
                    }

                    // Left: Distinctive Protocol Family Icon
                    Box {
                        ProtocolIcon(profile.protocol, size = 36.dp)
                        if (isActiveConnected || isSelected) {
                            Box(
                                modifier = Modifier
                                    .size(9.dp)
                                    .align(Alignment.BottomEnd)
                                    .clip(CircleShape)
                                    .background(if (isActiveConnected) GlassGreenConnected else GlassBlueConnecting)
                                    .border(1.dp, MaterialTheme.colorScheme.surface, CircleShape)
                            )
                        }
                    }

                    Spacer(Modifier.width(10.dp))

                    // Middle: Name + gray Protocol Name underneath
                    Column(modifier = Modifier.weight(1f)) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            if (profile.isFavorite) {
                                Icon(Icons.Rounded.Star, null, tint = AmberWarn, modifier = Modifier.size(13.dp))
                                Spacer(Modifier.width(3.dp))
                            }
                            Text(
                                text = profile.name,
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text(
                                text = profile.protocol.shortBadge,
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 1
                            )
                            if (profile.quota.isExhausted) {
                                Text(
                                    text = if (s.isFa) "حجم پر" else "QUOTA",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = CrimsonError,
                                    fontWeight = FontWeight.Bold
                                )
                            } else if (profile.quota.isNearLimit) {
                                Text(
                                    text = "${(profile.quota.usageFraction * 100).toInt()}%",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = AmberWarn
                                )
                            }
                        }
                    }

                    // Real Ping readout next to info
                    if (testing) {
                        CircularProgressIndicator(modifier = Modifier.size(16.dp), strokeWidth = 2.dp)
                    } else {
                        Text(
                            text = pingText,
                            style = MaterialTheme.typography.labelMedium.copy(fontFeatureSettings = "tnum"),
                            color = pingColor,
                            fontWeight = FontWeight.Bold,
                            modifier = Modifier.padding(end = 2.dp)
                        )
                    }

                    // Right: 3-dot overflow menu ONLY for this config's actions
                    Box {
                        IconButton(onClick = { menuExpanded = true }, modifier = Modifier.size(34.dp)) {
                            Icon(Icons.Rounded.MoreVert, contentDescription = "Options", modifier = Modifier.size(19.dp))
                        }
                        DropdownMenu(
                            expanded = menuExpanded,
                            onDismissRequest = { menuExpanded = false },
                            containerColor = MaterialTheme.colorScheme.surface
                        ) {
                            if (profile.protocol == ProtocolType.MTPROTO) {
                                DropdownMenuItem(
                                    text = { Text(s.openInTelegram) },
                                    leadingIcon = { Icon(Icons.AutoMirrored.Rounded.Send, null) },
                                    onClick = { menuExpanded = false; onOpenTelegram() }
                                )
                            } else if (profile.protocol.isConnectable) {
                                DropdownMenuItem(
                                    text = { Text(if (isActiveConnected) s.disconnect else s.connect) },
                                    leadingIcon = { Icon(Icons.Rounded.PowerSettingsNew, null, tint = if (isActiveConnected) CrimsonError else GlassGreenConnected) },
                                    onClick = {
                                        menuExpanded = false
                                        if (isActiveConnected) onDisconnect() else onConnect()
                                    }
                                )
                            }
                            DropdownMenuItem(
                                text = { Text(s.edit) },
                                leadingIcon = { Icon(Icons.Rounded.Edit, null) },
                                onClick = { menuExpanded = false; onEdit() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "تست پینگ" else "Test Ping") },
                                leadingIcon = { Icon(Icons.Rounded.NetworkCheck, null) },
                                onClick = { menuExpanded = false; onTest() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "تست سلامت واقعی تونل" else "Test Tunnel Health") },
                                leadingIcon = { Icon(Icons.Rounded.HealthAndSafety, null) },
                                onClick = { menuExpanded = false; onTestTunnelHealth() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "تغییر نام" else "Rename") },
                                leadingIcon = { Icon(Icons.Rounded.DriveFileRenameOutline, null) },
                                onClick = { menuExpanded = false; onRename() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "تکثیر" else "Duplicate") },
                                leadingIcon = { Icon(Icons.Rounded.ContentCopy, null) },
                                onClick = { menuExpanded = false; onDuplicate() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (profile.isFavorite) (if (s.isFa) "حذف از علاقه‌مندی" else "Unfavorite") else (if (s.isFa) "علاقه‌مندی" else "Favorite")) },
                                leadingIcon = { Icon(if (profile.isFavorite) Icons.Rounded.Star else Icons.Rounded.StarOutline, null, tint = AmberWarn) },
                                onClick = { menuExpanded = false; onToggleFavorite() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "تنظیم سقف مصرف" else "Data Usage Limit") },
                                leadingIcon = { Icon(Icons.Rounded.DataUsage, null) },
                                onClick = { menuExpanded = false; onEditQuota() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "اشتراک‌گذاری امن" else "Safe Share / QR") },
                                leadingIcon = { Icon(Icons.Rounded.Share, null) },
                                onClick = { menuExpanded = false; onShareSafe() }
                            )
                            DropdownMenuItem(
                                text = { Text(if (s.isFa) "مشاهده اطلاعات" else "View Info") },
                                leadingIcon = { Icon(Icons.Rounded.Info, null) },
                                onClick = { menuExpanded = false; onInfo() }
                            )
                            HorizontalDivider()
                            DropdownMenuItem(
                                text = { Text(s.delete, color = CrimsonError) },
                                leadingIcon = { Icon(Icons.Rounded.Delete, null, tint = CrimsonError) },
                                onClick = { menuExpanded = false; onDelete() }
                            )
                        }
                    }
                }

                // Thin compact quota progress bar only when quota is enabled
                if (profile.quota.enabled && profile.quota.limitBytes > 0L) {
                    Spacer(Modifier.height(4.dp))
                    LinearProgressIndicator(
                        progress = { profile.quota.usageFraction },
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(end = 10.dp)
                            .height(2.5.dp)
                            .clip(RoundedCornerShape(2.dp)),
                        color = when {
                            profile.quota.isExhausted -> CrimsonError
                            profile.quota.isNearLimit -> AmberWarn
                            else -> GlassBlueConnecting
                        }
                    )
                }
            }
        }
    }
}

@Composable
private fun DrawerItem(icon: ImageVector, label: String, tint: Color? = null, onClick: () -> Unit) {
    val c = tint ?: MaterialTheme.colorScheme.onSurface
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(12.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 10.dp, vertical = 11.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Icon(icon, null, tint = c, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(12.dp))
        Text(label, style = MaterialTheme.typography.bodyMedium, color = c, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
fun ImportReportDialog(
    report: BatchImportResult,
    onAddSubscription: (String) -> Unit,
    onCompleteIncomplete: (ImportItem) -> Unit,
    onDismiss: () -> Unit
) {
    val s = LocalAppStrings.current
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = MaterialTheme.colorScheme.surface,
        title = { Text(s.importSummaryTitle) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("${s.importedLabel}: ${report.imported.size}", color = TealConnected, fontWeight = FontWeight.Bold)
                if (report.incomplete.isNotEmpty()) {
                    Text("${s.incompleteLabel}: ${report.incomplete.size}", color = AmberWarn, fontWeight = FontWeight.Bold)
                    report.incomplete.take(3).forEach { item ->
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Text(
                                "${item.detectedFormat}: ${if (s.isFa) item.reasonFa else item.reasonEn}",
                                style = MaterialTheme.typography.bodySmall,
                                modifier = Modifier.weight(1f)
                            )
                            OutlinedButton(onClick = { onCompleteIncomplete(item) }) {
                                Text(s.completeMissingFields, maxLines = 1)
                            }
                        }
                    }
                }
                if (report.duplicates.isNotEmpty()) {
                    Text("${s.duplicateLabel}: ${report.duplicates.size}", color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                if (report.subscriptions.isNotEmpty()) {
                    Text("${s.subscriptionLabel}: ${report.subscriptions.size}", color = MaterialTheme.colorScheme.secondary, fontWeight = FontWeight.Bold)
                    report.subscriptions.take(3).forEach { url ->
                        OutlinedButton(onClick = { onAddSubscription(url) }, modifier = Modifier.fillMaxWidth()) {
                            Text(url.take(40), maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                }
                if (report.incompatible.isNotEmpty()) {
                    Text("${s.incompatibleLabel}: ${report.incompatible.size}", color = AmberWarn, fontWeight = FontWeight.Bold)
                    report.incompatible.take(3).forEach { item ->
                        Text(
                            "• ${item.detectedFormat}: ${if (s.isFa) item.reasonFa else item.reasonEn}",
                            style = MaterialTheme.typography.bodySmall,
                            color = AmberWarn
                        )
                    }
                }
                if (report.invalid.isNotEmpty()) {
                    Text("${s.invalidLabel}: ${report.invalid.size}", color = CrimsonError, fontWeight = FontWeight.Bold)
                    report.invalid.take(3).forEach { item ->
                        Text(
                            "• ${item.detectedFormat}: ${if (s.isFa) item.reasonFa else item.reasonEn}",
                            style = MaterialTheme.typography.bodySmall,
                            color = CrimsonError
                        )
                    }
                }
            }
        },
        confirmButton = { Button(onClick = onDismiss) { Text("OK") } }
    )
}

@Composable
private fun SubscriptionsDialog(
    subscriptions: List<Subscription>,
    profiles: List<VpnProfile>,
    onAdd: (String, String) -> Unit,
    onRefresh: (Subscription) -> Unit,
    onDelete: (String) -> Unit,
    onDismiss: () -> Unit
) {
    val s = LocalAppStrings.current
    var name by remember { mutableStateOf("") }
    var url by remember { mutableStateOf("") }
    var pendingDelete by remember { mutableStateOf<Subscription?>(null) }

    pendingDelete?.let { target ->
        val exclusiveCount = profiles.count { it.subscriptionId == target.id }
        val keptCount = profiles.size - exclusiveCount
        AlertDialog(
            onDismissRequest = { pendingDelete = null },
            containerColor = MaterialTheme.colorScheme.surface,
            title = { Text(if (s.isFa) "حذف اشتراک؟" else "Delete Subscription?") },
            text = {
                Text(
                    if (s.isFa)
                        "اشتراک «${target.name}» حذف شود؟\n• $exclusiveCount کانفیگ اختصاصی این اشتراک حذف می‌شود.\n• $keptCount کانفیگ مستقل/اشتراک‌های دیگر حفظ می‌شود."
                    else
                        "Delete '${target.name}'?\n• $exclusiveCount config(s) exclusively owned by this subscription will be removed.\n• $keptCount standalone / other-subscription config(s) will be preserved."
                )
            },
            confirmButton = {
                Button(
                    colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                    onClick = {
                        onDelete(target.id)
                        pendingDelete = null
                    }
                ) { Text(if (s.isFa) "تأیید حذف" else "Delete") }
            },
            dismissButton = { OutlinedButton(onClick = { pendingDelete = null }) { Text(s.cancel) } }
        )
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = MaterialTheme.colorScheme.surface,
        title = { Text(s.subscriptions) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(if (s.isFa) "نام اشتراک" else "Name") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
                OutlinedTextField(
                    value = url,
                    onValueChange = { url = it },
                    label = { Text("HTTPS URL") },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
                Button(
                    onClick = {
                        if (url.isNotBlank()) {
                            onAdd(name, url)
                            name = ""
                            url = ""
                        }
                    },
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Text(if (s.isFa) "افزودن و دریافت" else "Add & Fetch")
                }
                subscriptions.forEach { sub ->
                    val ownedCount = profiles.count { it.subscriptionId == sub.id }
                    Card(colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant)) {
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(8.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(sub.name, fontWeight = FontWeight.Bold, maxLines = 1)
                                Text(
                                    sub.lastError ?: "$ownedCount configs",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = if (sub.lastError != null) CrimsonError else MaterialTheme.colorScheme.onSurfaceVariant
                                )
                            }
                            IconButton(onClick = { onRefresh(sub) }) { Icon(Icons.Rounded.Refresh, "Refresh") }
                            IconButton(onClick = { pendingDelete = sub }) { Icon(Icons.Rounded.Delete, "Delete", tint = CrimsonError) }
                        }
                    }
                }
            }
        },
        confirmButton = { OutlinedButton(onClick = onDismiss) { Text(s.cancel) } }
    )
}
