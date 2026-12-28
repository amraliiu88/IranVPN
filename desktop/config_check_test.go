package main

import (
	"encoding/json"
	"os"
	"os/exec"
	"testing"
)

func TestAllProtocolsPassSingBox114Check(t *testing.T) {
	sb := "/home/antigravity/OmniTunnel/.cache-engines/desktop/bins/sing-box-linux-amd64"
	if _, err := os.Stat(sb); err != nil {
		t.Skip("sing-box binary not cached")
	}

	profiles := []Profile{
		{Name: "VLESS-REALITY", Protocol: ProtoVLESS, Server: "198.51.100.1", Port: 443, UUID: "11111111-2222-3333-4444-555555555555", TLS: true, SNI: "example.com", PublicKey: "kQ7K8m7S2W3e9L0xY2v1N4b6M8p0Q2r4S6t8U0v2W4Q", ShortID: "abcd", Flow: "xtls-rprx-vision", Fingerprint: "chrome"},
		{Name: "VMess-WS", Protocol: ProtoVMess, Server: "198.51.100.2", Port: 443, UUID: "11111111-2222-3333-4444-555555555555", Method: "auto", Transport: "ws", Path: "/ws", Host: "vm.example.com", TLS: true, SNI: "vm.example.com"},
		{Name: "Trojan-gRPC", Protocol: ProtoTrojan, Server: "198.51.100.3", Port: 443, Password: "secret", Transport: "grpc", ServiceName: "svc", TLS: true, SNI: "tr.example.com"},
		{Name: "SS-AEAD", Protocol: ProtoShadowsocks, Server: "198.51.100.4", Port: 8388, Method: "aes-256-gcm", Password: "secret"},
		{Name: "Hy2", Protocol: ProtoHysteria2, Server: "198.51.100.5", Port: 443, Password: "secret", SNI: "hy.example.com", Obfs: "salamander", ObfsPassword: "obfs"},
		{Name: "TUIC", Protocol: ProtoTUIC, Server: "198.51.100.6", Port: 443, UUID: "11111111-2222-3333-4444-555555555555", Password: "secret", SNI: "tu.example.com", ALPN: "h3", CongestionCtrl: "bbr"},
		{Name: "WireGuard", Protocol: ProtoWireGuard, Server: "198.51.100.7", Port: 51820, PrivateKey: "cHJpdmF0ZWtleTEyMzQ1Njc4OTAxMjM0NTY3ODkwMTI=", PublicKey: "cHVibGlja2V5MTIzNDU2Nzg5MDEyMzQ1Njc4OTAxMjM=", Address: "10.0.0.2/32", MTU: 1420},
		{Name: "SSH", Protocol: ProtoSSH, Server: "198.51.100.8", Port: 22, Username: "alice", Password: "secret"},
		{Name: "SOCKS5", Protocol: ProtoSOCKS5, Server: "198.51.100.9", Port: 1080, Username: "u", Password: "p"},
		{Name: "HTTP", Protocol: ProtoHTTPProxy, Server: "198.51.100.10", Port: 8080, Username: "u", Password: "p"},
	}

	prefs := DefaultPreferences()
	for _, tun := range []bool{false, true} {
		mode := "mixed"
		if tun {
			mode = "tun"
		}
		for _, p := range profiles {
			t.Run(p.Name+"_"+mode, func(t *testing.T) {
				cfg, err := BuildSingBoxConfig(p, prefs, 10808, 9090, "tok", tun)
				if err != nil {
					t.Fatalf("build error: %v", err)
				}
				b, _ := json.MarshalIndent(cfg, "", "  ")
				tf, err := os.CreateTemp("", "sbcheck-*.json")
				if err != nil {
					t.Fatal(err)
				}
				defer os.Remove(tf.Name())
				_, _ = tf.Write(b)
				_ = tf.Close()
				out, err := exec.Command(sb, "check", "-c", tf.Name()).CombinedOutput()
				if err != nil {
					t.Fatalf("sing-box check FAILED: %v\n%s\nCONFIG:\n%s", err, string(out), string(b))
				}
			})
		}
	}
}
