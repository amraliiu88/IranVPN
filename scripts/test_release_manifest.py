#!/usr/bin/env python3
"""Offline negative/positive release-manifest tests with disposable test-only key."""
import base64
import copy
import subprocess
import tempfile
import unittest
from pathlib import Path
import release_manifest as m


class TestSignedReleaseManifest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.key_dir = tempfile.TemporaryDirectory()
        p = Path(cls.key_dir.name)
        cls.key = p / "test-key.pem"
        subprocess.run(["openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:3072", "-out", str(cls.key)], check=True, capture_output=True)
        cls.key.chmod(0o600)
        cls.pub = p / "test-pub.b64"
        cls.pub.write_bytes(base64.b64encode(m.run("openssl", "pkey", "-in", str(cls.key), "-pubout", "-outform", "DER")))

    @classmethod
    def tearDownClass(cls):
        cls.key_dir.cleanup()

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        for name in m.ASSETS.values():
            (self.root / name).write_bytes(("fixture:" + name).encode())

    def tearDown(self):
        self.temp.cleanup()

    def make(self):
        return m.create(self.root, "2.2.4", 9, "a" * 40, True, self.key, self.pub)

    def test_real_detached_signature(self):
        result = self.make()
        self.assertEqual(result, m.verify(self.root, self.pub))
        self.assertEqual(len(result["assets"]), 10)
        self.assertEqual(len(base64.b64decode((self.root / m.SIGNATURE).read_text())), 384)

    def test_wrong_key_rejected_before_signing(self):
        with self.assertRaises(ValueError):
            m.create(self.root, "2.2.4", 9, "a" * 40, True, self.key, m.PUBLIC_KEY)
        self.assertFalse((self.root / m.MANIFEST).exists())

    def test_tampered_manifest_rejected(self):
        self.make()
        p = self.root / m.MANIFEST
        p.write_bytes(p.read_bytes().replace(b"2.2.4", b"8.2.4"))
        with self.assertRaises(subprocess.CalledProcessError):
            m.verify(self.root, self.pub)

    def test_tampered_asset_rejected(self):
        self.make()
        p = self.root / next(iter(m.ASSETS.values()))
        raw = bytearray(p.read_bytes())
        raw[0] ^= 1
        p.write_bytes(raw)
        with self.assertRaises(ValueError):
            m.verify(self.root, self.pub)

    def test_wrong_signature_rejected(self):
        self.make()
        p = self.root / m.SIGNATURE
        raw = bytearray(base64.b64decode(p.read_text()))
        raw[-1] ^= 1
        p.write_bytes(base64.b64encode(raw))
        with self.assertRaises(subprocess.CalledProcessError):
            m.verify(self.root, self.pub)

    def test_missing_asset_rejected(self):
        (self.root / next(iter(m.ASSETS.values()))).unlink()
        with self.assertRaises(ValueError):
            self.make()

    def test_asset_symlink_rejected(self):
        p = self.root / next(iter(m.ASSETS.values()))
        p.unlink()
        p.symlink_to(self.key)
        with self.assertRaises(ValueError):
            self.make()

    def test_duplicate_platform_asset_rejected(self):
        a = self.make()
        a["assets"].append(copy.deepcopy(a["assets"][0]))
        with self.assertRaises(ValueError):
            m.validate_metadata(a)

    def test_wrong_repo_version_and_commit_rejected(self):
        good = self.make()
        for field, value in [("repository", "other/repo"), ("version", "02.2.4"), ("commit", "deadbeef"), ("versionCode", -1)]:
            bad = dict(good)
            bad[field] = value
            with self.assertRaises(ValueError):
                m.validate_metadata(bad)

    def test_existing_manifest_is_not_overwritten(self):
        self.make()
        before = (self.root / m.MANIFEST).read_bytes()
        with self.assertRaises(FileExistsError):
            self.make()
        self.assertEqual((self.root / m.MANIFEST).read_bytes(), before)


if __name__ == "__main__":
    unittest.main(verbosity=2)
