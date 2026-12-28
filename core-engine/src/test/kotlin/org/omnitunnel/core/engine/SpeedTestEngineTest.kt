package org.omnitunnel.core.engine

import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import java.io.DataInputStream
import java.io.EOFException
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.MessageDigest
import java.util.Base64
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong
import kotlin.concurrent.thread
import org.junit.Test

class SpeedTestEngineTest {

    @Test
    fun customServerNormalization() {
        val wss = SpeedTestEngine.customServer("https://ndt.example.com:8443/")
        assertNotNull(wss)
        assertEquals("wss://ndt.example.com:8443/ndt/v7/download", wss!!.downloadUrl)
        assertEquals("wss://ndt.example.com:8443/ndt/v7/upload", wss.uploadUrl)
        assertTrue(wss.isCustom)

        val ws = SpeedTestEngine.customServer("http://127.0.0.1:9000")
        assertNotNull(ws)
        assertEquals("ws://127.0.0.1:9000/ndt/v7/download", ws!!.downloadUrl)
    }

    @Test
    fun runTestDirectAndViaSocks5AgainstRealLocalNdt7Server() = runBlocking {
        val running = AtomicBoolean(true)
        val ndtServer = ServerSocket(0, 16, InetAddress.getByName("127.0.0.1"))
        val ndtPort = ndtServer.localPort
        val ndtThread = thread(isDaemon = true) {
            while (running.get()) {
                val client = runCatching { ndtServer.accept() }.getOrNull() ?: break
                thread(isDaemon = true) { handleNdt7(client) }
            }
        }

        val socksConnects = AtomicInteger(0)
        val socksRelayed = AtomicLong(0L)
        val socksServer = ServerSocket(0, 16, InetAddress.getByName("127.0.0.1"))
        val socksPort = socksServer.localPort
        val socksThread = thread(isDaemon = true) {
            while (running.get()) {
                val client = runCatching { socksServer.accept() }.getOrNull() ?: break
                thread(isDaemon = true) { handleSocks5(client, socksConnects, socksRelayed) }
            }
        }

        try {
            val server = SpeedTestEngine.customServer("http://127.0.0.1:$ndtPort")!!

            // 1. Direct run
            var rxDirect = 0L
            var txDirect = 0L
            val directRes = SpeedTestEngine.runTest(
                server = server,
                phaseDurationMs = 900L,
                vpnActive = false,
                vpnProfileName = "",
                routeLabel = "Direct",
                knownExitIp = "127.0.0.1",
                socksProxy = null,
                onProgress = {},
                onTrafficBytes = { dRx, dTx -> rxDirect += dRx; txDirect += dTx }
            ).getOrThrow()

            assertTrue("Expected direct DL bytes > 0", directRes.bytesDownloaded > 0L)
            assertTrue("Expected direct UL bytes > 0", directRes.bytesUploaded > 0L)
            assertTrue("Expected direct DL Mbps > 0", directRes.downloadMbps > 0.0)
            assertTrue("Expected direct UL Mbps > 0", directRes.uploadMbps > 0.0)
            assertNotNull("Expected pingMs", directRes.pingMs)
            assertNotNull("Expected jitterMs", directRes.jitterMs)
            assertNotNull("Expected TCPInfo retrans %", directRes.packetLossPercent)
            assertEquals(directRes.bytesDownloaded, rxDirect)
            assertEquals(directRes.bytesUploaded, txDirect)

            // 2. Tunneled through RFC 1928 SOCKS5 proxy
            var rxTun = 0L
            var txTun = 0L
            val tunRes = SpeedTestEngine.runTest(
                server = server,
                phaseDurationMs = 900L,
                vpnActive = true,
                vpnProfileName = "Test VPN",
                routeLabel = "VPN · Test VPN (SOCKS5 Tunnel)",
                knownExitIp = "198.51.100.7",
                socksProxy = TunnelStateBus.LocalSocksProxy("127.0.0.1", socksPort),
                onProgress = {},
                onTrafficBytes = { dRx, dTx -> rxTun += dRx; txTun += dTx }
            ).getOrThrow()

            assertTrue("Expected tunneled DL bytes > 0", tunRes.bytesDownloaded > 0L)
            assertTrue("Expected tunneled UL bytes > 0", tunRes.bytesUploaded > 0L)
            assertEquals(tunRes.bytesDownloaded, rxTun)
            assertEquals(tunRes.bytesUploaded, txTun)
            assertTrue("Expected SOCKS5 proxy to handle >= 7 connections (5 ping + DL + UL), got ${socksConnects.get()}", socksConnects.get() >= 7)
            assertTrue("Expected SOCKS5 proxy to relay real bytes", socksRelayed.get() > 100_000L)
            assertEquals("198.51.100.7", tunRes.exitIp)
        } finally {
            running.set(false)
            runCatching { ndtServer.close() }
            runCatching { socksServer.close() }
            ndtThread.join(500)
            socksThread.join(500)
        }
    }

    @Test
    fun runHttpDownloadAndUploadEngineAgainstRealLocalServer() = runBlocking {
        val running = AtomicBoolean(true)
        val srv = ServerSocket(0, 16, InetAddress.getByName("127.0.0.1"))
        val port = srv.localPort
        val th = thread(isDaemon = true) {
            while (running.get()) {
                val client = runCatching { srv.accept() }.getOrNull() ?: break
                thread(isDaemon = true) { handleHttpSpeed(client) }
            }
        }
        try {
            val httpSrv = org.omnitunnel.core.model.SpeedTestServer(
                id = "cloudflare-edge",
                machine = "127.0.0.1:$port",
                city = "Local",
                country = "ZZ",
                downloadUrl = "http://127.0.0.1:$port/__down?bytes=524288",
                uploadUrl = "http://127.0.0.1:$port/__up",
                provider = "cloudflare"
            )
            var rx = 0L
            var tx = 0L
            val res = SpeedTestEngine.runTest(
                server = httpSrv,
                phaseDurationMs = 700L,
                vpnActive = false,
                vpnProfileName = "",
                routeLabel = "Direct",
                knownExitIp = "",
                socksProxy = null,
                onProgress = {},
                onTrafficBytes = { dRx, dTx -> rx += dRx; tx += dTx }
            ).getOrThrow()

            assertTrue("Expected HTTP DL bytes > 0", res.bytesDownloaded > 0L)
            assertTrue("Expected HTTP UL bytes > 0", res.bytesUploaded > 0L)
            assertTrue("Expected HTTP DL Mbps > 0", res.downloadMbps > 0.0)
            assertTrue("Expected HTTP UL Mbps > 0", res.uploadMbps > 0.0)
            assertEquals("198.51.100.42", res.exitIp)
            assertEquals("TestCity", res.city)
            assertEquals("US", res.country)
            assertEquals(res.bytesDownloaded, rx)
            assertEquals(res.bytesUploaded, tx)
        } finally {
            running.set(false)
            runCatching { srv.close() }
            th.join(500)
        }
    }

    private fun handleHttpSpeed(conn: Socket) {
        conn.use { s ->
            runCatching {
                s.soTimeout = 5000
                val inp = DataInputStream(s.getInputStream())
                val sb = StringBuilder()
                while (sb.length < 8192) {
                    val c = inp.read()
                    if (c < 0) return
                    sb.append(c.toChar())
                    if (sb.endsWith("\r\n\r\n")) break
                }
                val lines = sb.toString().split("\r\n")
                val reqLine = lines.firstOrNull().orEmpty()
                val out = s.getOutputStream()
                if (reqLine.startsWith("GET /__down")) {
                    val payload = ByteArray(262144) { 0x55 }
                    val hdr = "HTTP/1.1 200 OK\r\nContent-Length: ${payload.size}\r\ncf-meta-ip: 198.51.100.42\r\ncity: TestCity\r\ncountry: US\r\nConnection: close\r\n\r\n"
                    out.write(hdr.toByteArray(Charsets.US_ASCII))
                    out.write(payload)
                    out.flush()
                } else if (reqLine.startsWith("POST /__up")) {
                    val contentLen = lines.firstOrNull { it.startsWith("Content-Length:", ignoreCase = true) }
                        ?.substringAfter(":")?.trim()?.toIntOrNull() ?: 0
                    val buf = ByteArray(32768)
                    var left = contentLen
                    while (left > 0) {
                        val n = inp.read(buf, 0, minOf(buf.size, left))
                        if (n <= 0) break
                        left -= n
                    }
                    out.write("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok".toByteArray(Charsets.US_ASCII))
                    out.flush()
                } else {
                    out.write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII))
                    out.flush()
                }
            }
        }
    }

    private fun handleNdt7(conn: Socket) {
        conn.use { s ->
            runCatching {
                s.soTimeout = 4000
                val inp = DataInputStream(s.getInputStream())
                val sb = StringBuilder()
                while (sb.length < 8192) {
                    val c = inp.read()
                    if (c < 0) return
                    sb.append(c.toChar())
                    if (sb.endsWith("\r\n\r\n")) break
                }
                val lines = sb.toString().split("\r\n")
                val path = lines.firstOrNull()?.split(" ")?.getOrNull(1) ?: return
                val wsKey = lines.firstOrNull { it.startsWith("Sec-WebSocket-Key:", ignoreCase = true) }
                    ?.substringAfter(":")?.trim() ?: return
                val sha1 = MessageDigest.getInstance("SHA-1")
                    .digest((wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").toByteArray(Charsets.US_ASCII))
                val accept = Base64.getEncoder().encodeToString(sha1)
                val out = s.getOutputStream()
                val resp = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                    "Sec-WebSocket-Accept: $accept\r\nSec-WebSocket-Protocol: net.measurementlab.ndt.v7\r\n\r\n"
                out.write(resp.toByteArray(Charsets.US_ASCII))
                out.flush()

                if (path.startsWith("/ndt/v7/download")) {
                    val payload = ByteArray(16384) { 0x42 }
                    val deadline = System.currentTimeMillis() + 1200L
                    var sent = 0L
                    writeServerWs(out, 0x1, """{"TCPInfo":{"RTT":2500,"MinRTT":2000,"BytesSent":16384,"BytesRetrans":0}}""".toByteArray(Charsets.UTF_8))
                    while (System.currentTimeMillis() < deadline) {
                        writeServerWs(out, 0x2, payload)
                        sent += payload.size
                        if (sent % (16384L * 16) == 0L) {
                            val json = """{"TCPInfo":{"RTT":2500,"MinRTT":2000,"BytesSent":$sent,"BytesRetrans":0}}"""
                            writeServerWs(out, 0x1, json.toByteArray(Charsets.UTF_8))
                        }
                    }
                    writeServerWs(out, 0x8, byteArrayOf(0x03, 0xE8.toByte()))
                } else if (path.startsWith("/ndt/v7/upload")) {
                    val deadline = System.currentTimeMillis() + 2000L
                    while (System.currentTimeMillis() < deadline) {
                        val b0 = try { inp.readUnsignedByte() } catch (_: EOFException) { break }
                        val b1 = inp.readUnsignedByte()
                        val op = b0 and 0x0F
                        val masked = (b1 and 0x80) != 0
                        var len = (b1 and 0x7F).toLong()
                        if (len == 126L) len = inp.readUnsignedShort().toLong()
                        else if (len == 127L) len = inp.readLong()
                        if (masked) inp.skipBytes(4)
                        val buf = ByteArray(len.toInt())
                        inp.readFully(buf)
                        if (op == 0x8) break
                    }
                }
            }
        }
    }

    private fun writeServerWs(out: java.io.OutputStream, op: Int, data: ByteArray) {
        out.write(0x80 or op)
        when {
            data.size < 126 -> out.write(data.size)
            data.size <= 65535 -> {
                out.write(126)
                out.write((data.size shr 8) and 0xFF)
                out.write(data.size and 0xFF)
            }
        }
        out.write(data)
        out.flush()
    }

    private fun handleSocks5(client: Socket, connects: AtomicInteger, relayed: AtomicLong) {
        var upstream: Socket? = null
        try {
            client.soTimeout = 5000
            val inp = DataInputStream(client.getInputStream())
            val out = client.getOutputStream()
            val ver = inp.readUnsignedByte()
            if (ver != 5) return
            val nmeth = inp.readUnsignedByte()
            inp.skipBytes(nmeth)
            out.write(byteArrayOf(0x05, 0x00))
            out.flush()
            val rVer = inp.readUnsignedByte()
            val cmd = inp.readUnsignedByte()
            inp.readUnsignedByte()
            val atyp = inp.readUnsignedByte()
            if (rVer != 5 || cmd != 1) return
            val host = when (atyp) {
                1 -> ByteArray(4).also { inp.readFully(it) }.let { InetAddress.getByAddress(it).hostAddress!! }
                3 -> ByteArray(inp.readUnsignedByte()).also { inp.readFully(it) }.toString(Charsets.UTF_8)
                else -> return
            }
            val port = inp.readUnsignedShort()
            upstream = Socket(host, port).apply { soTimeout = 5000 }
            out.write(byteArrayOf(0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0))
            out.flush()
            connects.incrementAndGet()

            val t1 = thread(isDaemon = true) {
                runCatching {
                    val buf = ByteArray(32768)
                    val sIn = client.getInputStream()
                    val uOut = upstream!!.getOutputStream()
                    while (true) {
                        val n = sIn.read(buf)
                        if (n <= 0) break
                        uOut.write(buf, 0, n)
                        uOut.flush()
                        relayed.addAndGet(n.toLong())
                    }
                }
            }
            runCatching {
                val buf = ByteArray(32768)
                val uIn = upstream.getInputStream()
                val cOut = client.getOutputStream()
                while (true) {
                    val n = uIn.read(buf)
                    if (n <= 0) break
                    cOut.write(buf, 0, n)
                    cOut.flush()
                    relayed.addAndGet(n.toLong())
                }
            }
            t1.join(1000)
        } catch (_: Exception) {
        } finally {
            runCatching { client.close() }
            runCatching { upstream?.close() }
        }
    }
}
