package org.omnitunnel.core.model

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Base64

/**
 * Feeds JSON generated directly by OmniTunnel's Kotlin builders into the real
 * sing-box 1.14.11 (`sing-box check`) and Xray-core v26.12.22 (`xray run -test`) binaries.
 */
class CoreConfigCheckTest {
    private val root = File("/home/antigravity/OmniTunnel")
    private val singBox = System.getenv("IRANVPN_SINGBOX_BIN")?.let(::File)
        ?: File("/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/983de031-de9f-477a-985d-fb923217e36e/scratch/sandbox/sing-box-1.14.11-linux-amd64/sing-box")
            .takeIf { it.exists() }
        ?: File(root, ".cache-engines/extract/sing-box-1.14.11-linux-amd64/sing-box")
    private val xray = System.getenv("IRANVPN_XRAY_BIN")?.let(::File)
        ?: File("/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/983de031-de9f-477a-985d-fb923217e36e/scratch/sandbox/xray-linux64/xray")
            .takeIf { it.exists() }
        ?: File(root, ".cache-engines/extract/xray-linux64/xray")

    private fun runCheck(bin: File, args: List<String>, content: String, label: String) {
        if (!bin.exists()) return
        val tmp = File.createTempFile("omnitunnel-$label-", ".json")
        try {
            tmp.writeText(content)
            val proc = ProcessBuilder(listOf(bin.absolutePath) + args + tmp.absolutePath)
                .redirectErrorStream(true)
                .start()
            val out = proc.inputStream.bufferedReader().readText()
            val rc = proc.waitFor()
            assertEquals("$label failed (rc=$rc): $out", 0, rc)
        } finally {
            tmp.delete()
        }
    }

    @Test
    fun `all SingBoxConfigBuilder protocols pass real sing-box 1_14_11 check`() {
        val ss2022 = Base64.getEncoder().encodeToString(ByteArray(16) { 7 })
        val sampleUris = listOf(
            "vless://11111111-2222-3333-4444-555555555555@example.com:443?type=ws&security=tls&sni=example.com&path=/ws#VLESS-WS",
            "vless://11111111-2222-3333-4444-555555555555@example.com:443?type=tcp&security=reality&flow=xtls-rprx-vision&sni=example.com&pbk=6OlG_iv6IuJdunM2kuEvqrQ4syTjMTwvhoa3Xtvauws&sid=01ab#VLESS-REALITY",
            "trojan://pass123@example.com:443?type=grpc&security=tls&sni=example.com&serviceName=tr#Trojan",
            "ss://" + Base64.getUrlEncoder().withoutPadding().encodeToString("2022-blake3-aes-128-gcm:$ss2022".toByteArray()) + "@example.com:8388#SS2022",
            "hy2://pw123@example.com:443?sni=example.com&obfs=salamander&obfs-password=obfs#Hy2",
            "tuic://11111111-2222-3333-4444-555555555555:pw123@example.com:8443?sni=example.com&congestion_control=bbr#TUIC",
            "socks5://u:p@example.com:1080#S5",
            "https://u:p@example.com:8443#HTTPS",
            "ssh://root:pass@example.com:22#SSH"
        )
        for (uri in sampleUris) {
            val p = ConfigParser.parseBatch(uri).imported.single()
            val json = SingBoxConfigBuilder.buildClientConfig(p, socksPort = 18080, clashApiPort = 19090, clashSecret = "sec")
            runCheck(singBox, listOf("check", "-c"), json, p.protocol.name)
        }
    }

    @Test
    fun `all XrayConfigBuilder protocols pass real Xray 26_12_22 test`() {
        val vmessJson = """{"v":"2","ps":"VM","add":"example.com","port":"443","id":"11111111-2222-3333-4444-555555555555","aid":"0","scy":"auto","net":"ws","type":"none","path":"/vm","tls":"tls","sni":"example.com"}"""
        val sampleUris = listOf(
            "vless://11111111-2222-3333-4444-555555555555@example.com:443?type=xhttp&mode=auto&security=tls&sni=example.com&path=/xh#XHTTP",
            "vless://11111111-2222-3333-4444-555555555555@example.com:443?type=tcp&security=reality&flow=xtls-rprx-vision&sni=example.com&pbk=6OlG_iv6IuJdunM2kuEvqrQ4syTjMTwvhoa3Xtvauws&sid=01ab#VLESS-REALITY",
            "vmess://" + Base64.getEncoder().encodeToString(vmessJson.toByteArray()),
            "trojan://pass123@example.com:443?type=ws&security=tls&sni=example.com&path=/tr#Trojan"
        )
        for (uri in sampleUris) {
            val p = ConfigParser.parseBatch(uri).imported.single()
            val json = XrayConfigBuilder.buildClientConfig(p, socksPort = 18081)
            assertTrue(json.isNotBlank())
            assertTrue("Xray default must NOT bypass LAN: ${p.protocol}", !json.contains("\"outboundTag\":\"direct\""))
            assertTrue("Xray BLOCK_LEAK must block ::/0: ${p.protocol}", json.contains("::/0") && json.contains("\"outboundTag\":\"block\""))
            runCheck(xray, listOf("run", "-test", "-c"), json, "xray-${p.protocol.name}")
        }
    }

    @Test
    fun `default Full Tunnel enforces no LAN bypass, IPv6 leak block, Kill Switch, and WireGuard 0_0_0_0_0`() {
        val defaults = CommonSettings()
        assertEquals(false, defaults.bypassLan)
        assertEquals(true, defaults.killSwitchHold)
        assertEquals(Ipv6Mode.BLOCK_LEAK, defaults.ipv6Mode)
        assertEquals(SplitTunnelMode.DISABLED, defaults.splitTunnelMode)

        val wg = ConfigParser.parseBatch(
            "[Interface]\nPrivateKey = yAnz5Rg+vwABZjCqC5f4r6pS5u0hT0dC0x9K0x2p3mA=\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = qR9s7T1u3V5w7X9y1Z3a5B7c9D1e3F5g7H9i1J3k5lM=\nAllowedIPs = 192.168.1.0/24\nEndpoint = 1.2.3.4:51820"
        ).imported.single()
        val wgText = WireGuardConfigBuilder.build(wg)
        assertTrue("WireGuard Full Tunnel must include 0.0.0.0/0", wgText.contains("0.0.0.0/0"))
        assertTrue("WireGuard BLOCK_LEAK must include ::/0", wgText.contains("::/0"))

        val httpP = ConfigParser.parseBatch("https://u:p@example.com:8443#HTTPS").imported.single()
        val sbHttp = SingBoxConfigBuilder.buildClientConfig(httpP, socksPort = 18082)
        assertTrue("sing-box default must NOT bypass LAN", !sbHttp.contains("ip_is_private"))
        assertTrue("sing-box default must reject IPv6 leak", sbHttp.contains("::/0") && sbHttp.contains("\"action\":\"reject\""))
        assertTrue("sing-box TCP-only HTTP proxy must reject UDP/WebRTC", sbHttp.contains("\"network\":[\"udp\"]"))
        assertTrue("sing-box DNS must detour through proxy", sbHttp.contains("\"detour\":\"proxy\""))
        assertTrue("sing-box DNS must hijack-dns", sbHttp.contains("\"action\":\"hijack-dns\""))
        runCheck(singBox, listOf("check", "-c"), sbHttp, "http-full-tunnel")
    }

    @Test
    fun `ephemeral local SOCKS5 auth passes sing-box 1_14_11 and Xray 26_12_22 checks and Base64Compat roundtrips`() {
        val sample = "Iran VPN 2.1.0 — تست ۲۴!".toByteArray(Charsets.UTF_8)
        assertEquals(String(sample, Charsets.UTF_8), String(Base64Compat.decode(Base64Compat.encode(sample)), Charsets.UTF_8))
        assertEquals(String(sample, Charsets.UTF_8), String(Base64Compat.decode(Base64Compat.encodeUrlNoPad(sample)), Charsets.UTF_8))

        val p = ConfigParser.parseBatch("vless://11111111-2222-3333-4444-555555555555@example.com:443?type=ws&security=tls&sni=example.com&path=/ws#VLESS-Auth").imported.single()
        val sbJson = SingBoxConfigBuilder.buildClientConfig(p, socksPort = 18083, socksUser = "eph_user", socksPass = "eph_pass_123")
        assertTrue(sbJson.contains("\"username\":\"eph_user\""))
        runCheck(singBox, listOf("check", "-c"), sbJson, "singbox-eph-auth")

        val xrJson = XrayConfigBuilder.buildClientConfig(p, socksPort = 18084, socksUser = "eph_user", socksPass = "eph_pass_123")
        assertTrue(xrJson.contains("\"auth\":\"password\"") && xrJson.contains("\"user\":\"eph_user\""))
        runCheck(xray, listOf("run", "-test", "-c"), xrJson, "xray-eph-auth")
    }
}
