package org.omnitunnel.vpn.ui.screens

import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.ContentPasteGo
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.NetworkCheck
import androidx.compose.material.icons.rounded.QrCode2
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.rounded.VpnKey
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import org.omnitunnel.core.engine.ProbeResult
import org.omnitunnel.core.model.MtprotoConfig
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.core.model.Socks5Config
import org.omnitunnel.core.model.VpnProfile
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.TealConnected

@Composable
fun ProxiesScreen(
    profiles: List<VpnProfile>,
    probeResults: Map<String, ProbeResult>,
    testingIds: Set<String>,
    autoFailover: Boolean,
    onToggleAutoFailover: (Boolean) -> Unit,
    onImportClipboard: () -> Unit,
    onAddManual: (ProtocolType) -> Unit,
    onTest: (VpnProfile) -> Unit,
    onTestAll: (List<VpnProfile>) -> Unit,
    onSelectFastest: (List<VpnProfile>) -> Unit,
    onConnectVpn: (VpnProfile) -> Unit,
    onOpenTelegram: (VpnProfile) -> Unit,
    onEdit: (VpnProfile) -> Unit,
    onShareQr: (VpnProfile) -> Unit,
    onDelete: (String) -> Unit
) {
    val s = LocalAppStrings.current
    val proxyProfiles = profiles.filter {
        it.protocol == ProtocolType.SOCKS5 ||
            it.protocol == ProtocolType.HTTP_PROXY ||
            it.protocol == ProtocolType.MTPROTO
    }

    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 14.dp, bottom = 124.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        item {
            Text(
                text = if (s.isFa) "پراکسی‌های SOCKS5، HTTP و تلگرام MTProto" else "SOCKS5, HTTP & Telegram MTProto Proxies",
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold
            )
            Spacer(Modifier.height(4.dp))
            Text(
                text = if (s.isFa)
                    "SOCKS5 از طریق Android VpnService برای تمام برنامه‌ها (اینستاگرام، یوتیوب، مرورگر) فعال می‌شود. MTProto اختصاصی تلگرام است."
                else
                    "SOCKS5 runs system-wide via Android VpnService for Instagram, YouTube, and browsers. MTProto is dedicated to Telegram only.",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant
            )
        }

        item {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = onImportClipboard, modifier = Modifier.weight(1f), shape = RoundedCornerShape(12.dp)) {
                    Icon(Icons.Rounded.ContentPasteGo, null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(if (s.isFa) "لینک کلیپ‌بورد" else "Clipboard", maxLines = 1)
                }
                FilledTonalButton(
                    onClick = { onAddManual(ProtocolType.SOCKS5) },
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(12.dp)
                ) {
                    Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(4.dp))
                    Text("SOCKS5", maxLines = 1)
                }
                FilledTonalButton(
                    onClick = { onAddManual(ProtocolType.MTPROTO) },
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(12.dp)
                ) {
                    Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(4.dp))
                    Text("MTProto", maxLines = 1)
                }
            }
        }

        item {
            Card(
                shape = RoundedCornerShape(14.dp),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        Text(s.autoFailover, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                        Text(
                            if (s.isFa) "تعویض خودکار به سریع‌ترین سرور سالم در صورت قطعی" else "Switch to next fastest healthy proxy on drop",
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant
                        )
                    }
                    Switch(checked = autoFailover, onCheckedChange = onToggleAutoFailover)
                }
            }
        }

        if (proxyProfiles.isNotEmpty()) {
            item {
                Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(
                        onClick = { onTestAll(proxyProfiles) },
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(12.dp)
                    ) {
                        Icon(Icons.Rounded.NetworkCheck, null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(s.testAll)
                    }
                    OutlinedButton(
                        onClick = { onSelectFastest(proxyProfiles) },
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(12.dp)
                    ) {
                        Icon(Icons.Rounded.Bolt, null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(s.selectFastest, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
            }
        }

        if (proxyProfiles.isEmpty()) {
            item {
                Card(
                    shape = RoundedCornerShape(16.dp),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant)
                ) {
                    Text(
                        text = s.noProxiesYet,
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.padding(20.dp),
                        color = MaterialTheme.colorScheme.onSurfaceVariant
                    )
                }
            }
        } else {
            items(proxyProfiles, key = { it.id }) { profile ->
                val probe = probeResults[profile.id]
                val testing = profile.id in testingIds
                Card(
                    shape = RoundedCornerShape(16.dp),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)
                ) {
                    Column(modifier = Modifier.padding(14.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                    Text(profile.name, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    ProtocolBadge(profile.protocol.shortBadge, profile.protocol.supportLevel)
                                }
                                Text(
                                    "${profile.server}:${profile.port}",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                )
                            }
                            if (testing) {
                                CircularProgressIndicator(modifier = Modifier.size(20.dp), strokeWidth = 2.dp)
                            } else {
                                val ms = probe?.latencyMs ?: profile.lastLatencyMs
                                Text(
                                    text = if (probe != null && !probe.reachable) (if (s.isFa) "ناموفق" else "FAIL")
                                    else ms?.let { "${it} ms" } ?: "—",
                                    style = MaterialTheme.typography.labelLarge,
                                    fontWeight = FontWeight.Bold,
                                    color = when {
                                        probe != null && (!probe.reachable || probe.authOk == false) -> CrimsonError
                                        ms != null && ms < 250 -> TealConnected
                                        ms != null -> AmberWarn
                                        else -> MaterialTheme.colorScheme.onSurfaceVariant
                                    }
                                )
                            }
                        }

                        // Capability chips
                        Spacer(Modifier.height(6.dp))
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            when (val c = profile.config) {
                                is Socks5Config -> {
                                    val tcp = probe?.tcpSupported ?: c.lastTcpSupported
                                    val udp = probe?.udpSupported ?: c.lastUdpSupported
                                    CapChip("TCP: ${boolLabel(tcp, s.isFa)}", tcp == true)
                                    CapChip("UDP: ${boolLabel(udp, s.isFa)}", udp == true)
                                    CapChip(if (s.isFa) "تمام برنامه‌ها (VpnService)" else "System-wide VPN", true)
                                }
                                is MtprotoConfig -> {
                                    CapChip(if (s.isFa) "مخصوص تلگرام" else "Telegram only", false)
                                    if (c.secretType.isNotBlank()) {
                                        CapChip(
                                            when (c.secretType) {
                                                "ee" -> "FakeTLS (${c.fakeTlsDomain.ifBlank { "ee" }})"
                                                "dd" -> "Padding (dd)"
                                                else -> "Classic"
                                            },
                                            true
                                        )
                                    }
                                }
                                else -> {
                                    CapChip("TCP: HTTP CONNECT", true)
                                    CapChip("UDP: No", false)
                                }
                            }
                        }

                        if (probe != null) {
                            Spacer(Modifier.height(6.dp))
                            Text(
                                text = if (s.isFa) probe.detailFa else probe.detailEn,
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                        }

                        Spacer(Modifier.height(8.dp))
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp)
                        ) {
                            if (profile.protocol == ProtocolType.MTPROTO) {
                                Button(
                                    onClick = { onOpenTelegram(profile) },
                                    modifier = Modifier.weight(1f),
                                    shape = RoundedCornerShape(10.dp)
                                ) {
                                    Icon(Icons.AutoMirrored.Rounded.Send, null, modifier = Modifier.size(16.dp))
                                    Spacer(Modifier.width(6.dp))
                                    Text(s.openInTelegram, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                }
                            } else {
                                Button(
                                    onClick = { onConnectVpn(profile) },
                                    modifier = Modifier.weight(1f),
                                    shape = RoundedCornerShape(10.dp)
                                ) {
                                    Icon(Icons.Rounded.VpnKey, null, modifier = Modifier.size(16.dp))
                                    Spacer(Modifier.width(6.dp))
                                    Text(s.connectVpn, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                }
                            }
                            IconButton(onClick = { onTest(profile) }) { Icon(Icons.Rounded.NetworkCheck, s.test) }
                            IconButton(onClick = { onShareQr(profile) }) { Icon(Icons.Rounded.QrCode2, s.shareQr) }
                            IconButton(onClick = { onEdit(profile) }) { Icon(Icons.Rounded.Edit, s.edit) }
                            IconButton(onClick = { onDelete(profile.id) }) { Icon(Icons.Rounded.Delete, s.delete, tint = CrimsonError) }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun CapChip(text: String, positive: Boolean) {
    val bg = if (positive) TealConnected.copy(alpha = 0.14f) else AmberWarn.copy(alpha = 0.14f)
    val fg = if (positive) TealConnected else AmberWarn
    Surface(shape = RoundedCornerShape(6.dp), color = bg) {
        Text(
            text = text,
            style = MaterialTheme.typography.labelSmall,
            color = fg,
            modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp),
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
        )
    }
}

private fun boolLabel(value: Boolean?, isFa: Boolean): String = when (value) {
    true -> if (isFa) "بله" else "Yes"
    false -> if (isFa) "خیر" else "No"
    null -> "?"
}
