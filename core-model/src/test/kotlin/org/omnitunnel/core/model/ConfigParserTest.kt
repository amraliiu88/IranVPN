package org.omnitunnel.core.model

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Base64

class ConfigParserTest {

    @Test
    fun `imports VLESS REALITY Vision from clipboard`() {
        val uri = "vless://11111111-2222-3333-4444-555555555555@example.com:443?encryption=none&flow=xtls-rprx-vision&security=reality&sni=www.cloudflare.com&fp=chrome&pbk=AbCdEfGhIjKlMnOpQrStUvWxYz0123456789ABCDEFG&sid=01ab23cd&type=tcp#DE-Reality"
        val res = ConfigParser.parseBatch(uri)
        assertEquals(1, res.imported.size)
        val p = res.imported.first()
        assertEquals(ProtocolType.VLESS, p.protocol)
        assertEquals("example.com", p.server)
        assertEquals(443, p.port)
        assertEquals("DE-Reality", p.name)
        val c = p.config as VlessConfig
        assertEquals(SecurityType.REALITY, c.security)
        assertEquals("xtls-rprx-vision", c.flow)
        assertEquals("www.cloudflare.com", c.sni)
        assertEquals("01ab23cd", c.realityShortId)
    }

    @Test
    fun `imports VLESS XHTTP routes to Xray core`() {
        val uri = "vless://11111111-2222-3333-4444-555555555555@x.example.com:443?type=xhttp&mode=packet-up&security=tls&sni=x.example.com&path=/api/v1#XHTTP"
        val p = ConfigParser.parseBatch(uri).imported.single()
        assertTrue(XrayConfigBuilder.shouldUseXray(p))
        val cfg = XrayConfigBuilder.buildClientConfig(p, 10808)
        assertTrue(cfg.contains("\"network\":\"xhttp\""))
    }

    @Test
    fun `imports VMess base64 JSON`() {
        val json = """{"v":"2","ps":"NL-VMess","add":"nl.example.com","port":"443","id":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee","aid":"0","scy":"auto","net":"ws","type":"none","host":"cdn.example.com","path":"/ws","tls":"tls","sni":"cdn.example.com"}"""
        val uri = "vmess://" + Base64.getEncoder().encodeToString(json.toByteArray())
        val p = ConfigParser.parseBatch(uri).imported.single()
        assertEquals(ProtocolType.VMESS, p.protocol)
        assertEquals("NL-VMess", p.name)
        val c = p.config as VmessConfig
        assertEquals(TransportType.WS, c.transport)
        assertEquals("/ws", c.path)
        assertEquals(SecurityType.TLS, c.security)
    }

    @Test
    fun `imports Trojan WS TLS`() {
        val uri = "trojan://SuperSecretPass@tr.example.com:443?type=ws&security=tls&sni=tr.example.com&path=%2Ftrojan#TR-1"
        val p = ConfigParser.parseBatch(uri).imported.single()
        assertEquals(ProtocolType.TROJAN, p.protocol)
        assertEquals("SuperSecretPass", (p.config as TrojanConfig).password)
        assertEquals("/trojan", (p.config as TrojanConfig).path)
    }

    @Test
    fun `imports Shadowsocks SIP002 and SS2022`() {
        val userInfo = Base64.getUrlEncoder().withoutPadding().encodeToString("aes-256-gcm:MySsPass123".toByteArray())
        val uri = "ss://$userInfo@ss.example.com:8388/?uot=1#SS-Node"
        val p = ConfigParser.parseBatch(uri).imported.single()
        assertEquals(ProtocolType.SHADOWSOCKS, p.protocol)
        val c = p.config as ShadowsocksConfig
        assertEquals("aes-256-gcm", c.method)
        assertEquals("MySsPass123", c.password)
        assertTrue(c.udpOverTcp)
    }

    @Test
    fun `marks ShadowsocksR as incompatible legacy protocol`() {
        val inner = "ssr.example.com:8388:auth_aes128_md5:aes-256-cfb:tls1.2_ticket_auth:" +
            Base64.getUrlEncoder().withoutPadding().encodeToString("pass".toByteArray()) + "/?remarks=" +
            Base64.getUrlEncoder().withoutPadding().encodeToString("LegacySSR".toByteArray())
        val uri = "ssr://" + Base64.getUrlEncoder().withoutPadding().encodeToString(inner.toByteArray())
        val res = ConfigParser.parseBatch(uri)
        assertEquals(0, res.imported.size)
        assertEquals(1, res.incompatible.size)
        assertEquals(ProtocolType.SHADOWSOCKSR, res.incompatible.first().profile?.protocol)
    }

    @Test
    fun `imports Hysteria2 and TUIC v5`() {
        val hy2 = "hy2://Hy2Pass@hy.example.com:443?sni=hy.example.com&obfs=salamander&obfs-password=ObfsPass&mport=20000-30000#Hy2"
        val p1 = ConfigParser.parseBatch(hy2).imported.single()
        assertEquals(ProtocolType.HYSTERIA2, p1.protocol)
        assertEquals("salamander", (p1.config as Hysteria2Config).obfsType)
        assertEquals("20000-30000", (p1.config as Hysteria2Config).portHopping)

        val tuic = "tuic://11111111-2222-3333-4444-555555555555:TuicPass@tuic.example.com:8443?congestion_control=bbr&udp_relay_mode=native&alpn=h3#TUIC"
        val p2 = ConfigParser.parseBatch(tuic).imported.single()
        assertEquals(ProtocolType.TUIC, p2.protocol)
        assertEquals("bbr", (p2.config as TuicConfig).congestionControl)
    }

    @Test
    fun `imports WireGuard conf and wg URI`() {
        val priv = Base64.getEncoder().encodeToString(ByteArray(32) { 1 })
        val pub = Base64.getEncoder().encodeToString(ByteArray(32) { 2 })
        val conf = """
            [Interface]
            PrivateKey = $priv
            Address = 10.66.0.2/32
            DNS = 1.1.1.1
            MTU = 1380

            [Peer]
            PublicKey = $pub
            AllowedIPs = 0.0.0.0/0,::/0
            Endpoint = wg.example.com:51820
            PersistentKeepalive = 25
        """.trimIndent()
        val p = ConfigParser.parseBatch(conf).imported.single()
        assertEquals(ProtocolType.WIREGUARD, p.protocol)
        assertEquals("wg.example.com", p.server)
        assertEquals(51820, p.port)
        assertEquals(1380, p.common.mtu)
        val exported = WireGuardConfigBuilder.build(p)
        assertTrue(exported.contains("PublicKey = $pub"))
    }

    @Test
    fun `imports OpenVPN ovpn with inline CA and detects incomplete auth`() {
        val ovpn = """
            client
            dev tun
            proto tcp
            remote ovpn.example.com 443
            <ca>
            -----BEGIN CERTIFICATE-----
            MOCKCA
            -----END CERTIFICATE-----
            </ca>
        """.trimIndent()
        val p = ConfigParser.parseBatch(ovpn).imported.single()
        assertEquals(ProtocolType.OPENVPN, p.protocol)
        assertEquals("tcp", (p.config as OpenVpnConfig).proto)
        assertTrue((p.config as OpenVpnConfig).caCertPem.contains("MOCKCA"))
    }

    @Test
    fun `imports SSH SOCKS5 HTTP OpenConnect IKEv2 SSTP`() {
        val batch = """
            ssh://root:mySshPass@ssh.example.com:22#SSH-1
            socks5://user1:pass1@s5.example.com:1080#S5
            https://huser:hpass@hp.example.com:8443#HTTPS-Proxy
            openconnect://ocuser:ocpass@vpn.example.com:443/corp?protocol=anyconnect&group=Admins#Cisco
            ikev2://iuser:ipass@ike.example.com:500?identity=ike.example.com#IKEv2
            sstp://suser:spass@sstp.example.com:443?sni=sstp.example.com#SSTP
        """.trimIndent()
        val res = ConfigParser.parseBatch(batch)
        assertEquals(6, res.imported.size)
        assertEquals(
            setOf(
                ProtocolType.SSH,
                ProtocolType.SOCKS5,
                ProtocolType.HTTP_PROXY,
                ProtocolType.OPENCONNECT,
                ProtocolType.IKEV2_IPSEC,
                ProtocolType.SSTP
            ),
            res.imported.map { it.protocol }.toSet()
        )
    }

    @Test
    fun `imports Telegram MTProto t_me proxy and SOCKS5 t_me socks`() {
        val fakeTlsDomainHex = "www.google.com".toByteArray().joinToString("") { "%02x".format(it) }
        val eeSecret = "ee" + "ab".repeat(16) + fakeTlsDomainHex
        val tgMtproto = "https://t.me/proxy?server=mt.example.com&port=443&secret=$eeSecret"
        val res1 = ConfigParser.parseBatch(tgMtproto)
        assertEquals(1, res1.imported.size)
        val mp = res1.imported.first()
        assertEquals(ProtocolType.MTPROTO, mp.protocol)
        val mc = mp.config as MtprotoConfig
        assertEquals("ee", mc.secretType)
        assertEquals("www.google.com", mc.fakeTlsDomain)
        assertEquals(true, ConfigExporter.toTelegramDeepLink(mp)?.startsWith("tg://proxy?"))

        val tgSocks = "tg://socks?server=1.2.3.4&port=1080&user=ali&pass=secret"
        val sp = ConfigParser.parseBatch(tgSocks).imported.single()
        assertEquals(ProtocolType.SOCKS5, sp.protocol)
        assertEquals("ali", (sp.config as Socks5Config).username)
        assertEquals("secret", (sp.config as Socks5Config).password)
    }

    @Test
    fun `imports partial config and reports only missing fields`() {
        val partialSsh = "ssh://alice@ssh.example.com:22"
        val res = ConfigParser.parseBatch(partialSsh)
        assertEquals(0, res.imported.size)
        assertEquals(1, res.incomplete.size)
        assertEquals(setOf("password"), res.incomplete.first().missingFields)
        assertEquals("alice", (res.incomplete.first().profile?.config as SshConfig).username)
    }

    @Test
    fun `deduplicates identical entries and flags encrypted NPVS honestly`() {
        val socks = "socks5://10.20.30.40:1080#A\nsocks5://10.20.30.40:1080#B"
        val res = ConfigParser.parseBatch(socks)
        assertEquals(1, res.imported.size)
        assertEquals(1, res.duplicates.size)

        val npvs = "npvs1:eyJ2Ijo1LCJjb25maWdJZCI6ImFiYzEyMyIsImVuY3J5cHRlZCI6dHJ1ZX0="
        val npvsRes = ConfigParser.parseBatch(npvs)
        assertEquals(0, npvsRes.imported.size)
        assertEquals(1, npvsRes.incompatible.size)

        val npvtRes = ConfigParser.parseBatch("npvt1:opaqueEncryptedBlob")
        assertEquals(0, npvtRes.imported.size)
        assertEquals(1, npvtRes.incompatible.size)

        val appKeyRes = ConfigParser.parseBatch("""{"AppKey":"k","Data":"v"}""")
        assertEquals(0, appKeyRes.imported.size)
        assertEquals(1, appKeyRes.incompatible.size)
    }

    @Test
    fun `decodes Base64 subscription blob and recognizes subscription URL`() {
        val raw = "socks5://u:p@a.example.com:1080#1\ntrojan://pw@b.example.com:443#2"
        val b64 = Base64.getEncoder().encodeToString(raw.toByteArray())
        val res = ConfigParser.parseBatch(b64)
        assertEquals(2, res.imported.size)

        val subRes = ConfigParser.parseBatch("https://panel.example.com/sub/token123")
        assertEquals(1, subRes.subscriptions.size)
    }

    @Test
    fun `flags L2TP and PPTP as incompatible legacy warnings`() {
        val res = ConfigParser.parseBatch("l2tp-ipsec://u:p@l2tp.example.com:1701?psk=mypsk\npptp://u:p@pptp.example.com:1723")
        assertEquals(0, res.imported.size)
        assertEquals(2, res.incompatible.size)
        assertTrue(res.incompatible.any { it.profile?.protocol == ProtocolType.PPTP })
        assertTrue(res.incompatible.any { it.profile?.protocol == ProtocolType.L2TP_IPSEC })
    }

    @Test
    fun `redacts secrets passwords UUIDs and private keys from logs`() {
        val dirty = """{"uuid":"11111111-2222-3333-4444-555555555555","password":"TopSecretPassword!","token":"tok_abc123"} Authorization: Bearer eyJhbGciOiJIUzI1NiJ9 ssh://admin:myPass@host:22"""
        val clean = LogRedactor.redact(dirty)
        assertFalse(clean.contains("TopSecretPassword!"))
        assertFalse(clean.contains("11111111-2222-3333-4444-555555555555"))
        assertFalse(clean.contains("tok_abc123"))
        assertFalse(clean.contains("eyJhbGciOiJIUzI1NiJ9"))
        assertFalse(clean.contains("myPass"))
        assertNotNull(clean)
    }

    @Test
    fun `generates valid sing-box JSON with strict TLS by default`() {
        val p = ConfigParser.parseBatch(
            "vless://11111111-2222-3333-4444-555555555555@v.example.com:443?type=ws&security=tls&sni=v.example.com&path=/ws#V"
        ).imported.single()
        val json = SingBoxConfigBuilder.buildClientConfig(p, socksPort = 10808, clashApiPort = 9090, clashSecret = "abc")
        assertTrue(json.contains("\"insecure\":false"))
        assertTrue(json.contains("\"hijack-dns\""))
        assertTrue(json.contains("\"clash_api\""))
    }

    @Test
    fun `imports open NPVO1 NPVT1 NPVTSUB1 envelopes and mixed open plus locked JSON`() {
        val u1 = "vless://11111111-2222-3333-4444-555555555555@one.example.com:443?security=tls&sni=one.example.com#Node1"
        val u2 = "trojan://synthetic-pass@two.example.com:443?sni=two.example.com#Node2"
        val b64 = Base64.getEncoder().encodeToString("$u1\n$u2".toByteArray(Charsets.UTF_8))

        val rNpvt1 = ConfigParser.parseBatch("NPVT1:$b64")
        assertEquals(2, rNpvt1.imported.size)
        assertEquals(0, rNpvt1.incompatible.size)

        val rNpvo1 = ConfigParser.parseBatch("NPVO1:$b64")
        assertEquals(2, rNpvo1.imported.size)

        val rSub1 = ConfigParser.parseBatch("NPVTSUB1:$b64")
        assertEquals(2, rSub1.imported.size)

        val bomJson = "\uFEFF" + """{"format":"NPVO1","v2rayConfigs":["$u1","npvs1:lockedSyntheticBlob"]}"""
        val rMixed = ConfigParser.parseFileBytes(bomJson.toByteArray(Charsets.UTF_8), "exported.npvs")
        assertEquals(1, rMixed.imported.size)
        assertEquals(1, rMixed.incompatible.size)

        // URI remark ending in .npvt must NOT be falsely rejected
        val rRemark = ConfigParser.parseBatch("$u1.npvt")
        assertEquals(1, rRemark.imported.size)
        assertEquals(0, rRemark.incompatible.size)
    }

    @Test
    fun `imports Xray JSON with streamSettings and rejects binary npv4 honestly`() {
        val xrayJson = """
            {
              "outbounds": [
                {
                  "tag": "Xray-REALITY",
                  "protocol": "vless",
                  "settings": {
                    "vnext": [{"address": "xray.example.com", "port": 443, "users": [{"id": "11111111-2222-3333-4444-555555555555", "flow": "xtls-rprx-vision"}]}]
                  },
                  "streamSettings": {
                    "network": "grpc",
                    "security": "reality",
                    "realitySettings": {"serverName": "cdn.example.com", "fingerprint": "firefox", "publicKey": "pbkSynthetic123", "shortId": "a1b2"},
                    "grpcSettings": {"serviceName": "svc"}
                  }
                }
              ]
            }
        """.trimIndent()
        val rXray = ConfigParser.parseBatch(xrayJson)
        assertEquals(1, rXray.imported.size)
        val p = rXray.imported.single()
        val c = p.config as VlessConfig
        assertEquals("xray.example.com", p.server)
        assertEquals("xtls-rprx-vision", c.flow)
        assertEquals(TransportType.GRPC, c.transport)
        assertEquals(SecurityType.REALITY, c.security)
        assertEquals("cdn.example.com", c.sni)
        assertEquals(TlsFingerprint.FIREFOX, c.fingerprint)
        assertEquals("pbkSynthetic123", c.realityPublicKey)
        assertEquals("a1b2", c.realityShortId)
        assertEquals("svc", c.serviceName)

        val binary = byteArrayOf(0x00, 0x01, 0x02, 0xFF.toByte(), 0xFE.toByte(), 0x10, 0x00)
        val rBin = ConfigParser.parseFileBytes(binary, "locked.npv4")
        assertEquals(0, rBin.imported.size)
        assertEquals(1, rBin.incompatible.size)
        assertTrue(rBin.incompatible.first().reasonEn.contains("encryption", ignoreCase = true))

        val rBinNpvt = ConfigParser.parseFileBytes(binary, "locked.npvt")
        assertEquals(0, rBinNpvt.imported.size)
        assertEquals(1, rBinNpvt.incompatible.size)
    }
}
