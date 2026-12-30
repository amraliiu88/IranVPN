package org.omnitunnel.core.model

/**
 * Pure-Kotlin RFC 4648 Base64 encoder/decoder compatible with Android API 1–35+ and JVM tests.
 * Replaces java.util.Base64 (API 26+) so minSdk 24 (Android 7.0/7.1) works without desugaring.
 */
object Base64Compat {
    private const val STD_CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
    private const val URL_CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"

    private val DECODE_TABLE = IntArray(128) { -1 }.apply {
        STD_CHARS.forEachIndexed { i, c -> this[c.code] = i }
        this['-'.code] = 62
        this['_'.code] = 63
    }

    fun encode(data: ByteArray, urlSafe: Boolean = false, pad: Boolean = true): String {
        if (data.isEmpty()) return ""
        val table = if (urlSafe) URL_CHARS else STD_CHARS
        val out = StringBuilder(((data.size + 2) / 3) * 4)
        var i = 0
        while (i < data.size) {
            val b0 = data[i].toInt() and 0xFF
            val b1 = if (i + 1 < data.size) data[i + 1].toInt() and 0xFF else 0
            val b2 = if (i + 2 < data.size) data[i + 2].toInt() and 0xFF else 0
            val triple = (b0 shl 16) or (b1 shl 8) or b2
            out.append(table[(triple ushr 18) and 0x3F])
            out.append(table[(triple ushr 12) and 0x3F])
            if (i + 1 < data.size) out.append(table[(triple ushr 6) and 0x3F])
            else if (pad) out.append('=')
            if (i + 2 < data.size) out.append(table[triple and 0x3F])
            else if (pad) out.append('=')
            i += 3
        }
        return out.toString()
    }

    fun encodeNoPad(data: ByteArray): String = encode(data, urlSafe = false, pad = false)
    fun encodeUrlNoPad(data: ByteArray): String = encode(data, urlSafe = true, pad = false)

    fun decode(input: String): ByteArray {
        val clean = input.trim().filterNot { it == '\n' || it == '\r' || it == ' ' || it == '\t' }
            .trimEnd('=')
        if (clean.isEmpty()) return ByteArray(0)
        val outLen = (clean.length * 6) / 8
        val out = ByteArray(outLen)
        var buffer = 0
        var bitsLeft = 0
        var outIdx = 0
        for (ch in clean) {
            val code = ch.code
            val val6 = if (code in 0..127) DECODE_TABLE[code] else -1
            if (val6 < 0) throw IllegalArgumentException("Invalid Base64 character: '$ch'")
            buffer = (buffer shl 6) or val6
            bitsLeft += 6
            if (bitsLeft >= 8) {
                bitsLeft -= 8
                if (outIdx < out.size) {
                    out[outIdx++] = ((buffer shr bitsLeft) and 0xFF).toByte()
                }
            }
        }
        return if (outIdx == out.size) out else out.copyOf(outIdx)
    }
}
