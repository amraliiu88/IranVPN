package org.omnitunnel.vpn.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.RestartAlt
import androidx.compose.material.icons.rounded.Restore
import androidx.compose.material.icons.rounded.Save
import androidx.compose.material.icons.rounded.Visibility
import androidx.compose.material.icons.rounded.VisibilityOff
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.MenuAnchorType
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import org.omnitunnel.core.model.ConfigValidator
import org.omnitunnel.core.model.DataQuotaUnit
import org.omnitunnel.core.model.HttpProxyConfig
import org.omnitunnel.core.model.Hysteria2Config
import org.omnitunnel.core.model.Ikev2AuthMethod
import org.omnitunnel.core.model.Ikev2Config
import org.omnitunnel.core.model.Ipv6Mode
import org.omnitunnel.core.model.LegacyL2tpConfig
import org.omnitunnel.core.model.LegacyPptpConfig
import org.omnitunnel.core.model.LegacySsrConfig
import org.omnitunnel.core.model.MtprotoConfig
import org.omnitunnel.core.model.OpenConnectConfig
import org.omnitunnel.core.model.OpenConnectProtocol
import org.omnitunnel.core.model.OpenVpnConfig
import org.omnitunnel.core.model.ProtocolConfig
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.SecurityType
import org.omnitunnel.core.model.ShadowsocksConfig
import org.omnitunnel.core.model.Socks5Config
import org.omnitunnel.core.model.SshAuthMethod
import org.omnitunnel.core.model.SshConfig
import org.omnitunnel.core.model.SstpConfig
import org.omnitunnel.core.model.TlsFingerprint
import org.omnitunnel.core.model.TransportType
import org.omnitunnel.core.model.TrojanConfig
import org.omnitunnel.core.model.TuicConfig
import org.omnitunnel.core.model.VlessConfig
import org.omnitunnel.core.model.VmessConfig
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.core.model.WireGuardConfig
import org.omnitunnel.core.model.defaultConfigFor
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.GlassBlueConnecting

/**
 * Dynamic per-protocol editor supporting:
 * - Simple Mode (default when editing an existing config): Display name + protocol username/password/essentials.
 * - Advanced Mode (switch at top, ON automatically when adding manually or opening Data Usage Limit):
 *   all protocol-relevant fields, network/routing, and independent per-profile Data Usage Limit.
 * - Save, Cancel, and Revert to previous settings.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ProfileEditorScreen(
    initialProfile: VpnProfile,
    missingFields: Set<String> = emptySet(),
    startInAdvanced: Boolean = false,
    onSave: (VpnProfile) -> Unit,
    onResetQuota: (String) -> Unit = {},
    onCancel: () -> Unit
) {
    val s = LocalAppStrings.current
    var profile by remember(initialProfile) { mutableStateOf(initialProfile) }
    var advancedMode by remember(initialProfile, startInAdvanced) {
        mutableStateOf(startInAdvanced || missingFields.isNotEmpty())
    }
    val validation = remember(profile) { ConfigValidator.validate(profile) }
    var showErrors by remember { mutableStateOf(missingFields.isNotEmpty()) }
    var showResetQuotaConfirm by remember { mutableStateOf(false) }

    val isFieldError: (String) -> String? = { field ->
        if (!showErrors) null
        else validation.errors.firstOrNull { it.field == field }?.let { if (s.isFa) it.messageFa else it.messageEn }
            ?: if (field in missingFields) (if (s.isFa) "این فیلد ناقص است و باید تکمیل شود" else "Required field missing") else null
    }

    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text(profile.protocol.shortBadge + " · " + profile.name.take(18), maxLines = 1) },
                navigationIcon = {
                    IconButton(onClick = onCancel) { Icon(Icons.Rounded.Close, s.cancel) }
                },
                actions = {
                    IconButton(
                        onClick = { profile = initialProfile },
                        enabled = profile != initialProfile
                    ) {
                        Icon(
                            Icons.Rounded.Restore,
                            contentDescription = if (s.isFa) "بازگردانی تنظیمات قبلی" else "Revert"
                        )
                    }
                    Button(
                        onClick = {
                            showErrors = true
                            val canSaveLegacy = profile.protocol == ProtocolType.PPTP ||
                                profile.protocol == ProtocolType.L2TP ||
                                profile.protocol == ProtocolType.L2TP_IPSEC ||
                                profile.protocol == ProtocolType.SHADOWSOCKSR
                            if (validation.isValid || (canSaveLegacy && profile.server.isNotBlank())) {
                                onSave(profile)
                            }
                        },
                        modifier = Modifier.padding(end = 8.dp)
                    ) {
                        Icon(Icons.Rounded.Save, null)
                        Spacer(Modifier.width(4.dp))
                        Text(s.save)
                    }
                }
            )
        }
    ) { padding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 10.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp)
        ) {
            // Top Advanced Mode Switch (default OFF when editing, ON when manually adding)
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = if (s.isFa) "حالت پیشرفته (Advanced Mode)" else "Advanced Mode",
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.Bold
                        )
                        Text(
                            text = if (advancedMode) {
                                if (s.isFa) "تمام تنظیمات فنی، مسیریابی و سقف مصرف فعال است" else "All protocol, routing & data quota fields visible"
                            } else {
                                if (s.isFa) "حالت ساده: فقط نام، نام کاربری و رمز عبور ضروری" else "Simple mode: display name and essential credentials"
                            },
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                    Switch(checked = advancedMode, onCheckedChange = { advancedMode = it })
                }
            }

            if (missingFields.isNotEmpty()) {
                WarningBanner(
                    text = if (s.isFa) "کانفیگ تا حدی استخراج شد. لطفاً فقط فیلدهای مشخص‌شده را تکمیل کنید: ${missingFields.joinToString("، ")}"
                    else "Partially imported! Fill only the highlighted missing fields: ${missingFields.joinToString(", ")}",
                    critical = false
                )
            }

            if (profile.protocol == ProtocolType.PPTP) {
                WarningBanner(
                    text = if (s.isFa) "هشدار امنیتی جدی: پروتکل PPTP کاملاً قدیمی و ناامن است و در اندروید ۱۲+ حذف شده است."
                    else "CRITICAL SECURITY WARNING: PPTP is broken and removed from Android 12+.",
                    critical = true
                )
            } else if (profile.protocol == ProtocolType.L2TP || profile.protocol == ProtocolType.L2TP_IPSEC) {
                WarningBanner(
                    text = if (s.isFa) "محدودیت اندروید: L2TP/IPsec در اندروید ۱۲ به بعد بدون Root قابل اجرا نیست."
                    else "Android 12+ removed L2TP/IPsec; unrooted apps cannot run it.",
                    critical = false
                )
            } else if (profile.protocol == ProtocolType.SHADOWSOCKSR) {
                WarningBanner(
                    text = if (s.isFa) "ShadowsocksR متوقف شده است (۲۰۱۸) و در sing-box و Xray پشتیبانی نمی‌شود."
                    else "ShadowsocksR is unmaintained (2018) and unsupported by sing-box/Xray.",
                    critical = false
                )
            } else if (profile.protocol == ProtocolType.MTPROTO) {
                WarningBanner(
                    text = if (s.isFa) "MTProto فقط مخصوص تلگرام است و سایر برنامه‌ها را تونل نمی‌کند."
                    else "MTProto works exclusively in Telegram and does not tunnel other apps.",
                    critical = false
                )
            }

            // Simple mode fields (always visible)
            Field(
                value = profile.name,
                onChange = { profile = profile.copy(name = it) },
                label = if (s.isFa) "نام نمایشی" else "Display Name"
            )

            if (!advancedMode) {
                SimpleProtocolFields(
                    profile = profile,
                    isFa = s.isFa,
                    isFieldError = isFieldError,
                    onProfileChange = { profile = it }
                )
            } else {
                // Full Advanced Mode
                SimpleDropdown(
                    label = if (s.isFa) "نوع پروتکل" else "Protocol",
                    selected = profile.protocol.displayName,
                    options = ProtocolType.entries.map { it.displayName },
                    onSelect = { label ->
                        val chosen = ProtocolType.entries.first { it.displayName == label }
                        if (chosen != profile.protocol) {
                            profile = profile.copy(
                                protocol = chosen,
                                port = chosen.defaultPort,
                                config = defaultConfigFor(chosen)
                            )
                        }
                    }
                )
                Field(
                    value = profile.group,
                    onChange = { profile = profile.copy(group = it) },
                    label = if (s.isFa) "دسته‌بندی / گروه" else "Group"
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Field(
                        modifier = Modifier.weight(2f),
                        value = profile.server,
                        onChange = { profile = profile.copy(server = it) },
                        label = if (s.isFa) "آدرس سرور *" else "Server Address *",
                        error = isFieldError("server")
                    )
                    Field(
                        modifier = Modifier.weight(1f),
                        value = if (profile.port == 0) "" else profile.port.toString(),
                        onChange = { profile = profile.copy(port = it.toIntOrNull() ?: 0) },
                        label = if (s.isFa) "پورت *" else "Port *",
                        numeric = true,
                        error = isFieldError("port")
                    )
                }

                ProtocolFields(
                    config = profile.config,
                    isFa = s.isFa,
                    isFieldError = isFieldError,
                    onChange = { updatedCfg -> profile = profile.copy(config = updatedCfg) }
                )

                // Network & Routing (only for VPN/proxy protocols, never MTProto)
                if (profile.protocol != ProtocolType.MTPROTO) {
                    SectionHeader(if (s.isFa) "تنظیمات شبکه و مسیریابی" else "Network & Routing")
                    Field(
                        value = profile.common.dnsServers,
                        onChange = { profile = profile.copy(common = profile.common.copy(dnsServers = it)) },
                        label = s.dnsServers,
                        error = isFieldError("dnsServers")
                    )
                    Field(
                        value = profile.common.mtu.toString(),
                        onChange = { profile = profile.copy(common = profile.common.copy(mtu = it.toIntOrNull() ?: 1420)) },
                        label = s.mtu,
                        numeric = true,
                        error = isFieldError("mtu")
                    )
                    Field(
                        value = profile.common.excludeRoutes,
                        onChange = { profile = profile.copy(common = profile.common.copy(excludeRoutes = it)) },
                        label = if (s.isFa) "استثناهای مسیریابی (CIDR با کاما)" else "Excluded Routes (CIDR)"
                    )
                    ToggleRow(
                        if (s.isFa) "عبور مستقیم LAN (خاموش = Full Tunnel)" else "Bypass LAN (Off = Full Tunnel)",
                        profile.common.bypassLan
                    ) { profile = profile.copy(common = profile.common.copy(bypassLan = it)) }
                    ToggleRow(
                        s.killSwitchTitle,
                        profile.common.killSwitchHold
                    ) { profile = profile.copy(common = profile.common.copy(killSwitchHold = it)) }
                    SimpleDropdown(
                        label = s.ipv6Mode,
                        selected = profile.common.ipv6Mode.name,
                        options = Ipv6Mode.entries.map { it.name },
                        onSelect = { m -> profile = profile.copy(common = profile.common.copy(ipv6Mode = Ipv6Mode.valueOf(m))) }
                    )
                }

                // Independent Per-Profile Data Usage Limit (Advanced Mode)
                DataUsageLimitSection(
                    profile = profile,
                    isFa = s.isFa,
                    onQuotaChange = { q -> profile = profile.copy(quota = q) },
                    onRequestReset = { showResetQuotaConfirm = true }
                )
            }

            if (validation.warnings.isNotEmpty()) {
                validation.warnings.forEach { w ->
                    Text(
                        "⚠ ${if (s.isFa) w.messageFa else w.messageEn}",
                        style = MaterialTheme.typography.bodySmall,
                        color = AmberWarn
                    )
                }
            }

            Spacer(Modifier.height(8.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = onCancel, modifier = Modifier.weight(1f)) { Text(s.cancel) }
                OutlinedButton(
                    onClick = { profile = initialProfile },
                    enabled = profile != initialProfile,
                    modifier = Modifier.weight(1f)
                ) {
                    Text(if (s.isFa) "بازگردانی" else "Revert", maxLines = 1)
                }
                Button(
                    onClick = {
                        showErrors = true
                        if (validation.isValid || (profile.protocol.isLegacyInsecure && profile.server.isNotBlank())) {
                            onSave(profile)
                        }
                    },
                    modifier = Modifier.weight(1f)
                ) {
                    Text(s.save)
                }
            }
            Spacer(Modifier.height(24.dp))
        }
    }

    if (showResetQuotaConfirm) {
        AlertDialog(
            onDismissRequest = { showResetQuotaConfirm = false },
            title = { Text(if (s.isFa) "بازنشانی شمارنده مصرف" else "Reset Data Usage") },
            text = {
                Text(
                    if (s.isFa) "آیا مطمئن هستید که مصرف محلی (دانلود و آپلود) این کانفیگ صفر شود؟"
                    else "Are you sure you want to reset the local device usage counters for this config?"
                )
            },
            confirmButton = {
                Button(
                    colors = ButtonDefaults.buttonColors(containerColor = CrimsonError),
                    onClick = {
                        showResetQuotaConfirm = false
                        profile = profile.copy(
                            quota = profile.quota.copy(
                                usedRxBytes = 0L,
                                usedTxBytes = 0L,
                                limitReached = false,
                                warnedThisCycle = false
                            )
                        )
                        onResetQuota(profile.id)
                    }
                ) { Text(if (s.isFa) "بازنشانی" else "Reset") }
            },
            dismissButton = {
                OutlinedButton(onClick = { showResetQuotaConfirm = false }) { Text(s.cancel) }
            }
        )
    }
}

@Composable
private fun DataUsageLimitSection(
    profile: VpnProfile,
    isFa: Boolean,
    onQuotaChange: (org.omnitunnel.core.model.DataQuotaSettings) -> Unit,
    onRequestReset: () -> Unit
) {
    val q = profile.quota
    var limitText by remember(profile.id, q.limitValue) {
        mutableStateOf(if (q.limitValue % 1.0 == 0.0) q.limitValue.toLong().toString() else q.limitValue.toString())
    }
    var warnText by remember(profile.id, q.warningPercent) { mutableStateOf(q.warningPercent.toString()) }

    Card(
        shape = RoundedCornerShape(14.dp),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
        modifier = Modifier.fillMaxWidth()
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                text = if (isFa) "محدودیت مصرف (Data Usage Limit)" else "Data Usage Limit",
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.Bold
            )
            ToggleRow(
                if (isFa) "فعال‌سازی سقف مصرف مستقل برای این کانفیگ" else "Enable per-profile local data limit",
                q.enabled
            ) { onQuotaChange(q.copy(enabled = it)) }

            if (q.enabled) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Field(
                        value = limitText,
                        onChange = { raw ->
                            limitText = raw
                            val parsed = raw.toDoubleOrNull()
                            if (parsed != null && parsed >= 0.0) {
                                onQuotaChange(q.copy(limitValue = parsed, limitReached = false))
                            }
                        },
                        label = if (isFa) "سقف مصرف (مثلاً 50 یا 100)" else "Limit (e.g. 50 or 100)",
                        numeric = true,
                        modifier = Modifier.weight(1.4f)
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp), modifier = Modifier.weight(1f)) {
                        DataQuotaUnit.entries.forEach { u ->
                            FilterChip(
                                selected = q.unit == u,
                                onClick = { onQuotaChange(q.copy(unit = u)) },
                                label = { Text(u.label) }
                            )
                        }
                    }
                }
                Field(
                    value = warnText,
                    onChange = { raw ->
                        warnText = raw
                        val pct = raw.toIntOrNull()?.coerceIn(10, 99)
                        if (pct != null) onQuotaChange(q.copy(warningPercent = pct))
                    },
                    label = if (isFa) "آستانه هشدار (درصد، مثلاً 80)" else "Warning Threshold (%)",
                    numeric = true
                )

                LinearProgressIndicator(
                    progress = { q.usageFraction },
                    modifier = Modifier.fillMaxWidth().height(6.dp).clip(RoundedCornerShape(3.dp)),
                    color = when {
                        q.isExhausted -> CrimsonError
                        q.isNearLimit -> AmberWarn
                        else -> GlassBlueConnecting
                    }
                )
                Text(
                    text = if (isFa) {
                        "مصرف محلی دستگاه:\nدانلود: ${formatBytes(q.usedRxBytes)} · آپلود: ${formatBytes(q.usedTxBytes)}\nمجموع: ${formatBytes(q.usedTotalBytes)} · باقی‌مانده: ${formatBytes(q.remainingBytes)}"
                    } else {
                        "Local device usage:\nDown: ${formatBytes(q.usedRxBytes)} · Up: ${formatBytes(q.usedTxBytes)}\nTotal: ${formatBytes(q.usedTotalBytes)} · Remaining: ${formatBytes(q.remainingBytes)}"
                    },
                    style = MaterialTheme.typography.bodySmall
                )
                if (q.isExhausted) {
                    Text(
                        text = if (isFa) "سقف مصرف تکمیل شده است؛ بدون تأیید یا بازنشانی دوباره متصل نمی‌شود."
                        else "Data limit reached — blocked from reconnecting until reset or override.",
                        style = MaterialTheme.typography.labelSmall,
                        color = CrimsonError,
                        fontWeight = FontWeight.Bold
                    )
                }
                OutlinedButton(onClick = onRequestReset, modifier = Modifier.fillMaxWidth()) {
                    Icon(Icons.Rounded.RestartAlt, null)
                    Spacer(Modifier.width(6.dp))
                    Text(if (isFa) "بازنشانی دستی مصرف محلی" else "Reset Local Usage")
                }
            }

            // Strictly separate server-reported subscription quota (never guessed!)
            if (q.serverQuotaTotalBytes != null && q.serverQuotaTotalBytes!! > 0L) {
                val sUsed = q.serverQuotaUsedBytes ?: 0L
                val sTotal = q.serverQuotaTotalBytes!!
                Text(
                    text = if (isFa) "سهمیه اعلام‌شده سرور (اشتراک): ${formatBytes(sUsed)} از ${formatBytes(sTotal)}"
                    else "Server-reported subscription quota: ${formatBytes(sUsed)} / ${formatBytes(sTotal)}",
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.primary
                )
            } else {
                Text(
                    text = if (isFa) "مصرف محلی فقط ترافیک همین دستگاه را می‌شمارد و سهمیه مشترک سایر کاربران سرور را حدس نمی‌زند."
                    else "Local counter tracks only this device and never guesses shared server subscription usage.",
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant
                )
            }
        }
    }
}

@Composable
private fun SimpleProtocolFields(
    profile: VpnProfile,
    isFa: Boolean,
    isFieldError: (String) -> String?,
    onProfileChange: (VpnProfile) -> Unit
) {
    when (val cfg = profile.config) {
        is VlessConfig -> {
            Field(cfg.uuid, { onProfileChange(profile.copy(config = cfg.copy(uuid = it))) }, "UUID *", secret = true, error = isFieldError("uuid"))
        }
        is VmessConfig -> {
            Field(cfg.uuid, { onProfileChange(profile.copy(config = cfg.copy(uuid = it))) }, "UUID *", secret = true, error = isFieldError("uuid"))
        }
        is TrojanConfig -> {
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
        }
        is ShadowsocksConfig -> {
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور / کلید *" else "Password / Key *", secret = true, error = isFieldError("password"))
        }
        is Hysteria2Config -> {
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
        }
        is TuicConfig -> {
            Field(cfg.uuid, { onProfileChange(profile.copy(config = cfg.copy(uuid = it))) }, "UUID *", secret = true, error = isFieldError("uuid"))
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
        }
        is WireGuardConfig -> {
            Text(
                if (isFa) "برای تغییر کلیدها، آدرس و AllowedIPs سوییچ Advanced Mode را روشن کنید."
                else "Enable Advanced Mode above to edit keys, interface address, or AllowedIPs.",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant
            )
        }
        is OpenVpnConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری (اختیاری)" else "Username (optional)")
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور (اختیاری)" else "Password (optional)", secret = true)
        }
        is OpenConnectConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری" else "Username", error = isFieldError("username"))
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور" else "Password", secret = true, error = isFieldError("password"))
        }
        is Ikev2Config -> {
            if (cfg.authMethod == Ikev2AuthMethod.EAP_USERNAME_PASSWORD) {
                Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری *" else "Username *", error = isFieldError("username"))
                Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            } else if (cfg.authMethod == Ikev2AuthMethod.PSK) {
                Field(cfg.presharedKey, { onProfileChange(profile.copy(config = cfg.copy(presharedKey = it))) }, "IPsec PSK *", secret = true, error = isFieldError("presharedKey"))
            }
        }
        is SstpConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری *" else "Username *", error = isFieldError("username"))
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
        }
        is SshConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری *" else "Username *", error = isFieldError("username"))
            if (cfg.authMethod == SshAuthMethod.PASSWORD) {
                Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            }
        }
        is Socks5Config -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری (اختیاری)" else "Username (optional)")
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور (اختیاری)" else "Password (optional)", secret = true)
        }
        is HttpProxyConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, if (isFa) "نام کاربری (اختیاری)" else "Username (optional)")
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, if (isFa) "رمز عبور (اختیاری)" else "Password (optional)", secret = true)
        }
        is MtprotoConfig -> {
            Field(cfg.secret, { raw ->
                val parsed = ConfigValidator.parseMtprotoSecret(raw)
                onProfileChange(profile.copy(config = cfg.copy(secret = raw, secretType = parsed?.first.orEmpty(), fakeTlsDomain = parsed?.second.orEmpty())))
            }, "MTProto Secret *", error = isFieldError("secret"))
        }
        is LegacySsrConfig -> {
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, "Password", secret = true)
        }
        is LegacyL2tpConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, "Username")
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, "Password", secret = true)
            if (cfg.useIpsec) {
                Field(cfg.ipsecPsk, { onProfileChange(profile.copy(config = cfg.copy(ipsecPsk = it))) }, "IPsec PSK", secret = true)
            }
        }
        is LegacyPptpConfig -> {
            Field(cfg.username, { onProfileChange(profile.copy(config = cfg.copy(username = it))) }, "Username")
            Field(cfg.password, { onProfileChange(profile.copy(config = cfg.copy(password = it))) }, "Password", secret = true)
        }
    }
}

@Composable
private fun SectionHeader(title: String) {
    Text(
        text = title,
        style = MaterialTheme.typography.titleSmall,
        fontWeight = FontWeight.Bold,
        modifier = Modifier.padding(top = 6.dp)
    )
}

@Composable
private fun ProtocolFields(
    config: ProtocolConfig,
    isFa: Boolean,
    isFieldError: (String) -> String?,
    onChange: (ProtocolConfig) -> Unit
) {
    when (config) {
        is VlessConfig -> {
            Field(config.uuid, { onChange(config.copy(uuid = it)) }, "UUID *", error = isFieldError("uuid"), secret = true)
            Field(config.flow, { onChange(config.copy(flow = it)) }, "Flow (e.g. xtls-rprx-vision)")
            SimpleDropdown("Transport", config.transport.id, TransportType.entries.map { it.id }) { t ->
                onChange(config.copy(transport = TransportType.entries.first { it.id == t }))
            }
            SimpleDropdown("Security", config.security.id, SecurityType.entries.map { it.id }) { sec ->
                onChange(config.copy(security = SecurityType.entries.first { it.id == sec }))
            }
            Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI / serverName", error = isFieldError("sni"))
            Field(config.alpn, { onChange(config.copy(alpn = it)) }, "ALPN (e.g. h2,http/1.1)")
            SimpleDropdown("uTLS Fingerprint", config.fingerprint.id.ifBlank { "none" }, TlsFingerprint.entries.map { it.id.ifBlank { "none" } }) { fp ->
                onChange(config.copy(fingerprint = TlsFingerprint.entries.first { (it.id.ifBlank { "none" }) == fp }))
            }
            if (config.security == SecurityType.REALITY) {
                Field(config.realityPublicKey, { onChange(config.copy(realityPublicKey = it)) }, "REALITY Public Key (pbk) *", error = isFieldError("realityPublicKey"))
                Field(config.realityShortId, { onChange(config.copy(realityShortId = it)) }, "REALITY Short ID (sid)")
                Field(config.realitySpiderX, { onChange(config.copy(realitySpiderX = it)) }, "REALITY SpiderX (spx)")
            }
            if (config.transport in setOf(TransportType.WS, TransportType.HTTP_UPGRADE, TransportType.XHTTP, TransportType.HTTP)) {
                Field(config.host, { onChange(config.copy(host = it)) }, "Host Header")
                Field(config.path, { onChange(config.copy(path = it)) }, "Path")
            }
            if (config.transport == TransportType.GRPC) {
                Field(config.serviceName, { onChange(config.copy(serviceName = it)) }, "gRPC serviceName")
            }
            if (config.transport == TransportType.XHTTP) {
                Field(config.xhttpMode, { onChange(config.copy(xhttpMode = it)) }, "XHTTP Mode (auto / packet-up / stream-up)")
            }
            ToggleRow(if (isFa) "استفاده از هسته Xray-core" else "Prefer Xray-core", config.preferXrayCore) { onChange(config.copy(preferXrayCore = it)) }
            ToggleRow(if (isFa) "نادیده گرفتن خطای گواهی TLS (ناامن)" else "Allow Insecure TLS (unsafe)", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is VmessConfig -> {
            Field(config.uuid, { onChange(config.copy(uuid = it)) }, "UUID *", error = isFieldError("uuid"), secret = true)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Field(config.alterId.toString(), { onChange(config.copy(alterId = it.toIntOrNull() ?: 0)) }, "AlterID", Modifier.weight(1f), numeric = true)
                Field(config.cipher, { onChange(config.copy(cipher = it)) }, "Cipher (auto/aes-128-gcm)", Modifier.weight(2f))
            }
            SimpleDropdown("Transport", config.transport.id, TransportType.entries.map { it.id }) { t ->
                onChange(config.copy(transport = TransportType.entries.first { it.id == t }))
            }
            SimpleDropdown("Security", config.security.id, listOf("none", "tls")) { sec ->
                onChange(config.copy(security = if (sec == "tls") SecurityType.TLS else SecurityType.NONE))
            }
            Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI")
            Field(config.host, { onChange(config.copy(host = it)) }, "Host")
            Field(config.path, { onChange(config.copy(path = it)) }, "Path / ServiceName")
            ToggleRow(if (isFa) "نادیده گرفتن خطای TLS (ناامن)" else "Allow Insecure TLS", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is TrojanConfig -> {
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            SimpleDropdown("Transport", config.transport.id, listOf("tcp", "ws", "grpc", "httpupgrade")) { t ->
                onChange(config.copy(transport = TransportType.entries.first { it.id == t }))
            }
            Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI")
            Field(config.alpn, { onChange(config.copy(alpn = it)) }, "ALPN")
            Field(config.host, { onChange(config.copy(host = it)) }, "Host")
            Field(config.path, { onChange(config.copy(path = it)) }, "Path / ServiceName")
            ToggleRow(if (isFa) "نادیده گرفتن خطای TLS (ناامن)" else "Allow Insecure TLS", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is ShadowsocksConfig -> {
            SimpleDropdown(
                if (isFa) "روش رمزنگاری" else "Cipher Method",
                config.method,
                listOf("2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305", "aes-256-gcm", "aes-128-gcm", "chacha20-ietf-poly1305")
            ) { onChange(config.copy(method = it)) }
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور / کلید *" else "Password / Key *", secret = true, error = isFieldError("password"))
            Field(config.plugin, { onChange(config.copy(plugin = it)) }, "Plugin (optional)")
            Field(config.pluginOpts, { onChange(config.copy(pluginOpts = it)) }, "Plugin Options")
            ToggleRow("UDP over TCP", config.udpOverTcp) { onChange(config.copy(udpOverTcp = it)) }
        }
        is Hysteria2Config -> {
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI")
            Field(config.obfsType, { onChange(config.copy(obfsType = it)) }, "Obfs Type (salamander)")
            Field(config.obfsPassword, { onChange(config.copy(obfsPassword = it)) }, "Obfs Password", secret = true, error = isFieldError("obfsPassword"))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Field(if (config.upMbps == 0) "" else config.upMbps.toString(), { onChange(config.copy(upMbps = it.toIntOrNull() ?: 0)) }, "Up Mbps", Modifier.weight(1f), numeric = true)
                Field(if (config.downMbps == 0) "" else config.downMbps.toString(), { onChange(config.copy(downMbps = it.toIntOrNull() ?: 0)) }, "Down Mbps", Modifier.weight(1f), numeric = true)
            }
            Field(config.portHopping, { onChange(config.copy(portHopping = it)) }, "Port Hopping (e.g. 20000-40000)")
            ToggleRow(if (isFa) "نادیده گرفتن خطای TLS (ناامن)" else "Allow Insecure TLS", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is TuicConfig -> {
            Field(config.uuid, { onChange(config.copy(uuid = it)) }, "UUID *", secret = true, error = isFieldError("uuid"))
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI")
            SimpleDropdown("Congestion Control", config.congestionControl, listOf("bbr", "cubic", "new_reno")) { onChange(config.copy(congestionControl = it)) }
            SimpleDropdown("UDP Relay Mode", config.udpRelayMode, listOf("native", "quic")) { onChange(config.copy(udpRelayMode = it)) }
            ToggleRow("0-RTT Handshake", config.zeroRttHandshake) { onChange(config.copy(zeroRttHandshake = it)) }
            ToggleRow(if (isFa) "نادیده گرفتن خطای TLS (ناامن)" else "Allow Insecure TLS", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is WireGuardConfig -> {
            Field(config.privateKey, { onChange(config.copy(privateKey = it)) }, "Private Key *", secret = true, error = isFieldError("privateKey"))
            Field(config.address, { onChange(config.copy(address = it)) }, "Interface Address *", error = isFieldError("address"))
            Field(config.peerPublicKey, { onChange(config.copy(peerPublicKey = it)) }, "Peer Public Key *", error = isFieldError("peerPublicKey"))
            Field(config.presharedKey, { onChange(config.copy(presharedKey = it)) }, "Preshared Key (optional)", secret = true, error = isFieldError("presharedKey"))
            Field(config.allowedIps, { onChange(config.copy(allowedIps = it)) }, "Allowed IPs")
            Field(config.persistentKeepalive.toString(), { onChange(config.copy(persistentKeepalive = it.toIntOrNull() ?: 25)) }, "PersistentKeepalive (sec)", numeric = true)
        }
        is OpenVpnConfig -> {
            SimpleDropdown("Protocol", config.proto, listOf("udp", "tcp")) { onChange(config.copy(proto = it)) }
            Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری (اختیاری)" else "Username (optional)")
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور (اختیاری)" else "Password (optional)", secret = true)
            Field(config.caCertPem, { onChange(config.copy(caCertPem = it)) }, "CA Certificate PEM", singleLine = false, error = isFieldError("caCertPem"))
            Field(config.clientCertPem, { onChange(config.copy(clientCertPem = it)) }, "Client Cert PEM (optional)", singleLine = false)
            Field(config.clientKeyPem, { onChange(config.copy(clientKeyPem = it)) }, "Client Key PEM (optional)", singleLine = false)
            Field(config.rawOvpn, { onChange(config.copy(rawOvpn = it)) }, "Raw .ovpn Content (optional)", singleLine = false)
            ToggleRow(if (isFa) "بررسی گواهی سرور" else "Verify Server Certificate", config.verifyServerCert) { onChange(config.copy(verifyServerCert = it)) }
        }
        is OpenConnectConfig -> {
            SimpleDropdown("Gateway Protocol", config.openConnectProtocol.label, OpenConnectProtocol.entries.map { it.label }) { lbl ->
                onChange(config.copy(openConnectProtocol = OpenConnectProtocol.entries.first { it.label == lbl }))
            }
            Field(config.urlPath, { onChange(config.copy(urlPath = it)) }, "URL Path (optional)")
            Field(config.group, { onChange(config.copy(group = it)) }, "Group (optional)")
            Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری" else "Username", error = isFieldError("username"))
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور" else "Password", secret = true, error = isFieldError("password"))
            Field(config.tokenOrCookie, { onChange(config.copy(tokenOrCookie = it)) }, "Auth Cookie / Token (optional)", secret = true)
            Field(config.serverCertPinSha256, { onChange(config.copy(serverCertPinSha256 = it)) }, "Server Cert SHA-256 Pin (optional)")
            ToggleRow(if (isFa) "غیرفعال‌سازی DTLS (فقط TCP)" else "Disable DTLS (TCP only)", config.disableDtls) { onChange(config.copy(disableDtls = it)) }
            ToggleRow(if (isFa) "نادیده گرفتن خطای گواهی (ناامن)" else "Allow Insecure Cert", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is Ikev2Config -> {
            SimpleDropdown("Auth Method", config.authMethod.name, Ikev2AuthMethod.entries.map { it.name }) { m ->
                onChange(config.copy(authMethod = Ikev2AuthMethod.valueOf(m)))
            }
            Field(config.identity, { onChange(config.copy(identity = it)) }, "Identity (Remote/Server ID)", error = isFieldError("identity"))
            when (config.authMethod) {
                Ikev2AuthMethod.EAP_USERNAME_PASSWORD -> {
                    Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری *" else "Username *", error = isFieldError("username"))
                    Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
                }
                Ikev2AuthMethod.PSK -> {
                    Field(config.presharedKey, { onChange(config.copy(presharedKey = it)) }, "IPsec PSK *", secret = true, error = isFieldError("presharedKey"))
                }
                Ikev2AuthMethod.CERTIFICATE -> {
                    Field(config.clientPkcs12Base64, { onChange(config.copy(clientPkcs12Base64 = it)) }, "PKCS#12 Base64 *", singleLine = false, error = isFieldError("clientPkcs12Base64"))
                    Field(config.clientPkcs12Password, { onChange(config.copy(clientPkcs12Password = it)) }, "PKCS#12 Password", secret = true)
                }
            }
            Field(config.serverCaCertPem, { onChange(config.copy(serverCaCertPem = it)) }, "Server CA Certificate PEM (optional)", singleLine = false)
        }
        is SstpConfig -> {
            Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری *" else "Username *", error = isFieldError("username"))
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI (optional)")
            ToggleRow("MS-CHAPv2", config.useMsChapV2) { onChange(config.copy(useMsChapV2 = it)) }
            ToggleRow("PAP", config.usePap) { onChange(config.copy(usePap = it)) }
            ToggleRow(if (isFa) "نادیده گرفتن خطای TLS (ناامن)" else "Allow Insecure TLS", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
        }
        is SshConfig -> {
            Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری SSH *" else "SSH Username *", error = isFieldError("username"))
            SimpleDropdown("Auth Method", config.authMethod.name, SshAuthMethod.entries.map { it.name }) { m ->
                onChange(config.copy(authMethod = SshAuthMethod.valueOf(m)))
            }
            if (config.authMethod == SshAuthMethod.PASSWORD) {
                Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور *" else "Password *", secret = true, error = isFieldError("password"))
            } else {
                Field(config.privateKeyPem, { onChange(config.copy(privateKeyPem = it)) }, "Private Key PEM *", singleLine = false, error = isFieldError("privateKeyPem"))
                Field(config.keyPassphrase, { onChange(config.copy(keyPassphrase = it)) }, "Key Passphrase (optional)", secret = true)
            }
            Field(config.expectedHostKeyFingerprint, { onChange(config.copy(expectedHostKeyFingerprint = it)) }, "Host Key Fingerprint (SHA256:...)")
            ToggleRow(if (isFa) "بررسی سختگیرانه کلید میزبان" else "Strict Host Key Checking", config.strictHostKeyChecking) {
                onChange(config.copy(strictHostKeyChecking = it))
            }
            ToggleRow("Compression (zlib)", config.compression) { onChange(config.copy(compression = it)) }
        }
        is Socks5Config -> {
            Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری (اختیاری)" else "Username (optional)")
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور (اختیاری)" else "Password (optional)", secret = true, error = isFieldError("password"))
            ToggleRow(if (isFa) "پشتیبانی از UDP ASSOCIATE" else "Enable UDP Relay", config.enableUdp) { onChange(config.copy(enableUdp = it)) }
        }
        is HttpProxyConfig -> {
            Field(config.username, { onChange(config.copy(username = it)) }, if (isFa) "نام کاربری (اختیاری)" else "Username (optional)")
            Field(config.password, { onChange(config.copy(password = it)) }, if (isFa) "رمز عبور (اختیاری)" else "Password (optional)", secret = true, error = isFieldError("password"))
            ToggleRow("HTTPS (TLS)", config.useTls) { onChange(config.copy(useTls = it)) }
            if (config.useTls) {
                Field(config.sni, { onChange(config.copy(sni = it)) }, "SNI")
                ToggleRow(if (isFa) "نادیده گرفتن خطای TLS (ناامن)" else "Allow Insecure TLS", config.allowInsecure) { onChange(config.copy(allowInsecure = it)) }
            }
        }
        is MtprotoConfig -> {
            Field(config.secret, { raw ->
                val parsed = ConfigValidator.parseMtprotoSecret(raw)
                onChange(config.copy(secret = raw, secretType = parsed?.first.orEmpty(), fakeTlsDomain = parsed?.second.orEmpty()))
            }, "MTProto Secret (hex / dd / ee / base64url) *", error = isFieldError("secret"))
            if (config.secretType.isNotBlank()) {
                Text(
                    "Detected: ${config.secretType}" + if (config.fakeTlsDomain.isNotBlank()) " · SNI: ${config.fakeTlsDomain}" else "",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.primary
                )
            }
        }
        is LegacySsrConfig -> {
            Field(config.password, { onChange(config.copy(password = it)) }, "Password", secret = true)
            Field(config.method, { onChange(config.copy(method = it)) }, "Method")
            Field(config.ssrProtocol, { onChange(config.copy(ssrProtocol = it)) }, "SSR Protocol")
            Field(config.obfs, { onChange(config.copy(obfs = it)) }, "Obfs")
        }
        is LegacyL2tpConfig -> {
            Field(config.username, { onChange(config.copy(username = it)) }, "Username")
            Field(config.password, { onChange(config.copy(password = it)) }, "Password", secret = true)
            if (config.useIpsec) {
                Field(config.ipsecPsk, { onChange(config.copy(ipsecPsk = it)) }, "IPsec PSK", secret = true)
            }
        }
        is LegacyPptpConfig -> {
            Field(config.username, { onChange(config.copy(username = it)) }, "Username")
            Field(config.password, { onChange(config.copy(password = it)) }, "Password", secret = true)
            ToggleRow("Require MPPE", config.requireMppe) { onChange(config.copy(requireMppe = it)) }
        }
    }
}

@Composable
private fun WarningBanner(text: String, critical: Boolean) {
    val color = if (critical) CrimsonError else AmberWarn
    Card(
        colors = CardDefaults.cardColors(containerColor = color.copy(alpha = 0.14f)),
        shape = RoundedCornerShape(12.dp),
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(modifier = Modifier.padding(12.dp), verticalAlignment = Alignment.Top) {
            Icon(Icons.Rounded.Warning, null, tint = color)
            Spacer(Modifier.width(8.dp))
            Text(text, style = MaterialTheme.typography.bodySmall, color = color)
        }
    }
}

@Composable
private fun Field(
    value: String,
    onChange: (String) -> Unit,
    label: String,
    modifier: Modifier = Modifier.fillMaxWidth(),
    secret: Boolean = false,
    numeric: Boolean = false,
    singleLine: Boolean = true,
    error: String? = null
) {
    var visible by remember { mutableStateOf(!secret) }
    OutlinedTextField(
        value = value,
        onValueChange = onChange,
        label = { Text(label) },
        isError = error != null,
        supportingText = if (error != null) ({ Text(error, color = CrimsonError) }) else null,
        singleLine = singleLine,
        maxLines = if (singleLine) 1 else 6,
        visualTransformation = if (secret && !visible) PasswordVisualTransformation() else VisualTransformation.None,
        keyboardOptions = if (numeric) KeyboardOptions(keyboardType = KeyboardType.Decimal) else KeyboardOptions.Default,
        trailingIcon = if (secret) ({
            IconButton(onClick = { visible = !visible }) {
                Icon(if (visible) Icons.Rounded.VisibilityOff else Icons.Rounded.Visibility, null)
            }
        }) else null,
        shape = RoundedCornerShape(12.dp),
        modifier = modifier
    )
}

@Composable
private fun ToggleRow(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        Text(label, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SimpleDropdown(
    label: String,
    selected: String,
    options: List<String>,
    onSelect: (String) -> Unit
) {
    var expanded by remember { mutableStateOf(false) }
    ExposedDropdownMenuBox(expanded = expanded, onExpandedChange = { expanded = it }) {
        OutlinedTextField(
            value = selected,
            onValueChange = {},
            readOnly = true,
            label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
            shape = RoundedCornerShape(12.dp),
            modifier = Modifier
                .fillMaxWidth()
                .menuAnchor(MenuAnchorType.PrimaryNotEditable)
        )
        ExposedDropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
            options.forEach { opt ->
                DropdownMenuItem(
                    text = { Text(opt) },
                    onClick = {
                        expanded = false
                        onSelect(opt)
                    }
                )
            }
        }
    }
}
