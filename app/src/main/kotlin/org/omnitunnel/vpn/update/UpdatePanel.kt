package org.omnitunnel.vpn.update

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import org.omnitunnel.vpn.BuildConfig
import org.omnitunnel.vpn.ui.i18n.LocalAppStrings

@Composable internal fun UpdatePanel(repo: UpdateRepository, canInstall: Boolean, onCheck: () -> Unit, onDownload: () -> Unit, onInstall: () -> Unit) {
    val fa = LocalAppStrings.current.isFa
    val options by repo.settings.collectAsState()
    val state by repo.status.collectAsState()
    val busy = state.stage == UpdateStage.CHECKING || state.stage == UpdateStage.DOWNLOADING
    Card(shape = RoundedCornerShape(16.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(if (fa) "به‌روزرسانی امن" else "Verified updates", style = MaterialTheme.typography.titleSmall)
            Text("v" + BuildConfig.VERSION_NAME, style = MaterialTheme.typography.labelSmall)
            UpdateSwitch(if (fa) "بررسی خودکار نسخه جدید" else "Automatically check for updates", options.enabled) { repo.setSettings(options.copy(enabled = it)) }
            UpdateSwitch(if (fa) "دانلود خودکار در شبکه بدون محدودیت حجمی" else "Automatically download on unmetered networks", options.autoDownload) { repo.setSettings(options.copy(autoDownload = it)) }
            UpdateSwitch(if (fa) "دریافت نسخه آزمایشی" else "Include pre-release versions", options.prerelease) { repo.setSettings(options.copy(prerelease = it)) }
            Text(when (state.stage) {
                UpdateStage.IDLE -> if (fa) "آماده بررسی نسخه" else "Ready to check"
                UpdateStage.CHECKING -> if (fa) "در حال بررسی امضای انتشار…" else "Checking signed releases…"
                UpdateStage.AVAILABLE -> if (fa) "نسخه جدید: " + state.version else "Verified release: " + state.version
                UpdateStage.DOWNLOADING -> if (fa) "در حال دانلود: " + state.percent + "%" else "Downloading: " + state.percent + "%"
                UpdateStage.READY -> if (fa) "نسخه تأیید و آماده نصب است: " + state.version else "Verified APK ready: " + state.version
                UpdateStage.CURRENT -> if (fa) "نسخه جدیدِ امضاشده‌ای یافت نشد." else "No newer signed release found."
                UpdateStage.ERROR -> if (fa) "بررسی شبکه یا اصالت فایل موفق نبود. هیچ فایلی نصب نشد." else "Network or verification failed. Nothing was installed."
            }, style = MaterialTheme.typography.bodySmall)
            if (state.stage == UpdateStage.DOWNLOADING) LinearProgressIndicator(progress = { state.percent / 100f }, modifier = Modifier.fillMaxWidth())
            OutlinedButton(onClick = onCheck, enabled = !busy, modifier = Modifier.fillMaxWidth()) { Text(if (fa) "بررسی نسخه جدید" else "Check for updates") }
            if (state.stage == UpdateStage.AVAILABLE || (state.stage == UpdateStage.ERROR && state.version.isNotEmpty())) Button(onClick = onDownload, modifier = Modifier.fillMaxWidth()) { Text(if (fa) "دانلود نسخه تأییدشده" else "Download verified update") }
            if (state.stage == UpdateStage.READY) Button(onClick = onInstall, enabled = canInstall, modifier = Modifier.fillMaxWidth()) { Text(if (fa) "نصب با تأیید سیستم" else "Review and install") }
            if (!canInstall) Text(if (fa) "برای جلوگیری از قطع ناخواستهٔ VPN، ابتدا خودتان اتصال را قطع کنید." else "Disconnect manually before installing; an active VPN will not be interrupted.", style = MaterialTheme.typography.labelSmall)
            Text(if (fa) "نصب فقط با تأیید شما در نصب‌کنندهٔ اندروید انجام می‌شود." else "Android always asks you to confirm installation. No silent install.", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}
@Composable private fun UpdateSwitch(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Text(label, Modifier.weight(1f), style = MaterialTheme.typography.bodySmall)
        Switch(checked = checked, onCheckedChange = onChange)
    }
}
