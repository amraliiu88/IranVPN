package org.omnitunnel.core.model

/**
 * Clean DNS policy & resolver utilities designed for both normal Internet and
 * restricted / nationally isolated networks (including Iran & relay/Starlink bridges).
 *
 * Design principles:
 * 1. Numeric IPv4/IPv6 server endpoints NEVER require DNS resolution.
 * 2. Server hostnames are NEVER replaced with resolved IPs before TLS/Reality/WS/XHTTP
 *    so SNI, certificate verification, and HTTP Host headers remain intact.
 * 3. Pre-connect blocking DNS probes are NOT performed (fixes v2.2.9 connect hang).
 * 4. System/provider DNS is preserved for endpoint bootstrap by default.
 * 5. Domestic Iranian resolver presets are strictly OPT-IN (never forced globally or
 *    used to silently rewrite VPN server hostnames to anti-sanction proxy IPs).
 */
object DnsPolicy {
    const val SYSTEM_TOKEN = "system"
    const val DEFAULT_TUNNEL_DNS = "1.1.1.1,9.9.9.9"
    const val DEFAULT_TUNNEL_DNS_IPV6 = "2606:4700:4700::1111"

    private val ipv4Regex = Regex("""^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$""")

    data class DnsPreset(
        val id: String,
        val labelEn: String,
        val labelFa: String,
        val servers: String,
        val category: DnsPresetCategory
    )

    enum class DnsPresetCategory { SYSTEM, IRAN_OPTIONAL, GLOBAL_TUNNEL }

    val PRESETS: List<DnsPreset> = listOf(
        DnsPreset(
            id = "system",
            labelEn = "System / Provider (Default)",
            labelFa = "سیستم / اپراتور (پیش‌فرض)",
            servers = SYSTEM_TOKEN,
            category = DnsPresetCategory.SYSTEM
        ),
        DnsPreset(
            id = "ir_shecan",
            labelEn = "Shecan (IR, optional)",
            labelFa = "شکن (ایران، اختیاری)",
            servers = "178.22.122.100,185.51.200.2",
            category = DnsPresetCategory.IRAN_OPTIONAL
        ),
        DnsPreset(
            id = "ir_electro",
            labelEn = "Electro (IR, optional)",
            labelFa = "الکترو (ایران، اختیاری)",
            servers = "78.157.42.100,78.157.42.101",
            category = DnsPresetCategory.IRAN_OPTIONAL
        ),
        DnsPreset(
            id = "ir_radar",
            labelEn = "Radar Game (IR, optional)",
            labelFa = "رادار گیم (ایران، اختیاری)",
            servers = "10.202.10.202,10.202.10.102",
            category = DnsPresetCategory.IRAN_OPTIONAL
        ),
        DnsPreset(
            id = "ir_403",
            labelEn = "403.online (IR, optional)",
            labelFa = "403.online (ایران، اختیاری)",
            servers = "10.202.10.202,10.202.10.11",
            category = DnsPresetCategory.IRAN_OPTIONAL
        ),
        DnsPreset(
            id = "global_cf",
            labelEn = "Cloudflare (Tunnel)",
            labelFa = "کلادفلر (داخل تونل)",
            servers = "1.1.1.1,1.0.0.1",
            category = DnsPresetCategory.GLOBAL_TUNNEL
        ),
        DnsPreset(
            id = "global_quad9",
            labelEn = "Quad9 (Tunnel)",
            labelFa = "Quad9 (داخل تونل)",
            servers = "9.9.9.9,149.112.112.112",
            category = DnsPresetCategory.GLOBAL_TUNNEL
        ),
        DnsPreset(
            id = "global_google",
            labelEn = "Google (Tunnel)",
            labelFa = "گوگل (داخل تونل)",
            servers = "8.8.8.8,8.8.4.4",
            category = DnsPresetCategory.GLOBAL_TUNNEL
        )
    )

    /** Returns true if [rawHost] is a numeric IPv4 or IPv6 literal (with optional brackets). */
    fun isNumericIp(rawHost: String): Boolean {
        val h = rawHost.trim().removePrefix("[").removeSuffix("]")
        if (h.isEmpty()) return false
        val m = ipv4Regex.matchEntire(h)
        if (m != null) {
            return m.groupValues.drop(1).all { it.toIntOrNull()?.let { n -> n in 0..255 } == true }
        }
        // Strict IPv6 literal check (no hostname labels, contains at least one colon)
        if (!h.contains(':')) return false
        if (h.count { it == ':' } > 7) return false
        val allowed = h.all { it.isDigit() || it in 'a'..'f' || it in 'A'..'F' || it == ':' || it == '.' }
        if (!allowed) return false
        val doubleColons = Regex("::").findAll(h).count()
        if (doubleColons > 1) return false
        return true
    }

    /** Returns true when the setting means "use system / provider / server-pushed DNS". */
    fun isSystemDefault(raw: String): Boolean {
        val t = raw.trim()
        return t.isEmpty() || t.equals(SYSTEM_TOKEN, ignoreCase = true) || t.equals("auto", ignoreCase = true) || t.equals("default", ignoreCase = true)
    }

    /**
     * Extracts plain IPv4 DNS server literals from a comma/space/semicolon-separated string.
     * Excludes `"system"`, DoH/DoT URLs, and IPv6 literals.
     */
    fun parseIpv4Resolvers(raw: String): List<String> {
        if (isSystemDefault(raw)) return emptyList()
        return raw.split(",", " ", ";")
            .map { it.trim() }
            .filter { it.isNotEmpty() && !it.equals(SYSTEM_TOKEN, ignoreCase = true) && !it.startsWith("http") && !it.startsWith("tls") && !it.contains(":") }
            .filter { ipv4Regex.matchEntire(it)?.groupValues?.drop(1)?.all { p -> p.toInt() in 0..255 } == true }
            .distinct()
    }

    /** Extracts plain IPv6 DNS server literals. */
    fun parseIpv6Resolvers(raw: String): List<String> {
        if (isSystemDefault(raw)) return emptyList()
        return raw.split(",", " ", ";")
            .map { it.trim().removePrefix("[").removeSuffix("]") }
            .filter { it.contains(":") && !it.startsWith("http") && !it.startsWith("tls") && isNumericIp(it) }
            .distinct()
    }

    /**
     * Resolves the ordered list of DNS servers to use INSIDE an active VPN tunnel.
     * Private/ISP LAN resolvers cannot be reached across a remote VPN exit, so if the user
     * selected `"system"` (or left DNS empty), we use reliable public tunnel DNS (`1.1.1.1`, `9.9.9.9`)
     * routed strictly through the tunnel detour (never leaking to the local ISP).
     */
    fun resolveTunnelIpv4Dns(profileDns: String, fallback: String = DEFAULT_TUNNEL_DNS): List<String> {
        val explicit = parseIpv4Resolvers(profileDns)
        if (explicit.isNotEmpty()) return explicit
        return parseIpv4Resolvers(fallback).ifEmpty { listOf("1.1.1.1", "9.9.9.9") }
    }

    /**
     * Returns explicit bootstrap DNS resolver for resolving the VPN endpoint hostname on the
     * underlying physical network, or `null` to use Android's native OS/provider resolver
     * (`type: "local"` in sing-box).
     *
     * Never forces a global foreign resolver onto endpoint bootstrap (prevents hangs on
     * nationally isolated networks and preserves relay/Starlink bridge DNS).
     */
    fun resolveBootstrapIpv4(profile: VpnProfile): String? {
        if (isNumericIp(profile.server)) return null // Numeric endpoint bypasses DNS completely
        val explicit = parseIpv4Resolvers(profile.common.bootstrapDns).firstOrNull()
        return explicit // null -> native OS/provider resolver (type: "local")
    }
}
