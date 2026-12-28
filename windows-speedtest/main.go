package main

import (
	"bytes"
	"crypto/rand"
	"crypto/tls"
	"encoding/base64"
	"encoding/binary"
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"math"
	"net"
	"net/http"
	"net/url"
	"os"
	"strings"
	"time"
)

const (
	locateURL       = "https://locate.measurementlab.net/v2/nearest/ndt/ndt7"
	ndt7Subprotocol = "net.measurementlab.ndt.v7"
	cfDownURL       = "https://speed.cloudflare.com/__down?bytes=25000000"
	cfUpURL         = "https://speed.cloudflare.com/__up"
	cfTraceURL      = "https://speed.cloudflare.com/cdn-cgi/trace"
	cacheFlyURL     = "https://cachefly.cachefly.net/10mb.test"
	ovhProofURL     = "https://proof.ovh.net/files/10Mb.dat"
)

type locateResponse struct {
	Results []serverEntry `json:"results"`
}

type serverEntry struct {
	Machine  string `json:"machine"`
	Location struct {
		City    string `json:"city"`
		Country string `json:"country"`
	} `json:"location"`
	URLs     map[string]string `json:"urls"`
	Provider string            `json:"-"` // "ndt7", "cloudflare", "http_dl"
}

type tcpInfoMsg struct {
	TCPInfo *struct {
		RTT          float64 `json:"RTT"`
		MinRTT       float64 `json:"MinRTT"`
		BytesSent    int64   `json:"BytesSent"`
		BytesRetrans int64   `json:"BytesRetrans"`
	} `json:"TCPInfo"`
}

type resultRecord struct {
	Timestamp         string   `json:"timestamp"`
	Server            string   `json:"server"`
	City              string   `json:"city"`
	Country           string   `json:"country"`
	ExitIP            string   `json:"exit_ip,omitempty"`
	Route             string   `json:"route"`
	DownloadMbps      float64  `json:"download_mbps"`
	UploadMbps        float64  `json:"upload_mbps"`
	PingMs            *float64 `json:"ping_ms,omitempty"`
	JitterMs          *float64 `json:"jitter_ms,omitempty"`
	PacketLossPercent *float64 `json:"packet_loss_pct,omitempty"`
	BytesDownloaded   int64    `json:"bytes_downloaded"`
	BytesUploaded     int64    `json:"bytes_uploaded"`
	Engine            string   `json:"engine"`
}

func main() {
	engineFlag := flag.String("engine", "auto", "Engine: auto, ndt7, cloudflare, or custom (with -server)")
	custom := flag.String("server", "", "Custom NDT7 server URL (e.g. https://host:port or http://127.0.0.1:port)")
	durationSec := flag.Int("duration", 6, "Duration per direction (download/upload) in seconds")
	consent := flag.Bool("accept-mlab-policy", false, "Opt in to M-Lab NDT7 public measurement data policy")
	jsonOut := flag.Bool("json", false, "Output final result as JSON")
	flag.Parse()

	dur := time.Duration(*durationSec) * time.Second
	if dur < time.Second {
		dur = time.Second
	}

	var candidates []serverEntry
	switch {
	case *custom != "":
		srv, err := makeCustomServer(*custom)
		if err != nil {
			fatalf("invalid custom server: %v", err)
		}
		candidates = append(candidates, srv)
	case strings.EqualFold(*engineFlag, "ndt7"):
		if !*consent {
			fmt.Println("Amir IT Speed Test (NDT7 / Apache-2.0)")
			fmt.Println("NOTE: M-Lab publishes measurement records (including IP address) openly for research.")
			fmt.Println("Re-run with -accept-mlab-policy, omit -engine to use resilient auto mode (Cloudflare/CDN), or pass -server <url>.")
			os.Exit(2)
		}
		srv, err := locateNearest()
		if err != nil {
			fatalf("M-Lab locate failed: %v", err)
		}
		candidates = append(candidates, srv)
	case strings.EqualFold(*engineFlag, "cloudflare"):
		candidates = append(candidates, cloudflareServer())
	default:
		// Resilient auto cascade: works on ANY internet connection, even when VPN is off or M-Lab returns HTTP 429!
		if *consent {
			if srv, err := locateNearest(); err == nil {
				candidates = append(candidates, srv)
			} else if !*jsonOut {
				fmt.Printf("M-Lab unavailable (%v); switching to Cloudflare Edge HTTPS...\n", err)
			}
		}
		candidates = append(candidates,
			cloudflareServer(),
			httpDlServer("cachefly.cachefly.net", "Anycast CDN (DL)", "", cacheFlyURL),
			httpDlServer("proof.ovh.net", "Roubaix (DL)", "FR", ovhProofURL),
		)
	}

	var lastErr error
	for _, srv := range candidates {
		rec, err := executeCandidate(srv, dur, *custom != "", *jsonOut)
		if err == nil {
			if *jsonOut {
				b, _ := json.MarshalIndent(rec, "", "  ")
				fmt.Println(string(b))
			} else {
				fmt.Printf("\n--- Result (%s) ---\n", rec.Engine)
				fmt.Printf("Server:   %s (%s %s)\n", rec.Server, rec.City, rec.Country)
				if rec.ExitIP != "" {
					fmt.Printf("Exit IP:  %s\n", rec.ExitIP)
				}
				if rec.PingMs != nil {
					fmt.Printf("Ping:     %.1f ms | Jitter: %.1f ms\n", *rec.PingMs, *rec.JitterMs)
				}
				fmt.Printf("Download: %.2f Mbps (%.2f MB)\n", rec.DownloadMbps, float64(rec.BytesDownloaded)/1e6)
				if rec.BytesUploaded > 0 {
					fmt.Printf("Upload:   %.2f Mbps (%.2f MB)\n", rec.UploadMbps, float64(rec.BytesUploaded)/1e6)
				} else {
					fmt.Println("Upload:   — (download-only fallback server)")
				}
				if rec.PacketLossPercent != nil {
					fmt.Printf("Retrans:  %.2f%%\n", *rec.PacketLossPercent)
				}
			}
			return
		}
		lastErr = err
		if !*jsonOut {
			fmt.Printf("Provider %s failed (%v); trying next fallback...\n", srv.Machine, err)
		}
	}
	fatalf("all speed test providers failed: %v", lastErr)
}

func cloudflareServer() serverEntry {
	var s serverEntry
	s.Machine = "speed.cloudflare.com"
	s.Location.City = "Anycast Edge"
	s.Provider = "cloudflare"
	s.URLs = map[string]string{"dl": cfDownURL, "ul": cfUpURL}
	return s
}

func httpDlServer(host, city, country, dl string) serverEntry {
	var s serverEntry
	s.Machine = host
	s.Location.City = city
	s.Location.Country = country
	s.Provider = "http_dl"
	s.URLs = map[string]string{"dl": dl}
	return s
}

func executeCandidate(srv serverEntry, dur time.Duration, isCustom, quiet bool) (resultRecord, error) {
	if srv.Provider == "cloudflare" || srv.Provider == "http_dl" {
		return runHTTPSpeed(srv, dur, quiet)
	}
	return runNDT7Speed(srv, dur, isCustom, quiet)
}

func runHTTPSpeed(srv serverEntry, dur time.Duration, quiet bool) (resultRecord, error) {
	engineName := "HTTPS Speed Test"
	switch srv.Machine {
	case "speed.cloudflare.com":
		engineName = "Cloudflare Edge HTTPS"
	case "cachefly.cachefly.net":
		engineName = "CacheFly CDN (DL)"
	case "proof.ovh.net":
		engineName = "OVH Proof (DL)"
	}

	dlURL := srv.URLs["dl"]
	parsed, err := url.Parse(dlURL)
	if err != nil {
		return resultRecord{}, err
	}
	port := parsed.Port()
	if port == "" {
		if strings.EqualFold(parsed.Scheme, "https") {
			port = "443"
		} else {
			port = "80"
		}
	}
	if !quiet {
		fmt.Printf("Testing via %s (%s)...\n", engineName, srv.Machine)
	}
	ping, jitter := measurePing(parsed.Hostname(), port, 5)
	if ping == nil {
		return resultRecord{}, fmt.Errorf("server unreachable at %s:%s", parsed.Hostname(), port)
	}

	cli := &http.Client{Timeout: dur + 10*time.Second}
	city := srv.Location.City
	country := srv.Location.Country
	exitIP := ""

	// Download loop
	start := time.Now()
	deadline := start.Add(dur)
	var dlBytes int64
	buf := make([]byte, 65536)
	for time.Now().Before(deadline) {
		req, _ := http.NewRequest("GET", dlURL, nil)
		req.Header.Set("User-Agent", "AmirIT-SpeedTest-Windows/1.0")
		resp, err := cli.Do(req)
		if err != nil {
			if dlBytes == 0 {
				return resultRecord{}, err
			}
			break
		}
		if resp.StatusCode < 200 || resp.StatusCode >= 300 {
			_ = resp.Body.Close()
			if dlBytes == 0 {
				return resultRecord{}, fmt.Errorf("HTTP %d", resp.StatusCode)
			}
			break
		}
		if exitIP == "" {
			if v := resp.Header.Get("cf-meta-ip"); v != "" {
				exitIP = v
			}
			if v := resp.Header.Get("city"); v != "" {
				city = v
			}
			if v := resp.Header.Get("country"); v != "" {
				country = v
			}
		}
		for time.Now().Before(deadline) {
			n, rerr := resp.Body.Read(buf)
			if n > 0 {
				dlBytes += int64(n)
			}
			if rerr != nil {
				break
			}
		}
		_ = resp.Body.Close()
	}
	if dlBytes == 0 {
		return resultRecord{}, fmt.Errorf("zero download bytes received")
	}
	dlElapsed := math.Max(time.Since(start).Seconds(), 0.05)
	dlMbps := (float64(dlBytes) * 8.0) / (dlElapsed * 1_000_000.0)

	if exitIP == "" {
		exitIP = fetchExitIP()
	}

	// Upload loop (only for providers that accept POST upload)
	var ulBytes int64
	var ulMbps float64
	if ulURL := srv.URLs["ul"]; ulURL != "" {
		payload := make([]byte, 512*1024)
		_, _ = rand.Read(payload)
		uStart := time.Now()
		uDeadline := uStart.Add(dur)
		for time.Now().Before(uDeadline) {
			req, _ := http.NewRequest("POST", ulURL, bytes.NewReader(payload))
			req.Header.Set("User-Agent", "AmirIT-SpeedTest-Windows/1.0")
			req.Header.Set("Content-Type", "application/octet-stream")
			resp, err := cli.Do(req)
			if err != nil {
				break
			}
			_ = resp.Body.Close()
			if resp.StatusCode >= 200 && resp.StatusCode < 300 {
				ulBytes += int64(len(payload))
			} else {
				break
			}
		}
		uElapsed := math.Max(time.Since(uStart).Seconds(), 0.05)
		ulMbps = (float64(ulBytes) * 8.0) / (uElapsed * 1_000_000.0)
	}

	return resultRecord{
		Timestamp:       time.Now().UTC().Format(time.RFC3339),
		Server:          srv.Machine,
		City:            city,
		Country:         country,
		ExitIP:          exitIP,
		Route:           "System default route (uses active VPN adapter if connected)",
		DownloadMbps:    round2(dlMbps),
		UploadMbps:      round2(ulMbps),
		PingMs:          ping,
		JitterMs:        jitter,
		BytesDownloaded: dlBytes,
		BytesUploaded:   ulBytes,
		Engine:          engineName,
	}, nil
}

func fetchExitIP() string {
	cli := &http.Client{Timeout: 4 * time.Second}
	if resp, err := cli.Get(cfTraceURL); err == nil {
		defer resp.Body.Close()
		b, _ := io.ReadAll(io.LimitReader(resp.Body, 4096))
		for _, ln := range strings.Split(string(b), "\n") {
			if strings.HasPrefix(ln, "ip=") {
				return strings.TrimSpace(strings.TrimPrefix(ln, "ip="))
			}
		}
	}
	return ""
}

func runNDT7Speed(srv serverEntry, dur time.Duration, isCustom, quiet bool) (resultRecord, error) {
	engineName := "M-Lab NDT7"
	if isCustom {
		engineName = "NDT7 (Custom Server)"
	}
	dlURL := srv.URLs["wss:///ndt/v7/download"]
	ulURL := srv.URLs["wss:///ndt/v7/upload"]
	if dlURL == "" || ulURL == "" {
		return resultRecord{}, fmt.Errorf("missing NDT7 download/upload URLs")
	}
	parsed, err := url.Parse(dlURL)
	if err != nil {
		return resultRecord{}, err
	}
	port := parsed.Port()
	if port == "" {
		if strings.EqualFold(parsed.Scheme, "wss") {
			port = "443"
		} else {
			port = "80"
		}
	}
	if !quiet {
		fmt.Printf("Testing via %s (%s)...\n", engineName, srv.Machine)
	}
	ping, jitter := measurePing(parsed.Hostname(), port, 5)
	if ping == nil {
		return resultRecord{}, fmt.Errorf("unreachable at %s:%s", parsed.Hostname(), port)
	}
	dlBytes, dlMbps, lossPct, err := runDownload(dlURL, dur)
	if err != nil {
		return resultRecord{}, err
	}
	ulBytes, ulMbps, err := runUpload(ulURL, dur)
	if err != nil {
		return resultRecord{}, err
	}
	return resultRecord{
		Timestamp:         time.Now().UTC().Format(time.RFC3339),
		Server:            srv.Machine,
		City:              srv.Location.City,
		Country:           srv.Location.Country,
		ExitIP:            "",
		Route:             "System default route (uses active VPN adapter if connected)",
		DownloadMbps:      round2(dlMbps),
		UploadMbps:        round2(ulMbps),
		PingMs:            ping,
		JitterMs:          jitter,
		PacketLossPercent: lossPct,
		BytesDownloaded:   dlBytes,
		BytesUploaded:     ulBytes,
		Engine:            engineName,
	}, nil
}

func makeCustomServer(raw string) (serverEntry, error) {
	clean := strings.TrimRight(strings.TrimSpace(raw), "/")
	switch {
	case strings.HasPrefix(strings.ToLower(clean), "https://"):
		clean = "wss://" + clean[8:]
	case strings.HasPrefix(strings.ToLower(clean), "http://"):
		clean = "ws://" + clean[7:]
	case !strings.HasPrefix(strings.ToLower(clean), "ws://") && !strings.HasPrefix(strings.ToLower(clean), "wss://"):
		clean = "wss://" + clean
	}
	u, err := url.Parse(clean)
	if err != nil || u.Host == "" {
		return serverEntry{}, fmt.Errorf("bad URL: %s", raw)
	}
	base := strings.ToLower(u.Scheme) + "://" + u.Host
	var s serverEntry
	s.Machine = u.Host
	s.Location.City = "Custom"
	s.Provider = "ndt7"
	s.URLs = map[string]string{
		"wss:///ndt/v7/download": base + "/ndt/v7/download",
		"wss:///ndt/v7/upload":   base + "/ndt/v7/upload",
	}
	return s, nil
}

func locateNearest() (serverEntry, error) {
	cli := &http.Client{Timeout: 6 * time.Second}
	req, _ := http.NewRequest("GET", locateURL, nil)
	req.Header.Set("User-Agent", "AmirIT-SpeedTest-Windows/1.0")
	resp, err := cli.Do(req)
	if err != nil {
		return serverEntry{}, err
	}
	defer resp.Body.Close()
	if resp.StatusCode == 204 {
		return serverEntry{}, fmt.Errorf("M-Lab at capacity (HTTP 204)")
	}
	if resp.StatusCode == 429 {
		return serverEntry{}, fmt.Errorf("M-Lab rate limited (HTTP 429)")
	}
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return serverEntry{}, fmt.Errorf("HTTP %d", resp.StatusCode)
	}
	var lr locateResponse
	if err := json.NewDecoder(resp.Body).Decode(&lr); err != nil {
		return serverEntry{}, err
	}
	if len(lr.Results) == 0 {
		return serverEntry{}, fmt.Errorf("no NDT7 servers available")
	}
	s := lr.Results[0]
	s.Provider = "ndt7"
	return s, nil
}

func measurePing(host, port string, count int) (*float64, *float64) {
	var rtts []float64
	addr := net.JoinHostPort(host, port)
	for i := 0; i < count; i++ {
		t0 := time.Now()
		c, err := net.DialTimeout("tcp", addr, 3*time.Second)
		if err == nil {
			_ = c.Close()
			rtts = append(rtts, float64(time.Since(t0).Microseconds())/1000.0)
		}
	}
	if len(rtts) == 0 {
		return nil, nil
	}
	sum := 0.0
	for _, r := range rtts {
		sum += r
	}
	avg := round2(sum / float64(len(rtts)))
	jit := 0.0
	if len(rtts) >= 2 {
		js := 0.0
		for i := 1; i < len(rtts); i++ {
			js += math.Abs(rtts[i] - rtts[i-1])
		}
		jit = round2(js / float64(len(rtts)-1))
	}
	return &avg, &jit
}

func dialWS(rawURL string) (net.Conn, error) {
	u, err := url.Parse(rawURL)
	if err != nil {
		return nil, err
	}
	isTLS := strings.EqualFold(u.Scheme, "wss")
	host := u.Hostname()
	port := u.Port()
	if port == "" {
		if isTLS {
			port = "443"
		} else {
			port = "80"
		}
	}
	addr := net.JoinHostPort(host, port)
	conn, err := net.DialTimeout("tcp", addr, 7*time.Second)
	if err != nil {
		return nil, err
	}
	if isTLS {
		tc := tls.Client(conn, &tls.Config{ServerName: host, MinVersion: tls.VersionTLS12})
		if err := tc.Handshake(); err != nil {
			_ = conn.Close()
			return nil, err
		}
		conn = tc
	}
	_ = conn.SetDeadline(time.Now().Add(15 * time.Second))
	kb := make([]byte, 16)
	_, _ = rand.Read(kb)
	key := base64.StdEncoding.EncodeToString(kb)
	path := u.RequestURI()
	if path == "" {
		path = "/"
	}
	req := fmt.Sprintf("GET %s HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: %s\r\nUser-Agent: AmirIT-SpeedTest-Windows/1.0\r\n\r\n",
		path, u.Host, key, ndt7Subprotocol)
	if _, err := conn.Write([]byte(req)); err != nil {
		_ = conn.Close()
		return nil, err
	}
	var hdr strings.Builder
	b := make([]byte, 1)
	matched := 0
	for hdr.Len() < 8192 {
		if _, err := conn.Read(b); err != nil {
			_ = conn.Close()
			return nil, err
		}
		hdr.WriteByte(b[0])
		if (b[0] == '\r' && (matched == 0 || matched == 2)) || (b[0] == '\n' && (matched == 1 || matched == 3)) {
			matched++
		} else {
			matched = 0
		}
		if matched == 4 {
			break
		}
	}
	first := strings.SplitN(hdr.String(), "\r\n", 2)[0]
	if !strings.Contains(first, " 101 ") {
		_ = conn.Close()
		return nil, fmt.Errorf("websocket upgrade failed: %s", first)
	}
	return conn, nil
}

func runDownload(rawURL string, dur time.Duration) (int64, float64, *float64, error) {
	conn, err := dialWS(rawURL)
	if err != nil {
		return 0, 0, nil, err
	}
	defer conn.Close()
	start := time.Now()
	deadline := start.Add(dur)
	var total int64
	var loss *float64
	buf := make([]byte, 65536)
	for time.Now().Before(deadline) {
		_ = conn.SetReadDeadline(time.Now().Add(3 * time.Second))
		op, payload, err := readFrame(conn, buf)
		if err != nil {
			break
		}
		switch op {
		case 2:
			total += int64(len(payload))
		case 1:
			var m tcpInfoMsg
			if json.Unmarshal(payload, &m) == nil && m.TCPInfo != nil && m.TCPInfo.BytesSent > 0 {
				v := round2((float64(m.TCPInfo.BytesRetrans) / float64(m.TCPInfo.BytesSent)) * 100.0)
				loss = &v
			}
		case 9:
			_ = writeFrame(conn, 10, payload)
		case 8:
			deadline = time.Time{}
		}
	}
	_ = writeFrame(conn, 8, []byte{0x03, 0xE8})
	elapsed := math.Max(time.Since(start).Seconds(), 0.05)
	mbps := (float64(total) * 8.0) / (elapsed * 1_000_000.0)
	return total, mbps, loss, nil
}

func runUpload(rawURL string, dur time.Duration) (int64, float64, error) {
	conn, err := dialWS(rawURL)
	if err != nil {
		return 0, 0, err
	}
	defer conn.Close()
	chunk := make([]byte, 32*1024)
	_, _ = rand.Read(chunk)
	start := time.Now()
	deadline := start.Add(dur)
	var total int64
	for time.Now().Before(deadline) {
		_ = conn.SetWriteDeadline(time.Now().Add(5 * time.Second))
		if err := writeFrame(conn, 2, chunk); err != nil {
			break
		}
		total += int64(len(chunk))
	}
	_ = writeFrame(conn, 8, []byte{0x03, 0xE8})
	elapsed := math.Max(time.Since(start).Seconds(), 0.05)
	mbps := (float64(total) * 8.0) / (elapsed * 1_000_000.0)
	return total, mbps, nil
}

func readFrame(r io.Reader, buf []byte) (int, []byte, error) {
	var h [2]byte
	if _, err := io.ReadFull(r, h[:]); err != nil {
		return 0, nil, err
	}
	op := int(h[0] & 0x0F)
	masked := (h[1] & 0x80) != 0
	length := int64(h[1] & 0x7F)
	if length == 126 {
		var ext [2]byte
		if _, err := io.ReadFull(r, ext[:]); err != nil {
			return 0, nil, err
		}
		length = int64(binary.BigEndian.Uint16(ext[:]))
	} else if length == 127 {
		var ext [8]byte
		if _, err := io.ReadFull(r, ext[:]); err != nil {
			return 0, nil, err
		}
		length = int64(binary.BigEndian.Uint64(ext[:]))
	}
	if length < 0 || length > 4*1024*1024 {
		return 0, nil, fmt.Errorf("frame too large: %d", length)
	}
	var mask [4]byte
	if masked {
		if _, err := io.ReadFull(r, mask[:]); err != nil {
			return 0, nil, err
		}
	}
	n := int(length)
	out := buf[:n]
	if n > len(buf) {
		out = make([]byte, n)
	}
	if _, err := io.ReadFull(r, out); err != nil {
		return 0, nil, err
	}
	if masked {
		for i := 0; i < n; i++ {
			out[i] ^= mask[i%4]
		}
	}
	return op, out, nil
}

func writeFrame(w io.Writer, op int, payload []byte) error {
	l := len(payload)
	var hdr []byte
	if l < 126 {
		hdr = []byte{byte(0x80 | op), byte(0x80 | l)}
	} else if l <= 65535 {
		hdr = make([]byte, 4)
		hdr[0] = byte(0x80 | op)
		hdr[1] = 0x80 | 126
		binary.BigEndian.PutUint16(hdr[2:4], uint16(l))
	} else {
		hdr = make([]byte, 10)
		hdr[0] = byte(0x80 | op)
		hdr[1] = 0x80 | 127
		binary.BigEndian.PutUint64(hdr[2:10], uint64(l))
	}
	var mask [4]byte
	_, _ = rand.Read(mask[:])
	hdr = append(hdr, mask[:]...)
	if _, err := w.Write(hdr); err != nil {
		return err
	}
	out := make([]byte, l)
	for i := 0; i < l; i++ {
		out[i] = payload[i] ^ mask[i&3]
	}
	_, err := w.Write(out)
	return err
}

func round2(v float64) float64 { return math.Round(v*100) / 100 }

func fatalf(f string, args ...any) {
	fmt.Fprintf(os.Stderr, "Error: "+f+"\n", args...)
	os.Exit(1)
}
