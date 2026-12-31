package org.omnitunnel.vpn.update

import kotlinx.serialization.Serializable
import kotlinx.serialization.decodeFromString
import kotlinx.serialization.json.Json
import java.net.URI
import java.security.KeyFactory
import java.security.Signature
import java.security.spec.X509EncodedKeySpec

@Serializable internal data class GitAsset(val name: String, val size: Long, val browser_download_url: String)
@Serializable internal data class GitRelease(val tag_name: String, val prerelease: Boolean, val draft: Boolean, val assets: List<GitAsset>)
@Serializable internal data class SignedAsset(val platform: String, val arch: String, val name: String, val size: Long, val sha256: String)
@Serializable internal data class UpdateManifest(val schema: Int, val repository: String, val version: String, val versionCode: Long, val prerelease: Boolean, val commit: String, val assets: List<SignedAsset>)

internal object UpdateTrust {
    const val REPO = "amraliiu88/IranVPN"
    const val API = "https://api.github.com/repos/amraliiu88/IranVPN/releases?per_page=100"
    const val MANIFEST = "IranVPN-Update-Manifest.json"
    const val SIGNATURE = "IranVPN-Update-Manifest.sig"
    // Production release-signing public key (SPKI DER Base64; private key never belongs in the app).
    const val PUBLIC_KEY = "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEA3QatUcNfWFsKpgUI3sIrg7HRdO3nRs++rNc6LWDdU3P8Z+2wOmhre+DaDacL40xTFA1tNp2Kn9oict1gMHO+IsUGvGlqD4sTSd5ukhYBnVmAFRU3g9Kay2Xx43FFxtpXFDIornEBbZDu47I6ZzHbWO/J72MssTq7gWZm5R2MyRfmGL+loR1PPEvB9qsjMKQnM/LleaKatp4EBIQ5GJdf10bGDhumSZJqfKSJ0kvLFQ6soiIPnCJ+MAnjGAZWe1aWAkZtZg/xpQkX44ilVkrdP4HfMeBRlcXClnEXNqyyszOGrnkaC4td89ukfMI2SOYWOloit6m0FABSCnI8BSRswwfk/F5u60yFqIFHYgQxCvB4dzjt5n6d6/XM7Z401PvZbCP17EPMF01BXRq0R9jozkZuWpFsgMk3Nm6MYHI1myeuYRQ6vlBZ43y2ZuHaC5h5GUkbRxzylmQpi6xd8Shtwyec/QHzDNDeY9P0p3xSmkTZEF0WqByHUjrjIgjxOOJNAgMBAAE="
    const val MAX_APK_SIZE = 1073741824L
    private val cdn = setOf("release-assets.githubusercontent.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com")
    private val hashRegex = Regex("[0-9a-fA-F]{64}")
    private val versionRegex = Regex("(0|[1-9][0-9]{0,8})\\.(0|[1-9][0-9]{0,8})\\.(0|[1-9][0-9]{0,8})")
    val json = Json { ignoreUnknownKeys = true }

    data class Version(val major: Int, val minor: Int, val patch: Int) : Comparable<Version> {
        override fun compareTo(other: Version): Int = compareValuesBy(this, other, Version::major, Version::minor, Version::patch)
    }
    fun version(value: String): Version? {
        val m = versionRegex.matchEntire(value) ?: return null
        return Version(m.groupValues[1].toInt(), m.groupValues[2].toInt(), m.groupValues[3].toInt())
    }
    fun releaseUrl(tag: String, name: String): String {
        require(tag.startsWith("v") && version(tag.drop(1)) != null)
        require(name.matches(Regex("[A-Za-z0-9][A-Za-z0-9._-]{0,127}")))
        return "https://github.com/" + REPO + "/releases/download/" + tag + "/" + name
    }
    fun isAllowedRedirect(initial: URI, target: URI): Boolean {
        if (target.scheme != "https" || target.userInfo != null || target.fragment != null || (target.port != -1 && target.port != 443)) return false
        if (target.host == "github.com") return target == initial
        return target.host?.lowercase() in cdn
    }
    fun selectRelease(releases: List<GitRelease>, installed: String, allowPrerelease: Boolean): GitRelease? {
        val current = requireNotNull(version(installed)) { "Invalid local release version" }
        return releases.filter { !it.draft && (allowPrerelease || !it.prerelease) && it.tag_name.startsWith("v") &&
            (version(it.tag_name.drop(1))?.let { v -> v > current } == true) &&
            it.assets.count { a -> a.name == MANIFEST } == 1 && it.assets.count { a -> a.name == SIGNATURE } == 1 }
            .maxWithOrNull(compareBy { version(it.tag_name.drop(1))!! })
    }
    fun requireGitAsset(release: GitRelease, name: String): GitAsset {
        val asset = release.assets.singleOrNull { it.name == name } ?: error("Missing or duplicate release asset")
        require(asset.browser_download_url == releaseUrl(release.tag_name, name) && asset.size > 0) { "Unexpected release asset" }
        return asset
    }
    fun verifySignature(data: ByteArray, signature: ByteArray, publicKey: ByteArray): Boolean = runCatching {
        val key = KeyFactory.getInstance("RSA").generatePublic(X509EncodedKeySpec(publicKey))
        if ((key as java.security.interfaces.RSAPublicKey).modulus.bitLength() < 3072) return false
        Signature.getInstance("SHA256withRSA").run { initVerify(key); update(data); verify(signature) }
    }.getOrDefault(false)
    fun validateManifest(data: ByteArray, signature: ByteArray, key: ByteArray, release: GitRelease, installed: String, installedCode: Long): UpdateManifest {
        require(verifySignature(data, signature, key)) { "Release signature verification failed" }
        val signed = json.decodeFromString<UpdateManifest>(data.decodeToString())
        require(signed.schema == 1 && signed.repository == REPO && signed.commit.matches(Regex("[0-9a-f]{40}")) && signed.version == release.tag_name.removePrefix("v") &&
                signed.prerelease == release.prerelease && requireNotNull(version(signed.version)) > requireNotNull(version(installed)) &&
                signed.versionCode > installedCode) { "Release identity/version mismatch" }
        require(signed.assets.isNotEmpty() && signed.assets.distinctBy { it.platform to it.arch }.size == signed.assets.size &&
                signed.assets.distinctBy { it.name }.size == signed.assets.size) { "Ambiguous signed assets" }
        return signed
    }
    fun selectAndroidAsset(manifest: UpdateManifest, release: GitRelease, abis: List<String>): SignedAsset {
        val names = mapOf("arm64-v8a" to "IranVPN-Android-arm64-v8a.apk", "armeabi-v7a" to "IranVPN-Android-armeabi-v7a.apk", "x86_64" to "IranVPN-Android-x86_64.apk", "x86" to "IranVPN-Android-x86.apk", "universal" to "IranVPN-Android-Universal.apk")
        val asset = (abis + "universal").firstNotNullOfOrNull { abi -> manifest.assets.singleOrNull { it.platform == "android" && it.arch == abi && names[abi] == it.name } }
            ?: error("No compatible verified APK")
        require(asset.size in 1..MAX_APK_SIZE && hashRegex.matches(asset.sha256)) { "Invalid signed APK metadata" }
        require(requireGitAsset(release, asset.name).size == asset.size) { "GitHub asset size differs from signed manifest" }
        return asset
    }
}
