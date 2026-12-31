# IranVPN signed updates (v2.2.4+)

An update is only offered when the public GitHub release list identifies a strictly newer release for the configured channel and a manifest signature, exact repository, release version, release channel, architecture, byte size and SHA-256 all validate. The published `SHA256SUMS` file alone is **not** a trust root. Older prerelease installers remain downloadable separately. No updater is embedded in 2.2.3 or earlier.

## Release checklist (maintainer only)

1. In an isolated source checkout, choose the next version monotonically across desktop and Android. Build the exact reviewed commit and sign the Android APK with the existing app signing identity. Ensure APK `versionCode` strictly increases; ensure it and the app version match the release manifest. Use supported package/OS installation paths without disabling OS security.
2. Collect **all ten** tested platform artifacts under their existing canonical file names in a fresh staging directory. Do not rename artifacts from another version or sign placeholder files. Verify the artifact metadata and runtime tests before manifest signing.
3. Keep the per-project RSA-3072 private manifest signing key in secure owner-controlled storage, outside the Git checkout. Do not place the private key in Git, a release file, a chat, an APK, a desktop binary, or a log. It must be readable only by the signer. The public SPKI key is committed under `scripts/` and pinned by the apps. Maintain an encrypted owner-controlled backup and a documented key rotation plan separately from the repository.
4. From the exact reviewed checkout, run (example prerelease, replace paths and exact version):

```sh
python3 scripts/release_manifest.py create \
  --directory /path/to/fresh-staging \
  --version 2.2.4 --version-code 9 \
  --commit "$(git rev-parse HEAD)" --prerelease \
  --private-key /secure/path/owner-update-signing-key.pem
python3 scripts/release_manifest.py verify --directory /path/to/fresh-staging
```

5. The generator refuses missing assets, unsafe key permissions, keys that do not match the pinned public key, or re-signing/overwriting an existing manifest. Verify the exact build first; the manifest generator validates bytes, not whether a binary is the intended software. It produces `IranVPN-Update-Manifest.json` and `IranVPN-Update-Manifest.sig`. The signature is detached Base64 RSA-3072 PKCS#1 v1.5 SHA-256 over the **exact UTF-8 manifest file bytes**, not over reserialized JSON. Never modify the JSON after signing.
6. After explicit release approval, publish the exact verified binaries, manifest and signature on the **same** GitHub release tag `v<version>`. Match prerelease flag with the signed manifest. Do not publish a stable release until supported-platform regression QA passes. Retain a known-good previous release. Use GitHub's normal release mechanism; update scripts do not upload or publish anything.
7. Post-release checks: download again from the public GitHub release page, verify sizes and hashes, then exercise updater checks, preview/download and normal OS install confirmation with the previous version.

## Security and platform limits

- Update selection uses the public list endpoint instead of GitHub's arbitrary `/latest` designation and must never downgrade. Older unsigned releases are ignored.
- Manifest signatures detect compromise/tampering of the distribution assets unless the private signing key is compromised. A stolen key is an incident: stop signing/releases, notify users, and distribute a reviewed updater release that trusts a new key through a separately authenticated installation path.
- Android requires the installed app's signing certificate and package name to match, and the OS controls the installation confirmation. Windows SmartScreen and macOS Gatekeeper/notarization remain active; Linux uses the normal package-manager path. Silent privileged installation by bypassing OS consent is not supported.
- Do not interrupt live VPN sessions. Keep previous installers (rollback is a separate user-initiated recovery operation, not an automatic downgrade).
- Manifest signing does not substitute for Android APK signing, Windows Authenticode, macOS Developer ID/notarization, Linux distro package signing, or real device testing.

Run offline release-manifest tests: `python3 scripts/test_release_manifest.py`. These fixtures are signed with a disposable unrelated key, never with the production key. Do not publish fixtures.
