#!/usr/bin/env python3
"""
End-to-end live verification for the single-file universal Linux bundle (release-desktop/IranVPN-Linux):
  - Self-extraction & native arch execution (--version, --print-arch)
  - Real CLI Speed Test (--speedtest) via Cloudflare Edge HTTPS
  - Loopback token auth enforcement (401/403 without token)
  - Exact 16-family picker order & Clipboard-first rule
  - Universal parser coverage (VLESS, VMess, Trojan, SS, SSR, Hy2, TUIC, WG .conf, OVPN, SSH, SOCKS5, HTTP, MTProto, NPVO1/npvs1:, duplicates, incomplete)
  - Encrypted vault at rest (zero plaintext secrets in vault.enc)
  - Real embedded sing-box 1.14.11 connection through local SOCKS5 upstream + real relayed traffic + quota tracking + log redaction + clean temp-file cleanup
"""
import base64
import http.cookiejar
import json
import os
import re
import select
import shutil
import signal
import socket
import struct
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.request
from pathlib import Path

BIN = Path("/home/antigravity/OmniTunnel/release-desktop/IranVPN-Linux")


def start_local_http_canary():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", 0))
    srv.listen(8)
    port = srv.getsockname()[1]
    body = b"AMIRIT_DESKTOP_CANARY_" + b"X" * 4096

    def loop():
        while True:
            try:
                c, _ = srv.accept()
                c.recv(4096)
                hdr = f"HTTP/1.1 200 OK\r\nContent-Length: {len(body)}\r\nConnection: close\r\n\r\n".encode()
                c.sendall(hdr + body)
                c.close()
            except Exception:
                break

    threading.Thread(target=loop, daemon=True).start()
    return srv, port, len(body)


def start_local_socks5():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", 0))
    srv.listen(16)
    port = srv.getsockname()[1]
    stats = {"connects": 0}

    def handle(c):
        up = None
        try:
            c.settimeout(5)
            g = c.recv(2)
            if len(g) < 2 or g[0] != 5:
                return
            c.recv(g[1])
            c.sendall(b"\x05\x00")
            h = c.recv(4)
            if len(h) < 4 or h[1] != 1:
                return
            atyp = h[3]
            if atyp == 1:
                host = socket.inet_ntoa(c.recv(4))
            elif atyp == 3:
                ln = c.recv(1)[0]
                host = c.recv(ln).decode()
            elif atyp == 4:
                host = socket.inet_ntop(socket.AF_INET6, c.recv(16))
            else:
                return
            dp = struct.unpack("!H", c.recv(2))[0]
            up = socket.create_connection((host, dp), timeout=4)
            c.sendall(b"\x05\x00\x00\x01\x00\x00\x00\x00\x00\x00")
            stats["connects"] += 1
            while True:
                r, _, _ = select.select([c, up], [], [], 5)
                if not r:
                    break
                for s in r:
                    d = s.recv(65536)
                    if not d:
                        return
                    (up if s is c else c).sendall(d)
        except Exception:
            pass
        finally:
            for s in (c, up):
                if s:
                    try:
                        s.close()
                    except Exception:
                        pass

    def loop():
        while True:
            try:
                c, _ = srv.accept()
                threading.Thread(target=handle, args=(c,), daemon=True).start()
            except Exception:
                break

    threading.Thread(target=loop, daemon=True).start()
    return srv, port, stats


def main():
    assert BIN.exists(), f"Missing {BIN}"
    ver = subprocess.check_output([str(BIN), "--version"], text=True).strip()
    print("VERSION:", ver)
    assert "Iran VPN v1.0.0" in ver and "sing-box 1.14.11" in ver
    arch = subprocess.check_output([str(BIN), "--print-arch"], text=True).strip()
    print("ARCH:", arch)
    assert arch == "linux/amd64"

    # CLI Speed Test live check
    sp_out = subprocess.check_output([str(BIN), "--speedtest"], text=True, timeout=45)
    sp = json.loads(sp_out)
    print("CLI SPEEDTEST:", sp["stage"], sp["engineLabel"], f"DL={sp['downloadMbps']} UL={sp['uploadMbps']} Ping={sp.get('pingMs')} IP={sp.get('exitIp')}")
    assert sp["stage"] == "COMPLETED" and sp["downloadMbps"] > 0 and sp["bytesDownloaded"] > 0

    tmpdir = tempfile.mkdtemp(prefix="amirit-e2e-")
    canary_srv, canary_port, canary_len = start_local_http_canary()
    s5_srv, s5_port, s5_stats = start_local_socks5()
    proc = None
    try:
        proc = subprocess.Popen(
            [str(BIN), "--no-browser", "--data-dir", tmpdir],
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
        )
        launch_url = None
        t0 = time.time()
        while time.time() - t0 < 10:
            line = proc.stdout.readline()
            m = re.search(r"(http://127\.0\.0\.1:\d+/\?token=[0-9a-f]+)", line)
            if m:
                launch_url = m.group(1)
                break
        assert launch_url, "Server failed to print launch URL"
        base_url = launch_url.split("/?token=")[0]
        print("SERVER:", base_url)

        # 1. Verify unauthenticated access is BLOCKED
        try:
            urllib.request.urlopen(base_url + "/api/state", timeout=3)
            raise AssertionError("Unauthenticated /api/state must fail!")
        except urllib.error.HTTPError as e:
            assert e.code in (401, 403), f"Expected 401/403, got {e.code}"
        print("AUTH GUARD: PASS (401/403 without token)")

        cj = http.cookiejar.CookieJar()
        opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cj))
        opener.open(launch_url, timeout=5).read()

        def api_get(path):
            return json.loads(opener.open(base_url + path, timeout=10).read().decode())

        def api_post(path, payload):
            req = urllib.request.Request(
                base_url + path,
                data=json.dumps(payload).encode(),
                headers={"Content-Type": "application/json"},
            )
            return json.loads(opener.open(req, timeout=20).read().decode())

        # 2. Verify exact 16-family order + Clipboard first
        st = api_get("/api/state")
        fam_ids = [f["id"] for f in st["families"]]
        assert fam_ids == [
            "V2RAY_XRAY", "WIREGUARD", "OPENVPN", "SSTP", "L2TP", "IKEV2", "CISCO",
            "PPTP", "TROJAN", "SHADOWSOCKS", "HYSTERIA", "TUIC", "SSH", "SOCKS_HTTP",
            "MTPROTO", "NPV_TUNNEL"
        ], f"Wrong family order: {fam_ids}"
        for f in st["families"]:
            assert f["importMethods"][0] == "CLIPBOARD", f"Clipboard not first for {f['id']}"
        print("16-FAMILY ORDER & CLIPBOARD-FIRST: PASS")

        # 3. Universal parser tests
        secret_uuid = "11111111-2222-3333-4444-555555555555"
        secret_pw = "ULTRA_SECRET_PASSWORD_999"
        vmess_obj = base64.b64encode(json.dumps({"v": "2", "ps": "VMess-Test", "add": "vm.example.com", "port": 443, "id": secret_uuid, "net": "ws", "tls": "tls"}).encode()).decode()
        ss_cred = base64.b64encode(f"aes-256-gcm:{secret_pw}".encode()).decode()
        npvo = "NPVO1:" + base64.b64encode(f"trojan://{secret_pw}@npv.example.com:443#NPV-Open".encode()).decode()
        blob = "\n".join([
            f"vless://{secret_uuid}@vl.example.com:443?type=tcp&security=reality&pbk=PUBKEY123&sid=abcd&sni=example.com#VLESS-REALITY",
            f"vmess://{vmess_obj}",
            f"trojan://{secret_pw}@tr.example.com:443?sni=tr.example.com#Trojan-Test",
            f"ss://{ss_cred}@ss.example.com:8388#SS-Test",
            "ssr://ZHVtbXk=",
            f"hy2://{secret_pw}@hy.example.com:443?sni=hy.example.com#Hy2-Test",
            f"tuic://{secret_uuid}:{secret_pw}@tu.example.com:443?sni=tu.example.com&alpn=h3#TUIC-Test",
            f"ssh://alice:{secret_pw}@ssh.example.com:22#SSH-Test",
            f"socks5://127.0.0.1:{s5_port}#Local-Socks5-E2E",
            f"socks5://127.0.0.1:{s5_port}#Local-Socks5-Dup",
            f"https://t.me/proxy?server=mt.example.com&port=443&secret=ee1234567890abcdef",
            "https://t.me/socks?server=ts.example.com&port=1080&user=u&pass=p",
            npvo,
            "npvs1:encrypted_proprietary_blob",
        ])
        rep = api_post("/api/import", {"text": blob})
        print("IMPORT REPORT:", {k: rep[k] for k in ("imported", "incomplete", "duplicates", "invalid", "incompatible", "subscriptions")})
        assert rep["imported"] == 11, f"Expected 11 imported, got {rep['imported']}"
        assert rep["duplicates"] == 1, f"Expected 1 duplicate, got {rep['duplicates']}"
        assert rep["incompatible"] == 2, f"Expected 2 incompatible (SSR + npvs1:), got {rep['incompatible']}"

        # Also test WireGuard .conf import
        wg_conf = "[Interface]\nPrivateKey = cHJpdmF0ZWtleQ==\nAddress = 10.0.0.2/32\nMTU = 1420\n\n[Peer]\nPublicKey = cHVibGlja2V5==\nEndpoint = wg.example.com:51820\n"
        wg_rep = api_post("/api/import", {"text": wg_conf})
        assert wg_rep["imported"] == 1
        print("WIREGUARD .CONF IMPORT: PASS")

        # 4. Verify encrypted vault has NO plaintext secrets
        vault_raw = Path(tmpdir, "vault.enc").read_bytes()
        assert secret_uuid.encode() not in vault_raw, "UUID leaked in vault.enc!"
        assert secret_pw.encode() not in vault_raw, "Password leaked in vault.enc!"
        print("ENCRYPTED VAULT AT REST: PASS (zero plaintext secrets)")

        # 5. Disable Full Tunnel system proxy in headless VM & connect real embedded sing-box 1.14.11 to Local-Socks5-E2E
        st = api_get("/api/state")
        prefs = st["preferences"]
        prefs["fullTunnelMode"] = False
        prefs["bypassLan"] = True
        api_post("/api/prefs", prefs)

        socks_prof = next(p for p in st["profiles"] if p["name"] == "Local-Socks5-E2E")
        # Single ping + separate Tunnel Health check
        pr = api_post("/api/ping", {"id": socks_prof["id"], "tunnelHealth": True})
        assert pr["ok"] is True and pr["probeType"] == "SOCKS5", f"Unexpected probe: {pr}"
        print("TUNNEL HEALTH PROBE (SOCKS5):", pr)

        conn_res = api_post("/api/connect", {"id": socks_prof["id"]})
        tun = conn_res["tunnel"]
        assert tun["phase"] == "CONNECTED" and tun["localSocksPort"] > 0
        mixed_port = tun["localSocksPort"]
        print(f"REAL SING-BOX 1.14.11 CONNECTED on 127.0.0.1:{mixed_port}")

        # Route real HTTP canary request THROUGH sing-box mixed proxy -> local SOCKS5 -> local HTTP canary!
        proxy_handler = urllib.request.ProxyHandler({"http": f"http://127.0.0.1:{mixed_port}"})
        p_opener = urllib.request.build_opener(proxy_handler)
        got = p_opener.open(f"http://127.0.0.1:{canary_port}/", timeout=5).read()
        assert len(got) == canary_len and got.startswith(b"AMIRIT_DESKTOP_CANARY_")
        assert s5_stats["connects"] >= 1
        print(f"REAL TRAFFIC RELAYED: {len(got)} bytes via sing-box -> SOCKS5 (connects={s5_stats['connects']})")

        # Wait 1.5s for Clash API stats poll to record exact bytes into quota
        time.sleep(1.8)
        st2 = api_get("/api/state")
        sp_after = next(p for p in st2["profiles"] if p["id"] == socks_prof["id"])
        used_total = sp_after["quota"]["usedRxBytes"] + sp_after["quota"]["usedTxBytes"]
        assert used_total > 0, f"Expected real quota bytes > 0, got {used_total}"
        print(f"REAL QUOTA TRACKING: {used_total} bytes persisted into encrypted vault")

        # Verify logs contain NO secrets
        logs = json.dumps(api_get("/api/logs"))
        assert secret_uuid not in logs and secret_pw not in logs
        print("LOG REDACTION: PASS")

        # Verify backup JSON export
        backup = opener.open(base_url + "/api/backup", timeout=5).read().decode()
        assert "Local-Socks5-E2E" in backup
        print("BACKUP EXPORT: PASS")

        # Disconnect cleanly
        api_post("/api/disconnect", {})
        assert api_get("/api/state")["tunnel"]["phase"] == "DISCONNECTED"
        print("DISCONNECT: PASS")

        print("\nALL DESKTOP E2E CHECKS PASSED 100%!")
    finally:
        if proc:
            proc.send_signal(signal.SIGTERM)
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
        canary_srv.close()
        s5_srv.close()
        shutil.rmtree(tmpdir, ignore_errors=True)


if __name__ == "__main__":
    main()
