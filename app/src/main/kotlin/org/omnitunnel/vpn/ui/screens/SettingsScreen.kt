package org.omnitunnel.vpn.ui.screens

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.automirrored.rounded.Article
import androidx.compose.material.icons.rounded.DeleteForever
import androidx.compose.material.icons.rounded.Info
import androidx.compose.material.icons.rounded.Security
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import org.omnitunnel.core.engine.DiagnosticLogBuffer
import org.omnitunnel.core.engine.LogEntry
import org.omnitunnel.core.model.Ipv6Mode
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SplitTunnelMode
import org.omnitunnel.core.model.SupportLevel
import org.omnitunnel.core.security.AppPreferences
import org.omnitunnel.vpn.state.InstalledAppInfo
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.TealConnected

@Composable
fun SettingsScreen(
    prefs: AppPreferences,
    logs: List<LogEntry>,
    installedApps: List<InstalledAppInfo>,
    onUpdatePrefs: ((AppPreferences) -> AppPreferences) -> Unit,
    onOpenSystemVpnSettings: () -> Unit,
    onLoadApps: () -> Unit,
    onCopyLogs: (String) -> Unit,
    onWipeVault: () -> Unit,
    updatePanel: @Composable () -> Unit = {}
) {
    val s = LocalAppStrings.current
    var showMatrix by remember { mutableStateOf(false) }
    var showLogs by remember { mutableStateOf(false) }
    var showSplitApps by remember { mutableStateOf(false) }
    var showWipeConfirm by remember { mutableStateOf(false) }

    androidx.compose.foundation.layout.Box(
        modifier = Modifier.fillMaxSize(),
        contentAlignment = Alignment.TopCenter
    ) {
    LazyColumn(
        modifier = Modifier.widthIn(max = 760.dp).fillMaxWidth(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 14.dp, bottom = 124.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        item {
            Card(shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant)) {
                Row(modifier = Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
                    Icon(Icons.Rounded.Security, null, tint = TealConnected)
                    Spacer(Modifier.width(10.dp))
                    Text(s.securityNotice, style = MaterialTheme.typography.bodySmall)
                }
            }
        }

        item { updatePanel() }

        // Language & Theme & Performance
        item {
            SectionCard(title = "${s.language} / ${s.theme}") {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    FilterChip(
                        selected = prefs.language == "fa",
                        onClick = { onUpdatePrefs { it.copy(language = "fa") } },
                        label = { Text("فارسی (RTL)") }
                    )
                    FilterChip(
                        selected = prefs.language == "en",
                        onClick = { onUpdatePrefs { it.copy(language = "en") } },
                        label = { Text("English (LTR)") }
                    )
                }
                Spacer(Modifier.height(8.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf("dark" to (if (s.isFa) "OLED تاریک" else "OLED Dark"), "system" to (if (s.isFa) "سیستم" else "System"), "light" to (if (s.isFa) "روشن" else "Light")).forEach { (id, lbl) ->
                        FilterChip(
                            selected = prefs.themeMode == id,
                            onClick = { onUpdatePrefs { it.copy(themeMode = id) } },
                            label = { Text(lbl) }
                        )
                    }
                }
                Spacer(Modifier.height(6.dp))
                SwitchItem(
                    if (s.isFa) "حالت مات / کم‌مصرف (بدون شفافیت سنگین)" else "Matte / Low Performance Mode",
                    prefs.matteLowPowerMode
                ) { v -> onUpdatePrefs { it.copy(matteLowPowerMode = v) } }
                SwitchItem(
                    if (s.isFa) "کاهش انیمیشن‌ها" else "Reduce Animations",
                    prefs.reduceMotion
                ) { v -> onUpdatePrefs { it.copy(reduceMotion = v) } }
                Text(
                    if (s.isFa) "تنظیم کاهش انیمیشن سیستم و حالت کم‌مصرف نیز رعایت می‌شود." else "System animation settings and low-power mode are respected too.",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        // Connection & Resilience
        item {
            SectionCard(title = if (s.isFa) "اتصال و پایداری" else "Connection & Resilience") {
                SwitchItem(s.autoConnect, prefs.autoConnectOnLaunch) { v -> onUpdatePrefs { it.copy(autoConnectOnLaunch = v) } }
                SwitchItem(s.autoReconnect, prefs.autoReconnect) { v -> onUpdatePrefs { it.copy(autoReconnect = v) } }
                SwitchItem(s.autoFailover, prefs.autoFailoverProxy) { v -> onUpdatePrefs { it.copy(autoFailoverProxy = v) } }
                SwitchItem(s.killSwitchTitle, prefs.killSwitchHold) { v -> onUpdatePrefs { it.copy(killSwitchHold = v) } }
                Spacer(Modifier.height(6.dp))
                OutlinedButton(onClick = onOpenSystemVpnSettings, modifier = Modifier.fillMaxWidth()) {
                    Text(s.openSystemVpnSettings)
                }
            }
        }

        // Network, DNS, IPv6, Split Tunneling
        item {
            SectionCard(title = if (s.isFa) "شبکه، Full Tunnel و جلوگیری از نشت" else "Network, Full Tunnel & Leak Protection") {
                val isFullTunnel = !prefs.bypassLan && prefs.splitTunnelMode == SplitTunnelMode.DISABLED
                SwitchItem(
                    if (s.isFa) "حالت Full Tunnel (عبور تمام ترافیک از VPN)" else "Full Tunnel Mode (Route All Traffic)",
                    isFullTunnel
                ) { enable ->
                    if (enable) {
                        onUpdatePrefs {
                            it.copy(
                                bypassLan = false,
                                splitTunnelMode = SplitTunnelMode.DISABLED,
                                ipv6Mode = if (it.ipv6Mode == Ipv6Mode.DISABLED_ALLOW_BYPASS) Ipv6Mode.BLOCK_LEAK else it.ipv6Mode
                            )
                        }
                    } else {
                        onUpdatePrefs { it.copy(bypassLan = true) }
                    }
                }
                Spacer(Modifier.height(4.dp))
                OutlinedTextField(
                    value = prefs.globalDns,
                    onValueChange = { v -> onUpdatePrefs { it.copy(globalDns = v) } },
                    label = { Text(s.dnsServers) },
                    singleLine = true,
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.fillMaxWidth()
                )
                Spacer(Modifier.height(6.dp))
                androidx.compose.foundation.lazy.LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    items(org.omnitunnel.core.model.DnsPolicy.PRESETS) { preset ->
                        FilterChip(
                            selected = prefs.globalDns.trim().equals(preset.servers, ignoreCase = true),
                            onClick = { onUpdatePrefs { it.copy(globalDns = preset.servers) } },
                            label = { Text(if (s.isFa) preset.labelFa else preset.labelEn) }
                        )
                    }
                }
                Text(
                    text = if (s.isFa) {
                        "نام دامنه سرور برای حفظ SNI/TLS بدون تغییر می‌ماند و تنظیم پیش‌فرض از DNS سیستم/اپراتور استفاده می‌کند. سرورهای ایرانی اختیاری هستند؛ در قطعی کامل اگر خود سرور در دسترس نباشد، هیچ برنامه‌ای نمی‌تواند اینترنت آزاد را تضمین کند."
                    } else {
                        "Server hostnames stay untouched to preserve TLS SNI, and endpoint bootstrap defaults to system/provider DNS with zero blocking probes. Iranian resolver presets are opt-in. During a total outage, if the VPN endpoint itself is unreachable, public Internet cannot be guaranteed."
                    },
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
                Spacer(Modifier.height(8.dp))
                OutlinedTextField(
                    value = prefs.globalMtu.toString(),
                    onValueChange = { v -> onUpdatePrefs { it.copy(globalMtu = v.toIntOrNull()?.coerceIn(576, 9000) ?: 1420) } },
                    label = { Text(s.mtu) },
                    singleLine = true,
                    shape = RoundedCornerShape(12.dp),
                    modifier = Modifier.fillMaxWidth()
                )
                Spacer(Modifier.height(8.dp))
                Text(s.ipv6Mode, style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(
                        Ipv6Mode.BLOCK_LEAK to (if (s.isFa) "جلوگیری از نشت" else "Block Leak"),
                        Ipv6Mode.ENABLED to (if (s.isFa) "فعال" else "Enabled"),
                        Ipv6Mode.DISABLED_ALLOW_BYPASS to "IPv4 Only"
                    ).forEach { (mode, lbl) ->
                        FilterChip(
                            selected = prefs.ipv6Mode == mode,
                            onClick = { onUpdatePrefs { it.copy(ipv6Mode = mode) } },
                            label = { Text(lbl) }
                        )
                    }
                }
                SwitchItem(s.bypassLan, prefs.bypassLan) { v -> onUpdatePrefs { it.copy(bypassLan = v) } }
                Spacer(Modifier.height(6.dp))
                OutlinedButton(
                    onClick = {
                        onLoadApps()
                        showSplitApps = true
                    },
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Icon(Icons.Rounded.Apps, null)
                    Spacer(Modifier.width(6.dp))
                    Text("${s.splitTunneling} (${prefs.splitTunnelApps.size})")
                }
            }
        }

        // Honest Privacy & Anonymity Limitations
        item {
            SectionCard(title = if (s.isFa) "محدودیت‌های حریم خصوصی (بدون ادعای ناشناسی ۱۰۰٪)" else "Privacy Limitations (No 100% Anonymity)") {
                Text(
                    text = if (s.isFa) {
                        "• VPN فقط IP شبکه، DNS و ترافیک عبوری (و WebRTC/UDP در تونل) را محافظت می‌کند و هرگز ناشناسی صددرصدی ایجاد نمی‌کند.\n" +
                            "• برای مسدودسازی کامل در سطح کرنل اندروید حتی پس از بستن برنامه، در تنظیمات سیستم گزینه Always-on VPN و Block connections without VPN را فعال کنید.\n" +
                            "• GPS و مجوز موقعیت مکانی (Location / Wi-Fi / دکل مخابراتی) از طریق VPN پنهان نمی‌شوند.\n" +
                            "• کوکی‌ها، ورود به حساب کاربری، ذخیره محلی و اثر انگشت مرورگر (Browser Fingerprint: رزولوشن، فونت، WebGL، منطقه زمانی) همچنان می‌توانند شما را شناسایی کنند.\n" +
                            "• در پراکسی‌های فقط TCP (مثل HTTP Proxy و SSH Tunnel) بسته‌های UDP/STUN مسدود می‌شوند تا نشت WebRTC رخ ندهد."
                    } else {
                        "• A VPN protects network IP, DNS, and tunneled traffic (including WebRTC/UDP when routed) — it never guarantees 100% anonymity.\n" +
                            "• For kernel-level Kill Switch across app kills/reboots, enable Always-on VPN + Block connections without VPN in Android VPN settings.\n" +
                            "• GPS and Android location permissions (Wi-Fi/cell triangulation) are NOT hidden by a VPN.\n" +
                            "• Cookies, signed-in accounts, local storage, and browser fingerprinting (screen, fonts, WebGL, timezone) can still track you.\n" +
                            "• TCP-only tunnels (HTTP Proxy, SSH) block UDP/STUN packets to prevent WebRTC IP leaks."
                    },
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }

        // Diagnostics & Support Matrix
        item {
            val ctx = androidx.compose.ui.platform.LocalContext.current
            val nativeDir = ctx.applicationInfo.nativeLibraryDir
            val abis = android.os.Build.SUPPORTED_ABIS.joinToString(", ")
            val isWeak = (ctx.applicationContext as? org.omnitunnel.vpn.OmniTunnelApp)?.isWeakDevice() == true
            val engineStatus = listOf(
                "libsingbox.so",
                "libxray.so",
                "libhev-socks5-tunnel.so",
                "libopenconnect.so",
                "libopenvpn.so",
                "libwg-go.so"
            ).joinToString(" · ") { lib ->
                val ok = java.io.File(nativeDir, lib).exists()
                val short = lib.removePrefix("lib").removeSuffix(".so")
                "$short:${if (ok) "OK" else "N/A"}"
            }
            SectionCard(title = if (s.isFa) "تشخیص، سخت‌افزار و شفافیت فنی" else "Diagnostics, Device & Transparency") {
                Text(
                    text = "Android ${android.os.Build.VERSION.RELEASE} (API ${android.os.Build.VERSION.SDK_INT}) · ABI: $abis\n" +
                        "Low-RAM Mode: ${if (isWeak) "Yes (auto-tuned)" else "No"} · App v${org.omnitunnel.vpn.BuildConfig.VERSION_NAME} (minSdk 24, v1+v2+v3)\n" +
                        engineStatus,
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    fontFamily = FontFamily.Monospace
                )
                Spacer(Modifier.height(10.dp))
                OutlinedButton(onClick = { showMatrix = true }, modifier = Modifier.fillMaxWidth()) {
                    Icon(Icons.Rounded.Info, null)
                    Spacer(Modifier.width(6.dp))
                    Text(s.protocolMatrix)
                }
                Spacer(Modifier.height(6.dp))
                OutlinedButton(onClick = { showLogs = true }, modifier = Modifier.fillMaxWidth()) {
                    Icon(Icons.AutoMirrored.Rounded.Article, null)
                    Spacer(Modifier.width(6.dp))
                    Text("${s.diagnosticLogs} (${logs.size})")
                }
                Spacer(Modifier.height(10.dp))
                Button(
                    onClick = { showWipeConfirm = true },
                    colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Icon(Icons.Rounded.DeleteForever, null)
                    Spacer(Modifier.width(6.dp))
                    Text(s.wipeVault)
                }
            }
        }
    }
    }

    if (showMatrix) {
        AlertDialog(
            onDismissRequest = { showMatrix = false },
            title = { Text(s.protocolMatrix) },
            text = {
                LazyColumn(modifier = Modifier.heightIn(max = 380.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    items(ProtocolType.entries) { p ->
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(p.displayName, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.SemiBold)
                                Text(
                                    when (p.supportLevel) {
                                        SupportLevel.FULL -> "FULL · ${p.engineKind.name}"
                                        SupportLevel.PARTIAL -> "PARTIAL · ${p.engineKind.name}"
                                        SupportLevel.LIMITED_OS -> "OS LIMITED (Android 12+ removed)"
                                        SupportLevel.LEGACY_UNSUPPORTED -> "LEGACY UNSUPPORTED"
                                    },
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                            }
                            ProtocolBadge(p.shortBadge, p.supportLevel)
                        }
                    }
                }
            },
            confirmButton = { Button(onClick = { showMatrix = false }) { Text("OK") } }
        )
    }

    if (showLogs) {
        val textBlob = logs.joinToString("\n") { "[${it.timestamp}] ${it.level}/${it.tag}: ${it.message}" }
        AlertDialog(
            onDismissRequest = { showLogs = false },
            title = { Text(s.diagnosticLogs) },
            text = {
                LazyColumn(modifier = Modifier.heightIn(max = 360.dp)) {
                    items(logs.reversed()) { entry ->
                        Text(
                            "[${entry.timestamp}] ${entry.level}/${entry.tag}: ${entry.message}",
                            style = MaterialTheme.typography.labelSmall,
                            fontFamily = FontFamily.Monospace
                        )
                    }
                }
            },
            confirmButton = { Button(onClick = { onCopyLogs(textBlob) }) { Text(if (s.isFa) "کپی" else "Copy") } },
            dismissButton = {
                OutlinedButton(onClick = { DiagnosticLogBuffer.clear() }) { Text(if (s.isFa) "پاک کردن" else "Clear") }
            }
        )
    }

    if (showSplitApps) {
        SplitTunnelDialog(
            mode = prefs.splitTunnelMode,
            selected = prefs.splitTunnelApps,
            apps = installedApps,
            onSave = { m, apps ->
                onUpdatePrefs { it.copy(splitTunnelMode = m, splitTunnelApps = apps) }
                showSplitApps = false
            },
            onDismiss = { showSplitApps = false }
        )
    }

    if (showWipeConfirm) {
        AlertDialog(
            onDismissRequest = { showWipeConfirm = false },
            title = { Text(s.wipeVault) },
            text = { Text(if (s.isFa) "آیا مطمئن هستید؟ تمام پروفایل‌ها و اشتراک‌های رمزنگاری‌شده حذف می‌شوند." else "Are you sure? All encrypted profiles and subscriptions will be permanently deleted.") },
            confirmButton = {
                Button(
                    colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                    onClick = { showWipeConfirm = false; onWipeVault() }
                ) { Text(s.delete) }
            },
            dismissButton = { OutlinedButton(onClick = { showWipeConfirm = false }) { Text(s.cancel) } }
        )
    }
}

@Composable
private fun SplitTunnelDialog(
    mode: SplitTunnelMode,
    selected: Set<String>,
    apps: List<InstalledAppInfo>,
    onSave: (SplitTunnelMode, Set<String>) -> Unit,
    onDismiss: () -> Unit
) {
    val s = LocalAppStrings.current
    var curMode by remember { mutableStateOf(mode) }
    var curApps by remember { mutableStateOf(selected) }
    var search by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(s.splitTunneling) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(
                        SplitTunnelMode.DISABLED to (if (s.isFa) "غیرفعال" else "Off"),
                        SplitTunnelMode.BYPASS_SELECTED to (if (s.isFa) "دور زدن انتخابی" else "Bypass"),
                        SplitTunnelMode.ALLOW_ONLY_SELECTED to (if (s.isFa) "فقط انتخابی" else "Allow Only")
                    ).forEach { (m, lbl) ->
                        FilterChip(selected = curMode == m, onClick = { curMode = m }, label = { Text(lbl) })
                    }
                }
                OutlinedTextField(
                    value = search,
                    onValueChange = { search = it },
                    placeholder = { Text(s.searchHint) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth()
                )
                val shown = apps.filter { search.isBlank() || it.label.contains(search, true) || it.packageName.contains(search, true) }
                LazyColumn(modifier = Modifier.heightIn(max = 260.dp)) {
                    items(shown, key = { it.packageName }) { app ->
                        val checked = app.packageName in curApps
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    curApps = if (checked) curApps - app.packageName else curApps + app.packageName
                                }
                                .padding(vertical = 4.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Checkbox(
                                checked = checked,
                                onCheckedChange = { c ->
                                    curApps = if (c) curApps + app.packageName else curApps - app.packageName
                                }
                            )
                            Column {
                                Text(app.label, style = MaterialTheme.typography.bodySmall, fontWeight = FontWeight.Medium)
                                Text(app.packageName, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                }
            }
        },
        confirmButton = { Button(onClick = { onSave(curMode, curApps) }) { Text(s.save) } },
        dismissButton = { OutlinedButton(onClick = onDismiss) { Text(s.cancel) } }
    )
}

@Composable
private fun SectionCard(title: String, content: @Composable () -> Unit) {
    Card(shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)) {
        Column(modifier = Modifier.padding(14.dp)) {
            Text(title, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            content()
        }
    }
}

@Composable
private fun SwitchItem(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 2.dp),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(label, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
        Switch(checked = checked, onCheckedChange = onChange)
    }
}
