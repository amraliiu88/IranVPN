package main

import (
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"
)

func decodeB64Loose(s string) ([]byte, error) {
	s = strings.TrimSpace(s)
	s = strings.ReplaceAll(s, "-", "+")
	s = strings.ReplaceAll(s, "_", "/")
	if m := len(s) % 4; m != 0 {
		s += strings.Repeat("=", 4-m)
	}
	return base64.StdEncoding.DecodeString(s)
}

func profileFingerprint(p Profile) string {
	raw := fmt.Sprintf("%s|%s|%d|%s|%s|%s|%s|%s|%s",
		p.Protocol, strings.ToLower(strings.TrimSpace(p.Server)), p.Port,
		p.UUID, p.Username, p.Password, p.Secret, p.PublicKey, p.Path)
	sum := sha256.Sum256([]byte(raw))
	return hex.EncodeToString(sum[:])
}

func ParseBatch(rawText string, existing []Profile) BatchImportReport {
	report := BatchImportReport{Items: []ImportItem{}}
	seen := map[string]bool{}
	for _, ex := range existing {
		seen[profileFingerprint(ex)] = true
	}

	trim := strings.TrimSpace(rawText)
	if trim == "" {
		return report
	}

	// Reject encrypted NPV formats honestly
	if strings.HasPrefix(strings.ToLower(trim), "npvs1:") {
		report.Items = append(report.Items, ImportItem{
			Status: "INCOMPATIBLE",
			Name:   "NPV Encrypted File",
			Reason: "Encrypted npvs1: containers cannot be decoded without proprietary NPV key.",
		})
		report.Incompatible++
		return report
	}

	// 1. Check Iran VPN JSON backup/profile export
	if strings.HasPrefix(trim, "{") || strings.HasPrefix(trim, "[") {
		if items, ok := parseJSONInput(trim); ok {
			for _, it := range items {
				appendItem(&report, it, seen)
			}
			return report
		}
	}

	// 2. Check WireGuard INI (.conf)
	if strings.Contains(trim, "[Interface]") && strings.Contains(trim, "[Peer]") {
		it := parseWireGuardConf(trim)
		appendItem(&report, it, seen)
		return report
	}

	// 3. Check OpenVPN (.ovpn)
	if strings.Contains(trim, "remote ") && (strings.Contains(trim, "<ca>") || strings.Contains(trim, "client") || strings.Contains(trim, "dev tun")) {
		it := parseOvpn(trim)
		appendItem(&report, it, seen)
		return report
	}

	// 4. Whole-blob Base64 subscription decode (only if single token with no "://")
	if !strings.Contains(trim, "://") && !strings.Contains(trim, "\n") && len(trim) > 20 {
		if decoded, err := decodeB64Loose(trim); err == nil {
			ds := strings.TrimSpace(string(decoded))
			if strings.Contains(ds, "://") {
				trim = ds
			}
		}
	}

	// 5. Line-by-line parse
	for _, line := range strings.Split(trim, "\n") {
		line = strings.TrimSpace(line)
		if line == "" || strings.HasPrefix(line, "#") || strings.HasPrefix(line, "//") {
			continue
		}
		it := parseSingleLine(line)
		appendItem(&report, it, seen)
	}
	return report
}

func appendItem(report *BatchImportReport, it ImportItem, seen map[string]bool) {
	if it.Status == "IMPORTED" && it.Profile != nil {
		fp := profileFingerprint(*it.Profile)
		if seen[fp] {
			report.Items = append(report.Items, ImportItem{
				Status:   "DUPLICATE",
				Protocol: it.Profile.Protocol,
				Name:     it.Profile.Name,
				Reason:   "Already exists in vault",
			})
			report.Duplicates++
			return
		}
		seen[fp] = true
		report.Imported++
	} else {
		switch it.Status {
		case "INCOMPLETE":
			report.Incomplete++
		case "INVALID":
			report.Invalid++
		case "INCOMPATIBLE":
			report.Incompatible++
		case "SUBSCRIPTION":
			report.Subscriptions++
		}
	}
	report.Items = append(report.Items, it)
}

func parseJSONInput(trim string) ([]ImportItem, bool) {
	var single Profile
	if err := json.Unmarshal([]byte(trim), &single); err == nil && single.Protocol != "" && single.Server != "" {
		if single.ID == "" {
			single.ID = newID()
		}
		if single.Group == "" {
			single.Group = "Default"
		}
		if single.CreatedAt == 0 {
			single.CreatedAt = nowMs()
		}
		single.UpdatedAt = nowMs()
		return []ImportItem{{Status: "IMPORTED", Protocol: single.Protocol, Name: single.Name, Profile: &single}}, true
	}
	var arr []Profile
	if err := json.Unmarshal([]byte(trim), &arr); err == nil && len(arr) > 0 && arr[0].Protocol != "" {
		out := make([]ImportItem, 0, len(arr))
		for _, p := range arr {
			if p.ID == "" {
				p.ID = newID()
			}
			if p.Group == "" {
				p.Group = "Default"
			}
			p.CreatedAt = nowMs()
			p.UpdatedAt = nowMs()
			cp := p
			out = append(out, ImportItem{Status: "IMPORTED", Protocol: cp.Protocol, Name: cp.Name, Profile: &cp})
		}
		return out, true
	}
	var vault VaultData
	if err := json.Unmarshal([]byte(trim), &vault); err == nil && len(vault.Profiles) > 0 {
		out := make([]ImportItem, 0, len(vault.Profiles))
		for _, p := range vault.Profiles {
			if p.ID == "" {
				p.ID = newID()
			}
			cp := p
			out = append(out, ImportItem{Status: "IMPORTED", Protocol: cp.Protocol, Name: cp.Name, Profile: &cp})
		}
		return out, true
	}
	// Open unencrypted NPV JSON hint
	var m map[string]any
	if err := json.Unmarshal([]byte(trim), &m); err == nil {
		if uriStr, ok := m["uri"].(string); ok && strings.Contains(uriStr, "://") {
			return []ImportItem{parseSingleLine(uriStr)}, true
		}
	}
	return nil, false
}

func parseSingleLine(line string) ImportItem {
	lower := strings.ToLower(line)
	switch {
	case strings.HasPrefix(lower, "npvs1:"):
		return ImportItem{Status: "INCOMPATIBLE", Name: "NPV Encrypted", Reason: "Encrypted npvs1: format is proprietary and not supported."}
	case strings.HasPrefix(lower, "npvo1:") || strings.HasPrefix(lower, "npvt1:"):
		b64 := line[6:]
		if dec, err := decodeB64Loose(b64); err == nil {
			ds := strings.TrimSpace(string(dec))
			if strings.Contains(ds, "://") {
				return parseSingleLine(ds)
			}
			if items, ok := parseJSONInput(ds); ok && len(items) > 0 {
				return items[0]
			}
		}
		return ImportItem{Status: "INVALID", Name: "NPV", Reason: "Malformed NPVO1/NPVT1 payload."}
	case strings.HasPrefix(lower, "vless://"):
		return parseVLESS(line)
	case strings.HasPrefix(lower, "vmess://"):
		return parseVMess(line)
	case strings.HasPrefix(lower, "trojan://"):
		return parseTrojan(line)
	case strings.HasPrefix(lower, "ss://"):
		return parseSS(line)
	case strings.HasPrefix(lower, "ssr://"):
		return ImportItem{Status: "INCOMPATIBLE", Protocol: ProtoSSR, Name: "ShadowsocksR", Reason: "ShadowsocksR is deprecated/unmaintained and not executed by sing-box 1.14."}
	case strings.HasPrefix(lower, "hy2://") || strings.HasPrefix(lower, "hysteria2://"):
		return parseHy2(line)
	case strings.HasPrefix(lower, "tuic://"):
		return parseTUIC(line)
	case strings.HasPrefix(lower, "wireguard://") || strings.HasPrefix(lower, "wg://"):
		return parseWireGuardURI(line)
	case strings.HasPrefix(lower, "ssh://"):
		return parseSSH(line)
	case strings.HasPrefix(lower, "socks5://") || strings.HasPrefix(lower, "socks://") || strings.HasPrefix(lower, "socks5h://"):
		return parseSocksURI(line)
	case strings.HasPrefix(lower, "http://") && strings.Contains(line, "@"),
		strings.HasPrefix(lower, "https://") && strings.Contains(line, "@"):
		return parseHTTPProxyURI(line)
	case strings.HasPrefix(lower, "https://t.me/proxy"), strings.HasPrefix(lower, "http://t.me/proxy"), strings.HasPrefix(lower, "tg://proxy"):
		return parseTelegramMTProto(line)
	case strings.HasPrefix(lower, "https://t.me/socks"), strings.HasPrefix(lower, "http://t.me/socks"), strings.HasPrefix(lower, "tg://socks"):
		return parseTelegramSocks(line)
	case strings.HasPrefix(lower, "https://"):
		return ImportItem{Status: "SUBSCRIPTION", URL: line, Name: "HTTPS Subscription"}
	case strings.HasPrefix(lower, "http://"):
		return ImportItem{Status: "INVALID", Reason: "Insecure HTTP subscription URLs are rejected; use HTTPS."}
	default:
		return ImportItem{Status: "INVALID", Reason: "Unrecognized config format or URI scheme."}
	}
}

func makeBase(proto, name, server string, port int) Profile {
	now := nowMs()
	if strings.TrimSpace(name) == "" {
		name = fmt.Sprintf("%s %s", proto, server)
	}
	return Profile{
		ID:        newID(),
		Name:      strings.TrimSpace(name),
		Group:     "Default",
		Protocol:  proto,
		Server:    strings.TrimSpace(server),
		Port:      port,
		CreatedAt: now,
		UpdatedAt: now,
		Quota:     DataQuota{Unit: "GB", WarningPercent: 80, LimitValue: 50},
	}
}

func parsePort(s string, def int) int {
	if p, err := strconv.Atoi(strings.TrimSpace(s)); err == nil && p > 0 && p <= 65535 {
		return p
	}
	return def
}

func parseVLESS(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoVLESS, Reason: "Malformed vless:// URI"}
	}
	q := u.Query()
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoVLESS, name, u.Hostname(), parsePort(u.Port(), 443))
	p.UUID = u.User.Username()
	sec := strings.ToLower(q.Get("security"))
	p.TLS = sec == "tls" || sec == "reality" || sec == "xtls"
	p.Transport = strings.ToLower(q.Get("type"))
	if p.Transport == "" {
		p.Transport = "tcp"
	}
	p.SNI = q.Get("sni")
	p.Host = q.Get("host")
	p.Path = q.Get("path")
	p.ServiceName = q.Get("serviceName")
	p.Fingerprint = q.Get("fp")
	p.ALPN = q.Get("alpn")
	p.Flow = q.Get("flow")
	p.PublicKey = q.Get("pbk")
	p.ShortID = q.Get("sid")
	p.AllowInsecure = q.Get("allowInsecure") == "1" || strings.EqualFold(q.Get("allowInsecure"), "true")
	var missing []string
	if p.UUID == "" {
		missing = append(missing, "uuid")
	}
	if len(missing) > 0 {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoVLESS, Name: p.Name, MissingFields: missing, Profile: &p, Reason: "Missing UUID"}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoVLESS, Name: p.Name, Profile: &p}
}

func parseVMess(line string) ImportItem {
	body := line[len("vmess://"):]
	if i := strings.Index(body, "#"); i >= 0 {
		body = body[:i]
	}
	dec, err := decodeB64Loose(body)
	if err != nil {
		return ImportItem{Status: "INVALID", Protocol: ProtoVMess, Reason: "Invalid Base64 in vmess://"}
	}
	var m map[string]any
	if err := json.Unmarshal(dec, &m); err != nil {
		return ImportItem{Status: "INVALID", Protocol: ProtoVMess, Reason: "Invalid JSON inside vmess://"}
	}
	str := func(k string) string {
		if v, ok := m[k]; ok && v != nil {
			return fmt.Sprint(v)
		}
		return ""
	}
	server := str("add")
	if server == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoVMess, Reason: "Missing server address (add)"}
	}
	p := makeBase(ProtoVMess, str("ps"), server, parsePort(str("port"), 443))
	p.UUID = str("id")
	p.Method = str("scy")
	if p.Method == "" {
		p.Method = "auto"
	}
	p.Transport = strings.ToLower(str("net"))
	if p.Transport == "" {
		p.Transport = "tcp"
	}
	p.TLS = strings.EqualFold(str("tls"), "tls")
	p.SNI = str("sni")
	p.Host = str("host")
	p.Path = str("path")
	p.ALPN = str("alpn")
	p.Fingerprint = str("fp")
	if p.UUID == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoVMess, Name: p.Name, MissingFields: []string{"uuid"}, Profile: &p, Reason: "Missing UUID"}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoVMess, Name: p.Name, Profile: &p}
}

func parseTrojan(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoTrojan, Reason: "Malformed trojan:// URI"}
	}
	q := u.Query()
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoTrojan, name, u.Hostname(), parsePort(u.Port(), 443))
	p.Password = u.User.Username()
	p.TLS = q.Get("security") != "none"
	p.Transport = strings.ToLower(q.Get("type"))
	if p.Transport == "" {
		p.Transport = "tcp"
	}
	p.SNI = q.Get("sni")
	p.Host = q.Get("host")
	p.Path = q.Get("path")
	p.ServiceName = q.Get("serviceName")
	p.Fingerprint = q.Get("fp")
	p.ALPN = q.Get("alpn")
	p.AllowInsecure = q.Get("allowInsecure") == "1" || strings.EqualFold(q.Get("allowInsecure"), "true")
	if p.Password == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoTrojan, Name: p.Name, MissingFields: []string{"password"}, Profile: &p, Reason: "Missing password"}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoTrojan, Name: p.Name, Profile: &p}
}

func parseSS(line string) ImportItem {
	rest := line[len("ss://"):]
	name := ""
	if i := strings.Index(rest, "#"); i >= 0 {
		name, _ = url.QueryUnescape(rest[i+1:])
		rest = rest[:i]
	}
	if i := strings.Index(rest, "?"); i >= 0 {
		rest = rest[:i]
	}
	var method, password, host string
	var port int
	if strings.Contains(rest, "@") {
		parts := strings.SplitN(rest, "@", 2)
		userPart := parts[0]
		hostPort := parts[1]
		if dec, err := decodeB64Loose(userPart); err == nil && strings.Contains(string(dec), ":") {
			userPart = string(dec)
		} else if un, err := url.QueryUnescape(userPart); err == nil && strings.Contains(un, ":") {
			userPart = un
		}
		mp := strings.SplitN(userPart, ":", 2)
		if len(mp) == 2 {
			method, password = mp[0], mp[1]
		}
		u2, err := url.Parse("ss://" + hostPort)
		if err != nil {
			return ImportItem{Status: "INVALID", Protocol: ProtoShadowsocks, Reason: "Malformed ss:// host:port"}
		}
		host = u2.Hostname()
		port = parsePort(u2.Port(), 8388)
	} else {
		dec, err := decodeB64Loose(rest)
		if err != nil {
			return ImportItem{Status: "INVALID", Protocol: ProtoShadowsocks, Reason: "Malformed Base64 ss:// URI"}
		}
		inner := string(dec)
		at := strings.LastIndex(inner, "@")
		if at < 0 {
			return ImportItem{Status: "INVALID", Protocol: ProtoShadowsocks, Reason: "Missing @ in decoded ss://"}
		}
		mp := strings.SplitN(inner[:at], ":", 2)
		if len(mp) == 2 {
			method, password = mp[0], mp[1]
		}
		u2, err := url.Parse("ss://" + inner[at+1:])
		if err != nil {
			return ImportItem{Status: "INVALID", Protocol: ProtoShadowsocks, Reason: "Invalid ss:// endpoint"}
		}
		host = u2.Hostname()
		port = parsePort(u2.Port(), 8388)
	}
	if host == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoShadowsocks, Reason: "Missing server host"}
	}
	p := makeBase(ProtoShadowsocks, name, host, port)
	p.Method = method
	p.Password = password
	if p.Method == "" || p.Password == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoShadowsocks, Name: p.Name, MissingFields: []string{"method", "password"}, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoShadowsocks, Name: p.Name, Profile: &p}
}

func parseHy2(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoHysteria2, Reason: "Malformed hy2:// URI"}
	}
	q := u.Query()
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoHysteria2, name, u.Hostname(), parsePort(u.Port(), 443))
	p.Password = u.User.Username()
	if pw, ok := u.User.Password(); ok && p.Password != "" {
		p.Password = p.Password + ":" + pw
	}
	p.TLS = true
	p.SNI = q.Get("sni")
	p.Obfs = q.Get("obfs")
	p.ObfsPassword = q.Get("obfs-password")
	p.AllowInsecure = q.Get("insecure") == "1" || strings.EqualFold(q.Get("insecure"), "true")
	if p.Password == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoHysteria2, Name: p.Name, MissingFields: []string{"password"}, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoHysteria2, Name: p.Name, Profile: &p}
}

func parseTUIC(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoTUIC, Reason: "Malformed tuic:// URI"}
	}
	q := u.Query()
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoTUIC, name, u.Hostname(), parsePort(u.Port(), 443))
	p.UUID = u.User.Username()
	p.Password, _ = u.User.Password()
	p.TLS = true
	p.SNI = q.Get("sni")
	p.ALPN = q.Get("alpn")
	p.CongestionCtrl = q.Get("congestion_control")
	p.UDPRelayMode = q.Get("udp_relay_mode")
	p.AllowInsecure = q.Get("allow_insecure") == "1"
	if p.UUID == "" || p.Password == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoTUIC, Name: p.Name, MissingFields: []string{"uuid", "password"}, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoTUIC, Name: p.Name, Profile: &p}
}

func parseWireGuardURI(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoWireGuard, Reason: "Malformed wireguard:// URI"}
	}
	q := u.Query()
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoWireGuard, name, u.Hostname(), parsePort(u.Port(), 51820))
	p.PrivateKey, _ = url.QueryUnescape(u.User.Username())
	p.PublicKey = q.Get("publickey")
	if p.PublicKey == "" {
		p.PublicKey = q.Get("peer_public_key")
	}
	p.PresharedKey = q.Get("psk")
	p.Address = q.Get("address")
	if p.Address == "" {
		p.Address = "10.0.0.2/32"
	}
	p.MTU = parsePort(q.Get("mtu"), 1420)
	if p.PrivateKey == "" || p.PublicKey == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoWireGuard, Name: p.Name, MissingFields: []string{"privateKey", "publicKey"}, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoWireGuard, Name: p.Name, Profile: &p}
}

func parseWireGuardConf(raw string) ImportItem {
	p := makeBase(ProtoWireGuard, "WireGuard Config", "", 51820)
	p.RawConfig = raw
	section := ""
	for _, ln := range strings.Split(raw, "\n") {
		ln = strings.TrimSpace(ln)
		if ln == "" || strings.HasPrefix(ln, "#") {
			continue
		}
		if strings.HasPrefix(ln, "[") && strings.HasSuffix(ln, "]") {
			section = strings.ToLower(strings.Trim(ln, "[]"))
			continue
		}
		kv := strings.SplitN(ln, "=", 2)
		if len(kv) != 2 {
			continue
		}
		k := strings.ToLower(strings.TrimSpace(kv[0]))
		v := strings.TrimSpace(kv[1])
		if section == "interface" {
			switch k {
			case "privatekey":
				p.PrivateKey = v
			case "address":
				p.Address = v
			case "dns":
				p.DNS = v
			case "mtu":
				p.MTU = parsePort(v, 1420)
			}
		} else if section == "peer" {
			switch k {
			case "publickey":
				p.PublicKey = v
			case "presharedkey":
				p.PresharedKey = v
			case "endpoint":
				if u, err := url.Parse("wg://" + v); err == nil {
					p.Server = u.Hostname()
					p.Port = parsePort(u.Port(), 51820)
				}
			}
		}
	}
	if p.Server != "" {
		p.Name = "WG " + p.Server
	}
	var missing []string
	if p.Server == "" {
		missing = append(missing, "server")
	}
	if p.PrivateKey == "" {
		missing = append(missing, "privateKey")
	}
	if p.PublicKey == "" {
		missing = append(missing, "publicKey")
	}
	if len(missing) > 0 {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoWireGuard, Name: p.Name, MissingFields: missing, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoWireGuard, Name: p.Name, Profile: &p}
}

func parseOvpn(raw string) ImportItem {
	p := makeBase(ProtoOpenVPN, "OpenVPN Config", "", 1194)
	p.RawConfig = raw
	p.Transport = "udp"
	for _, ln := range strings.Split(raw, "\n") {
		ln = strings.TrimSpace(ln)
		if strings.HasPrefix(ln, "remote ") {
			parts := strings.Fields(ln)
			if len(parts) >= 2 {
				p.Server = parts[1]
				p.Name = "OVPN " + p.Server
			}
			if len(parts) >= 3 {
				p.Port = parsePort(parts[2], 1194)
			}
		} else if strings.HasPrefix(ln, "proto tcp") {
			p.Transport = "tcp"
		}
	}
	if p.Server == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoOpenVPN, Name: p.Name, MissingFields: []string{"server"}, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoOpenVPN, Name: p.Name, Profile: &p}
}

func parseSSH(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoSSH, Reason: "Malformed ssh:// URI"}
	}
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoSSH, name, u.Hostname(), parsePort(u.Port(), 22))
	p.Username = u.User.Username()
	p.Password, _ = u.User.Password()
	if p.Username == "" {
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoSSH, Name: p.Name, MissingFields: []string{"username"}, Profile: &p}
	}
	return ImportItem{Status: "IMPORTED", Protocol: ProtoSSH, Name: p.Name, Profile: &p}
}

func parseSocksURI(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoSOCKS5, Reason: "Malformed socks5:// URI"}
	}
	name, _ := url.QueryUnescape(u.Fragment)
	p := makeBase(ProtoSOCKS5, name, u.Hostname(), parsePort(u.Port(), 1080))
	p.Username = u.User.Username()
	p.Password, _ = u.User.Password()
	return ImportItem{Status: "IMPORTED", Protocol: ProtoSOCKS5, Name: p.Name, Profile: &p}
}

func parseHTTPProxyURI(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil || u.Hostname() == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoHTTPProxy, Reason: "Malformed http:// proxy URI"}
	}
	name, _ := url.QueryUnescape(u.Fragment)
	defPort := 8080
	if strings.EqualFold(u.Scheme, "https") {
		defPort = 443
	}
	p := makeBase(ProtoHTTPProxy, name, u.Hostname(), parsePort(u.Port(), defPort))
	p.Username = u.User.Username()
	p.Password, _ = u.User.Password()
	p.TLS = strings.EqualFold(u.Scheme, "https")
	return ImportItem{Status: "IMPORTED", Protocol: ProtoHTTPProxy, Name: p.Name, Profile: &p}
}

func parseTelegramMTProto(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil {
		return ImportItem{Status: "INVALID", Protocol: ProtoMTProto, Reason: "Malformed MTProto link"}
	}
	q := u.Query()
	srv := q.Get("server")
	sec := q.Get("secret")
	port := parsePort(q.Get("port"), 443)
	if srv == "" || sec == "" {
		p := makeBase(ProtoMTProto, "Telegram MTProto", srv, port)
		p.Secret = sec
		return ImportItem{Status: "INCOMPLETE", Protocol: ProtoMTProto, Name: p.Name, MissingFields: []string{"server", "secret"}, Profile: &p}
	}
	p := makeBase(ProtoMTProto, "TG "+srv, srv, port)
	p.Secret = sec
	return ImportItem{Status: "IMPORTED", Protocol: ProtoMTProto, Name: p.Name, Profile: &p}
}

func parseTelegramSocks(line string) ImportItem {
	u, err := url.Parse(line)
	if err != nil {
		return ImportItem{Status: "INVALID", Protocol: ProtoSOCKS5, Reason: "Malformed Telegram SOCKS link"}
	}
	q := u.Query()
	srv := q.Get("server")
	port := parsePort(q.Get("port"), 1080)
	if srv == "" {
		return ImportItem{Status: "INVALID", Protocol: ProtoSOCKS5, Reason: "Missing server parameter"}
	}
	p := makeBase(ProtoSOCKS5, "TG-SOCKS "+srv, srv, port)
	p.Username = q.Get("user")
	p.Password = q.Get("pass")
	return ImportItem{Status: "IMPORTED", Protocol: ProtoSOCKS5, Name: p.Name, Profile: &p}
}

func ExportShareLink(p Profile) string {
	switch p.Protocol {
	case ProtoVLESS:
		q := url.Values{}
		if p.Transport != "" {
			q.Set("type", p.Transport)
		}
		if p.PublicKey != "" {
			q.Set("security", "reality")
			q.Set("pbk", p.PublicKey)
			if p.ShortID != "" {
				q.Set("sid", p.ShortID)
			}
		} else if p.TLS {
			q.Set("security", "tls")
		} else {
			q.Set("security", "none")
		}
		if p.SNI != "" {
			q.Set("sni", p.SNI)
		}
		if p.Host != "" {
			q.Set("host", p.Host)
		}
		if p.Path != "" {
			q.Set("path", p.Path)
		}
		if p.Flow != "" {
			q.Set("flow", p.Flow)
		}
		if p.Fingerprint != "" {
			q.Set("fp", p.Fingerprint)
		}
		return fmt.Sprintf("vless://%s@%s:%d?%s#%s", url.QueryEscape(p.UUID), p.Server, p.Port, q.Encode(), url.QueryEscape(p.Name))
	case ProtoTrojan:
		q := url.Values{}
		if p.SNI != "" {
			q.Set("sni", p.SNI)
		}
		if p.Transport != "" {
			q.Set("type", p.Transport)
		}
		return fmt.Sprintf("trojan://%s@%s:%d?%s#%s", url.QueryEscape(p.Password), p.Server, p.Port, q.Encode(), url.QueryEscape(p.Name))
	case ProtoShadowsocks:
		cred := base64.RawURLEncoding.EncodeToString([]byte(p.Method + ":" + p.Password))
		return fmt.Sprintf("ss://%s@%s:%d#%s", cred, p.Server, p.Port, url.QueryEscape(p.Name))
	case ProtoHysteria2:
		q := url.Values{}
		if p.SNI != "" {
			q.Set("sni", p.SNI)
		}
		if p.Obfs != "" {
			q.Set("obfs", p.Obfs)
			q.Set("obfs-password", p.ObfsPassword)
		}
		return fmt.Sprintf("hy2://%s@%s:%d?%s#%s", url.QueryEscape(p.Password), p.Server, p.Port, q.Encode(), url.QueryEscape(p.Name))
	case ProtoTUIC:
		q := url.Values{}
		if p.SNI != "" {
			q.Set("sni", p.SNI)
		}
		if p.ALPN != "" {
			q.Set("alpn", p.ALPN)
		}
		if p.CongestionCtrl != "" {
			q.Set("congestion_control", p.CongestionCtrl)
		}
		return fmt.Sprintf("tuic://%s:%s@%s:%d?%s#%s", url.QueryEscape(p.UUID), url.QueryEscape(p.Password), p.Server, p.Port, q.Encode(), url.QueryEscape(p.Name))
	case ProtoMTProto:
		return fmt.Sprintf("tg://proxy?server=%s&port=%d&secret=%s", url.QueryEscape(p.Server), p.Port, url.QueryEscape(p.Secret))
	case ProtoSOCKS5:
		auth := ""
		if p.Username != "" {
			auth = url.QueryEscape(p.Username) + ":" + url.QueryEscape(p.Password) + "@"
		}
		return fmt.Sprintf("socks5://%s%s:%d#%s", auth, p.Server, p.Port, url.QueryEscape(p.Name))
	case ProtoHTTPProxy:
		auth := ""
		if p.Username != "" {
			auth = url.QueryEscape(p.Username) + ":" + url.QueryEscape(p.Password) + "@"
		}
		scheme := "http"
		if p.TLS {
			scheme = "https"
		}
		return fmt.Sprintf("%s://%s%s:%d#%s", scheme, auth, p.Server, p.Port, url.QueryEscape(p.Name))
	case ProtoSSH:
		return fmt.Sprintf("ssh://%s:%s@%s:%d#%s", url.QueryEscape(p.Username), url.QueryEscape(p.Password), p.Server, p.Port, url.QueryEscape(p.Name))
	case ProtoWireGuard:
		if p.RawConfig != "" {
			return p.RawConfig
		}
		return fmt.Sprintf("[Interface]\nPrivateKey = %s\nAddress = %s\nMTU = %d\n\n[Peer]\nPublicKey = %s\nEndpoint = %s:%d\nAllowedIPs = 0.0.0.0/0, ::/0\n",
			p.PrivateKey, p.Address, p.MTU, p.PublicKey, p.Server, p.Port)
	default:
		b, _ := json.MarshalIndent(p, "", "  ")
		return string(b)
	}
}

type SubscriptionMeta struct {
	Body          string
	ServerUsed    *int64
	ServerTotal   *int64
	ServerExpire  *int64
}

func FetchSubscription(rawURL string) (SubscriptionMeta, error) {
	if !strings.HasPrefix(strings.ToLower(strings.TrimSpace(rawURL)), "https://") {
		return SubscriptionMeta{}, fmt.Errorf("only HTTPS subscription URLs are permitted")
	}
	cli := &http.Client{Timeout: 15 * time.Second}
	req, err := http.NewRequest("GET", strings.TrimSpace(rawURL), nil)
	if err != nil {
		return SubscriptionMeta{}, err
	}
	req.Header.Set("User-Agent", "IranVPN/1.0")
	resp, err := cli.Do(req)
	if err != nil {
		return SubscriptionMeta{}, err
	}
	defer resp.Body.Close()
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return SubscriptionMeta{}, fmt.Errorf("HTTP %d", resp.StatusCode)
	}
	body, err := io.ReadAll(io.LimitReader(resp.Body, 4*1024*1024))
	if err != nil {
		return SubscriptionMeta{}, err
	}
	meta := SubscriptionMeta{Body: string(body)}
	if ui := resp.Header.Get("Subscription-Userinfo"); ui != "" {
		var up, dl int64
		hasUpDl := false
		for _, part := range strings.Split(ui, ";") {
			kv := strings.SplitN(strings.TrimSpace(part), "=", 2)
			if len(kv) != 2 {
				continue
			}
			val, err := strconv.ParseInt(strings.TrimSpace(kv[1]), 10, 64)
			if err != nil {
				continue
			}
			switch strings.ToLower(strings.TrimSpace(kv[0])) {
			case "upload":
				up = val
				hasUpDl = true
			case "download":
				dl = val
				hasUpDl = true
			case "total":
				t := val
				meta.ServerTotal = &t
			case "expire":
				e := val
				meta.ServerExpire = &e
			}
		}
		if hasUpDl {
			used := up + dl
			meta.ServerUsed = &used
		}
	}
	return meta, nil
}
