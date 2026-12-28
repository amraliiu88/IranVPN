#!/usr/bin/env python3
"""
Local RFC 6455 NDT7-compatible measurement server + RFC 1928 SOCKS5 proxy
used for real end-to-end verification of Amir IT's Go NDT7 client (Linux/Windows)
and Kotlin SpeedTestEngine (direct AND tunneled through SOCKS5).
"""
import base64
import hashlib
import json
import os
import select
import socket
import struct
import sys
import threading
import time

WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"


def ws_send_frame(conn, opcode, payload: bytes):
    l = len(payload)
    hdr = bytearray([0x80 | opcode])
    if l < 126:
        hdr.append(l)
    elif l <= 65535:
        hdr.append(126)
        hdr.extend(struct.pack("!H", l))
    else:
        hdr.append(127)
        hdr.extend(struct.pack("!Q", l))
    conn.sendall(bytes(hdr) + payload)


def ws_recv_frame(conn):
    def read_exact(n):
        buf = bytearray()
        while len(buf) < n:
            chunk = conn.recv(n - len(buf))
            if not chunk:
                return None
            buf.extend(chunk)
        return bytes(buf)

    h = read_exact(2)
    if not h:
        return None, None
    op = h[0] & 0x0F
    masked = (h[1] & 0x80) != 0
    length = h[1] & 0x7F
    if length == 126:
        ext = read_exact(2)
        if not ext:
            return None, None
        length = struct.unpack("!H", ext)[0]
    elif length == 127:
        ext = read_exact(8)
        if not ext:
            return None, None
        length = struct.unpack("!Q", ext)[0]
    mask = read_exact(4) if masked else None
    data = read_exact(length)
    if data is None:
        return None, None
    if mask:
        b = bytearray(data)
        for i in range(length):
            b[i] ^= mask[i & 3]
        data = bytes(b)
    return op, data


def handle_ndt7(conn):
    try:
        conn.settimeout(10)
        hdr_bytes = b""
        while b"\r\n\r\n" not in hdr_bytes and len(hdr_bytes) < 8192:
            chunk = conn.recv(4096)
            if not chunk:
                return
            hdr_bytes += chunk
        hdr_text = hdr_bytes.decode("ascii", errors="ignore")
        lines = hdr_text.split("\r\n")
        if not lines:
            return
        req_line = lines[0]
        parts = req_line.split(" ")
        path = parts[1] if len(parts) > 1 else "/"
        headers = {}
        for ln in lines[1:]:
            if ":" in ln:
                k, v = ln.split(":", 1)
                headers[k.strip().lower()] = v.strip()

        ws_key = headers.get("sec-websocket-key")
        if not ws_key:
            conn.sendall(b"HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n")
            return
        accept = base64.b64encode(hashlib.sha1((ws_key + WS_GUID).encode("ascii")).digest()).decode("ascii")
        proto = headers.get("sec-websocket-protocol", "")
        resp = (
            "HTTP/1.1 101 Switching Protocols\r\n"
            "Upgrade: websocket\r\n"
            "Connection: Upgrade\r\n"
            f"Sec-WebSocket-Accept: {accept}\r\n"
        )
        if "net.measurementlab.ndt.v7" in proto:
            resp += "Sec-WebSocket-Protocol: net.measurementlab.ndt.v7\r\n"
        resp += "\r\n"
        conn.sendall(resp.encode("ascii"))

        if path.startswith("/ndt/v7/download"):
            payload = os.urandom(32768)
            sent = 0
            start = time.monotonic()
            last_info = start
            while time.monotonic() - start < 3.0:
                ws_send_frame(conn, 0x2, payload)
                sent += len(payload)
                now = time.monotonic()
                if now - last_info >= 0.25:
                    # Emit realistic NDT7 TCPInfo JSON (retrans=1% simulated ONLY for framing test? No — read Linux TCP_INFO!)
                    retrans = 0
                    rtt_us = 1200.0
                    try:
                        # Query actual kernel TCP_INFO on Linux (getsockopt SOL_TCP, TCP_INFO=11)
                        raw_info = conn.getsockopt(socket.IPPROTO_TCP, 11, 256)
                        rtt_us = float(struct.unpack_from("I", raw_info, 68)[0])
                        total_retrans = struct.unpack_from("I", raw_info, 100)[0]
                        retrans = total_retrans * 1460
                    except Exception:
                        pass
                    msg = json.dumps({
                        "TCPInfo": {
                            "RTT": rtt_us,
                            "MinRTT": rtt_us,
                            "BytesSent": sent,
                            "BytesRetrans": retrans,
                        }
                    }).encode("utf-8")
                    ws_send_frame(conn, 0x1, msg)
                    last_info = now
            ws_send_frame(conn, 0x8, b"\x03\xe8")
        elif path.startswith("/ndt/v7/upload"):
            start = time.monotonic()
            while time.monotonic() - start < 5.0:
                op, data = ws_recv_frame(conn)
                if op is None or op == 0x8:
                    break
                if op == 0x9:
                    ws_send_frame(conn, 0xA, data)
    except Exception:
        pass
    finally:
        try:
            conn.close()
        except Exception:
            pass


def start_ndt7_server():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", 0))
    srv.listen(16)
    port = srv.getsockname()[1]

    def loop():
        while True:
            try:
                c, _ = srv.accept()
                threading.Thread(target=handle_ndt7, args=(c,), daemon=True).start()
            except Exception:
                break

    threading.Thread(target=loop, daemon=True).start()
    return srv, port


def handle_socks5(client, stats):
    upstream = None
    try:
        client.settimeout(10)
        g = client.recv(2)
        if len(g) < 2 or g[0] != 5:
            return
        client.recv(g[1])
        client.sendall(b"\x05\x00")
        hdr = client.recv(4)
        if len(hdr) < 4 or hdr[0] != 5 or hdr[1] != 1:
            client.sendall(b"\x05\x07\x00\x01\x00\x00\x00\x00\x00\x00")
            return
        atyp = hdr[3]
        if atyp == 1:
            host = socket.inet_ntoa(client.recv(4))
        elif atyp == 3:
            ln = client.recv(1)[0]
            host = client.recv(ln).decode("utf-8")
        elif atyp == 4:
            host = socket.inet_ntop(socket.AF_INET6, client.recv(16))
        else:
            return
        port = struct.unpack("!H", client.recv(2))[0]
        upstream = socket.create_connection((host, port), timeout=5)
        client.sendall(b"\x05\x00\x00\x01\x00\x00\x00\x00\x00\x00")
        stats["connects"] += 1
        socks = [client, upstream]
        while True:
            r, _, _ = select.select(socks, [], [], 5)
            if not r:
                break
            for s in r:
                data = s.recv(65536)
                if not data:
                    return
                dst = upstream if s is client else client
                dst.sendall(data)
                stats["bytes"] += len(data)
    except Exception:
        pass
    finally:
        for s in (client, upstream):
            if s:
                try:
                    s.close()
                except Exception:
                    pass


def start_socks5_server():
    stats = {"connects": 0, "bytes": 0}
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", 0))
    srv.listen(16)
    port = srv.getsockname()[1]

    def loop():
        while True:
            try:
                c, _ = srv.accept()
                threading.Thread(target=handle_socks5, args=(c, stats), daemon=True).start()
            except Exception:
                break

    threading.Thread(target=loop, daemon=True).start()
    return srv, port, stats


if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else "serve"
    ndt_srv, ndt_port = start_ndt7_server()
    s5_srv, s5_port, s5_stats = start_socks5_server()
    print(json.dumps({"ndt7_port": ndt_port, "socks5_port": s5_port}), flush=True)
    if mode == "serve":
        try:
            while True:
                time.sleep(0.5)
        except KeyboardInterrupt:
            pass
        print(json.dumps({"socks5_stats": s5_stats}), flush=True)
    elif mode == "run_go":
        import subprocess
        bin_path = sys.argv[2]
        out = subprocess.check_output(
            [bin_path, "-server", f"http://127.0.0.1:{ndt_port}", "-duration", "2", "-json"],
            text=True,
        )
        print(out)
        ndt_srv.close()
        s5_srv.close()
