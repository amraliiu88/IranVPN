package org.omnitunnel.vpn.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.Business
import androidx.compose.material.icons.rounded.Cable
import androidx.compose.material.icons.rounded.Extension
import androidx.compose.material.icons.rounded.Http
import androidx.compose.material.icons.rounded.Hub
import androidx.compose.material.icons.rounded.Key
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Public
import androidx.compose.material.icons.rounded.Security
import androidx.compose.material.icons.rounded.Shield
import androidx.compose.material.icons.rounded.Speed
import androidx.compose.material.icons.rounded.Terminal
import androidx.compose.material.icons.rounded.VpnKey
import androidx.compose.material.icons.rounded.VpnLock
import androidx.compose.material.icons.rounded.Warning
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import org.omnitunnel.core.model.ProtocolFamily
import org.omnitunnel.core.model.ProtocolType

data class ProtocolVisual(
    val icon: ImageVector,
    val primary: Color,
    val secondary: Color
)

/**
 * Distinctive, consistent badge icons and colors for each protocol family.
 * Designed cleanly so compact config cards stay immediately scannable at small sizes.
 */
fun visualForFamily(family: ProtocolFamily): ProtocolVisual = when (family) {
    ProtocolFamily.V2RAY_XRAY -> ProtocolVisual(Icons.Rounded.Hub, Color(0xFF0A84FF), Color(0xFF5E5CE6))
    ProtocolFamily.WIREGUARD -> ProtocolVisual(Icons.Rounded.VpnLock, Color(0xFFBF2D2D), Color(0xFFFF453A))
    ProtocolFamily.OPENVPN -> ProtocolVisual(Icons.Rounded.Shield, Color(0xFFEA7600), Color(0xFFFF9F0A))
    ProtocolFamily.SSTP -> ProtocolVisual(Icons.Rounded.Lock, Color(0xFF0078D4), Color(0xFF64D2FF))
    ProtocolFamily.L2TP -> ProtocolVisual(Icons.Rounded.Cable, Color(0xFF8E8E93), Color(0xFF636366))
    ProtocolFamily.IKEV2 -> ProtocolVisual(Icons.Rounded.Security, Color(0xFF30D158), Color(0xFF34C759))
    ProtocolFamily.CISCO -> ProtocolVisual(Icons.Rounded.Business, Color(0xFF049FD9), Color(0xFF007AFF))
    ProtocolFamily.PPTP -> ProtocolVisual(Icons.Rounded.Warning, Color(0xFFFF453A), Color(0xFFFF9F0A))
    ProtocolFamily.TROJAN -> ProtocolVisual(Icons.Rounded.Key, Color(0xFFBF5AF2), Color(0xFF5E5CE6))
    ProtocolFamily.SHADOWSOCKS -> ProtocolVisual(Icons.Rounded.VpnKey, Color(0xFF2897FF), Color(0xFF32ADE6))
    ProtocolFamily.HYSTERIA -> ProtocolVisual(Icons.Rounded.Bolt, Color(0xFFFF6B35), Color(0xFFFF9F0A))
    ProtocolFamily.TUIC -> ProtocolVisual(Icons.Rounded.Speed, Color(0xFF00C7BE), Color(0xFF30D158))
    ProtocolFamily.SSH -> ProtocolVisual(Icons.Rounded.Terminal, Color(0xFF30D158), Color(0xFF1F6F43))
    ProtocolFamily.SOCKS_HTTP -> ProtocolVisual(Icons.Rounded.Http, Color(0xFF64D2FF), Color(0xFF0A84FF))
    ProtocolFamily.MTPROTO -> ProtocolVisual(Icons.AutoMirrored.Rounded.Send, Color(0xFF2AABEE), Color(0xFF0088CC))
    ProtocolFamily.NPV_TUNNEL -> ProtocolVisual(Icons.Rounded.Extension, Color(0xFFFFD60A), Color(0xFFFF9F0A))
}

@Composable
fun ProtocolFamilyIcon(
    family: ProtocolFamily,
    modifier: Modifier = Modifier,
    size: Dp = 38.dp
) {
    val vis = visualForFamily(family)
    val shape = RoundedCornerShape(size * 0.28f)
    Box(
        modifier = modifier
            .size(size)
            .clip(shape)
            .background(
                Brush.linearGradient(
                    colors = listOf(vis.primary.copy(alpha = 0.26f), vis.secondary.copy(alpha = 0.14f))
                )
            )
            .border(0.8.dp, vis.primary.copy(alpha = 0.50f), shape),
        contentAlignment = Alignment.Center
    ) {
        Icon(
            imageVector = vis.icon,
            contentDescription = family.displayNameEn,
            tint = vis.primary,
            modifier = Modifier.size(size * 0.56f)
        )
    }
}

@Composable
fun ProtocolIcon(
    protocol: ProtocolType,
    modifier: Modifier = Modifier,
    size: Dp = 38.dp
) = ProtocolFamilyIcon(ProtocolFamily.forProtocol(protocol), modifier, size)
