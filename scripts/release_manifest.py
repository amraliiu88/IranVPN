#!/usr/bin/env python3
"""Generate/verify exact signed IranVPN release metadata (offline; no uploads)."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile

MANIFEST = "IranVPN-Update-Manifest.json"
SIGNATURE = "IranVPN-Update-Manifest.sig"
REPO = "amraliiu88/IranVPN"
PUBLIC_KEY = Path(__file__).resolve().with_name("iranvpn-update-public-spki.b64")
ASSETS = {
    ("android", "universal"): "IranVPN-Android-Universal.apk",
    ("android", "arm64-v8a"): "IranVPN-Android-arm64-v8a.apk",
    ("android", "armeabi-v7a"): "IranVPN-Android-armeabi-v7a.apk",
    ("windows", "x64"): "IranVPN-Windows-x64-Setup.exe",
    ("windows", "arm64"): "IranVPN-Windows-ARM64-Setup.exe",
    ("windows", "x86"): "IranVPN-Windows-x86-Setup.exe",
    ("linux", "amd64"): "IranVPN-Linux-amd64.deb",
    ("linux", "arm64"): "IranVPN-Linux-arm64.deb",
    ("macos", "arm64"): "IranVPN-macOS-arm64.dmg",
    ("macos", "x64"): "IranVPN-macOS-x64.dmg",
}


def run(*args: str) -> bytes:
    return subprocess.run(args, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE).stdout


def digest(path: Path) -> tuple[int, str]:
    if not path.is_file() or path.is_symlink():
        raise ValueError(f"Missing/nonregular release asset: {path.name}")
    h = hashlib.sha256()
    n = 0
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            n += len(chunk)
            h.update(chunk)
    if n <= 0 or n > 2 * 1024**3:
        raise ValueError(f"Invalid size for {path.name}")
    return n, h.hexdigest()


def validate_metadata(m):
    if set(m) != {"schema", "repository", "version", "versionCode", "commit", "prerelease", "assets"}:
        raise ValueError("Invalid manifest fields")
    if m["schema"] != 1 or m["repository"] != REPO:
        raise ValueError("Wrong manifest schema/repository")
    if not isinstance(m["version"], str) or not re.fullmatch(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)", m["version"]):
        raise ValueError("Invalid release version")
    if type(m["versionCode"]) is not int or not 1 <= m["versionCode"] <= 2100000000:
        raise ValueError("Invalid Android versionCode")
    if not isinstance(m["commit"], str) or not re.fullmatch(r"[0-9a-f]{40}", m["commit"]):
        raise ValueError("Expected exact full source commit SHA")
    if type(m["prerelease"]) is not bool or not isinstance(m["assets"], list):
        raise ValueError("Invalid prerelease/assets")
    seen = set()
    for a in m["assets"]:
        if set(a) != {"platform", "arch", "name", "size", "sha256"}:
            raise ValueError("Invalid asset fields")
        pair = (a["platform"], a["arch"])
        if pair in seen or ASSETS.get(pair) != a["name"]:
            raise ValueError(f"Unexpected/duplicate asset: {pair}")
        if type(a["size"]) is not int or not 0 < a["size"] <= 2 * 1024**3:
            raise ValueError("Invalid asset size")
        if not isinstance(a["sha256"], str) or not re.fullmatch(r"[0-9a-f]{64}", a["sha256"]):
            raise ValueError("Invalid asset digest")
        seen.add(pair)
    if seen != set(ASSETS):
        raise ValueError("Manifest must contain every supported platform/architecture")


def read_pub(public_key: Path) -> bytes:
    return base64.b64decode(public_key.read_text("ascii").strip(), validate=True)


def verify(directory: Path, public_key: Path = PUBLIC_KEY):
    raw = (directory / MANIFEST).read_bytes()
    signature = base64.b64decode((directory / SIGNATURE).read_text("ascii").strip(), validate=True)
    if len(raw) > 65536 or len(signature) != 384:
        raise ValueError("Invalid manifest/signature size")
    with tempfile.TemporaryDirectory() as td:
        t = Path(td)
        (t / "pub.der").write_bytes(read_pub(public_key))
        (t / "sig.bin").write_bytes(signature)
        (t / "manifest.json").write_bytes(raw)
        run("openssl", "pkey", "-pubin", "-inform", "DER", "-in", str(t / "pub.der"), "-out", str(t / "pub.pem"))
        run("openssl", "dgst", "-sha256", "-verify", str(t / "pub.pem"), "-signature", str(t / "sig.bin"), str(t / "manifest.json"))
    m = json.loads(raw)
    validate_metadata(m)
    for a in m["assets"]:
        if digest(directory / a["name"]) != (a["size"], a["sha256"]):
            raise ValueError(f"Asset size/hash mismatch: {a['name']}")
    return m


def create(directory: Path, version: str, version_code: int, commit: str, prerelease: bool,
           private_key: Path, public_key: Path = PUBLIC_KEY):
    directory = directory.resolve()
    private_key = private_key.resolve()
    repo = Path(__file__).resolve().parents[1]
    if private_key == repo or repo in private_key.parents:
        raise ValueError("Private signing key must be outside repository")
    if os.name == "posix" and private_key.stat().st_mode & 0o077:
        raise ValueError("Private signing key must not be accessible to group/other")
    if read_pub(public_key) != run("openssl", "pkey", "-in", str(private_key), "-pubout", "-outform", "DER"):
        raise ValueError("Private key does not match pinned public key")
    m = {"schema": 1, "repository": REPO, "version": version, "versionCode": version_code,
         "commit": commit, "prerelease": prerelease, "assets": []}
    for (platform, arch), name in sorted(ASSETS.items()):
        size, sha256 = digest(directory / name)
        m["assets"].append({"platform": platform, "arch": arch, "name": name, "size": size, "sha256": sha256})
    validate_metadata(m)
    if (directory / MANIFEST).exists() or (directory / SIGNATURE).exists():
        raise FileExistsError("Refusing to overwrite existing manifest/signature; use fresh staging directory")
    raw = (json.dumps(m, ensure_ascii=True, sort_keys=True, separators=(",", ":")) + "\n").encode("utf-8")
    with tempfile.TemporaryDirectory(dir=directory) as td:
        t = Path(td)
        (t / MANIFEST).write_bytes(raw)
        sig = run("openssl", "dgst", "-sha256", "-sign", str(private_key), str(t / MANIFEST))
        if len(sig) != 384:
            raise ValueError("Expected RSA-3072 signature")
        (t / SIGNATURE).write_bytes(base64.b64encode(sig) + b"\n")
        # Both are written exclusively; no overwrite of a prior release.
        for n in (MANIFEST, SIGNATURE):
            with (directory / n).open("xb") as out:
                out.write((t / n).read_bytes())
    return verify(directory, public_key)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    sub = p.add_subparsers(dest="command", required=True)
    for name in ("create", "verify"):
        s = sub.add_parser(name)
        s.add_argument("--directory", required=True, type=Path)
        if name == "create":
            s.add_argument("--private-key", required=True, type=Path)
            s.add_argument("--version", required=True)
            s.add_argument("--version-code", required=True, type=int)
            s.add_argument("--commit", required=True)
            c = s.add_mutually_exclusive_group(required=True)
            c.add_argument("--prerelease", action="store_true")
            c.add_argument("--stable", action="store_true")
    a = p.parse_args()
    try:
        m = create(a.directory, a.version, a.version_code, a.commit, a.prerelease, a.private_key) if a.command == "create" else verify(a.directory)
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        p.exit(1, f"Manifest refused: {exc}\n")
    print(f"MANIFEST_VERIFIED={REPO} v{m['version']} build={m['commit']} assets={len(m['assets'])}")


if __name__ == "__main__":
    main()
