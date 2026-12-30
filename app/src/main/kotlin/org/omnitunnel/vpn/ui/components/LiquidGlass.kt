package org.omnitunnel.vpn.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import org.omnitunnel.vpn.ui.theme.LocalGlassConfig

/**
 * Lightweight, GPU-friendly Liquid Glass material inspired by Apple HIG & WWDC25 (219 / 323).
 *
 * Follows strict hierarchy guidance:
 * - Reserve Liquid Glass for floating controls & navigation layers.
 * - Uses specular hairline rim highlights + soft inner gradient lensing (zero heavy full-screen blur).
 * - Automatically transitions to opaque matte surfaces when [matteLowPowerMode] is enabled.
 */
@Composable
fun LiquidGlassSurface(
    modifier: Modifier = Modifier,
    shape: Shape = RoundedCornerShape(24.dp),
    tint: Color? = null,
    elevated: Boolean = true,
    content: @Composable BoxScope.() -> Unit
) {
    val cfg = LocalGlassConfig.current
    // Opaque frosted matte base guarantees zero text bleed-through behind floating glass elements
    val matteBaseColor = when {
        cfg.matteLowPowerMode && cfg.isDark -> Color(0xFF141419)
        cfg.matteLowPowerMode -> Color(0xFFF6F6FA)
        cfg.isDark -> Color(0xFF16161C)
        else -> Color(0xFFF7F7FC)
    }

    val sheenBrush = when {
        cfg.matteLowPowerMode -> Brush.verticalGradient(
            listOf(
                if (cfg.isDark) Color.White.copy(alpha = 0.04f) else Color.White.copy(alpha = 0.65f),
                Color.Transparent
            )
        )
        cfg.isDark -> {
            val topTint = tint?.copy(alpha = 0.24f) ?: Color.White.copy(alpha = 0.14f)
            val midTint = tint?.copy(alpha = 0.08f) ?: Color.White.copy(alpha = 0.03f)
            val botTint = tint?.copy(alpha = 0.10f) ?: Color.White.copy(alpha = 0.05f)
            Brush.linearGradient(
                colors = listOf(topTint, midTint, botTint),
                start = Offset(0f, 0f),
                end = Offset(420f, 420f)
            )
        }
        else -> {
            val topTint = tint?.copy(alpha = 0.16f) ?: Color.White.copy(alpha = 0.90f)
            val midTint = tint?.copy(alpha = 0.05f) ?: Color.White.copy(alpha = 0.35f)
            val botTint = tint?.copy(alpha = 0.09f) ?: Color(0xFFE7E8F2).copy(alpha = 0.55f)
            Brush.linearGradient(
                colors = listOf(topTint, midTint, botTint),
                start = Offset(0f, 0f),
                end = Offset(420f, 420f)
            )
        }
    }

    val rimBrush = when {
        cfg.matteLowPowerMode -> Brush.linearGradient(
            listOf(
                if (cfg.isDark) Color.White.copy(alpha = 0.14f) else Color.Black.copy(alpha = 0.10f),
                if (cfg.isDark) Color.White.copy(alpha = 0.07f) else Color.Black.copy(alpha = 0.05f)
            )
        )
        cfg.isDark -> Brush.linearGradient(
            colors = listOf(
                (tint ?: Color.White).copy(alpha = 0.38f),
                Color.White.copy(alpha = 0.10f),
                Color.White.copy(alpha = 0.20f)
            ),
            start = Offset(0f, 0f),
            end = Offset(300f, 300f)
        )
        else -> Brush.linearGradient(
            colors = listOf(
                Color.White,
                Color.Black.copy(alpha = 0.10f),
                Color.White.copy(alpha = 0.75f)
            )
        )
    }

    val shadowMod = if (elevated && !cfg.matteLowPowerMode) {
        Modifier.shadow(
            elevation = if (cfg.isDark) 20.dp else 14.dp,
            shape = shape,
            ambientColor = (tint ?: Color.Black).copy(alpha = 0.40f),
            spotColor = (tint ?: Color.Black).copy(alpha = 0.52f)
        )
    } else Modifier

    Box(
        modifier = modifier
            .then(shadowMod)
            .clip(shape)
            .background(matteBaseColor)
            .background(sheenBrush)
            .border(width = 0.9.dp, brush = rimBrush, shape = shape),
        content = content
    )
}

/**
 * Pure OLED background (#000000) with subtle radial ambient light spill matching connection state.
 * Ambient glow is disabled cleanly when Low-Power Matte mode is active.
 */
@Composable
fun AmbientOledBackdrop(
    accentColor: Color,
    modifier: Modifier = Modifier
) {
    val cfg = LocalGlassConfig.current
    val animatedAccent by animateColorAsState(
        targetValue = accentColor,
        animationSpec = if (cfg.reduceMotion) tween(0) else tween(500),
        label = "ambientColor"
    )
    if (cfg.isDark && !cfg.matteLowPowerMode) {
        Canvas(modifier = modifier.fillMaxSize()) {
            drawRect(color = Color(0xFF000000))
            // Soft top-center ambient spill behind the floating connect lens
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(
                        animatedAccent.copy(alpha = 0.22f),
                        animatedAccent.copy(alpha = 0.07f),
                        Color.Transparent
                    ),
                    center = Offset(size.width * 0.5f, size.height * 0.28f),
                    radius = size.minDimension * 0.72f
                ),
                radius = size.minDimension * 0.72f,
                center = Offset(size.width * 0.5f, size.height * 0.28f)
            )
            // Subtle secondary bottom rim light for floating tab bar separation
            drawCircle(
                brush = Brush.radialGradient(
                    colors = listOf(
                        animatedAccent.copy(alpha = 0.08f),
                        Color.Transparent
                    ),
                    center = Offset(size.width * 0.5f, size.height * 0.96f),
                    radius = size.width * 0.65f
                ),
                radius = size.width * 0.65f,
                center = Offset(size.width * 0.5f, size.height * 0.96f)
            )
        }
    } else {
        Box(
            modifier = modifier
                .fillMaxSize()
                .background(if (cfg.isDark) Color(0xFF000000) else Color(0xFFF2F2F7))
        )
    }
}

data class FloatingTabItem(
    val label: String,
    val icon: ImageVector
)

/**
 * Floating iOS 26 Liquid Glass capsule navigation bar with elastic morphing pill indicator.
 */
@Composable
fun LiquidGlassTabBar(
    items: List<FloatingTabItem>,
    selectedIndex: Int,
    accentColor: Color,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier
) {
    val cfg = LocalGlassConfig.current
    val pillShape = RoundedCornerShape(32.dp)

    Box(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 18.dp, vertical = 12.dp),
        contentAlignment = Alignment.Center
    ) {
        LiquidGlassSurface(
            modifier = Modifier
                .fillMaxWidth()
                .height(64.dp),
            shape = pillShape,
            elevated = true
        ) {
            BoxWithConstraints(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(5.dp)
            ) {
                val count = items.size.coerceAtLeast(1)
                val slotWidth = maxWidth / count
                val targetOffset: Dp = slotWidth * selectedIndex
                val indicatorOffset by animateDpAsState(
                    targetValue = targetOffset,
                    animationSpec = if (cfg.reduceMotion) tween(0) else spring(
                        dampingRatio = 0.64f,
                        stiffness = Spring.StiffnessMediumLow
                    ),
                    label = "tabPillOffset"
                )
                // Slight gel-like horizontal stretch morph while pill travels between tabs
                val distanceFraction = kotlin.math.abs((targetOffset - indicatorOffset).value / slotWidth.value.coerceAtLeast(1f))
                val morphScaleX = if (cfg.reduceMotion) 1f else (1f + (distanceFraction * 0.16f).coerceAtMost(0.18f))

                Box(
                    modifier = Modifier
                        .offset(x = indicatorOffset)
                        .width(slotWidth)
                        .fillMaxHeight()
                        .graphicsLayer { scaleX = morphScaleX }
                        .clip(RoundedCornerShape(27.dp))
                        .background(
                            if (cfg.isDark) {
                                Brush.verticalGradient(
                                    listOf(
                                        accentColor.copy(alpha = 0.28f),
                                        accentColor.copy(alpha = 0.14f)
                                    )
                                )
                            } else {
                                Brush.verticalGradient(
                                    listOf(
                                        accentColor.copy(alpha = 0.20f),
                                        accentColor.copy(alpha = 0.10f)
                                    )
                                )
                            }
                        )
                        .border(
                            width = 0.75.dp,
                            color = accentColor.copy(alpha = if (cfg.matteLowPowerMode) 0.30f else 0.45f),
                            shape = RoundedCornerShape(27.dp)
                        )
                )

                Row(modifier = Modifier.fillMaxSize()) {
                    items.forEachIndexed { idx, item ->
                        val selected = idx == selectedIndex
                        val tint by animateColorAsState(
                            targetValue = if (selected) accentColor else MaterialTheme.colorScheme.onSurfaceVariant,
                            animationSpec = if (cfg.reduceMotion) tween(0) else tween(220),
                            label = "tabIconTint"
                        )
                        val iconScale by animateFloatAsState(
                            targetValue = if (selected && !cfg.reduceMotion) 1.08f else 1f,
                            animationSpec = if (cfg.reduceMotion) tween(0) else spring(dampingRatio = 0.55f, stiffness = Spring.StiffnessMedium),
                            label = "tabIconScale"
                        )
                        Column(
                            modifier = Modifier
                                .weight(1f)
                                .fillMaxHeight()
                                .clip(RoundedCornerShape(27.dp))
                                .clickable(
                                    interactionSource = remember { MutableInteractionSource() },
                                    indication = null
                                ) { onSelect(idx) },
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.Center
                        ) {
                            Icon(
                                imageVector = item.icon,
                                contentDescription = item.label,
                                tint = tint,
                                modifier = Modifier
                                    .size(22.dp)
                                    .graphicsLayer {
                                        scaleX = iconScale
                                        scaleY = iconScale
                                    }
                            )
                            Spacer(Modifier.height(2.dp))
                            Text(
                                text = item.label,
                                style = MaterialTheme.typography.labelSmall,
                                fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
                                color = tint,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                        }
                    }
                }
            }
        }
    }
}

/**
 * Minimal real-time dual-line sparkline chart (Download green/emerald, Upload blue).
 * Renders smoothly at 60/120fps on Canvas with zero heavy allocations.
 */
@Composable
fun ThroughputSparkline(
    rxHistory: List<Long>,
    txHistory: List<Long>,
    downloadColor: Color,
    uploadColor: Color,
    modifier: Modifier = Modifier
) {
    Canvas(modifier = modifier.fillMaxWidth().height(54.dp)) {
        val w = size.width
        val h = size.height
        val maxSamples = maxOf(rxHistory.size, txHistory.size, 2)
        val peak = maxOf(
            rxHistory.maxOrNull() ?: 0L,
            txHistory.maxOrNull() ?: 0L,
            1024L // minimum 1 KB/s baseline scale
        ).toFloat()

        fun drawSeries(values: List<Long>, strokeColor: Color, fillAlpha: Float) {
            if (values.size < 2) {
                drawLine(
                    color = strokeColor.copy(alpha = 0.25f),
                    start = Offset(0f, h - 3f),
                    end = Offset(w, h - 3f),
                    strokeWidth = 2f
                )
                return
            }
            val path = Path()
            val fillPath = Path()
            val step = w / (maxSamples - 1).coerceAtLeast(1)
            val startOffset = (maxSamples - values.size) * step
            values.forEachIndexed { idx, v ->
                val x = startOffset + idx * step
                val y = h - 4f - ((v.toFloat() / peak).coerceIn(0f, 1f) * (h - 10f))
                if (idx == 0) {
                    path.moveTo(x, y)
                    fillPath.moveTo(x, h)
                    fillPath.lineTo(x, y)
                } else {
                    path.lineTo(x, y)
                    fillPath.lineTo(x, y)
                }
            }
            fillPath.lineTo(startOffset + (values.size - 1) * step, h)
            fillPath.close()
            drawPath(
                path = fillPath,
                brush = Brush.verticalGradient(listOf(strokeColor.copy(alpha = fillAlpha), Color.Transparent))
            )
            drawPath(
                path = path,
                color = strokeColor,
                style = Stroke(width = 3f, cap = StrokeCap.Round, join = StrokeJoin.Round)
            )
        }

        drawSeries(txHistory, uploadColor, 0.14f)
        drawSeries(rxHistory, downloadColor, 0.22f)
    }
}

/**
 * Tactile Liquid Glass bounce on press (flexes to 0.94x with spring damping).
 */
fun Modifier.liquidPressBounce(enabled: Boolean = true, onPressChange: (Boolean) -> Unit = {}): Modifier = composed {
    val cfg = LocalGlassConfig.current
    var pressed by remember { mutableStateOf(false) }
    val scale by animateFloatAsState(
        targetValue = if (pressed && enabled && !cfg.reduceMotion) 0.93f else 1f,
        animationSpec = spring(dampingRatio = 0.52f, stiffness = Spring.StiffnessMedium),
        label = "pressBounce"
    )
    this
        .graphicsLayer {
            scaleX = scale
            scaleY = scale
        }
        .pointerInput(enabled) {
            detectTapGestures(
                onPress = {
                    pressed = true
                    onPressChange(true)
                    tryAwaitRelease()
                    pressed = false
                    onPressChange(false)
                }
            )
        }
}
