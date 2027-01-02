package org.omnitunnel.core.model

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DnsPolicyTest {

    @Test
    fun `numeric IPv4 and IPv6 endpoints are detected accurately`() {
        assertTrue(DnsPolicy.isNumericIp("1.2.3.4"))
        assertTrue(DnsPolicy.isNumericIp("192.168.100.1"))
        assertTrue(DnsPolicy.isNumericIp("2001:db8::1"))
        assertTrue(DnsPolicy.isNumericIp("[2001:db8::1]"))
        assertTrue(DnsPolicy.isNumericIp("::1"))
        assertFalse(DnsPolicy.isNumericIp("vpn.example.com"))
        assertFalse(DnsPolicy.isNumericIp("999.1.2.3"))
        assertFalse(DnsPolicy.isNumericIp("1.2.3.4.5"))
        assertFalse(DnsPolicy.isNumericIp(""))
        assertFalse(DnsPolicy.isNumericIp("2001::db8::1"))
    }

    @Test
    fun `system default tokens are recognized and preserve native bootstrap`() {
        assertTrue(DnsPolicy.isSystemDefault(""))
        assertTrue(DnsPolicy.isSystemDefault("system"))
        assertTrue(DnsPolicy.isSystemDefault("SYSTEM"))
        assertTrue(DnsPolicy.isSystemDefault("auto"))
        assertFalse(DnsPolicy.isSystemDefault("1.1.1.1"))
        assertFalse(DnsPolicy.isSystemDefault("178.22.122.100,185.51.200.2"))

        val profile = VpnProfile(
            name = "Test",
            protocol = ProtocolType.VLESS,
            server = "vpn.example.com",
            port = 443,
            common = CommonSettings(dnsServers = "system"),
            config = VlessConfig(uuid = "11111111-2222-3333-4444-555555555555")
        )
        assertNull(DnsPolicy.resolveBootstrapIpv4(profile))
        assertEquals(listOf("1.1.1.1", "9.9.9.9"), DnsPolicy.resolveTunnelIpv4Dns("system"))

        val numericProfile = profile.copy(
            server = "198.51.100.10",
            common = profile.common.copy(bootstrapDns = "178.22.122.100")
        )
        assertNull(DnsPolicy.resolveBootstrapIpv4(numericProfile))
    }

    @Test
    fun `SingBoxConfigBuilder uses local OS resolver for bootstrap and preserves hostname SNI`() {
        val profile = VpnProfile(
            name = "SNI-Test",
            protocol = ProtocolType.VLESS,
            server = "edge.example.org",
            port = 443,
            common = CommonSettings(dnsServers = "system", ipv6Mode = Ipv6Mode.BLOCK_LEAK),
            config = VlessConfig(
                uuid = "11111111-2222-3333-4444-555555555555",
                security = SecurityType.TLS,
                sni = "",
                transport = TransportType.WS,
                path = "/ws"
            )
        )
        val json = SingBoxConfigBuilder.buildClientConfig(profile, socksPort = 18080)
        assertTrue("Expected native local bootstrap DNS", json.contains("\"tag\":\"local-dns\",\"type\":\"local\""))
        assertTrue("Expected remote-dns detour through proxy", json.contains("\"tag\":\"remote-dns\"") && json.contains("\"detour\":\"proxy\""))
        assertTrue("Expected original server hostname preserved", json.contains("\"server\":\"edge.example.org\""))
        assertTrue("Expected TLS SNI preserved from original hostname", json.contains("\"server_name\":\"edge.example.org\""))
        assertFalse("Must NOT contain v2.2.9 sequential 900ms evaluate rules", json.contains("\"action\":\"evaluate\""))
        assertFalse("Must NOT force Iranian resolver automatically", json.contains("178.22.122.100"))
    }

    @Test
    fun `SingBoxConfigBuilder supports explicit optional bootstrapDns and IPv6 tunnel DNS`() {
        val profile = VpnProfile(
            name = "OptBootstrap",
            protocol = ProtocolType.TROJAN,
            server = "vpn.example.org",
            port = 443,
            common = CommonSettings(
                dnsServers = "9.9.9.9,149.112.112.112",
                dnsIpv6Servers = "2620:fe::fe",
                ipv6Mode = Ipv6Mode.ENABLED,
                bootstrapDns = "178.22.122.100"
            ),
            config = TrojanConfig(password = "secret-pass", security = SecurityType.TLS, sni = "cdn.example.org")
        )
        val json = SingBoxConfigBuilder.buildClientConfig(profile, socksPort = 18080)
        assertTrue(json.contains("\"tag\":\"local-dns\",\"type\":\"udp\",\"server\":\"178.22.122.100\""))
        assertTrue(json.contains("\"tag\":\"remote-dns\",\"type\":\"tcp\",\"server\":\"9.9.9.9\""))
        assertTrue(json.contains("\"tag\":\"remote-dns-v6\",\"type\":\"tcp\",\"server\":\"2620:fe::fe\""))
        assertTrue(json.contains("\"server\":\"vpn.example.org\""))
        assertTrue(json.contains("\"server_name\":\"cdn.example.org\""))
    }

    @Test
    fun `XrayConfigBuilder includes tunneled DNS and preserves allowInsecure default false`() {
        val strictProfile = VpnProfile(
            name = "XrayStrict",
            protocol = ProtocolType.VLESS,
            server = "edge.example.org",
            port = 443,
            common = CommonSettings(dnsServers = "1.1.1.1,9.9.9.9"),
            config = VlessConfig(
                uuid = "11111111-2222-3333-4444-555555555555",
                transport = TransportType.XHTTP,
                security = SecurityType.TLS,
                sni = "edge.example.org",
                allowInsecure = false
            )
        )
        val strictJson = XrayConfigBuilder.buildClientConfig(strictProfile, socksPort = 18081)
        assertTrue(strictJson.contains("\"dns\":"))
        assertTrue(strictJson.contains("\"queryStrategy\":\"UseIPv4\""))
        assertFalse(strictJson.contains("\"allowInsecure\":true"))

        val insecureOptIn = strictProfile.copy(
            config = (strictProfile.config as VlessConfig).copy(allowInsecure = true)
        )
        val insecureJson = XrayConfigBuilder.buildClientConfig(insecureOptIn, socksPort = 18081)
        assertTrue(insecureJson.contains("\"allowInsecure\":true"))
    }

    @Test
    fun `ConfigValidator accepts system DNS token and rejects malformed DNS`() {
        val profile = VpnProfile(
            name = "SysDns",
            protocol = ProtocolType.VLESS,
            server = "vpn.example.org",
            port = 443,
            common = CommonSettings(dnsServers = "system"),
            config = VlessConfig(uuid = "11111111-2222-3333-4444-555555555555")
        )
        assertTrue(ConfigValidator.validate(profile).isValid)

        val bad = profile.copy(common = profile.common.copy(dnsServers = "bad dns!!"))
        assertFalse(ConfigValidator.validate(bad).isValid)
    }

    @Test
    fun `optional presets include system default, Iranian domestic options, and global tunnel DNS`() {
        assertEquals(DnsPolicy.SYSTEM_TOKEN, DnsPolicy.PRESETS.first().servers)
        assertTrue(DnsPolicy.PRESETS.any { it.category == DnsPolicy.DnsPresetCategory.IRAN_OPTIONAL && it.servers.contains("178.22.122.100") })
        assertTrue(DnsPolicy.PRESETS.any { it.category == DnsPolicy.DnsPresetCategory.GLOBAL_TUNNEL && it.servers.contains("1.1.1.1") })
    }
}
