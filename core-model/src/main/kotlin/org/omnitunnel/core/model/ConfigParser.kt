package org.omnitunnel.core.model

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.net.URI
import java.net.URLDecoder
import java.security.MessageDigest

enum class ImportStatus {
    IMPORTED,
    INCOMPLETE,
    DUPLICATE,
    SUBSCRIPTION_URL,
    INCOMPATIBLE,
    INVALID
}

data class ImportItem(
    val status: ImportStatus,
    val profile: VpnProfile? = null,
    val missingFields: Set<String> = emptySet(),
    val warnings: List<FieldError> = emptyList(),
    val subscriptionUrl: String? = null,
    val detectedFormat: String = "",
    val reasonEn: String = "",
    val reasonFa: String = ""
)

data class BatchImportResult(
    val items: List<ImportItem>
) {
    val imported: List<VpnProfile> get() = items.filter { it.status == ImportStatus.IMPORTED }.mapNotNull { it.profile }
    val incomplete: List<ImportItem> get() = items.filter { it.status == ImportStatus.INCOMPLETE }
    val duplicates: List<ImportItem> get() = items.filter { it.status == ImportStatus.DUPLICATE }
    val subscriptions: List<String> get() = items.filter { it.status == ImportStatus.SUBSCRIPTION_URL }.mapNotNull { it.subscriptionUrl }
    val incompatible: List<ImportItem> get() = items.filter { it.status == ImportStatus.INCOMPATIBLE }
    val invalid: List<ImportItem> get() = items.filter { it.status == ImportStatus.INVALID }
}

/**
 * Universal clipboard, file, URI, JSON, Base64, multi-line, subscription, and open NPV config parser.
 * Never logs raw credentials or clipboard contents.
 */
object ConfigParser {
    private val json = Json {
        ignoreUnknownKeys = true
        isLenient = true
    }

    /**
     * Computes a non-reversible SHA-256 deduplication fingerprint (never exposes raw secret).
     */
    fun fingerprint(p: VpnProfile): String {
        val secretPart = when (val c = p.config) {
            is VlessConfig -> "${c.uuid}|${c.transport}|${c.security}|${c.sni}|${c.path}|${c.serviceName}|${c.realityPublicKey}"
            is VmessConfig -> "${c.uuid}|${c.transport}|${c.security}|${c.sni}|${c.path}"
            is TrojanConfig -> "${c.password}|${c.transport}|${c.sni}|${c.path}"
            is ShadowsocksConfig -> "${c.method}|${c.password}"
            is Hysteria2Config -> "${c.password}|${c.sni}|${c.obfsType}"
            is TuicConfig -> "${c.uuid}|${c.password}|${c.sni}"
            is WireGuardConfig -> "${c.privateKey}|${c.peerPublicKey}|${c.address}"
            is OpenVpnConfig -> "${c.proto}|${c.username}|${c.caCertPem.take(64)}|${c.rawOvpn.length}"
            is OpenConnectConfig -> "${c.openConnectProtocol}|${c.urlPath}|${c.username}|${c.group}"
            is Ikev2Config -> "${c.authMethod}|${c.identity}|${c.username}"
            is SstpConfig -> "${c.username}|${c.sni}"
            is SshConfig -> "${c.username}|${c.authMethod}|${c.password.hashCode()}|${c.privateKeyPem.hashCode()}"
            is Socks5Config -> "${c.username}|${c.password}"
            is HttpProxyConfig -> "${c.useTls}|${c.username}|${c.password}"
            is MtprotoConfig -> c.secret.lowercase()
            is LegacySsrConfig -> "${c.method}|${c.ssrProtocol}|${c.obfs}|${c.password}"
            is LegacyL2tpConfig -> "${c.useIpsec}|${c.username}"
            is LegacyPptpConfig -> c.username
        }
        val raw = "${p.protocol.name}|${p.server.trim().lowercase()}|${p.port}|$secretPart"
        val digest = MessageDigest.getInstance("SHA-256").digest(raw.toByteArray(Charsets.UTF_8))
        return digest.joinToString("") { "%02x".format(it) }
    }

    /**
     * Parses arbitrary text (single URI, multi-line batch, Base64, JSON, WireGuard .conf,
     * OpenVPN .ovpn, Telegram proxy links, NPVO1/NPVT1, subscription URL) and deduplicates
     * against [existingProfiles].
     */
    fun parseFileBytes(
        bytes: ByteArray,
        fileName: String? = null,
        existingProfiles: List<VpnProfile> = emptyList()
    ): BatchImportResult {
        val maxFileBytes = 5 * 1024 * 1024
        val ext = fileName?.substringAfterLast('.', "")?.lowercase()?.let { if (fileName.contains('.')) ".$it" else "" }.orEmpty()
        val isNpvExt = ext in setOf(".npvt", ".npvs", ".npv4", ".inpv")

        if (bytes.isEmpty()) {
            return BatchImportResult(
                listOf(
                    ImportItem(
                        status = ImportStatus.INVALID,
                        detectedFormat = fileName ?: "file",
                        reasonEn = "Selected file is empty.",
                        reasonFa = "فایل انتخاب‌شده خالی است."
                    )
                )
            )
        }
        if (bytes.size > maxFileBytes) {
            return BatchImportResult(
                listOf(
                    ImportItem(
                        status = ImportStatus.INVALID,
                        detectedFormat = fileName ?: "file",
                        reasonEn = "File exceeds 5 MiB import limit.",
                        reasonFa = "حجم فایل از سقف ۵ مگابایت بیشتر است."
                    )
                )
            )
        }
        // Sniff content first: open UTF-8 JSON/NPVO1/URIs work even if saved with .npvs/.npvt extension.
        val decodedText = decodeStrictUtf8IfText(bytes)
        if (decodedText == null) {
            return BatchImportResult(
                listOf(
                    ImportItem(
                        status = if (isNpvExt) ImportStatus.INCOMPATIBLE else ImportStatus.INVALID,
                        detectedFormat = if (isNpvExt) "NPV Encrypted ($ext)" else (fileName ?: "binary"),
                        reasonEn = if (isNpvExt) {
                            "Encrypted/binary NPV Tunnel file ($ext) cannot be imported without bypassing proprietary encryption. Export an unprotected link (vless://, vmess://, trojan://, ss://, ssh://), Xray/sing-box JSON, or open NPVO1/NPVT1 config from the owner app."
                        } else {
                            "Binary file is not a supported UTF-8 text/JSON VPN configuration."
                        },
                        reasonFa = if (isNpvExt) {
                            "فایل رمزگذاری‌شده/باینری NPV Tunnel ($ext) بدون دور زدن رمزنگاری قابل ورود نیست. از داخل برنامه اصلی، لینک بدون رمز (vless://، vmess://، trojan://، ss://، ssh://)، JSON استاندارد Xray/sing-box یا خروجی باز NPVO1/NPVT1 دریافت کنید."
                        } else {
                            "فایل باینری است و قالب متنی/JSON پشتیبانی‌شده نیست."
                        }
                    )
                )
            )
        }
        return parseBatch(decodedText, existingProfiles)
    }

    private fun decodeStrictUtf8IfText(bytes: ByteArray): String? {
        val checkLen = minOf(bytes.size, 4096)
        var ctrl = 0
        for (i in 0 until checkLen) {
            val b = bytes[i].toInt() and 0xFF
            if (b == 0) return null
            if (b < 0x09 || b in 0x0E..0x1F) ctrl++
        }
        if (checkLen > 0 && ctrl.toDouble() / checkLen > 0.05) return null
        return runCatching {
            val decoder = Charsets.UTF_8.newDecoder()
                .onMalformedInput(java.nio.charset.CodingErrorAction.REPORT)
                .onUnmappableCharacter(java.nio.charset.CodingErrorAction.REPORT)
            decoder.decode(java.nio.ByteBuffer.wrap(bytes)).toString().trimStart('\uFEFF')
        }.getOrNull()
    }

    fun parseBatch(rawInput: String, existingProfiles: List<VpnProfile> = emptyList()): BatchImportResult {
        val text = rawInput.trimStart('\uFEFF').trim()
        if (text.isEmpty()) {
            return BatchImportResult(
                listOf(
                    ImportItem(
                        status = ImportStatus.INVALID,
                        detectedFormat = "empty",
                        reasonEn = "Clipboard is empty",
                        reasonFa = "محتوای کلیپ‌بورد خالی است"
                    )
                )
            )
        }

        val seen = existingProfiles.mapTo(mutableSetOf()) { fingerprint(it) }
        val results = mutableListOf<ImportItem>()

        // 0. Open NPVO1 / NPVT1 / NPVTSUB1 envelope check BEFORE encrypted rejection
        val npvEnvelope = tryParseNpvEnvelope(text)
        if (npvEnvelope != null) {
            npvEnvelope.forEach { results += finalizeOrPass(it, seen) }
            return BatchImportResult(results)
        }

        // 1. Encrypted proprietary NPV container detection (never falsely claim decryption!)
        if (isEncryptedNpvsContainer(text)) {
            results += encryptedNpvItem()
            return BatchImportResult(results)
        }

        // 2. WireGuard INI config (.conf)
        if (looksLikeWireGuardConf(text)) {
            results += finalizeItem(parseWireGuardConf(text), "WireGuard .conf", seen)
            return BatchImportResult(results)
        }

        // 3. OpenVPN .ovpn config
        if (looksLikeOpenVpn(text)) {
            results += finalizeItem(parseOpenVpn(text), "OpenVPN .ovpn", seen)
            return BatchImportResult(results)
        }

        // 4. JSON (sing-box, Xray/V2Ray, NPVO1)
        if (text.startsWith("{") || text.startsWith("[")) {
            val jsonItems = parseJsonConfig(text)
            if (jsonItems.isNotEmpty()) {
                jsonItems.forEach { results += finalizeOrPass(it, seen) }
                return BatchImportResult(results)
            }
        }

        // 5. Try decoding whole Base64 subscription/profile blob if it has no URI scheme
        val candidateText = if (!text.contains("://") && !text.startsWith("npvt", true) && !text.startsWith("npvs", true) && looksLikeBase64(text)) {
            decodeBase64Flexible(text) ?: text
        } else {
            text
        }

        // 6. Plaintext NPV envelope after whole-blob Base64 decode
        val nestedNpv = tryParseNpvEnvelope(candidateText)
        if (nestedNpv != null) {
            nestedNpv.forEach { results += finalizeOrPass(it, seen) }
            return BatchImportResult(results)
        }

        // 7. Process line by line (handles multi-line batch, comments, subscriptions, mixed protocols)
        val lines = candidateText
            .lineSequence()
            .map { it.trim() }
            .filter { it.isNotEmpty() && !it.startsWith("#") && !it.startsWith("//") }
            .toList()

        if (lines.isEmpty()) {
            results += ImportItem(
                status = ImportStatus.INVALID,
                detectedFormat = "empty",
                reasonEn = "No configuration entries found",
                reasonFa = "هیچ کانفیگی یافت نشد"
            )
            return BatchImportResult(results)
        }

        for (line in lines) {
            val lineNpv = tryParseNpvEnvelope(line)
            if (lineNpv != null) {
                lineNpv.forEach { results += finalizeOrPass(it, seen) }
                continue
            }
            if (looksLikeBase64(line) && !line.contains("://") && !line.startsWith("npvs", true)) {
                val decoded = decodeBase64Flexible(line)
                if (decoded != null && (decoded.contains("://") || decoded.trimStart().startsWith("{") || decoded.trimStart().startsWith("["))) {
                    val nested = parseBatch(decoded, emptyList()).items
                    nested.forEach { results += finalizeOrPass(it, seen) }
                    continue
                }
            }
            val parsed = parseSingleEntry(line)
            results += finalizeOrPass(parsed, seen)
        }

        return BatchImportResult(results)
    }

    private fun encryptedNpvItem(extLabel: String = ".npvt/.npvs/.npv4/.inpv/npvs1:"): ImportItem = ImportItem(
        status = ImportStatus.INCOMPATIBLE,
        detectedFormat = "NPV Encrypted ($extLabel)",
        reasonEn = "Encrypted proprietary NPV Tunnel container ($extLabel) has no public specification and requires its authorized app/key. Export an unprotected link (vless://, vmess://, trojan://, ss://, ssh://) or Xray/sing-box JSON from the owner app.",
        reasonFa = "فایل یا رشته رمزگذاری‌شده اختصاصی NPV Tunnel ($extLabel) بدون دور زدن رمزنگاری قابل ورود نیست. از داخل برنامه اصلی لینک بدون رمز (vless://، vmess://، trojan://، ss://، ssh://) یا JSON استاندارد Xray/sing-box خروجی بگیرید."
    )

    private fun tryParseNpvEnvelope(input: String): List<ImportItem>? {
        val trimmed = input.trimStart('\uFEFF').trim()
        val payload = when {
            trimmed.startsWith("NPVO1:", ignoreCase = true) -> trimmed.substring(6).trim()
            trimmed.startsWith("NPVT1:", ignoreCase = true) -> trimmed.substring(6).trim()
            trimmed.startsWith("NPVTSUB1:", ignoreCase = true) -> trimmed.substring(9).trim()
            trimmed.startsWith("NPVT1 ", ignoreCase = true) || trimmed.startsWith("NPVT1\n", ignoreCase = true) || trimmed.startsWith("NPVT1\r", ignoreCase = true) -> trimmed.substring(5).trim()
            trimmed.startsWith("NPVTSUB1 ", ignoreCase = true) || trimmed.startsWith("NPVTSUB1\n", ignoreCase = true) || trimmed.startsWith("NPVTSUB1\r", ignoreCase = true) -> trimmed.substring(8).trim()
            else -> return null
        }

        if (payload.isEmpty()) {
            return listOf(encryptedNpvItem("empty NPV envelope"))
        }
        if (payload.startsWith("{") || payload.startsWith("[")) {
            val items = parseJsonConfig(payload)
            if (items.isNotEmpty()) return items
        }
        if (payload.contains("://")) {
            val extracted = extractUrisFromText(payload)
            if (extracted.isNotEmpty()) {
                return extracted.map { parseSingleEntry(it) }
            }
        }
        val decoded = decodeBase64Flexible(payload)?.trimStart('\uFEFF')?.trim()
        if (!decoded.isNullOrEmpty()) {
            if (decoded.startsWith("{") || decoded.startsWith("[")) {
                val items = parseJsonConfig(decoded)
                if (items.isNotEmpty()) return items
            }
            if (decoded.contains("://")) {
                return parseBatch(decoded, emptyList()).items
            }
        }
        return listOf(encryptedNpvItem("NPVT1/NPVO1"))
    }

    private fun finalizeOrPass(item: ImportItem, seen: MutableSet<String>): ImportItem {
        val profile = item.profile ?: return item
        if (item.status == ImportStatus.INVALID || item.status == ImportStatus.INCOMPATIBLE) return item
        val fp = fingerprint(profile)
        if (!seen.add(fp)) {
            return item.copy(
                status = ImportStatus.DUPLICATE,
                reasonEn = "Duplicate profile skipped (${profile.protocol.shortBadge} ${profile.server}:${profile.port})",
                reasonFa = "کانفیگ تکراری نادیده گرفته شد (${profile.protocol.shortBadge} ${profile.server}:${profile.port})"
            )
        }
        return item
    }

    private fun finalizeItem(profile: VpnProfile, format: String, seen: MutableSet<String>): ImportItem {
        val validation = ConfigValidator.validate(profile)
        val item = if (!validation.isValid) {
            if (validation.errors.all { it.code == ValidationErrorCode.REQUIRED }) {
                ImportItem(
                    status = ImportStatus.INCOMPLETE,
                    profile = profile,
                    missingFields = validation.missingFields,
                    warnings = validation.warnings,
                    detectedFormat = format,
                    reasonEn = "Missing required fields: ${validation.missingFields.joinToString(", ")}",
                    reasonFa = "فیلدهای ضروری ناقص هستند: ${validation.missingFields.joinToString("، ")}"
                )
            } else {
                ImportItem(
                    status = ImportStatus.INVALID,
                    profile = profile,
                    missingFields = validation.missingFields,
                    warnings = validation.warnings,
                    detectedFormat = format,
                    reasonEn = validation.errors.joinToString("; ") { it.messageEn },
                    reasonFa = validation.errors.joinToString("؛ ") { it.messageFa }
                )
            }
        } else {
            ImportItem(
                status = ImportStatus.IMPORTED,
                profile = profile,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = "Detected ${profile.protocol.displayName}",
                reasonFa = "تشخیص داده‌شده: ${profile.protocol.displayName}"
            )
        }
        return finalizeOrPass(item, seen)
    }

    private fun parseSingleEntry(raw: String): ImportItem {
        val trimmed = raw.trim()
        if (isEncryptedNpvsContainer(trimmed)) {
            return encryptedNpvItem()
        }
        val lower = trimmed.lowercase()
        val profileResult = runCatching {
            when {
                lower.startsWith("vless://") -> parseVlessUri(raw) to "vless://"
                lower.startsWith("vmess://") -> parseVmessUri(raw) to "vmess://"
                lower.startsWith("trojan://") -> parseTrojanUri(raw) to "trojan://"
                lower.startsWith("ss://") -> parseShadowsocksUri(raw) to "ss://"
                lower.startsWith("ssr://") -> parseSsrUri(raw) to "ssr://"
                lower.startsWith("hy2://") || lower.startsWith("hysteria2://") -> parseHysteria2Uri(raw) to "hy2://"
                lower.startsWith("tuic://") -> parseTuicUri(raw) to "tuic://"
                lower.startsWith("wg://") || lower.startsWith("wireguard://") -> parseWireGuardUri(raw) to "wg://"
                lower.startsWith("ssh://") -> parseSshUri(raw) to "ssh://"
                lower.startsWith("t.me/proxy") || lower.startsWith("https://t.me/proxy") || lower.startsWith("http://t.me/proxy") || lower.startsWith("tg://proxy") ->
                    parseTelegramMtprotoUri(raw) to "Telegram MTProto"
                lower.startsWith("t.me/socks") || lower.startsWith("https://t.me/socks") || lower.startsWith("http://t.me/socks") || lower.startsWith("tg://socks") ->
                    parseTelegramSocksUri(raw) to "Telegram SOCKS5"
                lower.startsWith("socks://") || lower.startsWith("socks5://") || lower.startsWith("socks5h://") ->
                    parseSocks5Uri(raw) to "socks5://"
                lower.startsWith("sstp://") -> parseSstpUri(raw) to "sstp://"
                lower.startsWith("ikev2://") -> parseIkev2Uri(raw) to "ikev2://"
                lower.startsWith("openconnect://") || lower.startsWith("anyconnect://") || lower.startsWith("oc://") ->
                    parseOpenConnectUri(raw) to "openconnect://"
                lower.startsWith("ovpn://") || lower.startsWith("openvpn://") -> parseOpenVpnUri(raw) to "ovpn://"
                lower.startsWith("l2tp://") || lower.startsWith("l2tp-ipsec://") -> parseL2tpUri(raw) to "l2tp://"
                lower.startsWith("pptp://") -> parsePptpUri(raw) to "pptp://"
                lower.startsWith("http://") || lower.startsWith("https://") -> {
                    val uri = safeUri(raw)
                    val isLikelyProxy = uri != null && !uri.userInfo.isNullOrBlank()
                    if (isLikelyProxy) {
                        parseHttpProxyUri(raw) to "http(s):// proxy"
                    } else if (uri != null && !uri.host.isNullOrBlank()) {
                        return ImportItem(
                            status = ImportStatus.SUBSCRIPTION_URL,
                            subscriptionUrl = raw,
                            detectedFormat = "Subscription URL",
                            reasonEn = "Detected HTTPS/HTTP subscription URL (or HTTP proxy if credentials are needed)",
                            reasonFa = "لینک اشتراک (Subscription) تشخیص داده شد"
                        )
                    } else {
                        return invalidItem("URL", "Malformed HTTP/HTTPS URL", "آدرس HTTP/HTTPS نامعتبر است")
                    }
                }
                else -> {
                    // Bare host:port shorthand for manual SOCKS5/HTTP? Report clearly without guessing blindly!
                    val hostPortMatch = Regex("""^([a-zA-Z0-9.\[\]-]+):(\d{1,5})(?::([^:\s]+):([^\s]+))?$""").matchEntire(raw)
                    if (hostPortMatch != null) {
                        val host = hostPortMatch.groupValues[1]
                        val port = hostPortMatch.groupValues[2].toIntOrNull() ?: 1080
                        val user = hostPortMatch.groupValues[3]
                        val pass = hostPortMatch.groupValues[4]
                        VpnProfile(
                            name = "SOCKS5 $host:$port",
                            protocol = ProtocolType.SOCKS5,
                            server = host,
                            port = port,
                            config = Socks5Config(username = user, password = pass)
                        ) to "host:port (SOCKS5)"
                    } else {
                        return invalidItem(
                            "Unknown",
                            "Unrecognized config format or URI scheme",
                            "فرمت کانفیگ یا نوع پروتکل شناسایی نشد"
                        )
                    }
                }
            }
        }

        val (profile, format) = profileResult.getOrElse { ex ->
            return invalidItem(
                raw.substringBefore("://", "unknown").take(16),
                "Parse error: ${LogRedactor.redact(ex.message ?: "invalid format")}",
                "خطا در تجزیه کانفیگ: ${LogRedactor.redact(ex.message ?: "فرمت نامعتبر")}"
            )
        }

        val validation = ConfigValidator.validate(profile)
        return when {
            profile.protocol == ProtocolType.SHADOWSOCKSR -> ImportItem(
                status = ImportStatus.INCOMPATIBLE,
                profile = profile,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = "ShadowsocksR is deprecated and unsupported by modern maintained engines (sing-box / Xray).",
                reasonFa = "پروتکل ShadowsocksR قدیمی و متوقف شده است و در هسته‌های مدرن پشتیبانی نمی‌شود."
            )
            profile.protocol == ProtocolType.PPTP -> ImportItem(
                status = if (validation.errors.any { it.code == ValidationErrorCode.REQUIRED }) ImportStatus.INCOMPLETE else ImportStatus.INCOMPATIBLE,
                profile = profile,
                missingFields = validation.missingFields,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = "PPTP is insecure (broken MS-CHAPv2/RC4) and removed in Android 12+; saved as legacy warning only.",
                reasonFa = "پروتکل PPTP ناامن است و از اندروید ۱۲ حذف شده است؛ فقط جهت نمایش هشدار و ویرایش شناسایی شد."
            )
            profile.protocol == ProtocolType.L2TP || profile.protocol == ProtocolType.L2TP_IPSEC -> ImportItem(
                status = if (validation.errors.any { it.code == ValidationErrorCode.REQUIRED }) ImportStatus.INCOMPLETE else ImportStatus.INCOMPATIBLE,
                profile = profile,
                missingFields = validation.missingFields,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = "L2TP/IPsec was removed in Android 12+ and cannot run via unrooted VpnService.",
                reasonFa = "پروتکل L2TP/IPsec از اندروید ۱۲ حذف شده و بدون دسترسی Root قابل اجرا نیست."
            )
            !validation.isValid && validation.errors.all { it.code == ValidationErrorCode.REQUIRED } -> ImportItem(
                status = ImportStatus.INCOMPLETE,
                profile = profile,
                missingFields = validation.missingFields,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = "Missing fields: ${validation.missingFields.joinToString(", ")}",
                reasonFa = "فیلدهای ناقص: ${validation.missingFields.joinToString("، ")}"
            )
            !validation.isValid -> ImportItem(
                status = ImportStatus.INVALID,
                profile = profile,
                missingFields = validation.missingFields,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = validation.errors.joinToString("; ") { it.messageEn },
                reasonFa = validation.errors.joinToString("؛ ") { it.messageFa }
            )
            else -> ImportItem(
                status = ImportStatus.IMPORTED,
                profile = profile,
                warnings = validation.warnings,
                detectedFormat = format,
                reasonEn = "Parsed ${profile.protocol.displayName}",
                reasonFa = "استخراج موفق ${profile.protocol.displayName}"
            )
        }
    }

    private fun parseVlessUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 443
        val remark = decodeUrl(u.rawFragment).ifBlank { "VLESS $host" }
        val security = when (q["security"]?.lowercase()) {
            "reality" -> SecurityType.REALITY
            "none", "" -> SecurityType.NONE
            else -> SecurityType.TLS
        }
        val transport = parseTransport(q["type"] ?: q["net"] ?: "tcp")
        val fp = TlsFingerprint.entries.firstOrNull { it.id == q["fp"]?.lowercase() } ?: TlsFingerprint.CHROME
        val xhttp = transport == TransportType.XHTTP
        val kcp = transport == TransportType.KCP
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.VLESS,
            server = host,
            port = port,
            config = VlessConfig(
                uuid = decodeUrl(u.rawUserInfo),
                flow = q["flow"].orEmpty(),
                encryption = q["encryption"].orEmpty().ifBlank { "none" },
                transport = transport,
                security = security,
                sni = q["sni"].orEmpty().ifBlank { q["peer"].orEmpty() },
                alpn = q["alpn"].orEmpty(),
                fingerprint = fp,
                allowInsecure = q["allowInsecure"] == "1" || q["insecure"] == "1",
                realityPublicKey = q["pbk"].orEmpty(),
                realityShortId = q["sid"].orEmpty(),
                realitySpiderX = q["spx"].orEmpty(),
                host = q["host"].orEmpty(),
                path = q["path"].orEmpty(),
                serviceName = q["serviceName"].orEmpty(),
                xhttpMode = q["mode"].orEmpty().ifBlank { "auto" },
                kcpSeed = q["seed"].orEmpty(),
                kcpHeaderType = q["headerType"].orEmpty().ifBlank { "none" },
                preferXrayCore = xhttp || kcp
            )
        )
    }

    private fun parseVmessUri(raw: String): VpnProfile {
        val b64 = raw.substringAfter("vmess://").substringBefore("#").trim()
        val decoded = decodeBase64Flexible(b64) ?: throw IllegalArgumentException("Invalid Base64 VMess payload")
        val obj = json.parseToJsonElement(decoded).jsonObject
        val host = obj.str("add")
        val port = obj.int("port") ?: 443
        val remark = obj.str("ps").ifBlank { "VMess $host" }
        val net = obj.str("net").ifBlank { "tcp" }
        val transport = parseTransport(net)
        val tlsStr = obj.str("tls").lowercase()
        val security = if (tlsStr == "tls") SecurityType.TLS else SecurityType.NONE
        val fp = TlsFingerprint.entries.firstOrNull { it.id == obj.str("fp").lowercase() } ?: TlsFingerprint.CHROME
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.VMESS,
            server = host,
            port = port,
            config = VmessConfig(
                uuid = obj.str("id"),
                alterId = obj.int("aid") ?: 0,
                cipher = obj.str("scy").ifBlank { "auto" },
                transport = transport,
                security = security,
                sni = obj.str("sni"),
                alpn = obj.str("alpn"),
                fingerprint = fp,
                host = obj.str("host"),
                path = obj.str("path"),
                serviceName = if (transport == TransportType.GRPC) obj.str("path") else "",
                kcpHeaderType = if (transport == TransportType.KCP) obj.str("type").ifBlank { "none" } else "none",
                preferXrayCore = transport == TransportType.KCP || transport == TransportType.XHTTP
            )
        )
    }

    private fun parseTrojanUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 443
        val remark = decodeUrl(u.rawFragment).ifBlank { "Trojan $host" }
        val security = when (q["security"]?.lowercase()) {
            "reality" -> SecurityType.REALITY
            "none" -> SecurityType.NONE
            else -> SecurityType.TLS
        }
        val fp = TlsFingerprint.entries.firstOrNull { it.id == q["fp"]?.lowercase() } ?: TlsFingerprint.CHROME
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.TROJAN,
            server = host,
            port = port,
            config = TrojanConfig(
                password = decodeUrl(u.rawUserInfo),
                transport = parseTransport(q["type"] ?: "tcp"),
                security = security,
                sni = q["sni"].orEmpty().ifBlank { q["peer"].orEmpty() },
                alpn = q["alpn"].orEmpty(),
                fingerprint = fp,
                allowInsecure = q["allowInsecure"] == "1" || q["insecure"] == "1",
                realityPublicKey = q["pbk"].orEmpty(),
                realityShortId = q["sid"].orEmpty(),
                host = q["host"].orEmpty(),
                path = q["path"].orEmpty(),
                serviceName = q["serviceName"].orEmpty()
            )
        )
    }

    private fun parseShadowsocksUri(raw: String): VpnProfile {
        val withoutScheme = raw.substringAfter("ss://")
        val remark = if (withoutScheme.contains("#")) decodeUrl(withoutScheme.substringAfterLast("#")) else ""
        val body = withoutScheme.substringBefore("#")
        val queryPart = if (body.contains("?")) body.substringAfter("?") else ""
        val q = parseQuery(queryPart)
        val main = body.substringBefore("?")

        val (method, password, host, port) = if (main.contains("@")) {
            val userInfoRaw = main.substringBeforeLast("@")
            val hostPortRaw = main.substringAfterLast("@")
            val decodedUserInfo = if (userInfoRaw.contains(":")) decodeUrl(userInfoRaw) else decodeBase64Flexible(userInfoRaw) ?: decodeUrl(userInfoRaw)
            val m = decodedUserInfo.substringBefore(":")
            val p = decodedUserInfo.substringAfter(":", "")
            val (h, prt) = splitHostPort(hostPortRaw, 8388)
            listOf(m, p, h, prt.toString())
        } else {
            val decoded = decodeBase64Flexible(main) ?: throw IllegalArgumentException("Invalid Shadowsocks Base64")
            val userInfo = decoded.substringBeforeLast("@")
            val hostPort = decoded.substringAfterLast("@")
            val m = userInfo.substringBefore(":")
            val p = userInfo.substringAfter(":", "")
            val (h, prt) = splitHostPort(hostPort, 8388)
            listOf(m, p, h, prt.toString())
        }
        val pluginRaw = q["plugin"].orEmpty()
        val pluginName = pluginRaw.substringBefore(";")
        val pluginOpts = if (pluginRaw.contains(";")) pluginRaw.substringAfter(";") else ""
        return VpnProfile(
            name = remark.ifBlank { "SS $host" },
            protocol = ProtocolType.SHADOWSOCKS,
            server = cleanHost(host),
            port = port.toIntOrNull() ?: 8388,
            config = ShadowsocksConfig(
                method = method,
                password = password,
                plugin = pluginName,
                pluginOpts = pluginOpts,
                udpOverTcp = q["uot"] == "1"
            )
        )
    }

    private fun parseSsrUri(raw: String): VpnProfile {
        val decoded = decodeBase64Flexible(raw.substringAfter("ssr://").trim())
            ?: throw IllegalArgumentException("Invalid SSR Base64 payload")
        val main = decoded.substringBefore("/?")
        val query = decoded.substringAfter("/?", "")
        val q = parseQuery(query)
        val parts = main.split(":")
        if (parts.size < 6) throw IllegalArgumentException("Invalid SSR structure")
        val host = parts[0]
        val port = parts[1].toIntOrNull() ?: 8388
        val proto = parts[2]
        val method = parts[3]
        val obfs = parts[4]
        val pass = decodeBase64Flexible(parts[5]) ?: parts[5]
        val remark = q["remarks"]?.let { decodeBase64Flexible(it) }.orEmpty().ifBlank { "SSR $host" }
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.SHADOWSOCKSR,
            server = host,
            port = port,
            config = LegacySsrConfig(
                password = pass,
                method = method,
                ssrProtocol = proto,
                ssrProtocolParam = q["protoparam"]?.let { decodeBase64Flexible(it) }.orEmpty(),
                obfs = obfs,
                obfsParam = q["obfsparam"]?.let { decodeBase64Flexible(it) }.orEmpty()
            )
        )
    }

    private fun parseHysteria2Uri(raw: String): VpnProfile {
        val normalized = raw.replaceFirst(Regex("^hy2://", RegexOption.IGNORE_CASE), "hysteria2://")
        val u = requireUri(normalized)
        val q = parseQuery(u.rawQuery)
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 443
        val remark = decodeUrl(u.rawFragment).ifBlank { "Hysteria2 $host" }
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.HYSTERIA2,
            server = host,
            port = port,
            config = Hysteria2Config(
                password = decodeUrl(u.rawUserInfo),
                sni = q["sni"].orEmpty(),
                alpn = q["alpn"].orEmpty().ifBlank { "h3" },
                allowInsecure = q["insecure"] == "1" || q["allowInsecure"] == "1",
                obfsType = q["obfs"].orEmpty(),
                obfsPassword = q["obfs-password"].orEmpty(),
                upMbps = q["upmbps"]?.toIntOrNull() ?: 0,
                downMbps = q["downmbps"]?.toIntOrNull() ?: 0,
                portHopping = q["mport"].orEmpty()
            )
        )
    }

    private fun parseTuicUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val uuid = userInfo.substringBefore(":")
        val pass = userInfo.substringAfter(":", "")
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 443
        val remark = decodeUrl(u.rawFragment).ifBlank { "TUIC $host" }
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.TUIC,
            server = host,
            port = port,
            config = TuicConfig(
                uuid = uuid,
                password = pass,
                sni = q["sni"].orEmpty(),
                alpn = q["alpn"].orEmpty().ifBlank { "h3" },
                allowInsecure = q["allow_insecure"] == "1" || q["insecure"] == "1",
                congestionControl = q["congestion_control"].orEmpty().ifBlank { "bbr" },
                udpRelayMode = q["udp_relay_mode"].orEmpty().ifBlank { "native" },
                zeroRttHandshake = q["reduce_rtt"] == "1"
            )
        )
    }

    private fun parseWireGuardUri(raw: String): VpnProfile {
        val normalized = raw.replaceFirst(Regex("^wg://", RegexOption.IGNORE_CASE), "wireguard://")
        val u = requireUri(normalized)
        val q = parseQuery(u.rawQuery)
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 51820
        val remark = decodeUrl(u.rawFragment).ifBlank { "WireGuard $host" }
        val mtu = q["mtu"]?.toIntOrNull() ?: 1420
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.WIREGUARD,
            server = host,
            port = port,
            common = CommonSettings(mtu = mtu, dnsServers = q["dns"].orEmpty().ifBlank { "1.1.1.1" }),
            config = WireGuardConfig(
                privateKey = decodeUrl(u.rawUserInfo).ifBlank { q["privateKey"].orEmpty() },
                address = q["address"].orEmpty().ifBlank { "10.0.0.2/32" },
                peerPublicKey = q["publickey"].orEmpty().ifBlank { q["publicKey"].orEmpty() },
                presharedKey = q["presharedkey"].orEmpty().ifBlank { q["psk"].orEmpty() },
                allowedIps = q["allowedIps"].orEmpty().ifBlank { "0.0.0.0/0,::/0" },
                persistentKeepalive = q["keepalive"]?.toIntOrNull() ?: 25,
                reservedBytes = q["reserved"].orEmpty()
            )
        )
    }

    private fun parseSshUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val username = userInfo.substringBefore(":")
        val password = userInfo.substringAfter(":", "")
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 22
        val remark = decodeUrl(u.rawFragment).ifBlank { "SSH $host" }
        val privKey = q["privateKey"]?.let { decodeBase64Flexible(it) ?: it }.orEmpty()
        return VpnProfile(
            name = remark,
            protocol = ProtocolType.SSH,
            server = host,
            port = port,
            config = SshConfig(
                username = username,
                authMethod = if (privKey.isNotBlank()) SshAuthMethod.PRIVATE_KEY else SshAuthMethod.PASSWORD,
                password = password,
                privateKeyPem = privKey,
                keyPassphrase = q["passphrase"].orEmpty(),
                expectedHostKeyFingerprint = q["hostKey"].orEmpty(),
                sniOverTls = q["sni"].orEmpty().isNotBlank(),
                sniHost = q["sni"].orEmpty(),
                customPayload = q["payload"].orEmpty()
            )
        )
    }

    private fun parseTelegramMtprotoUri(raw: String): VpnProfile {
        val normalized = when {
            raw.startsWith("t.me/", true) -> "https://$raw"
            else -> raw
        }
        val u = requireUri(normalized)
        val q = parseQuery(u.rawQuery)
        val server = cleanHost(q["server"].orEmpty())
        val port = q["port"]?.toIntOrNull() ?: 443
        val secret = q["secret"].orEmpty().trim()
        val parsedSecret = ConfigValidator.parseMtprotoSecret(secret)
        val remark = decodeUrl(u.rawFragment).ifBlank { "MTProto $server" }
        return VpnProfile(
            name = remark,
            group = "Telegram",
            protocol = ProtocolType.MTPROTO,
            server = server,
            port = port,
            config = MtprotoConfig(
                secret = secret,
                secretType = parsedSecret?.first.orEmpty(),
                fakeTlsDomain = parsedSecret?.second.orEmpty()
            )
        )
    }

    private fun parseTelegramSocksUri(raw: String): VpnProfile {
        val normalized = when {
            raw.startsWith("t.me/", true) -> "https://$raw"
            else -> raw
        }
        val u = requireUri(normalized)
        val q = parseQuery(u.rawQuery)
        val server = cleanHost(q["server"].orEmpty())
        val port = q["port"]?.toIntOrNull() ?: 1080
        val remark = decodeUrl(u.rawFragment).ifBlank { "SOCKS5 $server" }
        return VpnProfile(
            name = remark,
            group = "Proxies",
            protocol = ProtocolType.SOCKS5,
            server = server,
            port = port,
            config = Socks5Config(
                username = q["user"].orEmpty().ifBlank { q["username"].orEmpty() },
                password = q["pass"].orEmpty().ifBlank { q["password"].orEmpty() },
                enableUdp = true
            )
        )
    }

    private fun parseSocks5Uri(raw: String): VpnProfile {
        val normalized = raw
            .replaceFirst(Regex("^socks5h://", RegexOption.IGNORE_CASE), "socks5://")
            .replaceFirst(Regex("^socks://", RegexOption.IGNORE_CASE), "socks5://")
        val u = requireUri(normalized)
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else 1080
        val userInfoRaw = u.rawUserInfo.orEmpty()
        val (user, pass) = if (userInfoRaw.isNotEmpty()) {
            val decoded = if (userInfoRaw.contains(":") || userInfoRaw.contains("%3A", true)) {
                decodeUrl(userInfoRaw)
            } else {
                decodeBase64Flexible(userInfoRaw) ?: decodeUrl(userInfoRaw)
            }
            decoded.substringBefore(":") to decoded.substringAfter(":", "")
        } else "" to ""
        val q = parseQuery(u.rawQuery)
        val remark = decodeUrl(u.rawFragment).ifBlank { "SOCKS5 $host" }
        return VpnProfile(
            name = remark,
            group = "Proxies",
            protocol = ProtocolType.SOCKS5,
            server = host,
            port = port,
            config = Socks5Config(
                username = user.ifBlank { q["user"].orEmpty() },
                password = pass.ifBlank { q["pass"].orEmpty() },
                enableUdp = q["udp"] != "0"
            )
        )
    }

    private fun parseHttpProxyUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val isHttps = u.scheme.equals("https", ignoreCase = true)
        val host = cleanHost(u.host)
        val port = if (u.port > 0) u.port else if (isHttps) 443 else 8080
        val userInfo = decodeUrl(u.rawUserInfo)
        val remark = decodeUrl(u.rawFragment).ifBlank { "HTTP $host" }
        return VpnProfile(
            name = remark,
            group = "Proxies",
            protocol = ProtocolType.HTTP_PROXY,
            server = host,
            port = port,
            config = HttpProxyConfig(
                username = userInfo.substringBefore(":"),
                password = userInfo.substringAfter(":", ""),
                useTls = isHttps,
                sni = if (isHttps) host else ""
            )
        )
    }

    private fun parseSstpUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val host = cleanHost(u.host)
        return VpnProfile(
            name = decodeUrl(u.rawFragment).ifBlank { "SSTP $host" },
            protocol = ProtocolType.SSTP,
            server = host,
            port = if (u.port > 0) u.port else 443,
            config = SstpConfig(
                username = userInfo.substringBefore(":").ifBlank { q["user"].orEmpty() },
                password = userInfo.substringAfter(":", "").ifBlank { q["pass"].orEmpty() },
                sni = q["sni"].orEmpty().ifBlank { host }
            )
        )
    }

    private fun parseIkev2Uri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val host = cleanHost(u.host)
        val auth = when (q["auth"]?.lowercase()) {
            "psk" -> Ikev2AuthMethod.PSK
            "cert", "certificate" -> Ikev2AuthMethod.CERTIFICATE
            else -> Ikev2AuthMethod.EAP_USERNAME_PASSWORD
        }
        return VpnProfile(
            name = decodeUrl(u.rawFragment).ifBlank { "IKEv2 $host" },
            protocol = ProtocolType.IKEV2_IPSEC,
            server = host,
            port = if (u.port > 0) u.port else 500,
            config = Ikev2Config(
                authMethod = auth,
                identity = q["identity"].orEmpty().ifBlank { host },
                username = userInfo.substringBefore(":").ifBlank { q["user"].orEmpty() },
                password = userInfo.substringAfter(":", "").ifBlank { q["pass"].orEmpty() },
                presharedKey = q["psk"].orEmpty()
            )
        )
    }

    private fun parseOpenConnectUri(raw: String): VpnProfile {
        val norm = raw
            .replaceFirst(Regex("^(anyconnect|oc)://", RegexOption.IGNORE_CASE), "openconnect://")
        val u = requireUri(norm)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val host = cleanHost(u.host)
        val ocProto = OpenConnectProtocol.entries.firstOrNull { it.id == q["protocol"]?.lowercase() }
            ?: OpenConnectProtocol.ANYCONNECT
        return VpnProfile(
            name = decodeUrl(u.rawFragment).ifBlank { "OpenConnect $host" },
            protocol = ProtocolType.OPENCONNECT,
            server = host,
            port = if (u.port > 0) u.port else 443,
            config = OpenConnectConfig(
                openConnectProtocol = ocProto,
                urlPath = u.rawPath.orEmpty().trimStart('/'),
                group = q["group"].orEmpty(),
                username = userInfo.substringBefore(":").ifBlank { q["user"].orEmpty() },
                password = userInfo.substringAfter(":", "").ifBlank { q["pass"].orEmpty() },
                serverCertPinSha256 = q["servercert"].orEmpty()
            )
        )
    }

    private fun parseOpenVpnUri(raw: String): VpnProfile {
        val norm = raw.replaceFirst(Regex("^openvpn://", RegexOption.IGNORE_CASE), "ovpn://")
        val u = requireUri(norm)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val host = cleanHost(u.host)
        return VpnProfile(
            name = decodeUrl(u.rawFragment).ifBlank { "OpenVPN $host" },
            protocol = ProtocolType.OPENVPN,
            server = host,
            port = if (u.port > 0) u.port else 1194,
            config = OpenVpnConfig(
                proto = q["proto"].orEmpty().ifBlank { "udp" }.lowercase(),
                username = userInfo.substringBefore(":").ifBlank { q["user"].orEmpty() },
                password = userInfo.substringAfter(":", "").ifBlank { q["pass"].orEmpty() }
            )
        )
    }

    private fun parseL2tpUri(raw: String): VpnProfile {
        val useIpsec = raw.startsWith("l2tp-ipsec://", true) || raw.contains("psk=", true)
        val norm = raw.replaceFirst(Regex("^l2tp-ipsec://", RegexOption.IGNORE_CASE), "l2tp://")
        val u = requireUri(norm)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val host = cleanHost(u.host)
        return VpnProfile(
            name = decodeUrl(u.rawFragment).ifBlank { if (useIpsec) "L2TP/IPsec $host" else "L2TP $host" },
            protocol = if (useIpsec) ProtocolType.L2TP_IPSEC else ProtocolType.L2TP,
            server = host,
            port = if (u.port > 0) u.port else 1701,
            config = LegacyL2tpConfig(
                username = userInfo.substringBefore(":").ifBlank { q["user"].orEmpty() },
                password = userInfo.substringAfter(":", "").ifBlank { q["pass"].orEmpty() },
                ipsecPsk = q["psk"].orEmpty(),
                useIpsec = useIpsec
            )
        )
    }

    private fun parsePptpUri(raw: String): VpnProfile {
        val u = requireUri(raw)
        val q = parseQuery(u.rawQuery)
        val userInfo = decodeUrl(u.rawUserInfo)
        val host = cleanHost(u.host)
        return VpnProfile(
            name = decodeUrl(u.rawFragment).ifBlank { "PPTP $host" },
            protocol = ProtocolType.PPTP,
            server = host,
            port = if (u.port > 0) u.port else 1723,
            config = LegacyPptpConfig(
                username = userInfo.substringBefore(":").ifBlank { q["user"].orEmpty() },
                password = userInfo.substringAfter(":", "").ifBlank { q["pass"].orEmpty() }
            )
        )
    }

    fun parseWireGuardConf(text: String, defaultName: String = "WireGuard Profile"): VpnProfile {
        var section = ""
        var privateKey = ""
        var address = "10.0.0.2/32"
        var dns = "1.1.1.1"
        var mtu = 1420
        var peerPub = ""
        var psk = ""
        var allowedIps = "0.0.0.0/0,::/0"
        var endpoint = ""
        var keepalive = 25

        for (rawLine in text.lineSequence()) {
            val line = rawLine.substringBefore("#").trim()
            if (line.isEmpty()) continue
            if (line.startsWith("[") && line.endsWith("]")) {
                section = line.lowercase()
                continue
            }
            val eqIdx = line.indexOf('=')
            if (eqIdx <= 0) continue
            val k = line.substring(0, eqIdx).trim().lowercase()
            val v = line.substring(eqIdx + 1).trim()
            when (section) {
                "[interface]" -> when (k) {
                    "privatekey" -> privateKey = v
                    "address" -> address = v
                    "dns" -> dns = v
                    "mtu" -> mtu = v.toIntOrNull() ?: 1420
                }
                "[peer]" -> when (k) {
                    "publickey" -> peerPub = v
                    "presharedkey" -> psk = v
                    "allowedips" -> allowedIps = v
                    "endpoint" -> endpoint = v
                    "persistentkeepalive" -> keepalive = v.toIntOrNull() ?: 25
                }
            }
        }
        val (host, port) = splitHostPort(endpoint, 51820)
        return VpnProfile(
            name = if (host.isNotBlank()) "WG $host" else defaultName,
            protocol = ProtocolType.WIREGUARD,
            server = cleanHost(host),
            port = port,
            common = CommonSettings(dnsServers = dns, mtu = mtu),
            config = WireGuardConfig(
                privateKey = privateKey,
                address = address,
                peerPublicKey = peerPub,
                presharedKey = psk,
                allowedIps = allowedIps,
                persistentKeepalive = keepalive
            )
        )
    }

    fun parseOpenVpn(text: String, defaultName: String = "OpenVPN Profile"): VpnProfile {
        var server = ""
        var port = 1194
        var proto = "udp"
        var cipher = ""
        var auth = ""
        var keyDir = "1"
        var tlsAuthMode = ""

        for (rawLine in text.lineSequence()) {
            val line = rawLine.trim()
            if (line.isEmpty() || line.startsWith("#") || line.startsWith(";") || line.startsWith("<")) continue
            val parts = line.split(Regex("\\s+"))
            when (parts[0].lowercase()) {
                "remote" -> {
                    if (parts.size >= 2) server = parts[1]
                    if (parts.size >= 3) port = parts[2].toIntOrNull() ?: port
                    if (parts.size >= 4) proto = if (parts[3].contains("tcp", true)) "tcp" else "udp"
                }
                "proto" -> if (parts.size >= 2) proto = if (parts[1].contains("tcp", true)) "tcp" else "udp"
                "cipher", "data-ciphers" -> if (parts.size >= 2) cipher = parts[1].substringBefore(":")
                "auth" -> if (parts.size >= 2) auth = parts[1]
                "key-direction" -> if (parts.size >= 2) keyDir = parts[1]
            }
        }
        val ca = extractXmlBlock(text, "ca")
        val cert = extractXmlBlock(text, "cert")
        val key = extractXmlBlock(text, "key")
        val tlsCrypt = extractXmlBlock(text, "tls-crypt")
        val tlsAuth = extractXmlBlock(text, "tls-auth")
        val tlsKey = if (tlsCrypt.isNotBlank()) {
            tlsAuthMode = "tls-crypt"
            tlsCrypt
        } else if (tlsAuth.isNotBlank()) {
            tlsAuthMode = "tls-auth"
            tlsAuth
        } else ""

        return VpnProfile(
            name = if (server.isNotBlank()) "OVPN $server" else defaultName,
            protocol = ProtocolType.OPENVPN,
            server = server,
            port = port,
            config = OpenVpnConfig(
                proto = proto,
                caCertPem = ca,
                clientCertPem = cert,
                clientKeyPem = key,
                tlsAuthKeyPem = tlsKey,
                tlsAuthMode = tlsAuthMode,
                keyDirection = keyDir,
                cipher = cipher,
                authDigest = auth,
                rawOvpn = text
            )
        )
    }

    private fun parseJsonConfig(text: String): List<ImportItem> {
        val root = runCatching { json.parseToJsonElement(text) }.getOrNull() ?: return emptyList()
        val items = mutableListOf<ImportItem>()
        if (root is JsonObject) {
            // Encrypted proprietary NPV container (AppKey / npvs)
            if (root.containsKey("AppKey") || root.containsKey("npvs")) {
                return listOf(encryptedNpvItem("AppKey/npvs JSON"))
            }

            // Open NPVO1 / NPVT1 JSON envelope (even if saved with .npvs/.npvt extension)
            val isNpvo = root.str("format").equals("NPVO1", true)
            for (key in listOf("configs", "v2rayConfigs", "xrayConfigs", "sshConfigs", "profiles")) {
                val arr = root[key] as? JsonArray ?: continue
                val defaultType = if (key == "sshConfigs") "ssh" else ""
                for (el in arr) {
                    if (el is JsonPrimitive && el.isString) {
                        val s = el.content.trim()
                        if (s.isEmpty()) continue
                        val nested = tryParseNpvEnvelope(s)
                        if (nested != null) items += nested else items += parseSingleEntry(s)
                    } else if (el is JsonObject) {
                        parseOutboundObject(el, "NPVO1 JSON", defaultType)?.let { items += it }
                    }
                }
            }
            if (items.isNotEmpty()) return items
            if (isNpvo) {
                return listOf(encryptedNpvItem("empty NPVO1 JSON"))
            }

            // sing-box / Xray JSON outbounds / endpoints / singular outbound
            val outbounds = root["outbounds"] as? JsonArray
            if (outbounds != null) {
                for (el in outbounds) {
                    val obj = el as? JsonObject ?: continue
                    parseOutboundObject(obj, "sing-box/Xray JSON")?.let { items += it }
                }
            }
            val endpoints = root["endpoints"] as? JsonArray
            if (endpoints != null) {
                for (el in endpoints) {
                    val obj = el as? JsonObject ?: continue
                    parseOutboundObject(obj, "sing-box/Xray JSON")?.let { items += it }
                }
            }
            val singleOutbound = root["outbound"] as? JsonObject
            if (singleOutbound != null) {
                parseOutboundObject(singleOutbound, "Xray JSON outbound")?.let { items += it }
            }
            if (items.isNotEmpty()) return items

            // Single outbound object
            parseOutboundObject(root, "JSON outbound")?.let { items += it }
        } else if (root is JsonArray) {
            for (el in root) {
                if (el is JsonPrimitive && el.isString) {
                    val s = el.content.trim()
                    if (s.isEmpty()) continue
                    val nested = tryParseNpvEnvelope(s)
                    if (nested != null) items += nested else items += parseSingleEntry(s)
                } else if (el is JsonObject) {
                    parseOutboundObject(el, "JSON array")?.let { items += it }
                }
            }
        }
        return items
    }

    private fun parseOutboundObject(obj: JsonObject, fmt: String, defaultType: String = ""): ImportItem? {
        val rawType = obj.str("type").ifBlank { obj.str("protocol") }.lowercase()
        val type = when {
            rawType.isNotBlank() -> rawType
            obj.containsKey("v") && obj.containsKey("add") && obj.containsKey("id") -> "vmess"
            else -> defaultType
        }
        if (type.isBlank() || type in setOf("direct", "block", "dns", "freedom", "blackhole", "selector", "urltest")) return null

        // Check Xray settings.vnext / settings.servers style
        val vnextFirst = obj["settings"]?.jsonObjectOrNull()?.get("vnext")?.jsonArrayOrNull()?.firstOrNull()?.jsonObjectOrNull()
        val serversFirst = obj["settings"]?.jsonObjectOrNull()?.get("servers")?.jsonArrayOrNull()?.firstOrNull()?.jsonObjectOrNull()
        val stream = obj["streamSettings"]?.jsonObjectOrNull()
        val sbTls = obj["tls"]?.jsonObjectOrNull()
        val xrayTls = stream?.get("tlsSettings")?.jsonObjectOrNull()
        val xrayReality = stream?.get("realitySettings")?.jsonObjectOrNull()
        val tlsObj = sbTls ?: xrayTls
        val realityObj = sbTls?.get("reality")?.jsonObjectOrNull() ?: xrayReality
        val transportObj = obj["transport"]?.jsonObjectOrNull()
        val wsObj = stream?.get("wsSettings")?.jsonObjectOrNull()
        val grpcObj = stream?.get("grpcSettings")?.jsonObjectOrNull()
        val httpUpgradeObj = stream?.get("httpupgradeSettings")?.jsonObjectOrNull()
        val xhttpObj = stream?.get("xhttpSettings")?.jsonObjectOrNull()

        val tagName = obj.str("tag").ifBlank { obj.str("remarks") }.ifBlank { obj.str("ps") }.ifBlank { obj.str("name") }
        val resolvedTransport = parseTransport(
            transportObj?.str("type")?.ifBlank { null }
                ?: stream?.str("network")?.ifBlank { null }
                ?: obj.str("net").ifBlank { null }
                ?: "tcp"
        )
        val hasReality = realityObj?.get("enabled")?.jsonPrimitiveOrNull()?.booleanOrNull == true ||
            realityObj?.str("publicKey").orEmpty().isNotBlank() ||
            realityObj?.str("public_key").orEmpty().isNotBlank() ||
            stream?.str("security").equals("reality", true)
        val hasTls = sbTls?.get("enabled")?.jsonPrimitiveOrNull()?.booleanOrNull == true ||
            stream?.str("security").equals("tls", true) ||
            xrayTls != null
        val resolvedSecurity = when {
            hasReality -> SecurityType.REALITY
            hasTls -> SecurityType.TLS
            else -> SecurityType.NONE
        }
        val resolvedSni = realityObj?.str("serverName").orEmpty()
            .ifBlank { realityObj?.str("server_name").orEmpty() }
            .ifBlank { tlsObj?.str("server_name").orEmpty() }
            .ifBlank { tlsObj?.str("serverName").orEmpty() }
            .ifBlank { obj.str("sni") }
        val fpRaw = realityObj?.str("fingerprint").orEmpty()
            .ifBlank { xrayTls?.str("fingerprint").orEmpty() }
            .ifBlank { sbTls?.get("utls")?.jsonObjectOrNull()?.str("fingerprint").orEmpty() }
            .lowercase()
        val resolvedFp = TlsFingerprint.entries.firstOrNull { it.id == fpRaw } ?: TlsFingerprint.CHROME
        val resolvedAllowInsecure = tlsObj?.get("insecure")?.jsonPrimitiveOrNull()?.booleanOrNull == true ||
            tlsObj?.get("allowInsecure")?.jsonPrimitiveOrNull()?.booleanOrNull == true
        val resolvedHost = transportObj?.get("headers")?.jsonObjectOrNull()?.str("Host").orEmpty()
            .ifBlank { transportObj?.get("headers")?.jsonObjectOrNull()?.str("host").orEmpty() }
            .ifBlank { transportObj?.str("host").orEmpty() }
            .ifBlank { wsObj?.get("headers")?.jsonObjectOrNull()?.str("Host").orEmpty() }
            .ifBlank { wsObj?.get("headers")?.jsonObjectOrNull()?.str("host").orEmpty() }
            .ifBlank { httpUpgradeObj?.str("host").orEmpty() }
            .ifBlank { xhttpObj?.str("host").orEmpty() }
            .ifBlank { obj.str("host") }
        val resolvedPath = transportObj?.str("path").orEmpty()
            .ifBlank { wsObj?.str("path").orEmpty() }
            .ifBlank { httpUpgradeObj?.str("path").orEmpty() }
            .ifBlank { xhttpObj?.str("path").orEmpty() }
            .ifBlank { obj.str("path") }
        val resolvedServiceName = transportObj?.str("service_name").orEmpty()
            .ifBlank { grpcObj?.str("serviceName").orEmpty() }
            .ifBlank { grpcObj?.str("service_name").orEmpty() }

        val profile: VpnProfile = when (type) {
            "vless" -> {
                val server = obj.str("server").ifBlank { vnextFirst?.str("address").orEmpty() }.ifBlank { obj.str("address") }
                val port = obj.int("server_port") ?: vnextFirst?.int("port") ?: obj.int("port") ?: 443
                val userObj = vnextFirst?.get("users")?.jsonArrayOrNull()?.firstOrNull()?.jsonObjectOrNull()
                val uuid = obj.str("uuid").ifBlank { userObj?.str("id").orEmpty() }.ifBlank { obj.str("id") }
                val flow = obj.str("flow").ifBlank { userObj?.str("flow").orEmpty() }
                VpnProfile(
                    name = tagName.ifBlank { "VLESS $server" },
                    protocol = ProtocolType.VLESS,
                    server = server,
                    port = port,
                    config = VlessConfig(
                        uuid = uuid,
                        flow = flow,
                        transport = resolvedTransport,
                        security = resolvedSecurity,
                        sni = resolvedSni,
                        fingerprint = resolvedFp,
                        allowInsecure = resolvedAllowInsecure,
                        realityPublicKey = realityObj?.str("public_key").orEmpty().ifBlank { realityObj?.str("publicKey").orEmpty() },
                        realityShortId = realityObj?.str("short_id").orEmpty().ifBlank { realityObj?.str("shortId").orEmpty() },
                        realitySpiderX = realityObj?.str("spiderX").orEmpty().ifBlank { realityObj?.str("spider_x").orEmpty() },
                        host = resolvedHost,
                        path = resolvedPath,
                        serviceName = resolvedServiceName
                    )
                )
            }
            "vmess" -> {
                val server = obj.str("server").ifBlank { vnextFirst?.str("address").orEmpty() }.ifBlank { obj.str("add") }.ifBlank { obj.str("address") }
                val port = obj.int("server_port") ?: vnextFirst?.int("port") ?: obj.int("port") ?: 443
                val userObj = vnextFirst?.get("users")?.jsonArrayOrNull()?.firstOrNull()?.jsonObjectOrNull()
                val uuid = obj.str("uuid").ifBlank { userObj?.str("id").orEmpty() }.ifBlank { obj.str("id") }
                VpnProfile(
                    name = tagName.ifBlank { "VMess $server" },
                    protocol = ProtocolType.VMESS,
                    server = server,
                    port = port,
                    config = VmessConfig(
                        uuid = uuid,
                        alterId = obj.int("alter_id") ?: userObj?.int("alterId") ?: obj.int("aid") ?: 0,
                        cipher = obj.str("security").ifBlank { userObj?.str("security").orEmpty() }.ifBlank { "auto" },
                        transport = resolvedTransport,
                        security = if (resolvedSecurity == SecurityType.NONE && obj.str("tls").equals("tls", true)) SecurityType.TLS else if (resolvedSecurity == SecurityType.REALITY) SecurityType.TLS else resolvedSecurity,
                        sni = resolvedSni,
                        fingerprint = resolvedFp,
                        allowInsecure = resolvedAllowInsecure,
                        host = resolvedHost,
                        path = resolvedPath,
                        serviceName = resolvedServiceName
                    )
                )
            }
            "trojan" -> {
                val server = obj.str("server").ifBlank { serversFirst?.str("address").orEmpty() }.ifBlank { obj.str("address") }
                val port = obj.int("server_port") ?: serversFirst?.int("port") ?: obj.int("port") ?: 443
                VpnProfile(
                    name = tagName.ifBlank { "Trojan $server" },
                    protocol = ProtocolType.TROJAN,
                    server = server,
                    port = port,
                    config = TrojanConfig(
                        password = obj.str("password").ifBlank { serversFirst?.str("password").orEmpty() },
                        transport = resolvedTransport,
                        security = if (resolvedSecurity == SecurityType.NONE) SecurityType.TLS else resolvedSecurity,
                        sni = resolvedSni,
                        fingerprint = resolvedFp,
                        allowInsecure = resolvedAllowInsecure,
                        realityPublicKey = realityObj?.str("public_key").orEmpty().ifBlank { realityObj?.str("publicKey").orEmpty() },
                        realityShortId = realityObj?.str("short_id").orEmpty().ifBlank { realityObj?.str("shortId").orEmpty() },
                        host = resolvedHost,
                        path = resolvedPath,
                        serviceName = resolvedServiceName
                    )
                )
            }
            "shadowsocks" -> {
                val server = obj.str("server").ifBlank { serversFirst?.str("address").orEmpty() }.ifBlank { obj.str("address") }
                val port = obj.int("server_port") ?: serversFirst?.int("port") ?: obj.int("port") ?: 8388
                VpnProfile(
                    name = tagName.ifBlank { "SS $server" },
                    protocol = ProtocolType.SHADOWSOCKS,
                    server = server,
                    port = port,
                    config = ShadowsocksConfig(
                        method = obj.str("method").ifBlank { serversFirst?.str("method").orEmpty() }.ifBlank { "aes-256-gcm" },
                        password = obj.str("password").ifBlank { serversFirst?.str("password").orEmpty() }
                    )
                )
            }
            "hysteria2" -> {
                val obfsObj = obj["obfs"]?.jsonObjectOrNull()
                VpnProfile(
                    name = tagName.ifBlank { "Hy2 ${obj.str("server")}" },
                    protocol = ProtocolType.HYSTERIA2,
                    server = obj.str("server"),
                    port = obj.int("server_port") ?: obj.int("port") ?: 443,
                    config = Hysteria2Config(
                        password = obj.str("password"),
                        sni = resolvedSni,
                        allowInsecure = resolvedAllowInsecure,
                        obfsType = obfsObj?.str("type").orEmpty(),
                        obfsPassword = obfsObj?.str("password").orEmpty(),
                        upMbps = obj.int("up_mbps") ?: 0,
                        downMbps = obj.int("down_mbps") ?: 0
                    )
                )
            }
            "tuic" -> VpnProfile(
                name = tagName.ifBlank { "TUIC ${obj.str("server")}" },
                protocol = ProtocolType.TUIC,
                server = obj.str("server"),
                port = obj.int("server_port") ?: obj.int("port") ?: 443,
                config = TuicConfig(
                    uuid = obj.str("uuid"),
                    password = obj.str("password"),
                    sni = resolvedSni,
                    congestionControl = obj.str("congestion_control").ifBlank { "bbr" },
                    udpRelayMode = obj.str("udp_relay_mode").ifBlank { "native" }
                )
            )
            "socks" -> {
                val server = obj.str("server").ifBlank { serversFirst?.str("address").orEmpty() }
                val port = obj.int("server_port") ?: serversFirst?.int("port") ?: obj.int("port") ?: 1080
                VpnProfile(
                    name = tagName.ifBlank { "SOCKS5 $server" },
                    group = "Proxies",
                    protocol = ProtocolType.SOCKS5,
                    server = server,
                    port = port,
                    config = Socks5Config(username = obj.str("username"), password = obj.str("password"))
                )
            }
            "http" -> {
                val server = obj.str("server").ifBlank { serversFirst?.str("address").orEmpty() }
                val port = obj.int("server_port") ?: serversFirst?.int("port") ?: obj.int("port") ?: 8080
                VpnProfile(
                    name = tagName.ifBlank { "HTTP $server" },
                    group = "Proxies",
                    protocol = ProtocolType.HTTP_PROXY,
                    server = server,
                    port = port,
                    config = HttpProxyConfig(
                        username = obj.str("username"),
                        password = obj.str("password"),
                        useTls = hasTls,
                        sni = resolvedSni
                    )
                )
            }
            "ssh" -> {
                val server = obj.str("server").ifBlank { obj.str("host") }.ifBlank { obj.str("address") }
                VpnProfile(
                    name = tagName.ifBlank { "SSH $server" },
                    protocol = ProtocolType.SSH,
                    server = server,
                    port = obj.int("server_port") ?: obj.int("port") ?: 22,
                    config = SshConfig(
                        username = obj.str("user").ifBlank { obj.str("username") },
                        password = obj.str("password"),
                        privateKeyPem = obj.str("private_key"),
                        authMethod = if (obj.str("private_key").isNotBlank()) SshAuthMethod.PRIVATE_KEY else SshAuthMethod.PASSWORD
                    )
                )
            }
            else -> return null
        }

        val validation = ConfigValidator.validate(profile)
        return ImportItem(
            status = when {
                validation.isValid -> ImportStatus.IMPORTED
                validation.errors.all { it.code == ValidationErrorCode.REQUIRED } -> ImportStatus.INCOMPLETE
                else -> ImportStatus.INVALID
            },
            profile = profile,
            missingFields = validation.missingFields,
            warnings = validation.warnings,
            detectedFormat = fmt,
            reasonEn = if (validation.isValid) "Parsed from $fmt" else validation.errors.joinToString("; ") { it.messageEn },
            reasonFa = if (validation.isValid) "استخراج از $fmt" else validation.errors.joinToString("؛ ") { it.messageFa }
        )
    }

    private fun parseTransport(raw: String): TransportType = when (raw.lowercase()) {
        "ws", "websocket" -> TransportType.WS
        "grpc" -> TransportType.GRPC
        "httpupgrade" -> TransportType.HTTP_UPGRADE
        "xhttp", "splithttp" -> TransportType.XHTTP
        "kcp", "mkcp" -> TransportType.KCP
        "h2", "http" -> TransportType.HTTP
        "quic" -> TransportType.QUIC
        else -> TransportType.TCP
    }

    private fun isEncryptedNpvsContainer(text: String): Boolean =
        text.startsWith("npvs1:", true) ||
            text.startsWith("npv4://", true) ||
            text.startsWith("inpv://", true) ||
            text.startsWith("npvt://", true) ||
            text.startsWith("npvs://", true) ||
            (!text.contains("://") && !text.startsWith("{") && (
                text.endsWith(".npvs", true) ||
                    text.endsWith(".npvt", true) ||
                    text.endsWith(".npv4", true) ||
                    text.endsWith(".inpv", true)
                )) ||
            (text.startsWith("NPVS", false) && text.contains("AppKey", true)) ||
            (text.startsWith("{") && (text.contains("\"AppKey\"", true) || text.contains("\"npvs\"", true)))

    private fun looksLikeWireGuardConf(text: String): Boolean =
        text.contains("[Interface]", true) && text.contains("[Peer]", true)

    private fun looksLikeOpenVpn(text: String): Boolean =
        text.contains("remote ", true) && (text.contains("<ca>", true) || text.contains("dev tun", true) || text.contains("client", true))

    private fun looksLikeBase64(text: String): Boolean {
        val compact = text.replace("\\s".toRegex(), "")
        if (compact.length < 16 || compact.length % 4 !in setOf(0, 2, 3)) return false
        return compact.all { it.isLetterOrDigit() || it in "+/=_-." }
    }

    private fun extractUrisFromText(text: String): List<String> =
        Regex("""(vless|vmess|trojan|ss|ssr|hy2|hysteria2|tuic|wg|wireguard|ssh|socks5h|socks5|socks|sstp|ikev2|openconnect|anyconnect|oc|ovpn|openvpn|l2tp-ipsec|l2tp|pptp|tg|https?://t\.me/(?:proxy|socks)|https?)://?[^\s"'<>]+""", RegexOption.IGNORE_CASE)
            .findAll(text).map { it.value }.toList()

    private fun decodeBase64Flexible(raw: String): String? = runCatching {
        val cleaned = raw.trim().replace("\\s".toRegex(), "").replace('-', '+').replace('_', '/')
        val padded = cleaned + "=".repeat((4 - cleaned.length % 4) % 4)
        String(Base64Compat.decode(padded), Charsets.UTF_8)
    }.getOrNull()

    private fun parseQuery(rawQuery: String?): Map<String, String> {
        if (rawQuery.isNullOrBlank()) return emptyMap()
        return rawQuery.split("&").mapNotNull { pair ->
            val idx = pair.indexOf('=')
            if (idx <= 0) null
            else decodeUrl(pair.substring(0, idx)) to decodeUrl(pair.substring(idx + 1))
        }.toMap()
    }

    private fun decodeUrl(value: String?): String {
        if (value.isNullOrEmpty()) return ""
        return runCatching { URLDecoder.decode(value, "UTF-8") }.getOrDefault(value)
    }

    private fun requireUri(raw: String): URI =
        safeUri(raw) ?: throw IllegalArgumentException("Malformed URI syntax")

    private fun safeUri(raw: String): URI? = runCatching { URI(raw.trim()) }.getOrNull()

    private fun cleanHost(raw: String?): String =
        raw.orEmpty().trim().removePrefix("[").removeSuffix("]")

    private fun splitHostPort(raw: String, defaultPort: Int): Pair<String, Int> {
        val t = raw.trim()
        if (t.isEmpty()) return "" to defaultPort
        return if (t.startsWith("[")) {
            val close = t.indexOf(']')
            val h = if (close > 1) t.substring(1, close) else t
            val p = if (close > 0 && close + 2 <= t.length && t[close + 1] == ':') t.substring(close + 2).toIntOrNull() ?: defaultPort else defaultPort
            h to p
        } else {
            val idx = t.lastIndexOf(':')
            if (idx > 0 && t.indexOf(':') == idx) {
                t.substring(0, idx) to (t.substring(idx + 1).toIntOrNull() ?: defaultPort)
            } else t to defaultPort
        }
    }

    private fun extractXmlBlock(text: String, tag: String): String {
        val regex = Regex("""<$tag>([\s\S]*?)</$tag>""", RegexOption.IGNORE_CASE)
        return regex.find(text)?.groupValues?.get(1)?.trim().orEmpty()
    }

    private fun invalidItem(format: String, en: String, fa: String) =
        ImportItem(status = ImportStatus.INVALID, detectedFormat = format, reasonEn = en, reasonFa = fa)

    private fun JsonObject.str(key: String): String =
        (this[key] as? JsonPrimitive)?.contentOrNull.orEmpty()

    private fun JsonObject.int(key: String): Int? =
        (this[key] as? JsonPrimitive)?.let { it.intOrNull ?: it.contentOrNull?.toIntOrNull() }

    private fun JsonElement.jsonObjectOrNull(): JsonObject? = this as? JsonObject
    private fun JsonElement.jsonArrayOrNull(): JsonArray? = this as? JsonArray
    private fun JsonElement.jsonPrimitiveOrNull(): JsonPrimitive? = this as? JsonPrimitive
}
