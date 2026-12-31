package org.omnitunnel.vpn.ui.screens

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import org.omnitunnel.vpn.R
import org.omnitunnel.vpn.ui.theme.LocalGlassConfig

/**
 * Cold-launch memorial splash screen shown once per app process launch
 * (never re-displayed when returning from background until fully closed).
 */
@Composable
fun MemorialSplashScreen(onFinished: () -> Unit) {
    val reduceMotion = LocalGlassConfig.current.reduceMotion
    val alpha = remember { Animatable(if (reduceMotion) 1f else 0f) }
    val scale = remember { Animatable(if (reduceMotion) 1f else 0.96f) }

    LaunchedEffect(reduceMotion) {
        if (reduceMotion) {
            alpha.snapTo(1f); scale.snapTo(1f)
        } else {
            alpha.animateTo(1f, animationSpec = tween(220, easing = FastOutSlowInEasing))
            scale.animateTo(1f, animationSpec = tween(220, easing = FastOutSlowInEasing))
        }
        delay(1900L)
        if (!reduceMotion) alpha.animateTo(0f, animationSpec = tween(180))
        onFinished()
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(
                Brush.verticalGradient(
                    colors = listOf(
                        Color(0xFF000000),
                        Color(0xFF0A0C10),
                        Color(0xFF000000)
                    )
                )
            )
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null
            ) { onFinished() }
            .statusBarsPadding()
            .navigationBarsPadding()
            .alpha(alpha.value)
    ) {
        // Center large Iran VPN icon + bilingual memorial tribute
        Column(
            modifier = Modifier
                .align(Alignment.Center)
                .fillMaxWidth()
                .padding(horizontal = 32.dp)
                .scale(scale.value),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.Center
        ) {
            Image(
                painter = painterResource(id = R.drawable.iran_vpn_mark),
                contentDescription = "Iran VPN",
                contentScale = ContentScale.Fit,
                modifier = Modifier.size(132.dp)
            )

            Spacer(Modifier.height(20.dp))

            Text(
                text = "Iran VPN",
                color = Color.White,
                fontSize = 26.sp,
                fontWeight = FontWeight.Bold,
                letterSpacing = 0.5.sp
            )

            Spacer(Modifier.height(26.dp))

            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Rtl) {
                Text(
                    text = "به یاد جاویدنامان وطن",
                    color = Color(0xFFF3F5F8),
                    fontSize = 18.sp,
                    fontWeight = FontWeight.SemiBold,
                    textAlign = TextAlign.Center
                )
                Spacer(Modifier.height(6.dp))
                Text(
                    text = "۱۸ و ۱۹ دی — به یاد کسانی که در ایران کشته شدند",
                    color = Color(0xFFA8B0C0),
                    fontSize = 13.sp,
                    textAlign = TextAlign.Center,
                    lineHeight = 20.sp
                )
            }

            Spacer(Modifier.height(16.dp))

            CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                Text(
                    text = "In Memory of Iran's Fallen",
                    color = Color(0xFFE6EAF2),
                    fontSize = 15.sp,
                    fontWeight = FontWeight.SemiBold,
                    textAlign = TextAlign.Center
                )
                Spacer(Modifier.height(4.dp))
                Text(
                    text = "18 & 19 Dey — Remembering those killed in Iran",
                    color = Color(0xFF9AA3B5),
                    fontSize = 12.sp,
                    textAlign = TextAlign.Center,
                    lineHeight = 18.sp
                )
            }
        }

        // Bottom credit line in English
        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            Text(
                text = "Created by Amirali Jebelli",
                color = Color(0xFF8C94A6),
                fontSize = 12.sp,
                fontWeight = FontWeight.Medium,
                modifier = Modifier
                    .align(Alignment.BottomCenter)
                    .padding(bottom = 26.dp)
            )
        }
    }
}
