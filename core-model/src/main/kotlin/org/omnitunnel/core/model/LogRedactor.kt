package org.omnitunnel.core.model

/**
 * Redacts passwords, private keys, UUIDs, PSKs, tokens, cookies, and auth query params
 * before any diagnostic log line is buffered, shown in UI, or written to logcat.
 */
object LogRedactor {
    private val keyValuePattern = Regex(
        """(?i)("?(?:password|pass|passwd|psk|preshared_key|private_key|privateKey|secret|token|cookie|auth|authorization|uuid|id|key|obfs_password|passphrase|client_key|tls_auth)"?\s*[:=]\s*"?)([^"\s,&;}\r\n]+)""",
    )
    private val bearerPattern = Regex("""(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*""")
    private val pemBlockPattern = Regex(
        """-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----"""
    )
    private val uriAuthPattern = Regex("""([a-zA-Z][a-zA-Z0-9+.-]*://)([^/\s:@]+):([^/\s@]+)@""")
    private val uuidPattern = Regex("""\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b""")

    fun redact(input: String): String {
        if (input.isEmpty()) return input
        var out = input
        out = pemBlockPattern.replace(out, "[REDACTED_PRIVATE_KEY]")
        out = bearerPattern.replace(out) { "${it.groupValues[1]}[REDACTED]" }
        out = uriAuthPattern.replace(out) { "${it.groupValues[1]}${it.groupValues[2]}:[REDACTED]@" }
        out = keyValuePattern.replace(out) { "${it.groupValues[1]}[REDACTED]" }
        out = uuidPattern.replace(out, "[REDACTED_UUID]")
        return out
    }
}
