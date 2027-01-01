package org.omnitunnel.vpn.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

/**
 * Apple iOS 26 / Liquid Glass inspired semantic tokens on pure OLED Black (#000000).
 */
val GlassGrayDisconnected = Color(0xFF8E8E93)
val GlassBlueConnecting = Color(0xFF0A84FF)
val GlassGreenConnected = Color(0xFF30D158)
val AmberWarn = Color(0xFFFF9F0A)
val CrimsonError = Color(0xFFFF453A)
val CyanAccent = Color(0xFF64D2FF)
val TealConnected = GlassGreenConnected

data class GlassConfig(
    val isDark: Boolean = true,
    val matteLowPowerMode: Boolean = false,
    val reduceMotion: Boolean = false
)

val LocalGlassConfig = staticCompositionLocalOf { GlassConfig() }

private val OledDarkColors = darkColorScheme(
    primary = GlassBlueConnecting,
    onPrimary = Color.White,
    primaryContainer = Color(0xFF0A2540),
    onPrimaryContainer = Color(0xFFCDE5FF),
    secondary = CyanAccent,
    onSecondary = Color(0xFF001F2B),
    secondaryContainer = Color(0xFF142A36),
    onSecondaryContainer = Color(0xFFD6F4FF),
    tertiary = GlassGreenConnected,
    error = CrimsonError,
    background = Color(0xFF000000), // True OLED pure black
    onBackground = Color(0xFFF5F5F7),
    surface = Color(0xFF101218), // Elevated content layer beneath Liquid Glass chrome
    onSurface = Color(0xFFF5F5F7),
    surfaceVariant = Color(0xFF1E222B),
    onSurfaceVariant = Color(0xFFB4BAC6),
    outline = Color(0xFF2C2C33)
)

private val CrispLightColors = lightColorScheme(
    primary = Color(0xFF005CBF),
    onPrimary = Color.White,
    primaryContainer = Color(0xFFDCEBFF),
    onPrimaryContainer = Color(0xFF002F6C),
    secondary = Color(0xFF32ADE6),
    onSecondary = Color.White,
    secondaryContainer = Color(0xFFE0F4FC),
    onSecondaryContainer = Color(0xFF003B54),
    tertiary = Color(0xFF248A3D),
    error = Color(0xFFFF3B30),
    background = Color(0xFFF3F5FA),
    onBackground = Color(0xFF0B0B0F),
    surface = Color(0xFFFFFFFF),
    onSurface = Color(0xFF0B0B0F),
    surfaceVariant = Color(0xFFE9E9EE),
    onSurfaceVariant = Color(0xFF5A5A62),
    outline = Color(0xFFD1D1D6)
)

private val OmniTypography = Typography(
    headlineSmall = TextStyle(fontSize = 23.sp, fontWeight = FontWeight.Bold, letterSpacing = (-0.4).sp),
    titleLarge = TextStyle(fontSize = 20.sp, fontWeight = FontWeight.Bold, letterSpacing = (-0.3).sp),
    titleMedium = TextStyle(fontSize = 16.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.15).sp),
    titleSmall = TextStyle(fontSize = 14.sp, fontWeight = FontWeight.SemiBold),
    bodyMedium = TextStyle(fontSize = 14.sp, fontWeight = FontWeight.Normal),
    bodySmall = TextStyle(fontSize = 12.sp, fontWeight = FontWeight.Normal),
    labelLarge = TextStyle(fontSize = 13.sp, fontWeight = FontWeight.SemiBold),
    labelMedium = TextStyle(fontSize = 11.sp, fontWeight = FontWeight.Medium),
    labelSmall = TextStyle(fontSize = 10.sp, fontWeight = FontWeight.Medium)
)

@Composable
fun OmniTunnelTheme(
    themeMode: String = "dark",
    matteLowPowerMode: Boolean = false,
    reduceMotion: Boolean = false,
    content: @Composable () -> Unit
) {
    val useDark = when (themeMode) {
        "dark" -> true
        "light" -> false
        else -> isSystemInDarkTheme()
    }
    CompositionLocalProvider(
        LocalGlassConfig provides GlassConfig(
            isDark = useDark,
            matteLowPowerMode = matteLowPowerMode,
            reduceMotion = reduceMotion
        )
    ) {
        MaterialTheme(
            colorScheme = if (useDark) OledDarkColors else CrispLightColors,
            typography = OmniTypography
        ) {
            // Canvas/Box-based controls are not Material Surface children. Supply the
            // semantic foreground explicitly so default icons and text cannot turn black
            // on OLED or glass; nested Material components keep their own colors.
            CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onSurface) {
                content()
            }
        }
    }
}
