package org.omnitunnel.vpn.ui.screens

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.AddCircleOutline
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.ContentPasteGo
import androidx.compose.material.icons.rounded.FileOpen
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.RssFeed
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import org.omnitunnel.core.model.ImportMethod
import org.omnitunnel.core.model.ProtocolFamily
import org.omnitunnel.core.model.ProtocolType
import org.omnitunnel.vpn.ui.components.ProtocolFamilyIcon
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings
import org.omnitunnel.vpn.ui.theme.AmberWarn
import org.omnitunnel.vpn.ui.theme.CrimsonError
import org.omnitunnel.vpn.ui.theme.LocalGlassConfig

/**
 * Two-step config creation flow opened exclusively by the `+` button:
 * Step 1: Choose ProtocolFamily in exact order (V2Ray/Xray -> ... -> NPV Tunnel).
 * Step 2: Choose an import method compatible with that family (Clipboard ALWAYS first).
 */
@Composable
fun AddConfigDialog(
    onPickClipboard: (ProtocolFamily) -> Unit,
    onPickQr: (ProtocolFamily) -> Unit,
    onPickFile: (ProtocolFamily) -> Unit,
    onPickSubscription: (ProtocolFamily) -> Unit,
    onPickManual: (ProtocolType) -> Unit,
    onDismiss: () -> Unit
) {
    val s = LocalAppStrings.current
    val reduceMotion = LocalGlassConfig.current.reduceMotion
    var selectedFamily by remember { mutableStateOf<ProtocolFamily?>(null) }
    var selectedSubProtocol by remember { mutableStateOf<ProtocolType?>(null) }

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = MaterialTheme.colorScheme.surface,
        title = {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (selectedFamily != null) {
                    IconButton(
                        onClick = { selectedFamily = null; selectedSubProtocol = null },
                        modifier = Modifier.size(32.dp)
                    ) {
                        Icon(Icons.AutoMirrored.Rounded.ArrowBack, contentDescription = "Back")
                    }
                    Spacer(Modifier.width(6.dp))
                }
                Text(
                    text = selectedFamily?.let { if (s.isFa) it.displayNameFa else it.displayNameEn }
                        ?: (if (s.isFa) "انتخاب نوع پروتکل" else "Select Protocol"),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold
                )
            }
        },
        text = {
            AnimatedContent(
                targetState = selectedFamily,
                transitionSpec = {
                    if (reduceMotion) fadeIn(tween(0)) togetherWith fadeOut(tween(0))
                    else {
                        val direction = (if (targetState != null) 1 else -1) * (if (s.isFa) -1 else 1)
                        (fadeIn(tween(170)) + slideInHorizontally(tween(190)) { it * direction / 12 }) togetherWith fadeOut(tween(110))
                    }
                },
                label = "addConfigStep"
            ) { family ->
                if (family == null) {
                    LazyColumn(
                        modifier = Modifier.heightIn(max = 420.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp)
                    ) {
                        items(ProtocolFamily.entries) { fam ->
                            val l2tpBlockedOnOs = fam == ProtocolFamily.L2TP && android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.S
                            Card(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clip(RoundedCornerShape(14.dp))
                                    .clickable(enabled = !l2tpBlockedOnOs) {
                                        selectedFamily = fam
                                        selectedSubProtocol = fam.protocols.first()
                                    },
                                shape = RoundedCornerShape(14.dp),
                                colors = CardDefaults.cardColors(
                                    containerColor = if (l2tpBlockedOnOs)
                                        MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.45f)
                                    else
                                        MaterialTheme.colorScheme.surfaceVariant
                                )
                            ) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(horizontal = 12.dp, vertical = 10.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.SpaceBetween
                                ) {
                                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                                        ProtocolFamilyIcon(fam, size = 34.dp)
                                        Spacer(Modifier.width(10.dp))
                                        Column {
                                            Text(
                                                text = if (s.isFa) fam.displayNameFa else fam.displayNameEn,
                                                style = MaterialTheme.typography.bodyMedium,
                                                fontWeight = FontWeight.SemiBold,
                                                color = when {
                                                    l2tpBlockedOnOs -> MaterialTheme.colorScheme.onSurfaceVariant
                                                    fam.isLegacyWarning && fam == ProtocolFamily.PPTP -> CrimsonError
                                                    else -> MaterialTheme.colorScheme.onSurface
                                                }
                                            )
                                            if (l2tpBlockedOnOs) {
                                                Text(
                                                    text = if (s.isFa)
                                                        "غیرفعال در اندروید ۱۲+: L2TP بدون روت حذف شده است (WireGuard/VLESS/OpenVPN استفاده کنید)"
                                                    else
                                                        "Disabled on Android 12+: L2TP removed by OS without root (use WireGuard/VLESS/OpenVPN)",
                                                    style = MaterialTheme.typography.labelSmall,
                                                    color = AmberWarn
                                                )
                                            } else if (fam.protocols.size > 1) {
                                                Text(
                                                    text = fam.protocols.joinToString(" / ") { it.shortBadge },
                                                    style = MaterialTheme.typography.labelSmall,
                                                    color = MaterialTheme.colorScheme.onSurfaceVariant
                                                )
                                            }
                                        }
                                    }
                                    if (!l2tpBlockedOnOs) {
                                        Icon(
                                            Icons.Rounded.ChevronRight,
                                            contentDescription = null,
                                            tint = MaterialTheme.colorScheme.onSurfaceVariant
                                        )
                                    }
                                }
                            }
                        }
                    }
                } else {
                    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        val note = if (s.isFa) family.noteFa else family.noteEn
                        if (note.isNotBlank()) {
                            Card(
                                colors = CardDefaults.cardColors(
                                    containerColor = if (family == ProtocolFamily.PPTP) CrimsonError.copy(alpha = 0.14f) else AmberWarn.copy(alpha = 0.14f)
                                ),
                                shape = RoundedCornerShape(12.dp)
                            ) {
                                Row(modifier = Modifier.padding(10.dp), verticalAlignment = Alignment.Top) {
                                    Icon(
                                        Icons.Rounded.Warning,
                                        null,
                                        tint = if (family == ProtocolFamily.PPTP) CrimsonError else AmberWarn,
                                        modifier = Modifier.size(18.dp)
                                    )
                                    Spacer(Modifier.width(6.dp))
                                    Text(
                                        text = note,
                                        style = MaterialTheme.typography.labelSmall,
                                        color = if (family == ProtocolFamily.PPTP) CrimsonError else AmberWarn
                                    )
                                }
                            }
                        }

                        if (family.protocols.size > 1 && family != ProtocolFamily.NPV_TUNNEL) {
                            Text(
                                if (s.isFa) "زیرنوع پروتکل (برای افزودن دستی):" else "Variant (for manual entry):",
                                style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant
                            )
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                family.protocols.forEach { proto ->
                                    FilterChip(
                                        selected = selectedSubProtocol == proto,
                                        onClick = { selectedSubProtocol = proto },
                                        label = { Text(proto.shortBadge) }
                                    )
                                }
                            }
                        }

                        val fileHint = if (s.isFa) family.fileHintFa else family.fileHintEn
                        family.importMethods.forEachIndexed { idx, method ->
                            val icon = when (method) {
                                ImportMethod.CLIPBOARD -> Icons.Rounded.ContentPasteGo
                                ImportMethod.QR_CODE -> Icons.Rounded.QrCodeScanner
                                ImportMethod.FILE -> Icons.Rounded.FileOpen
                                ImportMethod.SUBSCRIPTION -> Icons.Rounded.RssFeed
                                ImportMethod.MANUAL -> Icons.Rounded.AddCircleOutline
                            }
                            Card(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .clip(RoundedCornerShape(14.dp))
                                    .clickable {
                                        onDismiss()
                                        when (method) {
                                            ImportMethod.CLIPBOARD -> onPickClipboard(family)
                                            ImportMethod.QR_CODE -> onPickQr(family)
                                            ImportMethod.FILE -> onPickFile(family)
                                            ImportMethod.SUBSCRIPTION -> onPickSubscription(family)
                                            ImportMethod.MANUAL -> onPickManual(selectedSubProtocol ?: family.protocols.first())
                                        }
                                    },
                                shape = RoundedCornerShape(14.dp),
                                colors = CardDefaults.cardColors(
                                    containerColor = if (method == ImportMethod.CLIPBOARD)
                                        MaterialTheme.colorScheme.primaryContainer
                                    else MaterialTheme.colorScheme.surfaceVariant
                                )
                            ) {
                                Row(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .padding(horizontal = 12.dp, vertical = 12.dp),
                                    verticalAlignment = Alignment.CenterVertically
                                ) {
                                    Icon(icon, null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(22.dp))
                                    Spacer(Modifier.width(10.dp))
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(
                                            text = "${idx + 1}) ${if (s.isFa) method.labelFa else method.labelEn}",
                                            style = MaterialTheme.typography.bodyMedium,
                                            fontWeight = FontWeight.SemiBold
                                        )
                                        if (method == ImportMethod.FILE && fileHint.isNotBlank()) {
                                            Text(
                                                text = fileHint,
                                                style = MaterialTheme.typography.labelSmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            OutlinedButton(onClick = onDismiss) { Text(s.cancel) }
        }
    )
}
