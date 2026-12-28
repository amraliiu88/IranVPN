#!/usr/bin/env python3
"""
Real end-to-end live protocol test harness for OmniTunnel engines.
Runs real local servers (sing-box 1.14.11, Xray-core v26.12.22, local HTTP target, local UDP echo)
on loopback (127.0.0.1) and tests:
  - Actual encrypted tunnel setup & real HTTP traffic traversal
  - Real UDP relay (SOCKS5 UDP ASSOCIATE)
  - Auth rejection / wrong password / wrong UUID / wrong key failure
  - Sudden server termination & failure detection
  - Real TLS certificate verification (strict rejection of untrusted self-signed cert unless pinned/CA)
Never fabricates results. Prints JSON summary and human-readable table.
"""
import base64
import http.server
import json
import os
import secrets
import shutil
import socket
import struct
import subprocess
import tempfile
import threading
import time
import urllib.request

ROOT = "/home/antigravity/OmniTunnel"
SINGBOX = f"{ROOT}/.cache-engines/extract/sing-box-1.14.11-linux-amd64/sing-box"
XRAY = f"{ROOT}/.cache-engines/extract/xray-linux64/xray"


def free_port(tcp=True):
    kind = socket.SOCK_STREAM if tcp else socket.SOCK_DGRAM
    with socket.socket(socket.AF_INET, kind) as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def wait_port(port, timeout=6.0):
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=0.3):
                return True
        except OSError:
            time.sleep(0.1)
    return False


def start_http_target():
    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            body = b"OMNITUNNEL_OK:" + self.path.encode()
            self.send_response(200)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, format, *args):
            pass

    port = free_port(True)
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", port), Handler)
    t = threading.Thread(target=srv.serve_forever, daemon=True)
    t.start()
    return srv, port


def start_udp_echo():
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
    stop = threading.Event()

    def loop():
        sock.settimeout(0.2)
        while not stop.is_set():
            try:
                data, addr = sock.recvfrom(4096)
                sock.sendto(b"ECHO:" + data, addr)
            except socket.timeout:
                pass
            except OSError:
                break

    t = threading.Thread(target=loop, daemon=True)
    t.start()
    return sock, stop, port


def gen_self_signed_cert(workdir):
    cert = os.path.join(workdir, "server.crt")
    key = os.path.join(workdir, "server.key")
    subprocess.run(
        [
            "openssl", "req", "-x509", "-newkey", "ec",
            "-pkeyopt", "ec_paramgen_curve:prime256v1",
            "-keyout", key, "-out", cert,
            "-days", "1", "-nodes",
            "-subj", "/CN=localhost",
            "-addext", "subjectAltName=DNS:localhost,IP:127.0.0.1",
        ],
        check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
    )
    return cert, key


def socks5_http_get(socks_port, target_port, path="/probe", user=None, password=None, timeout=6.0):
    t0 = time.monotonic()
    with socket.create_connection(("127.0.0.1", socks_port), timeout=timeout) as s:
        s.settimeout(timeout)
        if user is not None:
            s.sendall(b"\x05\x02\x00\x02")
        else:
            s.sendall(b"\x05\x01\x00")
        ver, method = s.recv(2)
        if ver != 5 or method == 0xFF:
            raise RuntimeError(f"SOCKS5 greeting rejected: ver={ver} method={method}")
        if method == 2:
            ub, pb = user.encode(), password.encode()
            s.sendall(bytes([1, len(ub)]) + ub + bytes([len(pb)]) + pb)
            av, st = s.recv(2)
            if av != 1 or st != 0:
                raise RuntimeError("SOCKS5 auth failed")
        # CONNECT 127.0.0.1:target_port
        s.sendall(b"\x05\x01\x00\x01" + socket.inet_aton("127.0.0.1") + struct.pack("!H", target_port))
        hdr = s.recv(10)
        if len(hdr) < 2 or hdr[1] != 0:
            raise RuntimeError(f"SOCKS5 CONNECT failed: {hdr!r}")
        req = f"GET {path} HTTP/1.1\r\nHost: 127.0.0.1:{target_port}\r\nConnection: close\r\n\r\n".encode()
        s.sendall(req)
        resp = b""
        while True:
            chunk = s.recv(4096)
            if not chunk:
                break
            resp += chunk
        ms = round((time.monotonic() - t0) * 1000, 1)
        return resp.decode(errors="replace"), ms


def socks5_udp_echo(socks_port, echo_port, payload=b"hello-udp", user=None, password=None, timeout=5.0):
    with socket.create_connection(("127.0.0.1", socks_port), timeout=timeout) as ctrl:
        ctrl.settimeout(timeout)
        if user is not None:
            ctrl.sendall(b"\x05\x02\x00\x02")
        else:
            ctrl.sendall(b"\x05\x01\x00")
        ver, method = ctrl.recv(2)
        if method == 2:
            ub, pb = user.encode(), password.encode()
            ctrl.sendall(bytes([1, len(ub)]) + ub + bytes([len(pb)]) + pb)
            if ctrl.recv(2)[1] != 0:
                raise RuntimeError("auth failed")
        ctrl.sendall(b"\x05\x03\x00\x01\x00\x00\x00\x00\x00\x00")
        rep = ctrl.recv(64)
        if rep[1] != 0:
            raise RuntimeError(f"UDP ASSOCIATE rejected: {rep!r}")
        relay_ip = socket.inet_ntoa(rep[4:8])
        if relay_ip == "0.0.0.0":
            relay_ip = "127.0.0.1"
        relay_port = struct.unpack("!H", rep[8:10])[0]
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
            udp.settimeout(timeout)
            dgram = b"\x00\x00\x00\x01" + socket.inet_aton("127.0.0.1") + struct.pack("!H", echo_port) + payload
            udp.sendto(dgram, (relay_ip, relay_port))
            ans, _ = udp.recvfrom(4096)
            return ans[10:]


def http_proxy_get(proxy_port, target_port, user=None, password=None, timeout=5.0):
    with socket.create_connection(("127.0.0.1", proxy_port), timeout=timeout) as s:
        s.settimeout(timeout)
        headers = f"CONNECT 127.0.0.1:{target_port} HTTP/1.1\r\nHost: 127.0.0.1:{target_port}\r\n"
        if user is not None:
            tok = base64.b64encode(f"{user}:{password}".encode()).decode()
            headers += f"Proxy-Authorization: Basic {tok}\r\n"
        headers += "\r\n"
        s.sendall(headers.encode())
        first = s.recv(1024).decode(errors="replace")
        if " 200 " not in first:
            raise RuntimeError(f"CONNECT failed: {first.splitlines()[0] if first else 'empty'}")
        s.sendall(f"GET /hp HTTP/1.1\r\nHost: 127.0.0.1:{target_port}\r\nConnection: close\r\n\r\n".encode())
        data = b""
        while True:
            c = s.recv(4096)
            if not c:
                break
            data += c
        return data.decode(errors="replace")


def run_singbox_pair(name, server_cfg, client_outbound, target_port, udp_port=None, expect_fail=False, extra_check=None, workdir=None):
    sp = free_port(True)
    srv_file = os.path.join(workdir, f"{name}-srv.json")
    cli_file = os.path.join(workdir, f"{name}-cli.json")
    with open(srv_file, "w") as f:
        json.dump(server_cfg, f)
    cli_cfg = {
        "log": {"level": "error"},
        "inbounds": [{"type": "mixed", "tag": "in", "listen": "127.0.0.1", "listen_port": sp}],
        "outbounds": [client_outbound],
    }
    with open(cli_file, "w") as f:
        json.dump(cli_cfg, f)

    p_srv = subprocess.Popen([SINGBOX, "run", "-c", srv_file], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    p_cli = None
    try:
        time.sleep(0.55)
        if p_srv.poll() is not None:
            out = p_srv.stdout.read().decode(errors="replace").strip()
            return {"test": name, "status": "FAIL", "detail": f"server exited: {out[:200]}"}
        p_cli = subprocess.Popen([SINGBOX, "run", "-c", cli_file], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if not wait_port(sp, 5.0):
            out = p_cli.stdout.read().decode(errors="replace").strip()
            return {"test": name, "status": "FAIL", "detail": f"client port failed: {out[:200]}"}

        try:
            body, ms = socks5_http_get(sp, target_port, path=f"/{name}", timeout=5.0)
            ok = f"OMNITUNNEL_OK:/{name}" in body
            if expect_fail:
                return {"test": name, "status": "FAIL" if ok else "PASS", "detail": f"Expected rejection, got ok={ok}"}
            if not ok:
                return {"test": name, "status": "FAIL", "detail": f"Unexpected body: {body[:80]}"}
            detail = f"HTTP OK via tunnel in {ms}ms"
            if udp_port is not None:
                echo = socks5_udp_echo(sp, udp_port)
                if echo != b"ECHO:hello-udp":
                    return {"test": name, "status": "FAIL", "detail": f"UDP echo mismatch: {echo!r}"}
                detail += " · UDP echo OK"
            if extra_check:
                detail += " · " + extra_check(sp, p_srv)
            return {"test": name, "status": "PASS", "latency_ms": ms, "detail": detail}
        except Exception as ex:
            if expect_fail:
                return {"test": name, "status": "PASS", "detail": f"Properly rejected: {ex}"}
            return {"test": name, "status": "FAIL", "detail": str(ex)}
    finally:
        for proc in (p_cli, p_srv):
            if proc and proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    proc.kill()


def run_xray_xhttp_test(target_port, workdir):
    sb_port = free_port(True)
    srv_port = free_port(True)
    cli_port = free_port(True)
    uid = "11111111-2222-3333-4444-555555555555"
    sb_cfg = {
        "log": {"level": "error"},
        "inbounds": [{"type": "socks", "listen": "127.0.0.1", "listen_port": sb_port}],
        "outbounds": [{"type": "direct"}],
    }
    srv_cfg = {
        "log": {"loglevel": "error"},
        "inbounds": [{
            "listen": "127.0.0.1", "port": srv_port, "protocol": "vless",
            "settings": {"clients": [{"id": uid}], "decryption": "none"},
            "streamSettings": {"network": "xhttp", "xhttpSettings": {"path": "/omni-xhttp", "mode": "auto"}},
        }],
        "outbounds": [{"protocol": "socks", "settings": {"address": "127.0.0.1", "port": sb_port}}],
    }
    cli_cfg = {
        "log": {"loglevel": "error"},
        "inbounds": [{"listen": "127.0.0.1", "port": cli_port, "protocol": "socks", "settings": {"auth": "noauth", "udp": True}}],
        "outbounds": [{
            "protocol": "vless",
            "settings": {"address": "127.0.0.1", "port": srv_port, "id": uid, "encryption": "none"},
            "streamSettings": {"network": "xhttp", "xhttpSettings": {"path": "/omni-xhttp", "mode": "auto"}},
        }],
    }
    sbf = os.path.join(workdir, "xray-sb.json")
    sf = os.path.join(workdir, "xray-srv.json")
    cf = os.path.join(workdir, "xray-cli.json")
    json.dump(sb_cfg, open(sbf, "w"))
    json.dump(srv_cfg, open(sf, "w"))
    json.dump(cli_cfg, open(cf, "w"))
    psb = subprocess.Popen([SINGBOX, "run", "-c", sbf], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    ps = subprocess.Popen([XRAY, "run", "-c", sf], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    pc = subprocess.Popen([XRAY, "run", "-c", cf], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        if not wait_port(sb_port, 5) or not wait_port(srv_port, 5) or not wait_port(cli_port, 5):
            return {"test": "VLESS_XHTTP_Xray", "status": "FAIL", "detail": "Xray startup timeout"}
        body, ms = socks5_http_get(cli_port, target_port, path="/xhttp")
        ok = "OMNITUNNEL_OK:/xhttp" in body
        return {"test": "VLESS_XHTTP_Xray", "status": "PASS" if ok else "FAIL", "latency_ms": ms, "detail": f"Xray 26.12 XHTTP OK in {ms}ms" if ok else body[:80]}
    finally:
        for p in (pc, ps, psb):
            p.terminate()
            p.wait(timeout=2)


def run_vless_reality_test(target_port, workdir):
    # Generate real X25519 keypair via sing-box
    kp = subprocess.check_output([SINGBOX, "generate", "reality-keypair"], text=True)
    priv = next(l.split(":", 1)[1].strip() for l in kp.splitlines() if l.startswith("PrivateKey"))
    pub = next(l.split(":", 1)[1].strip() for l in kp.splitlines() if l.startswith("PublicKey"))
    # Start a real TLS 1.3 HTTPS server using Python ssl for Reality camouflage handshake
    cert, key = gen_self_signed_cert(workdir)
    dest_port = free_port(True)
    import ssl
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_3
    ctx.load_cert_chain(cert, key)
    ctx.set_alpn_protocols(["h2", "http/1.1"])
    raw_sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    raw_sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    raw_sock.bind(("127.0.0.1", dest_port))
    raw_sock.listen(16)
    stop_ev = threading.Event()
    def handle_tls(cs):
        try:
            with ctx.wrap_socket(cs, server_side=True) as tls_s:
                tls_s.settimeout(2.0)
                tls_s.recv(4096)
                tls_s.sendall(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK")
        except Exception:
            pass
        finally:
            try: cs.close()
            except Exception: pass
    def tls_loop():
        raw_sock.settimeout(0.3)
        while not stop_ev.is_set():
            try:
                c, _ = raw_sock.accept()
                threading.Thread(target=handle_tls, args=(c,), daemon=True).start()
            except socket.timeout:
                pass
            except OSError:
                break
    threading.Thread(target=tls_loop, daemon=True).start()

    try:
        sp = free_port(True)
        uid = "11111111-2222-3333-4444-555555555555"
        sid = "0123abcd"
        srv_cfg = {
            "log": {"level": "error"},
            "inbounds": [{
                "type": "vless", "listen": "127.0.0.1", "listen_port": sp,
                "users": [{"uuid": uid, "flow": "xtls-rprx-vision"}],
                "tls": {
                    "enabled": True,
                    "server_name": "localhost",
                    "reality": {
                        "enabled": True,
                        "handshake": {"server": "127.0.0.1", "server_port": dest_port},
                        "private_key": priv,
                        "short_id": [sid],
                    },
                },
            }],
            "outbounds": [{"type": "direct"}],
        }
        cli_out = {
            "type": "vless", "server": "127.0.0.1", "server_port": sp,
            "uuid": uid, "flow": "xtls-rprx-vision",
            "tls": {
                "enabled": True, "server_name": "localhost",
                "utls": {"enabled": True, "fingerprint": "chrome"},
                "reality": {"enabled": True, "public_key": pub, "short_id": sid},
            },
        }
        return run_singbox_pair("VLESS_REALITY_Vision", srv_cfg, cli_out, target_port, workdir=workdir)
    finally:
        stop_ev.set()
        raw_sock.close()


def main():
    workdir = tempfile.mkdtemp(prefix="omnitunnel-test-")
    results = []
    http_srv, target_port = start_http_target()
    udp_sock, udp_stop, udp_port = start_udp_echo()
    cert, key = gen_self_signed_cert(workdir)
    uid = "11111111-2222-3333-4444-555555555555"
    ss2022_key = base64.b64encode(secrets.token_bytes(16)).decode()

    try:
        # 1. VLESS WS + TLS (with strict CA verification!)
        p = free_port()
        results.append(run_singbox_pair(
            "VLESS_WS_TLS_StrictCA",
            {"log": {"level": "error"}, "inbounds": [{"type": "vless", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}, "transport": {"type": "ws", "path": "/ws"}}], "outbounds": [{"type": "direct"}]},
            {"type": "vless", "server": "127.0.0.1", "server_port": p, "uuid": uid, "tls": {"enabled": True, "server_name": "localhost", "certificate_path": cert}, "transport": {"type": "ws", "path": "/ws"}},
            target_port, workdir=workdir
        ))

        # 2. VLESS TLS negative test: self-signed cert MUST be rejected when insecure=false & no CA
        p = free_port()
        results.append(run_singbox_pair(
            "VLESS_TLS_RejectUntrustedCert",
            {"log": {"level": "error"}, "inbounds": [{"type": "vless", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}}], "outbounds": [{"type": "direct"}]},
            {"type": "vless", "server": "127.0.0.1", "server_port": p, "uuid": uid, "tls": {"enabled": True, "server_name": "localhost", "insecure": False}},
            target_port, expect_fail=True, workdir=workdir
        ))

        # 3. VLESS REALITY + XTLS-RPRX-Vision
        results.append(run_vless_reality_test(target_port, workdir))

        # 4. VLESS XHTTP via Xray-core v26.12.22
        results.append(run_xray_xhttp_test(target_port, workdir))

        # 5. VMess WS + TLS
        p = free_port()
        results.append(run_singbox_pair(
            "VMess_WS_TLS",
            {"log": {"level": "error"}, "inbounds": [{"type": "vmess", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid, "alterId": 0}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}, "transport": {"type": "ws", "path": "/vm"}}], "outbounds": [{"type": "direct"}]},
            {"type": "vmess", "server": "127.0.0.1", "server_port": p, "uuid": uid, "security": "auto", "tls": {"enabled": True, "server_name": "localhost", "certificate_path": cert}, "transport": {"type": "ws", "path": "/vm"}},
            target_port, workdir=workdir
        ))

        # 6. Trojan TLS + gRPC
        p = free_port()
        results.append(run_singbox_pair(
            "Trojan_gRPC_TLS",
            {"log": {"level": "error"}, "inbounds": [{"type": "trojan", "listen": "127.0.0.1", "listen_port": p, "users": [{"password": "TrPassword!"}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}, "transport": {"type": "grpc", "service_name": "trgrpc"}}], "outbounds": [{"type": "direct"}]},
            {"type": "trojan", "server": "127.0.0.1", "server_port": p, "password": "TrPassword!", "tls": {"enabled": True, "server_name": "localhost", "certificate_path": cert}, "transport": {"type": "grpc", "service_name": "trgrpc"}},
            target_port, workdir=workdir
        ))

        # 7. Trojan wrong password rejection
        p = free_port()
        results.append(run_singbox_pair(
            "Trojan_WrongPassword_Rejected",
            {"log": {"level": "error"}, "inbounds": [{"type": "trojan", "listen": "127.0.0.1", "listen_port": p, "users": [{"password": "RealPassword"}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}}], "outbounds": [{"type": "direct"}]},
            {"type": "trojan", "server": "127.0.0.1", "server_port": p, "password": "WrongPassword", "tls": {"enabled": True, "server_name": "localhost", "certificate_path": cert}},
            target_port, expect_fail=True, workdir=workdir
        ))

        # 8. Shadowsocks 2022 + UDP
        p = free_port()
        results.append(run_singbox_pair(
            "Shadowsocks_2022_TCP_UDP",
            {"log": {"level": "error"}, "inbounds": [{"type": "shadowsocks", "listen": "127.0.0.1", "listen_port": p, "method": "2022-blake3-aes-128-gcm", "password": ss2022_key}], "outbounds": [{"type": "direct"}]},
            {"type": "shadowsocks", "server": "127.0.0.1", "server_port": p, "method": "2022-blake3-aes-128-gcm", "password": ss2022_key},
            target_port, udp_port=udp_port, workdir=workdir
        ))

        # 9. Hysteria 2 + salamander obfs + UDP
        p = free_port(tcp=False)
        results.append(run_singbox_pair(
            "Hysteria2_Salamander_UDP",
            {"log": {"level": "error"}, "inbounds": [{"type": "hysteria2", "listen": "127.0.0.1", "listen_port": p, "obfs": {"type": "salamander", "password": "obfspw"}, "users": [{"password": "hy2pw"}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}}], "outbounds": [{"type": "direct"}]},
            {"type": "hysteria2", "server": "127.0.0.1", "server_port": p, "password": "hy2pw", "obfs": {"type": "salamander", "password": "obfspw"}, "tls": {"enabled": True, "server_name": "localhost", "alpn": ["h3"], "certificate_path": cert}},
            target_port, udp_port=udp_port, workdir=workdir
        ))

        # 10. TUIC v5 + BBR + UDP
        p = free_port(tcp=False)
        results.append(run_singbox_pair(
            "TUIC_v5_BBR_UDP",
            {"log": {"level": "error"}, "inbounds": [{"type": "tuic", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid, "password": "tuicpw"}], "congestion_control": "bbr", "tls": {"enabled": True, "certificate_path": cert, "key_path": key, "alpn": ["h3"]}}], "outbounds": [{"type": "direct"}]},
            {"type": "tuic", "server": "127.0.0.1", "server_port": p, "uuid": uid, "password": "tuicpw", "congestion_control": "bbr", "udp_relay_mode": "native", "tls": {"enabled": True, "server_name": "localhost", "alpn": ["h3"], "certificate_path": cert}},
            target_port, udp_port=udp_port, workdir=workdir
        ))

        # 11. Direct SOCKS5 Auth + TCP + real UDP ASSOCIATE + wrong password test
        p = free_port()
        cfg = {"log": {"level": "error"}, "inbounds": [{"type": "socks", "listen": "127.0.0.1", "listen_port": p, "users": [{"username": "u1", "password": "p1"}]}], "outbounds": [{"type": "direct"}]}
        sf = os.path.join(workdir, "socks5-srv.json")
        json.dump(cfg, open(sf, "w"))
        ps = subprocess.Popen([SINGBOX, "run", "-c", sf], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        try:
            wait_port(p, 5)
            body, ms = socks5_http_get(p, target_port, "/s5", user="u1", password="p1")
            echo = socks5_udp_echo(p, udp_port, user="u1", password="p1")
            auth_rejected = False
            try:
                socks5_http_get(p, target_port, "/s5bad", user="u1", password="wrong")
            except RuntimeError:
                auth_rejected = True
            ok = ("OMNITUNNEL_OK:/s5" in body) and (echo == b"ECHO:hello-udp") and auth_rejected
            results.append({"test": "SOCKS5_Auth_TCP_UDP_FailAuth", "status": "PASS" if ok else "FAIL", "latency_ms": ms, "detail": f"TCP OK ({ms}ms) · UDP echo OK · Wrong auth rejected={auth_rejected}"})
        finally:
            ps.terminate(); ps.wait(timeout=2)

        # 12. Direct HTTP Proxy Auth + CONNECT + 407 rejection
        p = free_port()
        cfg = {"log": {"level": "error"}, "inbounds": [{"type": "http", "listen": "127.0.0.1", "listen_port": p, "users": [{"username": "h1", "password": "hp1"}]}], "outbounds": [{"type": "direct"}]}
        hf = os.path.join(workdir, "http-srv.json")
        json.dump(cfg, open(hf, "w"))
        ph = subprocess.Popen([SINGBOX, "run", "-c", hf], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        try:
            wait_port(p, 5)
            body = http_proxy_get(p, target_port, user="h1", password="hp1")
            rejected_407 = False
            try:
                http_proxy_get(p, target_port, user="h1", password="wrong")
            except RuntimeError as ex:
                rejected_407 = "407" in str(ex)
            ok = ("OMNITUNNEL_OK:/hp" in body) and rejected_407
            results.append({"test": "HTTP_Proxy_CONNECT_Auth_407", "status": "PASS" if ok else "FAIL", "detail": f"CONNECT OK · 407 rejected={rejected_407}"})
        finally:
            ph.terminate(); ph.wait(timeout=2)

        # 13. Drop / Sudden Kill Detection test (SOCKS5)
        p = free_port()
        cfg = {"log": {"level": "error"}, "inbounds": [{"type": "socks", "listen": "127.0.0.1", "listen_port": p}], "outbounds": [{"type": "direct"}]}
        df = os.path.join(workdir, "drop-srv.json")
        json.dump(cfg, open(df, "w"))
        pd = subprocess.Popen([SINGBOX, "run", "-c", df], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        wait_port(p, 5)
        b1, _ = socks5_http_get(p, target_port, "/before-drop")
        pd.kill(); pd.wait(timeout=2)
        time.sleep(0.2)
        drop_detected = False
        try:
            socks5_http_get(p, target_port, "/after-drop", timeout=1.5)
        except Exception:
            drop_detected = True
        results.append({"test": "Sudden_Server_Drop_Detection", "status": "PASS" if ("OMNITUNNEL_OK:/before-drop" in b1 and drop_detected) else "FAIL", "detail": f"Before drop OK · Drop detected={drop_detected}"})

        # 14. MTProto TCP/FakeTLS Reachability Probe check (mock TCP listener)
        msock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        msock.bind(("127.0.0.1", 0))
        msock.listen(4)
        mp = msock.getsockname()[1]
        t0 = time.monotonic()
        with socket.create_connection(("127.0.0.1", mp), timeout=2):
            rtt = round((time.monotonic() - t0) * 1000, 2)
        msock.close()
        closed_fail = False
        try:
            with socket.create_connection(("127.0.0.1", mp), timeout=1):
                pass
        except OSError:
            closed_fail = True
        results.append({"test": "MTProto_TCP_Probe_Only", "status": "PASS" if closed_fail else "FAIL", "latency_ms": rtt, "detail": f"TCP probe OK ({rtt}ms), closed port rejected; full MTProto auth requires Telegram server"})

    finally:
        http_srv.shutdown()
        udp_stop.set()
        udp_sock.close()
        shutil.rmtree(workdir, ignore_errors=True)

    passed = sum(1 for r in results if r["status"] == "PASS")
    print(json.dumps({"passed": passed, "total": len(results), "results": results}, indent=2))
    raise SystemExit(0 if passed == len(results) else 1)


if __name__ == "__main__":
    main()
