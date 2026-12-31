package org.omnitunnel.vpn.update

import kotlinx.serialization.encodeToString
import org.junit.Assert.*
import org.junit.Test
import java.net.URI
import java.security.KeyPairGenerator
import java.security.Signature

class UpdateTrustTest {
    private val keys = KeyPairGenerator.getInstance("RSA").apply { initialize(3072) }.generateKeyPair()
    private val hash = "a".repeat(64)
    private val commit = "b".repeat(40)
    private val apk = SignedAsset("android", "universal", "IranVPN-Android-Universal.apk", 100, hash)
    private fun release(version: String, pre: Boolean = false, draft: Boolean = false): GitRelease = GitRelease("v" + version, pre, draft,
        listOf(UpdateTrust.MANIFEST, UpdateTrust.SIGNATURE, apk.name).map { GitAsset(it, 100, UpdateTrust.releaseUrl("v" + version, it)) })
    private fun manifest(version: String = "2.2.4", code: Long = 9, repo: String = UpdateTrust.REPO, pre: Boolean = false, assets: List<SignedAsset> = listOf(apk)) = UpdateManifest(1, repo, version, code, pre, commit, assets)
    private fun encode(m: UpdateManifest) = UpdateTrust.json.encodeToString(m).toByteArray()
    private fun sign(data: ByteArray) = Signature.getInstance("SHA256withRSA").run { initSign(keys.private); update(data); sign() }
    private fun verify(m: UpdateManifest, r: GitRelease = release("2.2.4")): UpdateManifest { val bytes = encode(m); return UpdateTrust.validateManifest(bytes, sign(bytes), keys.public.encoded, r, "2.2.3", 8) }
    @Test fun semanticVersionOrder() { assertTrue(UpdateTrust.version("2.10.0")!! > UpdateTrust.version("2.9.9")!!); assertNull(UpdateTrust.version("02.2.4")); assertNull(UpdateTrust.version("2.2.4-rc1")) }
    @Test fun stableDefaultAndPrereleaseOptIn() { val releases = listOf(release("2.2.5", true), release("2.2.4"), release("2.2.6", draft = true)); assertEquals("v2.2.4", UpdateTrust.selectRelease(releases,"2.2.3",false)?.tag_name); assertEquals("v2.2.5", UpdateTrust.selectRelease(releases,"2.2.3",true)?.tag_name) }
    @Test fun ignoresDowngradesAndUnsignedReleases() { assertNull(UpdateTrust.selectRelease(listOf(release("2.2.2"), release("3.0.0").copy(assets = emptyList())),"2.2.3",false)) }
    @Test fun verifiesAndSelectsUniversal() { val r=release("2.2.4"); assertEquals(apk,UpdateTrust.selectAndroidAsset(verify(manifest(),r),r,listOf("arm64-v8a"))) }
    @Test fun tamperedManifestRejected() { val bytes=encode(manifest()); val sig=sign(bytes); bytes[10]=(bytes[10]+1).toByte(); assertFalse(UpdateTrust.verifySignature(bytes,sig,keys.public.encoded)) }
    @Test fun wrongSignerRejected() { val bytes=encode(manifest()); assertFalse(UpdateTrust.verifySignature(bytes,sign(bytes),byteArrayOf(1,2,3))) }
    @Test fun signedRollbackRejected() { assertTrue(runCatching { verify(manifest(code=8)) }.isFailure) }
    @Test fun signedForeignRepoRejected() { assertTrue(runCatching { verify(manifest(repo="other/repo")) }.isFailure) }
    @Test fun prereleaseChannelMismatchRejected() { assertTrue(runCatching { verify(manifest(pre=true)) }.isFailure) }
    @Test fun mismatchedSizeAndDuplicateAssetsRejected() { val r=release("2.2.4"); assertTrue(runCatching { UpdateTrust.selectAndroidAsset(verify(manifest(assets=listOf(apk.copy(size=200)))),r,listOf("arm64-v8a")) }.isFailure); assertTrue(runCatching { verify(manifest(assets=listOf(apk,apk))) }.isFailure) }
    @Test fun untrustedRedirectsRejected() { val u=URI(UpdateTrust.releaseUrl("v2.2.4",apk.name)); listOf("http://release-assets.githubusercontent.com/x", "https://release-assets.githubusercontent.com.attacker.test/x", "https://evil.test/x", "https://release-assets.githubusercontent.com:444/x", "https://github.com/evil/repo/releases/download/v2.2.4/x", "https://foo@release-assets.githubusercontent.com/x").forEach { assertFalse(it,UpdateTrust.isAllowedRedirect(u,URI(it))) }; assertTrue(UpdateTrust.isAllowedRedirect(u,URI("https://release-assets.githubusercontent.com/x?a=1"))) }
}
