package org.omnitunnel.vpn.ui.theme

import android.database.ContentObserver
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext

/** Shared finite animation timing; never used to infer or delay actual VPN state. */
internal object MotionPolicy {
    fun enabled(reduceMotion: Boolean, matte: Boolean, systemAnimations: Boolean): Boolean =
        !reduceMotion && !matte && systemAnimations

    fun duration(enabled: Boolean, normalMs: Int): Int = if (enabled) normalMs else 0
}

@Composable
internal fun rememberSystemAnimationsEnabled(): Boolean {
    val resolver = LocalContext.current.applicationContext.contentResolver
    fun readSystemAnimationPreference() = runCatching {
        Settings.Global.getFloat(resolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) > 0f
    }.getOrDefault(true)
    var enabled by remember(resolver) { mutableStateOf(readSystemAnimationPreference()) }
    DisposableEffect(resolver) {
        val observer = object : ContentObserver(Handler(Looper.getMainLooper())) {
            override fun onChange(selfChange: Boolean) { enabled = readSystemAnimationPreference() }
        }
        val registered = runCatching {
            resolver.registerContentObserver(Settings.Global.getUriFor(Settings.Global.ANIMATOR_DURATION_SCALE), false, observer)
        }.isSuccess
        enabled = readSystemAnimationPreference()
        onDispose { if (registered) runCatching { resolver.unregisterContentObserver(observer) } }
    }
    return enabled
}
