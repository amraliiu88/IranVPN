package org.omnitunnel.core.model

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ProtocolFamilyAndQuotaTest {

    @Test
    fun protocolFamilyOrderMatchesSpecExactly() {
        val names = ProtocolFamily.entries.map { it.name }
        assertEquals(
            listOf(
                "V2RAY_XRAY",
                "WIREGUARD",
                "OPENVPN",
                "SSTP",
                "L2TP",
                "IKEV2",
                "CISCO",
                "PPTP",
                "TROJAN",
                "SHADOWSOCKS",
                "HYSTERIA",
                "TUIC",
                "SSH",
                "SOCKS_HTTP",
                "MTPROTO",
                "NPV_TUNNEL"
            ),
            names
        )
        // Clipboard MUST always be the first import method for every single family
        ProtocolFamily.entries.forEach { family ->
            assertEquals(
                "Clipboard must be first for ${family.name}",
                ImportMethod.CLIPBOARD,
                family.importMethods.first()
            )
            if (family == ProtocolFamily.NPV_TUNNEL) {
                assertEquals(
                    listOf(ImportMethod.CLIPBOARD, ImportMethod.FILE),
                    family.importMethods
                )
            } else {
                assertTrue(
                    "Manual must be available for ${family.name}",
                    ImportMethod.MANUAL in family.importMethods
                )
            }
        }
        // Subscription must NOT be offered on WireGuard / MTProto / OpenVPN / SSH / SOCKS_HTTP
        assertFalse(ImportMethod.SUBSCRIPTION in ProtocolFamily.WIREGUARD.importMethods)
        assertFalse(ImportMethod.SUBSCRIPTION in ProtocolFamily.MTPROTO.importMethods)
        assertFalse(ImportMethod.SUBSCRIPTION in ProtocolFamily.OPENVPN.importMethods)
        assertFalse(ImportMethod.SUBSCRIPTION in ProtocolFamily.SSH.importMethods)
        assertFalse(ImportMethod.SUBSCRIPTION in ProtocolFamily.SOCKS_HTTP.importMethods)
        assertTrue(ImportMethod.SUBSCRIPTION in ProtocolFamily.V2RAY_XRAY.importMethods)
    }

    @Test
    fun dataQuotaUnitCalculationsAndThresholds() {
        val gbQuota = DataQuotaSettings(
            enabled = true,
            limitValue = 10.0,
            unit = DataQuotaUnit.GB,
            warningPercent = 80,
            usedRxBytes = 7_500_000_000L,
            usedTxBytes = 1_000_000_000L
        )
        assertEquals(10_000_000_000L, gbQuota.limitBytes)
        assertEquals(8_500_000_000L, gbQuota.usedTotalBytes)
        assertEquals(1_500_000_000L, gbQuota.remainingBytes)
        assertTrue(gbQuota.isNearLimit)
        assertFalse(gbQuota.isExhausted)

        val gibQuota = DataQuotaSettings(
            enabled = true,
            limitValue = 2.0,
            unit = DataQuotaUnit.GiB,
            usedRxBytes = 2L * 1024L * 1024L * 1024L,
            serverQuotaTotalBytes = 50L * 1024L * 1024L * 1024L,
            serverQuotaUsedBytes = 5L * 1024L * 1024L * 1024L
        )
        assertEquals(2_147_483_648L, gibQuota.limitBytes)
        assertTrue(gibQuota.isExhausted)
        assertEquals(0L, gibQuota.remainingBytes)
        // Server quota stays strictly separate from local device counter
        assertEquals(50L * 1024L * 1024L * 1024L, gibQuota.serverQuotaTotalBytes)
        assertEquals(5L * 1024L * 1024L * 1024L, gibQuota.serverQuotaUsedBytes)
    }

    @Test
    fun disabledQuotaNeverExhausts() {
        val q = DataQuotaSettings(
            enabled = false,
            limitValue = 1.0,
            unit = DataQuotaUnit.GB,
            usedRxBytes = 5_000_000_000L,
            limitReached = true
        )
        assertFalse(q.isExhausted)
        assertFalse(q.isNearLimit)
    }

    @Test
    fun protocolTypeMapsToExpectedFamily() {
        assertEquals(ProtocolFamily.V2RAY_XRAY, ProtocolFamily.forProtocol(ProtocolType.VLESS))
        assertEquals(ProtocolFamily.V2RAY_XRAY, ProtocolFamily.forProtocol(ProtocolType.VMESS))
        assertEquals(ProtocolFamily.WIREGUARD, ProtocolFamily.forProtocol(ProtocolType.WIREGUARD))
        assertEquals(ProtocolFamily.SHADOWSOCKS, ProtocolFamily.forProtocol(ProtocolType.SHADOWSOCKS))
        assertEquals(ProtocolFamily.SHADOWSOCKS, ProtocolFamily.forProtocol(ProtocolType.SHADOWSOCKSR))
        assertEquals(ProtocolFamily.SOCKS_HTTP, ProtocolFamily.forProtocol(ProtocolType.SOCKS5))
        assertEquals(ProtocolFamily.SOCKS_HTTP, ProtocolFamily.forProtocol(ProtocolType.HTTP_PROXY))
        assertEquals(ProtocolFamily.MTPROTO, ProtocolFamily.forProtocol(ProtocolType.MTPROTO))
    }
}
