package main

import (
	"bytes"
	"context"
	"crypto/rand"
	"crypto/tls"
	"encoding/base64"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"io"
	"math"
	"net"
	"net/http"
	"net/url"
	"strings"
	"sync"
	"time"
)

const (
	ndt7LocateURL = "https://locate.measurementlab.net/v2/nearest/ndt/ndt7"
	ndt7Proto     = "net.measurementlab.ndt.v7"
	cfDownURL     = "https://speed.cloudflare.com/__down?bytes=25000000"
	cfUpURL       = "https://speed.cloudflare.com/__up"
	cfTraceURL    = "https://speed.cloudflare.com/cdn-cgi/trace"
	cacheFlyURL   = "https://cachefly.cachefly.net/10mb.test"
	ovhProofURL   = "https://proof.ovh.net/files/10Mb.dat"
)

var BuiltinSpeedServers = []SpeedTestServer{
	{ID: "cloudflare-edge", Machine: "speed.cloudflare.com", City: "Anycast Edge", Country: "", DownloadURL: cfDownURL, UploadURL: cfUpURL, Provider: "cloudflare"},
	{ID: "cachefly-10mb", Machine: "cachefly.cachefly.net", City: "Anycast CDN (DL)", Country: "", DownloadURL: cacheFlyURL, Provider: "http_dl"},
	{ID: "ovh-10mb", Machine: "proof.ovh.net", City: "Roubaix (DL)", Country: "FR", DownloadURL: ovhProofURL, Provider: "http_dl"},
}

type SpeedTestManager struct {
	mu       sync.Mutex
	progress SpeedTestProgress
	cancel   context.CancelFunc
	servers  []SpeedTestServer
}

func NewSpeedTestManager() *SpeedTestManager {
	return &SpeedTestManager{
		progress: SpeedTestProgress{Stage: "IDLE"},
		servers:  append([]SpeedTestServer{}, BuiltinSpeedServers...),
	}
}

func (s *SpeedTestManager) Progress() SpeedTestProgress {
	s.mu.Lock()
	defer s.mu.Unlock()
	cp := s.progress
	cp.SeriesMbps = append([]float64{}, s.progress.SeriesMbps...)
	return cp
}

func (s *SpeedTestManager) Servers() []SpeedTestServer {
	s.mu.Lock()
	defer s.mu.Unlock()
	return append([]SpeedTestServer{}, s.servers...)
}

func (s *SpeedTestManager) setProgress(p SpeedTestProgress) {
	s.mu.Lock()
	s.progress = p
	s.mu.Unlock()
}

func (s *SpeedTestManager) Stop() {
	s.mu.Lock()
	if s.cancel != nil {
		s.cancel()
		s.cancel = nil
	}
	s.mu.Unlock()
}

func (s *SpeedTestManager) DiscoverMLab(socksAddr string) ([]SpeedTestServer, error) {
	cli := makeHTTPClient(socksAddr, 6*time.Second)
	req, _ := http.NewRequest("GET", ndt7LocateURL, nil)
	req.Header.Set("User-Agent", "IranVPN-SpeedTest-Desktop/1.0")
	resp, err := cli.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode == 204 || resp.StatusCode == 429 {
		return nil, fmt.Errorf("M-Lab Locate API HTTP %d", resp.StatusCode)
	}
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return nil, fmt.Errorf("HTTP %d", resp.StatusCode)
	}
	var raw struct {
		Results []struct {
			Machine  string `json:"machine"`
			Location struct {
				City    string `json:"city"`
				Country string `json:"country"`
			} `json:"location"`
			URLs map[string]string `json:"urls"`
		} `json:"results"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&raw); err != nil {
		return nil, err
	}
	var list []SpeedTestServer
	for _, r := range raw.Results {
		dl := r.URLs["wss:///ndt/v7/download"]
		ul := r.URLs["wss:///ndt/v7/upload"]
		if dl != "" && ul != "" {
			list = append(list, SpeedTestServer{
				ID:          r.Machine,
				Machine:     r.Machine,
				City:        r.Location.City,
				Country:     r.Location.Country,
				DownloadURL: dl,
				UploadURL:   ul,
				Provider:    "ndt7",
			})
		}
	}
	if len(list) == 0 {
		return nil, fmt.Errorf("no NDT7 servers available")
	}
	s.mu.Lock()
	s.servers = append(append([]SpeedTestServer{}, list...), BuiltinSpeedServers...)
	s.mu.Unlock()
	return list, nil
}

func makeCustomNDT7Server(raw string) (SpeedTestServer, error) {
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
		return SpeedTestServer{}, fmt.Errorf("invalid custom server URL")
	}
	base := strings.ToLower(u.Scheme) + "://" + u.Host
	return SpeedTestServer{
		ID:          "custom-" + u.Host,
		Machine:     u.Host,
		City:        "Custom",
		DownloadURL: base + "/ndt/v7/download",
		UploadURL:   base + "/ndt/v7/upload",
		IsCustom:    true,
		Provider:    "ndt7",
	}, nil
}

func (s *SpeedTestManager) Start(em *EngineManager, serverID, customURL string, dur time.Duration) error {
	s.Stop()
	snap := em.Snapshot()
	if snap.Phase == "KILL_SWITCH_HOLD" {
		errMsg := "Kill Switch is holding traffic. Disconnect VPN first to test direct internet."
		s.setProgress(SpeedTestProgress{Stage: "ERROR", Error: errMsg})
		return fmt.Errorf("%s", errMsg)
	}

	vpnActive := snap.Phase == "CONNECTED"
	socksAddr := em.ActiveSocksAddr()
	routeLabel := "Direct Internet"
	if vpnActive {
		routeLabel = fmt.Sprintf("VPN · %s (%s)", snap.ActiveProfileName, snap.RouteMode)
	}
	prefs := em.vault.Snapshot().Preferences

	ctx, cancel := context.WithCancel(context.Background())
	s.mu.Lock()
	s.cancel = cancel
	s.progress = SpeedTestProgress{Stage: "LOCATING"}
	s.mu.Unlock()

	go func() {
		defer func() {
			s.mu.Lock()
			s.cancel = nil
			s.mu.Unlock()
		}()

		var candidates []SpeedTestServer
		switch {
		case strings.TrimSpace(customURL) != "":
			cs, err := makeCustomNDT7Server(customURL)
			if err != nil {
				s.setProgress(SpeedTestProgress{Stage: "ERROR", Error: err.Error()})
				return
			}
			candidates = []SpeedTestServer{cs}
		case serverID != "" && serverID != "auto":
			for _, srv := range s.Servers() {
				if srv.ID == serverID {
					candidates = []SpeedTestServer{srv}
					break
				}
			}
			if len(candidates) == 0 {
				s.setProgress(SpeedTestProgress{Stage: "ERROR", Error: "selected server not found"})
				return
			}
		default:
			if prefs.MlabConsentGiven {
				s.setProgress(SpeedTestProgress{Stage: "LOCATING", EngineLabel: "M-Lab NDT7"})
				if ml, err := s.DiscoverMLab(socksAddr); err == nil && len(ml) > 0 {
					candidates = append(candidates, ml[0])
				}
			}
			candidates = append(candidates, BuiltinSpeedServers...)
		}

		var lastErr error
		for _, srv := range candidates {
			if ctx.Err() != nil {
				s.setProgress(SpeedTestProgress{Stage: "CANCELLED"})
				return
			}
			res, err := s.runCandidate(ctx, srv, socksAddr, dur, vpnActive, snap.ActiveProfileName, routeLabel, snap.ExitIP)
			if err == nil {
				_ = em.vault.Update(func(v *VaultData) {
					v.Preferences.SpeedTestHistory = append([]SpeedTestResult{res}, v.Preferences.SpeedTestHistory...)
					if len(v.Preferences.SpeedTestHistory) > 50 {
						v.Preferences.SpeedTestHistory = v.Preferences.SpeedTestHistory[:50]
					}
				})
				em.Log("INFO", "SpeedTest", fmt.Sprintf("[%s] %s DL=%.1fMbps UL=%.1fMbps", res.EngineLabel, routeLabel, res.DownloadMbps, res.UploadMbps))
				return
			}
			lastErr = err
		}
		if ctx.Err() != nil {
			s.setProgress(SpeedTestProgress{Stage: "CANCELLED"})
			return
		}
		s.setProgress(SpeedTestProgress{Stage: "ERROR", Error: fmt.Sprint(lastErr)})
	}()
	return nil
}

func (s *SpeedTestManager) runCandidate(
	ctx context.Context,
	srv SpeedTestServer,
	socksAddr string,
	dur time.Duration,
	vpnActive bool,
	vpnName, routeLabel, knownIP string,
) (SpeedTestResult, error) {
	if srv.Provider == "cloudflare" || srv.Provider == "http_dl" {
		return s.runHTTP(ctx, srv, socksAddr, dur, vpnActive, vpnName, routeLabel, knownIP)
	}
	return s.runNDT7(ctx, srv, socksAddr, dur, vpnActive, vpnName, routeLabel, knownIP)
}

func (s *SpeedTestManager) runHTTP(
	ctx context.Context,
	srv SpeedTestServer,
	socksAddr string,
	dur time.Duration,
	vpnActive bool,
	vpnName, routeLabel, knownIP string,
) (SpeedTestResult, error) {
	engineName := "HTTPS Speed Test"
	switch srv.ID {
	case "cloudflare-edge":
		engineName = "Cloudflare Edge HTTPS"
	case "cachefly-10mb":
		engineName = "CacheFly CDN (DL)"
	case "ovh-10mb":
		engineName = "OVH Proof (DL)"
	}

	u, err := url.Parse(srv.DownloadURL)
	if err != nil {
		return SpeedTestResult{}, err
	}
	port := u.Port()
	if port == "" {
		if strings.EqualFold(u.Scheme, "https") {
			port = "443"
		} else {
			port = "80"
		}
	}

	s.setProgress(SpeedTestProgress{Stage: "PINGING", Server: srv.Machine, City: srv.City, Country: srv.Country, ExitIP: knownIP, EngineLabel: engineName})
	ping, jitter := measureTCPPing(ctx, u.Hostname(), port, socksAddr, 5)
	if ping == nil {
		return SpeedTestResult{}, fmt.Errorf("server unreachable at %s:%s", u.Hostname(), port)
	}

	cli := makeHTTPClient(socksAddr, dur+8*time.Second)
	city, country, exitIP := srv.City, srv.Country, knownIP
	var dlBytes, ulBytes int64
	var dlMbps, ulMbps float64
	var samples []float64

	// Download
	start := time.Now()
	deadline := start.Add(dur)
	lastEmit := start
	buf := make([]byte, 65536)
	for time.Now().Before(deadline) && ctx.Err() == nil {
		req, _ := http.NewRequestWithContext(ctx, "GET", srv.DownloadURL, nil)
		req.Header.Set("User-Agent", "IranVPN-SpeedTest-Desktop/1.0")
		resp, err := cli.Do(req)
		if err != nil {
			if dlBytes == 0 {
				return SpeedTestResult{}, err
			}
			break
		}
		if resp.StatusCode < 200 || resp.StatusCode >= 300 {
			_ = resp.Body.Close()
			if dlBytes == 0 {
				return SpeedTestResult{}, fmt.Errorf("HTTP %d", resp.StatusCode)
			}
			break
		}
		if exitIP == "" {
			if v := resp.Header.Get("cf-meta-ip"); v != "" {
				exitIP = v
			}
		}
		if v := resp.Header.Get("city"); v != "" {
			city = v
		}
		if v := resp.Header.Get("country"); v != "" {
			country = v
		}
		for time.Now().Before(deadline) && ctx.Err() == nil {
			n, rerr := resp.Body.Read(buf)
			if n > 0 {
				dlBytes += int64(n)
				if time.Since(lastEmit) >= 200*time.Millisecond {
					el := math.Max(time.Since(start).Seconds(), 0.05)
					mbps := (float64(dlBytes) * 8.0) / (el * 1_000_000.0)
					samples = append(samples, mbps)
					if len(samples) > 48 {
						samples = samples[1:]
					}
					s.setProgress(SpeedTestProgress{
						Stage: "DOWNLOADING", CurrentMbps: mbps, DownloadMbps: mbps,
						PingMs: ping, JitterMs: jitter, BytesDownloaded: dlBytes,
						ElapsedFraction: math.Min(1, time.Since(start).Seconds()/dur.Seconds()),
						Server: srv.Machine, City: city, Country: country, ExitIP: exitIP,
						EngineLabel: engineName, SeriesMbps: append([]float64{}, samples...),
					})
					lastEmit = time.Now()
				}
			}
			if rerr != nil {
				break
			}
		}
		_ = resp.Body.Close()
	}
	if ctx.Err() != nil {
		return SpeedTestResult{}, ctx.Err()
	}
	if dlBytes == 0 {
		return SpeedTestResult{}, fmt.Errorf("zero bytes downloaded")
	}
	dlMbps = (float64(dlBytes) * 8.0) / (math.Max(time.Since(start).Seconds(), 0.05) * 1_000_000.0)
	if exitIP == "" {
		exitIP = fetchExitIP(socksAddr)
	}

	// Upload (only when server supports real POST upload)
	if srv.UploadURL != "" {
		samples = nil
		payload := make([]byte, 512*1024)
		_, _ = rand.Read(payload)
		uStart := time.Now()
		uDeadline := uStart.Add(dur)
		for time.Now().Before(uDeadline) && ctx.Err() == nil {
			req, _ := http.NewRequestWithContext(ctx, "POST", srv.UploadURL, bytes.NewReader(payload))
			req.Header.Set("User-Agent", "IranVPN-SpeedTest-Desktop/1.0")
			req.Header.Set("Content-Type", "application/octet-stream")
			resp, err := cli.Do(req)
			if err != nil {
				break
			}
			_ = resp.Body.Close()
			if resp.StatusCode >= 200 && resp.StatusCode < 300 {
				ulBytes += int64(len(payload))
				el := math.Max(time.Since(uStart).Seconds(), 0.05)
				mbps := (float64(ulBytes) * 8.0) / (el * 1_000_000.0)
				samples = append(samples, mbps)
				if len(samples) > 48 {
					samples = samples[1:]
				}
				s.setProgress(SpeedTestProgress{
					Stage: "UPLOADING", CurrentMbps: mbps, DownloadMbps: dlMbps, UploadMbps: mbps,
					PingMs: ping, JitterMs: jitter, BytesDownloaded: dlBytes, BytesUploaded: ulBytes,
					ElapsedFraction: math.Min(1, time.Since(uStart).Seconds()/dur.Seconds()),
					Server: srv.Machine, City: city, Country: country, ExitIP: exitIP,
					EngineLabel: engineName, SeriesMbps: append([]float64{}, samples...),
				})
			} else {
				break
			}
		}
		if ctx.Err() != nil {
			return SpeedTestResult{}, ctx.Err()
		}
		ulMbps = (float64(ulBytes) * 8.0) / (math.Max(time.Since(uStart).Seconds(), 0.05) * 1_000_000.0)
	}

	res := SpeedTestResult{
		ID: newID(), TimestampMs: nowMs(), ServerName: srv.Machine, City: city, Country: country,
		ExitIP: exitIP, VpnActive: vpnActive, VpnProfileName: vpnName, RouteLabel: routeLabel,
		DownloadMbps: round2(dlMbps), UploadMbps: round2(ulMbps), PingMs: ping, JitterMs: jitter,
		BytesDownloaded: dlBytes, BytesUploaded: ulBytes, EngineLabel: engineName,
	}
	s.setProgress(SpeedTestProgress{
		Stage: "COMPLETED", DownloadMbps: res.DownloadMbps, UploadMbps: res.UploadMbps,
		PingMs: ping, JitterMs: jitter, BytesDownloaded: dlBytes, BytesUploaded: ulBytes,
		ElapsedFraction: 1, Server: srv.Machine, City: city, Country: country, ExitIP: exitIP,
		EngineLabel: engineName, SeriesMbps: samples,
	})
	return res, nil
}

func (s *SpeedTestManager) runNDT7(
	ctx context.Context,
	srv SpeedTestServer,
	socksAddr string,
	dur time.Duration,
	vpnActive bool,
	vpnName, routeLabel, knownIP string,
) (SpeedTestResult, error) {
	engineName := "M-Lab NDT7"
	if srv.IsCustom {
		engineName = "NDT7 (Custom Server)"
	}
	u, err := url.Parse(srv.DownloadURL)
	if err != nil {
		return SpeedTestResult{}, err
	}
	port := u.Port()
	if port == "" {
		if strings.EqualFold(u.Scheme, "wss") {
			port = "443"
		} else {
			port = "80"
		}
	}
	s.setProgress(SpeedTestProgress{Stage: "PINGING", Server: srv.Machine, City: srv.City, Country: srv.Country, ExitIP: knownIP, EngineLabel: engineName})
	ping, jitter := measureTCPPing(ctx, u.Hostname(), port, socksAddr, 5)
	if ping == nil {
		return SpeedTestResult{}, fmt.Errorf("unreachable at %s:%s", u.Hostname(), port)
	}

	dlConn, err := dialNDT7WS(ctx, srv.DownloadURL, socksAddr)
	if err != nil {
		return SpeedTestResult{}, err
	}
	var dlBytes int64
	var lossPct *float64
	start := time.Now()
	deadline := start.Add(dur)
	lastEmit := start
	buf := make([]byte, 65536)
	for time.Now().Before(deadline) && ctx.Err() == nil {
		_ = dlConn.SetReadDeadline(time.Now().Add(3 * time.Second))
		op, payload, err := wsReadFrame(dlConn, buf)
		if err != nil {
			break
		}
		switch op {
		case 2:
			dlBytes += int64(len(payload))
		case 1:
			var m struct {
				TCPInfo *struct {
					BytesSent    int64 `json:"BytesSent"`
					BytesRetrans int64 `json:"BytesRetrans"`
				} `json:"TCPInfo"`
			}
			if json.Unmarshal(payload, &m) == nil && m.TCPInfo != nil && m.TCPInfo.BytesSent > 0 {
				v := round2((float64(m.TCPInfo.BytesRetrans) / float64(m.TCPInfo.BytesSent)) * 100.0)
				lossPct = &v
			}
		case 9:
			_ = wsWriteFrame(dlConn, 10, payload)
		case 8:
			deadline = time.Time{}
		}
		if time.Since(lastEmit) >= 200*time.Millisecond {
			mbps := (float64(dlBytes) * 8.0) / (math.Max(time.Since(start).Seconds(), 0.05) * 1_000_000.0)
			s.setProgress(SpeedTestProgress{
				Stage: "DOWNLOADING", CurrentMbps: mbps, DownloadMbps: mbps, PingMs: ping, JitterMs: jitter,
				PacketLossPercent: lossPct, BytesDownloaded: dlBytes,
				ElapsedFraction: math.Min(1, time.Since(start).Seconds()/dur.Seconds()),
				Server: srv.Machine, City: srv.City, Country: srv.Country, ExitIP: knownIP, EngineLabel: engineName,
			})
			lastEmit = time.Now()
		}
	}
	_ = wsWriteFrame(dlConn, 8, []byte{0x03, 0xE8})
	_ = dlConn.Close()
	dlMbps := (float64(dlBytes) * 8.0) / (math.Max(time.Since(start).Seconds(), 0.05) * 1_000_000.0)

	ulConn, err := dialNDT7WS(ctx, srv.UploadURL, socksAddr)
	if err != nil {
		return SpeedTestResult{}, err
	}
	chunk := make([]byte, 32*1024)
	_, _ = rand.Read(chunk)
	var ulBytes int64
	uStart := time.Now()
	uDeadline := uStart.Add(dur)
	lastEmit = uStart
	for time.Now().Before(uDeadline) && ctx.Err() == nil {
		_ = ulConn.SetWriteDeadline(time.Now().Add(4 * time.Second))
		if err := wsWriteFrame(ulConn, 2, chunk); err != nil {
			break
		}
		ulBytes += int64(len(chunk))
		if time.Since(lastEmit) >= 200*time.Millisecond {
			mbps := (float64(ulBytes) * 8.0) / (math.Max(time.Since(uStart).Seconds(), 0.05) * 1_000_000.0)
			s.setProgress(SpeedTestProgress{
				Stage: "UPLOADING", CurrentMbps: mbps, DownloadMbps: dlMbps, UploadMbps: mbps,
				PingMs: ping, JitterMs: jitter, PacketLossPercent: lossPct,
				BytesDownloaded: dlBytes, BytesUploaded: ulBytes,
				ElapsedFraction: math.Min(1, time.Since(uStart).Seconds()/dur.Seconds()),
				Server: srv.Machine, City: srv.City, Country: srv.Country, ExitIP: knownIP, EngineLabel: engineName,
			})
			lastEmit = time.Now()
		}
	}
	_ = wsWriteFrame(ulConn, 8, []byte{0x03, 0xE8})
	_ = ulConn.Close()
	ulMbps := (float64(ulBytes) * 8.0) / (math.Max(time.Since(uStart).Seconds(), 0.05) * 1_000_000.0)

	res := SpeedTestResult{
		ID: newID(), TimestampMs: nowMs(), ServerName: srv.Machine, City: srv.City, Country: srv.Country,
		ExitIP: knownIP, VpnActive: vpnActive, VpnProfileName: vpnName, RouteLabel: routeLabel,
		DownloadMbps: round2(dlMbps), UploadMbps: round2(ulMbps), PingMs: ping, JitterMs: jitter,
		PacketLossPercent: lossPct, BytesDownloaded: dlBytes, BytesUploaded: ulBytes, EngineLabel: engineName,
	}
	s.setProgress(SpeedTestProgress{
		Stage: "COMPLETED", DownloadMbps: res.DownloadMbps, UploadMbps: res.UploadMbps,
		PingMs: ping, JitterMs: jitter, PacketLossPercent: lossPct,
		BytesDownloaded: dlBytes, BytesUploaded: ulBytes, ElapsedFraction: 1,
		Server: srv.Machine, City: srv.City, Country: srv.Country, ExitIP: knownIP, EngineLabel: engineName,
	})
	return res, nil
}

// Pure stdlib RFC 1928 SOCKS5 dialer (zero external deps!)
func dialTCP(ctx context.Context, targetAddr, socksAddr string, timeout time.Duration) (net.Conn, error) {
	d := net.Dialer{Timeout: timeout}
	if socksAddr == "" {
		return d.DialContext(ctx, "tcp", targetAddr)
	}
	conn, err := d.DialContext(ctx, "tcp", socksAddr)
	if err != nil {
		return nil, err
	}
	_ = conn.SetDeadline(time.Now().Add(timeout))
	host, portStr, err := net.SplitHostPort(targetAddr)
	if err != nil {
		_ = conn.Close()
		return nil, err
	}
	var port int
	_, _ = fmt.Sscanf(portStr, "%d", &port)

	if _, err := conn.Write([]byte{0x05, 0x01, 0x00}); err != nil {
		_ = conn.Close()
		return nil, err
	}
	rep := make([]byte, 2)
	if _, err := io.ReadFull(conn, rep); err != nil || rep[0] != 0x05 || rep[1] != 0x00 {
		_ = conn.Close()
		return nil, fmt.Errorf("SOCKS5 greeting failed")
	}
	req := []byte{0x05, 0x01, 0x00, 0x03, byte(len(host))}
	req = append(req, []byte(host)...)
	req = append(req, byte(port>>8), byte(port&0xFF))
	if _, err := conn.Write(req); err != nil {
		_ = conn.Close()
		return nil, err
	}
	hdr := make([]byte, 4)
	if _, err := io.ReadFull(conn, hdr); err != nil || hdr[1] != 0x00 {
		_ = conn.Close()
		return nil, fmt.Errorf("SOCKS5 CONNECT rejected (rep=%d)", hdr[1])
	}
	skip := 0
	switch hdr[3] {
	case 1:
		skip = 6
	case 4:
		skip = 18
	case 3:
		lb := make([]byte, 1)
		if _, err := io.ReadFull(conn, lb); err != nil {
			_ = conn.Close()
			return nil, err
		}
		skip = int(lb[0]) + 2
	}
	if skip > 0 {
		if _, err := io.CopyN(io.Discard, conn, int64(skip)); err != nil {
			_ = conn.Close()
			return nil, err
		}
	}
	_ = conn.SetDeadline(time.Time{})
	return conn, nil
}

func makeHTTPClient(socksAddr string, timeout time.Duration) *http.Client {
	tr := &http.Transport{
		TLSClientConfig: &tls.Config{MinVersion: tls.VersionTLS12},
		DialContext: func(ctx context.Context, network, addr string) (net.Conn, error) {
			return dialTCP(ctx, addr, socksAddr, 8*time.Second)
		},
	}
	return &http.Client{Transport: tr, Timeout: timeout}
}

func fetchExitIP(socksAddr string) string {
	cli := makeHTTPClient(socksAddr, 4500*time.Millisecond)
	if resp, err := cli.Get(cfTraceURL); err == nil {
		defer resp.Body.Close()
		b, _ := io.ReadAll(io.LimitReader(resp.Body, 4096))
		for _, ln := range strings.Split(string(b), "\n") {
			if strings.HasPrefix(ln, "ip=") {
				return strings.TrimSpace(strings.TrimPrefix(ln, "ip="))
			}
		}
	}
	if resp, err := cli.Get("https://api.ipify.org"); err == nil {
		defer resp.Body.Close()
		b, _ := io.ReadAll(io.LimitReader(resp.Body, 128))
		ip := strings.TrimSpace(string(b))
		if len(ip) >= 7 && len(ip) <= 45 {
			return ip
		}
	}
	return ""
}

func measureTCPPing(ctx context.Context, host, port, socksAddr string, count int) (*float64, *float64) {
	addr := net.JoinHostPort(host, port)
	var rtts []float64
	for i := 0; i < count; i++ {
		if ctx.Err() != nil {
			break
		}
		t0 := time.Now()
		c, err := dialTCP(ctx, addr, socksAddr, 3500*time.Millisecond)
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

func dialNDT7WS(ctx context.Context, rawURL, socksAddr string) (net.Conn, error) {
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
	conn, err := dialTCP(ctx, net.JoinHostPort(host, port), socksAddr, 7*time.Second)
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
	kb := make([]byte, 16)
	_, _ = rand.Read(kb)
	key := base64.StdEncoding.EncodeToString(kb)
	path := u.RequestURI()
	if path == "" {
		path = "/"
	}
	req := fmt.Sprintf("GET %s HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: %s\r\nUser-Agent: IranVPN-SpeedTest-Desktop/1.0\r\n\r\n",
		path, u.Host, key, ndt7Proto)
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

func wsReadFrame(r io.Reader, buf []byte) (int, []byte, error) {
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
	out := buf
	if n > len(buf) {
		out = make([]byte, n)
	} else {
		out = buf[:n]
	}
	if _, err := io.ReadFull(r, out); err != nil {
		return 0, nil, err
	}
	if masked {
		for i := 0; i < n; i++ {
			out[i] ^= mask[i&3]
		}
	}
	return op, out, nil
}

func wsWriteFrame(w io.Writer, op int, payload []byte) error {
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

func round2(v float64) float64 {
	return math.Round(v*100) / 100
}
