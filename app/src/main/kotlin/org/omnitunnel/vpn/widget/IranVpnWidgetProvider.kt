package org.omnitunnel.vpn.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.VpnService
import android.widget.RemoteViews
import kotlinx.coroutines.launch
import org.omnitunnel.core.engine.TunnelPhase
import org.omnitunnel.core.engine.TunnelStateBus
import org.omnitunnel.engine.proxy.OmniTunnelVpnService
import org.omnitunnel.vpn.MainActivity
import org.omnitunnel.vpn.OmniTunnelApp
import org.omnitunnel.vpn.R

/**
 * 1×1 Home Screen toggle widget reflecting real TunnelStateBus phase.
 * Provider is exported strictly for system launcher APPWIDGET_UPDATE discovery;
 * tap toggles are routed to non-exported [IranVpnWidgetToggleReceiver] via immutable PendingIntent.
 */
class IranVpnWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray
    ) {
        appWidgetIds.forEach { id ->
            appWidgetManager.updateAppWidget(id, buildRemoteViews(context))
        }
    }

    companion object {
        const val ACTION_TOGGLE = "org.omnitunnel.vpn.widget.ACTION_TOGGLE"

        fun updateAllWidgets(context: Context) {
            runCatching {
                val mgr = AppWidgetManager.getInstance(context)
                val ids = mgr.getAppWidgetIds(ComponentName(context, IranVpnWidgetProvider::class.java))
                if (ids.isNotEmpty()) {
                    val views = buildRemoteViews(context)
                    ids.forEach { mgr.updateAppWidget(it, views) }
                }
            }
        }

        private fun buildRemoteViews(context: Context): RemoteViews {
            val phase = TunnelStateBus.phase.value
            val (bgRes, label) = when (phase) {
                TunnelPhase.CONNECTED -> R.drawable.widget_bg_connected to "ON"
                TunnelPhase.CONNECTING,
                TunnelPhase.PREPARING,
                TunnelPhase.RECONNECTING,
                TunnelPhase.FAILOVER_SWITCHING -> R.drawable.widget_bg_connecting to "..."
                TunnelPhase.KILL_SWITCH_HOLD,
                TunnelPhase.ERROR -> R.drawable.widget_bg_error to "!"
                else -> R.drawable.widget_bg_idle to "OFF"
            }

            val views = RemoteViews(context.packageName, R.layout.widget_toggle_1x1)
            views.setInt(R.id.widget_root, "setBackgroundResource", bgRes)
            views.setTextViewText(R.id.widget_status_label, label)

            val toggleIntent = Intent(context, IranVpnWidgetToggleReceiver::class.java).apply {
                action = ACTION_TOGGLE
            }
            val pending = PendingIntent.getBroadcast(
                context,
                9101,
                toggleIntent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            views.setOnClickPendingIntent(R.id.widget_root, pending)
            return views
        }
    }
}

/**
 * Internal non-exported receiver handling widget toggle taps with goAsync() safety.
 */
class IranVpnWidgetToggleReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != IranVpnWidgetProvider.ACTION_TOGGLE) return
        val app = context.applicationContext as? OmniTunnelApp ?: return
        val pendingResult = goAsync()
        val phase = TunnelStateBus.phase.value
        val isRunning = phase == TunnelPhase.CONNECTED ||
            phase == TunnelPhase.CONNECTING ||
            phase == TunnelPhase.PREPARING ||
            phase == TunnelPhase.RECONNECTING ||
            phase == TunnelPhase.KILL_SWITCH_HOLD

        app.appScope.launch {
            try {
                if (isRunning) {
                    app.engines.forEach { e -> if (e.isRunning()) e.stop(app) }
                    OmniTunnelVpnService.stopService(app)
                    TunnelStateBus.setPhase(TunnelPhase.DISCONNECTED)
                } else {
                    val snap = app.vault.load()
                    val profiles = app.profilesFlow.value.ifEmpty { snap.profiles }
                    val prefs = snap.preferences
                    val target = profiles.firstOrNull { it.id == prefs.selectedProfileId }
                        ?: profiles.firstOrNull { it.protocol.isConnectable }
                    if (target == null || !target.protocol.isConnectable) {
                        openApp(context)
                        return@launch
                    }
                    if (VpnService.prepare(context) != null) {
                        openApp(context)
                        return@launch
                    }
                    val engine = app.engineFor(target.protocol)
                    if (engine != null) {
                        TunnelStateBus.setPhase(TunnelPhase.CONNECTING)
                        IranVpnWidgetProvider.updateAllWidgets(context)
                        engine.start(app, target)
                    } else {
                        openApp(context)
                    }
                }
            } finally {
                IranVpnWidgetProvider.updateAllWidgets(context)
                pendingResult.finish()
            }
        }
    }

    private fun openApp(context: Context) {
        val launch = Intent(context, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP
        }
        context.startActivity(launch)
    }
}
