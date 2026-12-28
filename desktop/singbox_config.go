package main

import (
	"fmt"
	"net/netip"
	"strconv"
	"strings"
)

// BuildSingBoxConfig creates a strict sing-box 1.14.11 JSON configuration.
// Supports VLESS (REALITY/XTLS/TLS/WS/gRPC/HTTPUpgrade), VMess, Trojan, Shadowsocks,
// Hysteria 2, TUIC v5, WireGuard (endpoints API), SSH, SOCKS5, and HTTP Proxy.
func BuildSingBoxConfig(
	p Profile,
	prefs Preferences,
	mixedPort int,
	apiPort int,
	apiSecret string,
	enableTUN bool,
) (map[string]any, error) {
	outbound, isEndpoint, err := buildPrimaryOutbound(p)
	if err != nil {
		return nil, err
	}

	inbounds := []map[string]any{
		{
			"type":        "mixed",
			"tag":         "mixed-in",
			"listen":      "127.0.0.1",
			"listen_port": mixedPort,
		},
	}

	mtu := p.MTU
	if mtu < 1280 || mtu > 9000 {
		mtu = prefs.GlobalMTU
	}
	if mtu < 1280 || mtu > 9000 {
		mtu = 1420
	}

	if enableTUN {
		addrs := []string{"172.19.0.1/30"}
		if prefs.IPv6Mode != "DISABLED_ALLOW_BYPASS" {
			addrs = append(addrs, "fdfe:dcba:9876::1/126")
		}
		inbounds = append(inbounds, map[string]any{
			"type":        "tun",
			"tag":         "tun-in",
			"address":     addrs,
			"mtu":         mtu,
			"auto_route":  true,
			"strict_route": true,
			"stack":       "mixed",
		})
	}

	dnsAddr := strings.Split(strings.TrimSpace(p.DNS), ",")[0]
	if dnsAddr == "" {
		dnsAddr = strings.Split(strings.TrimSpace(prefs.GlobalDNS), ",")[0]
	}
	if dnsAddr == "" {
		dnsAddr = "1.1.1.1"
	}
	dnsServer := map[string]any{
		"tag":    "remote-dns",
		"type":   "udp",
		"server": dnsAddr,
		"detour": "proxy",
	}
	if strings.HasPrefix(dnsAddr, "https://") {
		host := strings.TrimPrefix(dnsAddr, "https://")
		host = strings.SplitN(host, "/", 2)[0]
		dnsServer = map[string]any{
			"tag":    "remote-dns",
			"type":   "https",
			"server": host,
			"detour": "proxy",
		}
	}

	rules := []map[string]any{
		{"action": "sniff"},
		{"protocol": "dns", "action": "hijack-dns"},
	}

	if prefs.BypassLAN {
		rules = append(rules, map[string]any{"ip_is_private": true, "outbound": "direct"})
	}

	if prefs.IPv6Mode == "BLOCK_LEAK" {
		rules = append(rules, map[string]any{"ip_cidr": []string{"::/0"}, "action": "reject"})
	}

	// Block non-DNS UDP / WebRTC STUN on TCP-only protocols (SSH, HTTP proxy) so UDP cannot leak direct.
	if !ProtocolSupportsUDP(p.Protocol) {
		rules = append(rules, map[string]any{"network": "udp", "action": "reject"})
	}

	outbounds := []map[string]any{
		{"type": "direct", "tag": "direct"},
		{"type": "block", "tag": "block"},
	}
	var endpoints []map[string]any
	if isEndpoint {
		endpoints = append(endpoints, outbound)
	} else {
		outbounds = append([]map[string]any{outbound}, outbounds...)
	}

	cfg := map[string]any{
		"log": map[string]any{
			"level":     "warn",
			"timestamp": true,
		},
		"dns": map[string]any{
			"servers": []map[string]any{
				dnsServer,
				{"tag": "local-dns", "type": "local"},
			},
			"final":    "remote-dns",
			"strategy": dnsStrategy(prefs.IPv6Mode),
		},
		"inbounds":  inbounds,
		"outbounds": outbounds,
		"route": map[string]any{
			"rules":                   rules,
			"final":                   "proxy",
			"auto_detect_interface":   enableTUN,
			"default_domain_resolver": "local-dns",
		},
		"experimental": map[string]any{
			"clash_api": map[string]any{
				"external_controller": fmt.Sprintf("127.0.0.1:%d", apiPort),
				"secret":              apiSecret,
			},
		},
	}
	if len(endpoints) > 0 {
		cfg["endpoints"] = endpoints
	}
	return cfg, nil
}

func dnsStrategy(ipv6Mode string) string {
	switch ipv6Mode {
	case "ENABLED":
		return "prefer_ipv4"
	default:
		return "ipv4_only"
	}
}

func buildPrimaryOutbound(p Profile) (map[string]any, bool, error) {
	if strings.TrimSpace(p.Server) == "" || p.Port <= 0 {
		return nil, false, fmt.Errorf("missing server or port")
	}
	switch p.Protocol {
	case ProtoVLESS:
		ob := map[string]any{
			"type":        "vless",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"uuid":        p.UUID,
		}
		if p.Flow != "" {
			ob["flow"] = p.Flow
		}
		attachTLS(ob, p)
		attachTransport(ob, p)
		return ob, false, nil

	case ProtoVMess:
		scy := p.Method
		if scy == "" {
			scy = "auto"
		}
		ob := map[string]any{
			"type":        "vmess",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"uuid":        p.UUID,
			"security":    scy,
		}
		attachTLS(ob, p)
		attachTransport(ob, p)
		return ob, false, nil

	case ProtoTrojan:
		ob := map[string]any{
			"type":        "trojan",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"password":    p.Password,
		}
		attachTLS(ob, p)
		attachTransport(ob, p)
		return ob, false, nil

	case ProtoShadowsocks:
		method := p.Method
		if method == "" {
			method = "aes-256-gcm"
		}
		return map[string]any{
			"type":        "shadowsocks",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"method":      method,
			"password":    p.Password,
		}, false, nil

	case ProtoHysteria2:
		ob := map[string]any{
			"type":        "hysteria2",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"password":    p.Password,
			"tls": map[string]any{
				"enabled":     true,
				"server_name": firstNonEmpty(p.SNI, p.Server),
				"insecure":    p.AllowInsecure,
			},
		}
		if p.Obfs != "" {
			ob["obfs"] = map[string]any{
				"type":     p.Obfs,
				"password": p.ObfsPassword,
			}
		}
		return ob, false, nil

	case ProtoTUIC:
		cc := firstNonEmpty(p.CongestionCtrl, "bbr")
		alpn := splitCSV(p.ALPN)
		if len(alpn) == 0 {
			alpn = []string{"h3"}
		}
		return map[string]any{
			"type":               "tuic",
			"tag":                "proxy",
			"server":             p.Server,
			"server_port":        p.Port,
			"uuid":               p.UUID,
			"password":           p.Password,
			"congestion_control": cc,
			"udp_relay_mode":     firstNonEmpty(p.UDPRelayMode, "native"),
			"tls": map[string]any{
				"enabled":     true,
				"server_name": firstNonEmpty(p.SNI, p.Server),
				"alpn":        alpn,
				"insecure":    p.AllowInsecure,
			},
		}, false, nil

	case ProtoWireGuard:
		var addrs []string
		for _, a := range splitCSV(firstNonEmpty(p.Address, "10.0.0.2/32")) {
			if _, err := netip.ParsePrefix(a); err == nil {
				addrs = append(addrs, a)
			} else if addr, err := netip.ParseAddr(a); err == nil {
				if addr.Is6() {
					addrs = append(addrs, a+"/128")
				} else {
					addrs = append(addrs, a+"/32")
				}
			}
		}
		if len(addrs) == 0 {
			addrs = []string{"10.0.0.2/32"}
		}
		peer := map[string]any{
			"address":       p.Server,
			"port":          p.Port,
			"public_key":    p.PublicKey,
			"allowed_ips":   []string{"0.0.0.0/0", "::/0"},
		}
		if p.PresharedKey != "" {
			peer["pre_shared_key"] = p.PresharedKey
		}
		ep := map[string]any{
			"type":        "wireguard",
			"tag":         "proxy",
			"address":     addrs,
			"private_key": p.PrivateKey,
			"mtu":         maxInt(p.MTU, 1280),
			"peers":       []map[string]any{peer},
		}
		return ep, true, nil

	case ProtoSSH:
		ob := map[string]any{
			"type":        "ssh",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"user":        firstNonEmpty(p.Username, "root"),
		}
		if p.Password != "" {
			ob["password"] = p.Password
		}
		if p.PrivateKey != "" {
			ob["private_key"] = p.PrivateKey
		}
		return ob, false, nil

	case ProtoSOCKS5:
		ob := map[string]any{
			"type":        "socks",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
			"version":     "5",
		}
		if p.Username != "" {
			ob["username"] = p.Username
			ob["password"] = p.Password
		}
		return ob, false, nil

	case ProtoHTTPProxy:
		ob := map[string]any{
			"type":        "http",
			"tag":         "proxy",
			"server":      p.Server,
			"server_port": p.Port,
		}
		if p.Username != "" {
			ob["username"] = p.Username
			ob["password"] = p.Password
		}
		if p.TLS {
			ob["tls"] = map[string]any{
				"enabled":     true,
				"server_name": firstNonEmpty(p.SNI, p.Server),
				"insecure":    p.AllowInsecure,
			}
		}
		return ob, false, nil

	default:
		return nil, false, fmt.Errorf("protocol %s is not executed directly by embedded sing-box core", p.Protocol)
	}
}

func attachTLS(ob map[string]any, p Profile) {
	if !p.TLS && p.PublicKey == "" {
		return
	}
	tlsObj := map[string]any{
		"enabled":     true,
		"server_name": firstNonEmpty(p.SNI, p.Host, p.Server),
		"insecure":    p.AllowInsecure,
	}
	if alpn := splitCSV(p.ALPN); len(alpn) > 0 {
		tlsObj["alpn"] = alpn
	}
	if p.Fingerprint != "" || p.PublicKey != "" {
		tlsObj["utls"] = map[string]any{
			"enabled":     true,
			"fingerprint": firstNonEmpty(p.Fingerprint, "chrome"),
		}
	}
	if p.PublicKey != "" {
		tlsObj["reality"] = map[string]any{
			"enabled":    true,
			"public_key": p.PublicKey,
			"short_id":   p.ShortID,
		}
	}
	ob["tls"] = tlsObj
}

func attachTransport(ob map[string]any, p Profile) {
	switch strings.ToLower(p.Transport) {
	case "ws", "websocket":
		tr := map[string]any{
			"type": "ws",
			"path": firstNonEmpty(p.Path, "/"),
		}
		if h := firstNonEmpty(p.Host, p.SNI); h != "" {
			tr["headers"] = map[string]string{"Host": h}
		}
		ob["transport"] = tr
	case "grpc":
		ob["transport"] = map[string]any{
			"type":         "grpc",
			"service_name": firstNonEmpty(p.ServiceName, p.Path),
		}
	case "httpupgrade":
		tr := map[string]any{
			"type": "httpupgrade",
			"path": firstNonEmpty(p.Path, "/"),
		}
		if h := firstNonEmpty(p.Host, p.SNI); h != "" {
			tr["host"] = h
		}
		ob["transport"] = tr
	case "http", "h2":
		tr := map[string]any{
			"type": "http",
			"path": firstNonEmpty(p.Path, "/"),
		}
		if h := firstNonEmpty(p.Host, p.SNI); h != "" {
			tr["host"] = []string{h}
		}
		ob["transport"] = tr
	}
}

func splitCSV(s string) []string {
	var out []string
	for _, p := range strings.Split(s, ",") {
		if t := strings.TrimSpace(p); t != "" {
			out = append(out, t)
		}
	}
	return out
}

func firstNonEmpty(vals ...string) string {
	for _, v := range vals {
		if strings.TrimSpace(v) != "" {
			return strings.TrimSpace(v)
		}
	}
	return ""
}

func maxInt(a, b int) int {
	if a > b {
		return a
	}
	return b
}

func parsePortStr(p int) string {
	return strconv.Itoa(p)
}
