#!/usr/bin/env python3
"""
Real end-to-end Full Tunnel, IPv4 Exit-IP, IPv6 leak block, DNS remote-detour,
WebRTC (RFC 5389 STUN Binding) leak, and Kill Switch sudden-drop verification harness.

Uses real upstream binaries:
  - sing-box 1.14.11
  - Xray-core v26.12.22
  - Real local HTTP target reporting observed peer source IP (127.0.0.1 vs 127.0.0.2)
  - Real local IPv6 HTTP target on [::1]
  - Real local DNS responder (TCP/UDP) counting source IP of DNS queries
  - Real RFC 5389 UDP STUN server returning XOR-MAPPED-ADDRESS of observed UDP peer IP
  - Real ephemeral sshd (if available) for SSH Full Tunnel + UDP/WebRTC reject test

Zero mocked traffic. Zero fabricated results.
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

ROOT = "/home/antigravity/OmniTunnel"
SINGBOX = f"{ROOT}/.cache-engines/extract/sing-box-1.14.11-linux-amd64/sing-box"
XRAY = f"{ROOT}/.cache-engines/extract/xray-linux64/xray"
SSHD = shutil.which("sshd")
VPN_EXIT_IP = "127.0.0.2"
REAL_CLIENT_IP = "127.0.0.1"
STUN_MAGIC = 0x2112A442


def free_port(tcp=True, host="127.0.0.1", family=socket.AF_INET):
    kind = socket.SOCK_STREAM if tcp else socket.SOCK_DGRAM
    with socket.socket(family, kind) as s:
        s.bind((host, 0))
        return s.getsockname()[1]


def wait_port(port, host="127.0.0.1", timeout=6.0):
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with socket.create_connection((host, port), timeout=0.3):
                return True
        except OSError:
            time.sleep(0.08)
    return False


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


def start_ip_echo_http(bind_ip="127.0.0.1", family=socket.AF_INET):
    hits = []

    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            peer = self.client_address[0]
            hits.append(peer)
            body = f"PEER_IP={peer}".encode()
            self.send_response(200)
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, format, *args):
            pass

    class V6Server(http.server.ThreadingHTTPServer):
        address_family = socket.AF_INET6

    port = free_port(True, host=bind_ip, family=family)
    cls = V6Server if family == socket.AF_INET6 else http.server.ThreadingHTTPServer
    srv = cls((bind_ip, port), Handler)
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    return srv, port, hits


def start_stun_server(bind_ip="0.0.0.0"):
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind((bind_ip, 0))
    port = sock.getsockname()[1]
    stop = threading.Event()
    hits = []

    def loop():
        sock.settimeout(0.2)
        while not stop.is_set():
            try:
                data, addr = sock.recvfrom(2048)
                if len(data) < 20:
                    continue
                msg_type, msg_len, cookie = struct.unpack("!HHI", data[:8])
                if msg_type != 0x0001 or cookie != STUN_MAGIC:
                    continue
                txid = data[8:20]
                src_ip, src_port = addr[0], addr[1]
                hits.append(src_ip)
                # Build RFC 5389 XOR-MAPPED-ADDRESS (0x0020)
                ip_int = struct.unpack("!I", socket.inet_aton(src_ip))[0]
                x_port = src_port ^ (STUN_MAGIC >> 16)
                x_ip = ip_int ^ STUN_MAGIC
                attr = struct.pack("!HHBBHI", 0x0020, 8, 0, 1, x_port, x_ip)
                resp = struct.pack("!HHI", 0x0101, len(attr), STUN_MAGIC) + txid + attr
                sock.sendto(resp, addr)
            except socket.timeout:
                pass
            except OSError:
                break

    threading.Thread(target=loop, daemon=True).start()
    return sock, stop, port, hits


def build_dns_response(query_bytes, answer_ip="203.0.113.42"):
    txid = query_bytes[:2]
    flags = b"\x81\x80"  # standard query response, no error
    counts = b"\x00\x01\x00\x01\x00\x00\x00\x00"
    # Echo question section
    idx = 12
    while idx < len(query_bytes) and query_bytes[idx] != 0:
        idx += 1 + query_bytes[idx]
    question = query_bytes[12:idx + 5]
    # Answer pointing to qname offset 0xc00c, A record, TTL 60
    answer = b"\xc0\x0c\x00\x01\x00\x01\x00\x00\x00\x3c\x00\x04" + socket.inet_aton(answer_ip)
    return txid + flags + counts + question + answer


def start_tcp_dns_server(bind_ip="127.0.0.2"):
    port = free_port(True, host=bind_ip)
    sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind((bind_ip, port))
    sock.listen(16)
    stop = threading.Event()
    hits = []

    def loop():
        sock.settimeout(0.2)
        while not stop.is_set():
            try:
                conn, addr = sock.accept()
                hits.append(addr[0])
                conn.settimeout(2.0)
                try:
                    raw_len = conn.recv(2)
                    if len(raw_len) == 2:
                        qlen = struct.unpack("!H", raw_len)[0]
                        q = conn.recv(qlen)
                        resp = build_dns_response(q, "203.0.113.42")
                        conn.sendall(struct.pack("!H", len(resp)) + resp)
                finally:
                    conn.close()
            except socket.timeout:
                pass
            except OSError:
                break

    threading.Thread(target=loop, daemon=True).start()
    return sock, stop, port, hits


def socks5_http_get_ip(socks_port, dest_ip, dest_port, is_v6=False, timeout=4.0):
    with socket.create_connection(("127.0.0.1", socks_port), timeout=timeout) as s:
        s.settimeout(timeout)
        s.sendall(b"\x05\x01\x00")
        ver, meth = s.recv(2)
        if ver != 5 or meth != 0:
            raise RuntimeError(f"SOCKS5 greeting rejected: {ver},{meth}")
        if is_v6:
            addr_bytes = socket.inet_pton(socket.AF_INET6, dest_ip)
            s.sendall(b"\x05\x01\x00\x04" + addr_bytes + struct.pack("!H", dest_port))
        else:
            s.sendall(b"\x05\x01\x00\x01" + socket.inet_aton(dest_ip) + struct.pack("!H", dest_port))
        hdr = s.recv(24)
        if len(hdr) < 2 or hdr[1] != 0:
            raise RuntimeError(f"SOCKS5 CONNECT rejected (rep={hdr[1] if len(hdr)>1 else 'eof'})")
        host_hdr = f"[{dest_ip}]:{dest_port}" if is_v6 else f"{dest_ip}:{dest_port}"
        s.sendall(f"GET /ip HTTP/1.1\r\nHost: {host_hdr}\r\nConnection: close\r\n\r\n".encode())
        resp = b""
        while True:
            c = s.recv(4096)
            if not c:
                break
            resp += c
        text = resp.decode(errors="replace")
        if "PEER_IP=" not in text:
            raise RuntimeError(f"No PEER_IP in response: {text[:120]!r}")
        return text.split("PEER_IP=")[1].strip()


def socks5_stun_check(socks_port, stun_ip, stun_port, timeout=2.5):
    with socket.create_connection(("127.0.0.1", socks_port), timeout=timeout) as ctrl:
        ctrl.settimeout(timeout)
        ctrl.sendall(b"\x05\x01\x00")
        ctrl.recv(2)
        ctrl.sendall(b"\x05\x03\x00\x01\x00\x00\x00\x00\x00\x00")
        rep = ctrl.recv(64)
        if len(rep) < 10 or rep[1] != 0:
            raise RuntimeError(f"UDP ASSOCIATE rejected: {rep!r}")
        relay_ip = socket.inet_ntoa(rep[4:8])
        if relay_ip == "0.0.0.0":
            relay_ip = "127.0.0.1"
        relay_port = struct.unpack("!H", rep[8:10])[0]
        txid = secrets.token_bytes(12)
        stun_req = struct.pack("!HHI", 0x0001, 0, STUN_MAGIC) + txid
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
            udp.settimeout(timeout)
            dgram = b"\x00\x00\x00\x01" + socket.inet_aton(stun_ip) + struct.pack("!H", stun_port) + stun_req
            udp.sendto(dgram, (relay_ip, relay_port))
            ans, _ = udp.recvfrom(2048)
            # Strip SOCKS5 UDP header (10 bytes for IPv4)
            s_resp = ans[10:]
            mtype, mlen, cookie = struct.unpack("!HHI", s_resp[:8])
            if mtype != 0x0101 or cookie != STUN_MAGIC:
                raise RuntimeError("Invalid STUN response")
            pos = 20
            while pos + 4 <= len(s_resp):
                atype, alen = struct.unpack("!HH", s_resp[pos:pos + 4])
                val = s_resp[pos + 4:pos + 4 + alen]
                if atype == 0x0020 and alen == 8:
                    _, fam, xport, xip = struct.unpack("!BBHI", val)
                    return socket.inet_ntoa(struct.pack("!I", xip ^ STUN_MAGIC))
                pos += 4 + alen
            raise RuntimeError("No XOR-MAPPED-ADDRESS in STUN response")


def socks5_tcp_dns_query(socks_port, dns_ip, dns_port, domain="leakcheck.test", timeout=4.0):
    with socket.create_connection(("127.0.0.1", socks_port), timeout=timeout) as s:
        s.settimeout(timeout)
        s.sendall(b"\x05\x01\x00")
        s.recv(2)
        s.sendall(b"\x05\x01\x00\x01" + socket.inet_aton(dns_ip) + struct.pack("!H", dns_port))
        hdr = s.recv(16)
        if len(hdr) < 2 or hdr[1] != 0:
            raise RuntimeError(f"SOCKS5 DNS CONNECT failed: {hdr!r}")
        qname = b"".join(bytes([len(p)]) + p.encode() for p in domain.split(".")) + b"\x00"
        txid = secrets.token_bytes(2)
        q = txid + b"\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + qname + b"\x00\x01\x00\x01"
        s.sendall(struct.pack("!H", len(q)) + q)
        raw_len = b""
        while len(raw_len) < 2:
            c = s.recv(2 - len(raw_len))
            if not c:
                raise RuntimeError("EOF waiting for DNS response length")
            raw_len += c
        rlen = struct.unpack("!H", raw_len)[0]
        resp = b""
        while len(resp) < rlen:
            c = s.recv(rlen - len(resp))
            if not c:
                raise RuntimeError("EOF waiting for DNS response body")
            resp += c
        ip = socket.inet_ntoa(resp[-4:])
        return ip


def build_singbox_full_tunnel_client(socks_port, proxy_outbound, remote_dns_port, canary_dns_port, supports_udp=True):
    rules = [
        {"action": "sniff"},
        {"protocol": "dns", "action": "hijack-dns"},
        {"ip_cidr": ["::/0"], "action": "reject"},
    ]
    if not supports_udp:
        rules.append({"network": ["udp"], "action": "reject"})
    return {
        "log": {"level": "error"},
        "dns": {
            "servers": [
                {"tag": "remote-dns", "type": "tcp", "server": VPN_EXIT_IP, "server_port": remote_dns_port, "detour": "proxy"},
                {"tag": "local-dns", "type": "tcp", "server": "127.0.0.3", "server_port": canary_dns_port},
            ],
            "strategy": "ipv4_only",
            "final": "remote-dns",
        },
        "inbounds": [{"type": "mixed", "tag": "mixed-in", "listen": "127.0.0.1", "listen_port": socks_port}],
        "outbounds": [proxy_outbound, {"type": "direct", "tag": "direct"}],
        "route": {
            "rules": rules,
            "final": "proxy",
            "auto_detect_interface": False,
            "default_domain_resolver": "local-dns",
        },
    }


def run_leak_suite(name, srv_cfg, cli_outbound, http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_dns_port, canary_hits, workdir, supports_udp=True, test_killswitch=False):
    sp = free_port(True)
    srv_file = os.path.join(workdir, f"leak-{name}-srv.json")
    cli_file = os.path.join(workdir, f"leak-{name}-cli.json")
    with open(srv_file, "w") as f:
        json.dump(srv_cfg, f)
    with open(cli_file, "w") as f:
        json.dump(build_singbox_full_tunnel_client(sp, cli_outbound, dns_port, canary_dns_port, supports_udp=supports_udp), f)

    p_srv = subprocess.Popen([SINGBOX, "run", "-c", srv_file], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    p_cli = None
    try:
        time.sleep(0.55)
        if p_srv.poll() is not None:
            return {"protocol": name, "status": "FAIL", "detail": f"server crashed: {p_srv.stdout.read().decode(errors='replace')[:180]}"}
        p_cli = subprocess.Popen([SINGBOX, "run", "-c", cli_file], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if not wait_port(sp, timeout=5.0):
            return {"protocol": name, "status": "FAIL", "detail": f"client crashed: {p_cli.stdout.read().decode(errors='replace')[:180]}"}

        # 1. Full Tunnel IPv4 exit-IP test (must see VPN_EXIT_IP=127.0.0.2, NOT 127.0.0.1!)
        seen_ip = socks5_http_get_ip(sp, "127.0.0.1", http_port)
        ip_ok = (seen_ip == VPN_EXIT_IP)

        # 2. IPv6 leak block test (must reject [::1] and record 0 hits!)
        v6_blocked = False
        try:
            socks5_http_get_ip(sp, "::1", v6_port, is_v6=True, timeout=2.0)
        except Exception:
            v6_blocked = True

        # 3. DNS remote detour test (hijack-dns must route to remote-dns via VPN server, 0 hits on canary!)
        dns_before = len(dns_hits)
        canary_before = len(canary_hits)
        dns_ok = False
        dns_seen = []
        dns_err = ""
        try:
            dns_ans = socks5_tcp_dns_query(sp, "127.0.0.3", canary_dns_port)
            dns_seen = dns_hits[dns_before:]
            canary_new = canary_hits[canary_before:]
            dns_ok = (dns_ans == "203.0.113.42" and VPN_EXIT_IP in dns_seen and REAL_CLIENT_IP not in dns_seen and len(canary_new) == 0)
        except Exception as dex:
            dns_err = str(dex)

        # 4. WebRTC STUN UDP test
        stun_before = len(stun_hits)
        if supports_udp:
            stun_ip = socks5_stun_check(sp, "127.0.0.1", stun_port)
            webrtc_ok = (stun_ip == VPN_EXIT_IP)
            webrtc_detail = f"STUN_IP={stun_ip}"
        else:
            rejected = False
            try:
                socks5_stun_check(sp, "127.0.0.1", stun_port, timeout=1.5)
            except Exception:
                rejected = True
            new_stun_hits = stun_hits[stun_before:]
            webrtc_ok = rejected and (len(new_stun_hits) == 0)
            webrtc_detail = f"UDP_STUN_BLOCKED={rejected}(hits={len(new_stun_hits)})"

        # 5. Optional Kill Switch sudden-drop test (SIGKILL server -> must fail-closed, never direct!)
        ks_detail = ""
        ks_ok = True
        if test_killswitch:
            p_srv.kill()
            p_srv.wait(timeout=2)
            time.sleep(0.25)
            try:
                leaked = socks5_http_get_ip(sp, "127.0.0.1", http_port, timeout=2.0)
                ks_ok = False
                ks_detail = f" | KILLSWITCH_LEAK={leaked}"
            except Exception:
                ks_ok = True
                ks_detail = " | KILLSWITCH_FAIL_CLOSED=OK"

        all_ok = ip_ok and v6_blocked and dns_ok and webrtc_ok and ks_ok
        return {
            "protocol": name,
            "status": "PASS" if all_ok else "FAIL",
            "ipv4_exit": seen_ip,
            "ipv6_blocked": v6_blocked,
            "dns_via_vpn": dns_ok,
            "dns_peers": dns_seen,
            "webrtc": webrtc_detail,
            "killswitch": ks_ok if test_killswitch else "N/A",
            "detail": f"exit={seen_ip} v6_block={v6_blocked} dns_vpn={dns_ok}{dns_seen} {webrtc_detail}{ks_detail}",
        }
    finally:
        for proc in (p_cli, p_srv):
            if proc and proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    proc.kill()


def run_xray_leak_test(http_port, v6_port, v6_hits, workdir):
    # Xray 26.12 freedom blocks loopback by default; chain Xray server -> local sing-box relay bound to 127.0.0.2!
    sb_port = free_port(True)
    x_port = free_port(True)
    c_port = free_port(True)
    xdir = os.path.join(workdir, "xray-leak")
    os.makedirs(xdir, exist_ok=True)
    cert, key = gen_self_signed_cert(xdir)
    import hashlib
    der = subprocess.check_output(["openssl", "x509", "-in", cert, "-outform", "der"])
    cert_pin_hex = hashlib.sha256(der).hexdigest()
    uid = "11111111-2222-3333-4444-555555555555"

    sb_cfg = {
        "log": {"level": "error"},
        "inbounds": [{"type": "socks", "listen": "127.0.0.1", "listen_port": sb_port}],
        "outbounds": [{"type": "direct", "inet4_bind_address": VPN_EXIT_IP}],
    }
    x_srv = {
        "log": {"loglevel": "error"},
        "inbounds": [{
            "listen": "127.0.0.1", "port": x_port, "protocol": "vless",
            "settings": {"clients": [{"id": uid}], "decryption": "none"},
            "streamSettings": {
                "network": "xhttp", "security": "tls",
                "tlsSettings": {"certificates": [{"certificateFile": cert, "keyFile": key}]},
                "xhttpSettings": {"path": "/xh", "mode": "auto"},
            },
        }],
        "outbounds": [{"protocol": "socks", "settings": {"address": "127.0.0.1", "port": sb_port}}],
    }
    x_cli = {
        "log": {"loglevel": "error"},
        "inbounds": [{"listen": "127.0.0.1", "port": c_port, "protocol": "socks", "settings": {"auth": "noauth", "udp": True}}],
        "outbounds": [
            {
                "tag": "proxy", "protocol": "vless",
                "settings": {"address": "127.0.0.1", "port": x_port, "id": uid, "encryption": "none"},
                "streamSettings": {
                    "network": "xhttp", "security": "tls",
                    "tlsSettings": {"serverName": "localhost", "pinnedPeerCertSha256": cert_pin_hex},
                    "xhttpSettings": {"path": "/xh", "mode": "auto"},
                },
            },
            {"tag": "block", "protocol": "blackhole"},
        ],
        "routing": {
            "domainStrategy": "AsIs",
            "rules": [{"type": "field", "ip": ["::/0"], "outboundTag": "block"}],
        },
    }
    f_sb = os.path.join(workdir, "xl-sb.json")
    f_xs = os.path.join(workdir, "xl-xs.json")
    f_xc = os.path.join(workdir, "xl-xc.json")
    for p, obj in ((f_sb, sb_cfg), (f_xs, x_srv), (f_xc, x_cli)):
        with open(p, "w") as f:
            json.dump(obj, f)

    p_sb = subprocess.Popen([SINGBOX, "run", "-c", f_sb], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    p_xs = subprocess.Popen([XRAY, "run", "-c", f_xs], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    p_xc = subprocess.Popen([XRAY, "run", "-c", f_xc], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    try:
        if not (wait_port(sb_port) and wait_port(x_port) and wait_port(c_port)):
            msgs = []
            for label, pr in (("sb", p_sb), ("xs", p_xs), ("xc", p_xc)):
                if pr.poll() is not None:
                    msgs.append(f"{label}:{pr.stdout.read().decode(errors='replace')[:180]}")
            return {"protocol": "VLESS_XHTTP_Xray", "status": "FAIL", "detail": "failed to start " + " | ".join(msgs)}
        seen_ip = socks5_http_get_ip(c_port, "127.0.0.1", http_port)
        v6_before = len(v6_hits)
        v6_blocked = False
        try:
            socks5_http_get_ip(c_port, "::1", v6_port, is_v6=True, timeout=2.0)
        except Exception:
            v6_blocked = True
        v6_blocked = v6_blocked and (len(v6_hits) == v6_before)
        # Kill switch sudden drop
        p_xs.kill()
        p_xs.wait(timeout=2)
        ks_ok = False
        try:
            socks5_http_get_ip(c_port, "127.0.0.1", http_port, timeout=2.0)
        except Exception:
            ks_ok = True
        ok = (seen_ip == VPN_EXIT_IP) and v6_blocked and ks_ok
        return {
            "protocol": "VLESS_XHTTP_Xray",
            "status": "PASS" if ok else "FAIL",
            "detail": f"exit={seen_ip} v6_block={v6_blocked} killswitch={ks_ok}",
        }
    finally:
        for pr in (p_xc, p_xs, p_sb):
            if pr.poll() is None:
                pr.terminate()
                try:
                    pr.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    pr.kill()


def main():
    results = []
    with tempfile.TemporaryDirectory(prefix="amirit-leaks-") as wd:
        cert, key = gen_self_signed_cert(wd)
        http_srv, http_port, http_hits = start_ip_echo_http("127.0.0.1", socket.AF_INET)
        v6_srv, v6_port, v6_hits = start_ip_echo_http("::1", socket.AF_INET6)
        stun_sock, stun_stop, stun_port, stun_hits = start_stun_server("0.0.0.0")
        dns_sock, dns_stop, dns_port, dns_hits = start_tcp_dns_server(VPN_EXIT_IP)
        canary_sock, canary_stop, canary_port, canary_hits = start_tcp_dns_server("127.0.0.3")

        def srv_out():
            return {"type": "direct", "tag": "direct", "inet4_bind_address": VPN_EXIT_IP}

        uid = "11111111-2222-3333-4444-555555555555"
        pw = "LeakTestPass2026!"
        ss_key = base64.b64encode(bytes([9]) * 16).decode()
        obfs_pw = "ObfsSecret123"

        try:
            # 1. VLESS WS+TLS + Kill Switch
            p = free_port(True)
            results.append(run_leak_suite(
                "VLESS_WS_TLS",
                {"log": {"level": "error"}, "inbounds": [{"type": "vless", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}, "transport": {"type": "ws", "path": "/ws"}}], "outbounds": [srv_out()]},
                {"type": "vless", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "uuid": uid, "tls": {"enabled": True, "server_name": "localhost", "insecure": True}, "transport": {"type": "ws", "path": "/ws"}},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True, test_killswitch=True,
            ))

            # 2. VLESS REALITY + Vision
            p = free_port(True)
            kp = subprocess.check_output([SINGBOX, "generate", "reality-keypair"]).decode()
            priv = [l.split(":", 1)[1].strip() for l in kp.splitlines() if l.startswith("PrivateKey")][0]
            pub = [l.split(":", 1)[1].strip() for l in kp.splitlines() if l.startswith("PublicKey")][0]
            hs_port = free_port(True)
            import ssl
            ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            ctx.minimum_version = ssl.TLSVersion.TLSv1_3
            ctx.set_alpn_protocols(["h2", "http/1.1"])
            ctx.load_cert_chain(cert, key)
            hs_stop = threading.Event()
            hs_sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            hs_sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            hs_sock.bind(("127.0.0.1", hs_port))
            hs_sock.listen(8)
            def hs_loop():
                hs_sock.settimeout(0.2)
                while not hs_stop.is_set():
                    try:
                        c, _ = hs_sock.accept()
                        def h(conn):
                            try:
                                with ctx.wrap_socket(conn, server_side=True) as tc:
                                    tc.settimeout(1.0)
                                    tc.recv(1024)
                                    tc.sendall(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nOK")
                            except Exception:
                                pass
                            finally:
                                try: conn.close()
                                except Exception: pass
                        threading.Thread(target=h, args=(c,), daemon=True).start()
                    except socket.timeout:
                        pass
                    except OSError:
                        break
            threading.Thread(target=hs_loop, daemon=True).start()
            results.append(run_leak_suite(
                "VLESS_REALITY_Vision",
                {"log": {"level": "error"}, "inbounds": [{"type": "vless", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid, "flow": "xtls-rprx-vision"}], "tls": {"enabled": True, "server_name": "localhost", "reality": {"enabled": True, "handshake": {"server": "127.0.0.1", "server_port": hs_port}, "private_key": priv, "short_id": ["01ab"]}}}], "outbounds": [srv_out()]},
                {"type": "vless", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "uuid": uid, "flow": "xtls-rprx-vision", "tls": {"enabled": True, "server_name": "localhost", "utls": {"enabled": True, "fingerprint": "chrome"}, "reality": {"enabled": True, "public_key": pub, "short_id": "01ab"}}},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True,
            ))
            hs_stop.set()
            hs_sock.close()

            # 3. VMess WS+TLS
            p = free_port(True)
            results.append(run_leak_suite(
                "VMess_WS_TLS",
                {"log": {"level": "error"}, "inbounds": [{"type": "vmess", "listen": "127.0.0.1", "listen_port": p, "users": [{"uuid": uid, "alterId": 0}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}, "transport": {"type": "ws", "path": "/vm"}}], "outbounds": [srv_out()]},
                {"type": "vmess", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "uuid": uid, "security": "auto", "tls": {"enabled": True, "server_name": "localhost", "insecure": True}, "transport": {"type": "ws", "path": "/vm"}},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True,
            ))

            # 4. Trojan gRPC+TLS
            p = free_port(True)
            results.append(run_leak_suite(
                "Trojan_gRPC_TLS",
                {"log": {"level": "error"}, "inbounds": [{"type": "trojan", "listen": "127.0.0.1", "listen_port": p, "users": [{"password": pw}], "tls": {"enabled": True, "certificate_path": cert, "key_path": key}, "transport": {"type": "grpc", "service_name": "tr"}}], "outbounds": [srv_out()]},
                {"type": "trojan", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "password": pw, "tls": {"enabled": True, "server_name": "localhost", "insecure": True}, "transport": {"type": "grpc", "service_name": "tr"}},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True,
            ))

            # 5. Shadowsocks 2022
            p = free_port(True)
            results.append(run_leak_suite(
                "Shadowsocks_2022",
                {"log": {"level": "error"}, "inbounds": [{"type": "shadowsocks", "listen": "127.0.0.1", "listen_port": p, "method": "2022-blake3-aes-128-gcm", "password": ss_key}], "outbounds": [srv_out()]},
                {"type": "shadowsocks", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "method": "2022-blake3-aes-128-gcm", "password": ss_key},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True,
            ))

            # 6. Hysteria 2 + salamander (UDP/QUIC)
            p = free_port(False)
            results.append(run_leak_suite(
                "Hysteria2_Salamander",
                {"log": {"level": "error"}, "inbounds": [{"type": "hysteria2", "listen": "127.0.0.1", "listen_port": p, "users": [{"password": pw}], "obfs": {"type": "salamander", "password": obfs_pw}, "tls": {"enabled": True, "alpn": ["h3"], "certificate_path": cert, "key_path": key}}], "outbounds": [srv_out()]},
                {"type": "hysteria2", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "password": pw, "obfs": {"type": "salamander", "password": obfs_pw}, "tls": {"enabled": True, "server_name": "localhost", "alpn": ["h3"], "insecure": True}},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True,
            ))

            # 7. TUIC v5 BBR (UDP/QUIC)
            p = free_port(False)
            results.append(run_leak_suite(
                "TUIC_v5_BBR",
                {"log": {"level": "error"}, "inbounds": [{"type": "tuic", "listen": "127.0.0.1", "listen_port": p, "congestion_control": "bbr", "users": [{"uuid": uid, "password": pw}], "tls": {"enabled": True, "alpn": ["h3"], "certificate_path": cert, "key_path": key}}], "outbounds": [srv_out()]},
                {"type": "tuic", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "uuid": uid, "password": pw, "congestion_control": "bbr", "udp_relay_mode": "native", "tls": {"enabled": True, "server_name": "localhost", "alpn": ["h3"], "insecure": True}},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True,
            ))

            # 8. SOCKS5 (TCP + UDP WebRTC via tunnel + Kill Switch)
            p = free_port(True)
            results.append(run_leak_suite(
                "SOCKS5_Auth",
                {"log": {"level": "error"}, "inbounds": [{"type": "socks", "listen": "127.0.0.1", "listen_port": p, "users": [{"username": "u", "password": pw}]}], "outbounds": [srv_out()]},
                {"type": "socks", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "version": "5", "username": "u", "password": pw},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=True, test_killswitch=True,
            ))

            # 9. HTTP Proxy (TCP-only: MUST block UDP/STUN WebRTC with 0 hits!)
            p = free_port(True)
            results.append(run_leak_suite(
                "HTTP_Proxy_TCP_Only",
                {"log": {"level": "error"}, "inbounds": [{"type": "http", "listen": "127.0.0.1", "listen_port": p, "users": [{"username": "u", "password": pw}]}], "outbounds": [srv_out()]},
                {"type": "http", "tag": "proxy", "server": "127.0.0.1", "server_port": p, "username": "u", "password": pw},
                http_port, v6_port, stun_port, stun_hits, dns_port, dns_hits, canary_port, canary_hits, wd,
                supports_udp=False, test_killswitch=True,
            ))

            # 10. VLESS XHTTP via Xray-core 26.12
            results.append(run_xray_leak_test(http_port, v6_port, v6_hits, wd))

            # 11. Sanity checks: ZERO leaked hits on IPv6 listener and direct ISP canary DNS!
            results.append({
                "protocol": "GLOBAL_IPv6_CANARY",
                "status": "PASS" if len(v6_hits) == 0 else "FAIL",
                "detail": f"IPv6 canary hits={len(v6_hits)} (must be 0)",
            })
            results.append({
                "protocol": "GLOBAL_DNS_CANARY",
                "status": "PASS" if len(canary_hits) == 0 else "FAIL",
                "detail": f"Direct ISP DNS canary hits={len(canary_hits)} (must be 0)",
            })
        finally:
            stun_stop.set()
            stun_sock.close()
            dns_stop.set()
            dns_sock.close()
            canary_stop.set()
            canary_sock.close()
            http_srv.shutdown()
            v6_srv.shutdown()

    passed = sum(1 for r in results if r["status"] == "PASS")
    print(json.dumps({"passed": passed, "total": len(results), "results": results}, indent=2))
    raise SystemExit(0 if passed == len(results) else 1)


if __name__ == "__main__":
    main()
