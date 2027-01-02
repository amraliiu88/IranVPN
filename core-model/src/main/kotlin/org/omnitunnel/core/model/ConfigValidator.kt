package org.omnitunnel.core.model

import java.util.UUID

enum class ValidationErrorCode {
    REQUIRED,
    INVALID_SERVER,
    INVALID_PORT,
    INVALID_UUID,
    INVALID_KEY_BASE64_32,
    INVALID_MTU,
    INVALID_DNS,
    INVALID_CIDR,
    INVALID_MTPROTO_SECRET,
    INVALID_URL_PATH,
    INCOMPATIBLE_TRANSPORT,
    INSECURE_PROTOCOL_WARNING,
    UNSUPPORTED_LEGACY_PROTOCOL
}

data class FieldError(
    val field: String,
    val code: ValidationErrorCode,
    val messageEn: String,
    val messageFa: String
)

data class ValidationResult(
    val errors: List<FieldError> = emptyList(),
    val warnings: List<FieldError> = emptyList()
) {
    val isValid: Boolean get() = errors.isEmpty()
    val missingFields: Set<String> get() = errors.filter { it.code == ValidationErrorCode.REQUIRED }.map { it.field }.toSet()
}

object ConfigValidator {
    private val hexRegex = Regex("^[0-9a-fA-F]+$")
    private val serverRegex = Regex("^[a-zA-Z0-9._:\\[\\]-]+$")
    private val ipv4Regex = Regex("""^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$""")

    fun validate(profile: VpnProfile): ValidationResult {
        val errors = mutableListOf<FieldError>()
        val warnings = mutableListOf<FieldError>()

        if (profile.server.isBlank()) {
            errors += req("server", "Server address is required", "آدرس سرور الزامی است")
        } else if (!serverRegex.matches(profile.server.trim()) || profile.server.contains(" ")) {
            errors += err(
                "server",
                ValidationErrorCode.INVALID_SERVER,
                "Invalid server host or IP address",
                "آدرس سرور یا IP نامعتبر است"
            )
        }

        if (profile.port !in 1..65535) {
            errors += err(
                "port",
                ValidationErrorCode.INVALID_PORT,
                "Port must be between 1 and 65535",
                "پورت باید بین ۱ تا ۶۵۵۳۵ باشد"
            )
        }

        if (profile.common.mtu !in 576..9000) {
            errors += err(
                "mtu",
                ValidationErrorCode.INVALID_MTU,
                "MTU must be between 576 and 9000",
                "مقدار MTU باید بین ۵۷۶ تا ۹۰۰۰ باشد"
            )
        }

        validateDnsList(profile.common.dnsServers, "dnsServers", errors)
        if (profile.common.includeRoutes.isNotBlank()) {
            validateCidrList(profile.common.includeRoutes, "includeRoutes", errors)
        }
        if (profile.common.excludeRoutes.isNotBlank()) {
            validateCidrList(profile.common.excludeRoutes, "excludeRoutes", errors)
        }

        when (val c = profile.config) {
            is VlessConfig -> {
                if (c.uuid.isBlank()) {
                    errors += req("uuid", "UUID is required", "شناسه UUID الزامی است")
                } else if (!isValidUuid(c.uuid)) {
                    errors += err("uuid", ValidationErrorCode.INVALID_UUID, "Invalid UUID format", "فرمت UUID نامعتبر است")
                }
                if (c.security == SecurityType.REALITY) {
                    if (c.realityPublicKey.isBlank()) {
                        errors += req("realityPublicKey", "REALITY public key (pbk) is required", "کلید عمومی REALITY (pbk) الزامی است")
                    }
                    if (c.sni.isBlank()) {
                        errors += req("sni", "SNI / serverName is required for REALITY", "مقدار SNI برای REALITY الزامی است")
                    }
                }
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is VmessConfig -> {
                if (c.uuid.isBlank()) {
                    errors += req("uuid", "UUID is required", "شناسه UUID الزامی است")
                } else if (!isValidUuid(c.uuid)) {
                    errors += err("uuid", ValidationErrorCode.INVALID_UUID, "Invalid UUID format", "فرمت UUID نامعتبر است")
                }
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is TrojanConfig -> {
                if (c.password.isBlank()) {
                    errors += req("password", "Password is required", "رمز عبور الزامی است")
                }
                if (c.security == SecurityType.REALITY && c.realityPublicKey.isBlank()) {
                    errors += req("realityPublicKey", "REALITY public key is required", "کلید عمومی REALITY الزامی است")
                }
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is ShadowsocksConfig -> {
                if (c.password.isBlank()) {
                    errors += req("password", "Password / key is required", "رمز عبور یا کلید Shadowsocks الزامی است")
                }
                if (c.method.isBlank()) {
                    errors += req("method", "Encryption method is required", "روش رمزنگاری الزامی است")
                }
            }

            is Hysteria2Config -> {
                if (c.password.isBlank()) {
                    errors += req("password", "Authentication password is required", "رمز عبور Hysteria 2 الزامی است")
                }
                if (c.obfsType == "salamander" && c.obfsPassword.isBlank()) {
                    errors += req("obfsPassword", "Salamander obfuscation password is required", "رمز عبور Obfs (salamander) الزامی است")
                }
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is TuicConfig -> {
                if (c.uuid.isBlank()) {
                    errors += req("uuid", "UUID is required", "شناسه UUID الزامی است")
                } else if (!isValidUuid(c.uuid)) {
                    errors += err("uuid", ValidationErrorCode.INVALID_UUID, "Invalid UUID format", "فرمت UUID نامعتبر است")
                }
                if (c.password.isBlank()) {
                    errors += req("password", "Password is required", "رمز عبور TUIC الزامی است")
                }
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is WireGuardConfig -> {
                if (c.privateKey.isBlank()) {
                    errors += req("privateKey", "Client private key is required", "کلید خصوصی کلاینت الزامی است")
                } else if (!isValidBase64Key32(c.privateKey)) {
                    errors += err("privateKey", ValidationErrorCode.INVALID_KEY_BASE64_32, "Must be a 32-byte Base64 key", "باید یک کلید ۳۲ بایتی Base64 باشد")
                }
                if (c.peerPublicKey.isBlank()) {
                    errors += req("peerPublicKey", "Server peer public key is required", "کلید عمومی سرور (Peer PublicKey) الزامی است")
                } else if (!isValidBase64Key32(c.peerPublicKey)) {
                    errors += err("peerPublicKey", ValidationErrorCode.INVALID_KEY_BASE64_32, "Must be a 32-byte Base64 key", "باید یک کلید ۳۲ بایتی Base64 باشد")
                }
                if (c.presharedKey.isNotBlank() && !isValidBase64Key32(c.presharedKey)) {
                    errors += err("presharedKey", ValidationErrorCode.INVALID_KEY_BASE64_32, "Preshared key must be 32-byte Base64", "کلید Preshared باید ۳۲ بایتی Base64 باشد")
                }
                if (c.address.isBlank()) {
                    errors += req("address", "Interface tunnel address is required", "آدرس IP تونل (Address) الزامی است")
                } else {
                    validateCidrList(c.address, "address", errors)
                }
            }

            is OpenVpnConfig -> {
                val hasRaw = c.rawOvpn.isNotBlank()
                val hasCerts = c.caCertPem.isNotBlank()
                val hasUserPass = c.username.isNotBlank() && c.password.isNotBlank()
                if (!hasRaw && !hasCerts && !hasUserPass) {
                    errors += req("caCertPem", "Provide an .ovpn file, CA certificate, or username/password", "فایل ovpn یا گواهی CA یا نام کاربری/رمز الزامی است")
                }
                if (!c.verifyServerCert) {
                    warnings += warn("verifyServerCert", "Server certificate verification disabled", "بررسی گواهی سرور غیرفعال شده است")
                }
            }

            is OpenConnectConfig -> {
                if (c.tokenOrCookie.isBlank() && c.clientCertPem.isBlank()) {
                    if (c.username.isBlank()) {
                        errors += req("username", "Username is required (unless using certificate or cookie)", "نام کاربری الزامی است")
                    }
                    if (c.password.isBlank()) {
                        errors += req("password", "Password is required", "رمز عبور الزامی است")
                    }
                }
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is Ikev2Config -> {
                when (c.authMethod) {
                    Ikev2AuthMethod.EAP_USERNAME_PASSWORD -> {
                        if (c.username.isBlank()) errors += req("username", "Username is required for EAP", "نام کاربری برای EAP الزامی است")
                        if (c.password.isBlank()) errors += req("password", "Password is required for EAP", "رمز عبور برای EAP الزامی است")
                    }
                    Ikev2AuthMethod.PSK -> {
                        if (c.presharedKey.isBlank()) errors += req("presharedKey", "Pre-shared key (PSK) is required", "کلید اشتراکی PSK الزامی است")
                    }
                    Ikev2AuthMethod.CERTIFICATE -> {
                        if (c.clientPkcs12Base64.isBlank()) errors += req("clientPkcs12Base64", "Client PKCS#12 certificate is required", "گواهی کلاینت PKCS#12 الزامی است")
                    }
                }
                if (c.identity.isBlank() && profile.server.isBlank()) {
                    errors += req("identity", "Identity is required", "شناسه Identity الزامی است")
                }
            }

            is SstpConfig -> {
                if (c.username.isBlank()) errors += req("username", "Username is required", "نام کاربری الزامی است")
                if (c.password.isBlank()) errors += req("password", "Password is required", "رمز عبور الزامی است")
                if (c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is SshConfig -> {
                if (c.username.isBlank()) errors += req("username", "SSH username is required", "نام کاربری SSH الزامی است")
                when (c.authMethod) {
                    SshAuthMethod.PASSWORD -> if (c.password.isBlank()) {
                        errors += req("password", "SSH password is required", "رمز عبور SSH الزامی است")
                    }
                    SshAuthMethod.PRIVATE_KEY -> if (c.privateKeyPem.isBlank()) {
                        errors += req("privateKeyPem", "SSH private key is required", "کلید خصوصی SSH الزامی است")
                    }
                }
            }

            is Socks5Config -> {
                if (c.username.isNotBlank() && c.password.isBlank()) {
                    errors += req("password", "Password is required when username is set", "در صورت وارد کردن نام کاربری، رمز عبور الزامی است")
                }
            }

            is HttpProxyConfig -> {
                if (c.username.isNotBlank() && c.password.isBlank()) {
                    errors += req("password", "Password is required when username is set", "در صورت وارد کردن نام کاربری، رمز عبور الزامی است")
                }
                if (c.useTls && c.allowInsecure) {
                    warnings += warn("allowInsecure", "TLS certificate verification is disabled", "بررسی گواهی TLS غیرفعال شده است (ناامن)")
                }
            }

            is MtprotoConfig -> {
                if (c.secret.isBlank()) {
                    errors += req("secret", "MTProto secret is required", "مقدار Secret برای MTProto الزامی است")
                } else if (parseMtprotoSecret(c.secret) == null) {
                    errors += err(
                        "secret",
                        ValidationErrorCode.INVALID_MTPROTO_SECRET,
                        "Invalid MTProto secret (expected 32 hex, dd+32 hex, ee+32 hex+domain hex, or valid Base64URL)",
                        "کلید Secret نامعتبر است (باید ۳۲ کاراکتر hex، یا dd/ee با دامنه FakeTLS یا Base64URL معتبر باشد)"
                    )
                }
                warnings += warn(
                    "dedicatedTelegramOnly",
                    "MTProto works exclusively inside Telegram and cannot tunnel other apps via VpnService",
                    "پروتکل MTProto فقط مخصوص تلگرام است و سایر برنامه‌ها را از طریق VPN عبور نمی‌دهد"
                )
            }

            is LegacySsrConfig -> {
                if (c.password.isBlank()) errors += req("password", "Password is required", "رمز عبور الزامی است")
                warnings += warn(
                    "protocol",
                    "ShadowsocksR is unmaintained (last upstream update 2018) and dropped by sing-box and Xray-core",
                    "پروتکل ShadowsocksR متوقف شده و در هسته‌های مدرن sing-box و Xray پشتیبانی نمی‌شود"
                )
            }

            is LegacyL2tpConfig -> {
                if (c.username.isBlank()) errors += req("username", "Username is required", "نام کاربری الزامی است")
                if (c.password.isBlank()) errors += req("password", "Password is required", "رمز عبور الزامی است")
                if (c.useIpsec && c.ipsecPsk.isBlank()) errors += req("ipsecPsk", "IPsec PSK is required for L2TP/IPsec", "کلید اشتراکی PSK برای L2TP/IPsec الزامی است")
                warnings += warn(
                    "protocol",
                    "Android 12+ removed L2TP/IPsec; unrooted VpnService apps cannot create kernel L2TP/XFRM tunnels",
                    "اندروید ۱۲ به بعد L2TP/IPsec را حذف کرده است؛ اپلیکیشن‌های بدون Root امکان اجرای کرنل L2TP را ندارند"
                )
            }

            is LegacyPptpConfig -> {
                if (c.username.isBlank()) errors += req("username", "Username is required", "نام کاربری الزامی است")
                if (c.password.isBlank()) errors += req("password", "Password is required", "رمز عبور الزامی است")
                warnings += warn(
                    "protocol",
                    "CRITICAL SECURITY WARNING: PPTP is cryptographically broken (MS-CHAPv2/DES-56/RC4, CVE-2023-28232) and removed from Android 12+",
                    "هشدار امنیتی جدی: پروتکل PPTP ناامن و قدیمی است (MS-CHAPv2 و RC4 قابل شکستن هستند) و از اندروید ۱۲ حذف شده است"
                )
            }
        }

        return ValidationResult(errors = errors, warnings = warnings)
    }

    /**
     * Parses an MTProto secret in hex (classic / dd / ee FakeTLS) or Base64URL form.
     * Returns pair(secretType, fakeTlsDomain) or null if invalid.
     */
    fun parseMtprotoSecret(raw: String): Pair<String, String>? {
        val clean = raw.trim().replace(" ", "")
        if (clean.isEmpty()) return null
        val hexStr = if (hexRegex.matches(clean)) {
            clean.lowercase()
        } else {
            // Try base64url decode
            val decoded = runCatching {
                val padded = clean.replace('-', '+').replace('_', '/').let {
                    it + "=".repeat((4 - it.length % 4) % 4)
                }
                Base64Compat.decode(padded)
            }.getOrNull() ?: return null
            if (decoded.size < 16) return null
            decoded.joinToString("") { "%02x".format(it) }
        }
        return when {
            hexStr.length == 32 -> "classic" to ""
            hexStr.length == 34 && hexStr.startsWith("dd") -> "dd" to ""
            hexStr.length > 34 && hexStr.startsWith("ee") && hexStr.length % 2 == 0 -> {
                val domainBytes = hexStr.substring(34).chunked(2).map { it.toInt(16).toByte() }.toByteArray()
                val domain = String(domainBytes, Charsets.UTF_8)
                if (domain.isNotBlank() && domain.all { it.code in 33..126 }) {
                    "ee" to domain
                } else {
                    "ee" to ""
                }
            }
            else -> null
        }
    }

    fun isValidUuid(value: String): Boolean =
        runCatching { UUID.fromString(value.trim()) }.isSuccess

    fun isValidBase64Key32(value: String): Boolean {
        val trimmed = value.trim()
        val decoded = runCatching { Base64Compat.decode(trimmed) }.getOrNull() ?: return false
        return decoded.size == 32
    }

    fun isValidIpOrCidr(value: String): Boolean {
        val trimmed = value.trim()
        val parts = trimmed.split("/")
        if (parts.size > 2) return false
        val ip = parts[0]
        val isV4 = ipv4Regex.matchEntire(ip)?.groupValues?.drop(1)?.all { it.toInt() in 0..255 } == true
        val isV6 = ip.contains(":") && ip.all { it.isDigit() || it in 'a'..'f' || it in 'A'..'F' || it == ':' }
        if (!isV4 && !isV6) return false
        if (parts.size == 2) {
            val prefix = parts[1].toIntOrNull() ?: return false
            val max = if (isV4) 32 else 128
            if (prefix !in 0..max) return false
        }
        return true
    }

    private fun validateDnsList(raw: String, field: String, errors: MutableList<FieldError>) {
        if (DnsPolicy.isSystemDefault(raw)) return
        val items = raw.split(",", " ", ";").map { it.trim() }.filter { it.isNotEmpty() }
        if (items.isEmpty()) {
            errors += req(field, "At least one DNS server is required", "حداقل یک سرور DNS الزامی است")
            return
        }
        for (dns in items) {
            val valid = dns.equals(DnsPolicy.SYSTEM_TOKEN, ignoreCase = true) ||
                dns.startsWith("https://") || dns.startsWith("tls://") || isValidIpOrCidr(dns) || serverRegex.matches(dns)
            if (!valid) {
                errors += err(field, ValidationErrorCode.INVALID_DNS, "Invalid DNS server: $dns", "آدرس DNS نامعتبر است: $dns")
                break
            }
        }
    }

    private fun validateCidrList(raw: String, field: String, errors: MutableList<FieldError>) {
        val items = raw.split(",", "\n", " ").map { it.trim() }.filter { it.isNotEmpty() }
        for (item in items) {
            if (!isValidIpOrCidr(item)) {
                errors += err(field, ValidationErrorCode.INVALID_CIDR, "Invalid IP/CIDR: $item", "مقدار IP یا CIDR نامعتبر است: $item")
                break
            }
        }
    }

    private fun req(field: String, en: String, fa: String) =
        FieldError(field, ValidationErrorCode.REQUIRED, en, fa)

    private fun err(field: String, code: ValidationErrorCode, en: String, fa: String) =
        FieldError(field, code, en, fa)

    private fun warn(field: String, en: String, fa: String) =
        FieldError(field, ValidationErrorCode.INSECURE_PROTOCOL_WARNING, en, fa)
}
