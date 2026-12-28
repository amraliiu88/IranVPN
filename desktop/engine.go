package main

import (
	"bufio"
	"bytes"
	"compress/gzip"
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"time"
)

type EngineManager struct {
	mu           sync.Mutex
	vault        *VaultStore
	corePath     string
	cmd          *exec.Cmd
	cfgFile      string
	mixedPort    int
	apiPort      int
	apiSecret    string
	sysProxyOn   bool
	tunEnabled   bool
	stopStats    context.CancelFunc
	logs         []LogEntry
	snap         TunnelSnapshot
	onAlert      func(string)
	prevRxTotal  int64
	prevTxTotal  int64
	lastFlushMs  int64
	batchCancel  context.CancelFunc
	batchRunning bool
	batchDone    int
	batchTotal   int
}

func NewEngineManager(vault *VaultStore) *EngineManager {
	return &EngineManager{
		vault: vault,
		snap: TunnelSnapshot{
			Phase:      "DISCONNECTED",
			RouteMode:  "Direct",
			RxHistory:  []int64{},
			TxHistory:  []int64{},
			IsElevated: isProcessElevated(),
		},
		logs: []LogEntry{},
	}
}

func (e *EngineManager) Log(level, tag, msg string) {
	safe := RedactLog(msg)
	entry := LogEntry{
		Timestamp: time.Now().Format("15:04:05"),
		Level:     level,
		Tag:       tag,
		Message:   safe,
	}
	e.mu.Lock()
	e.logs = append(e.logs, entry)
	if len(e.logs) > 300 {
		e.logs = e.logs[len(e.logs)-300:]
	}
	e.mu.Unlock()
}

func (e *EngineManager) Logs() []LogEntry {
	e.mu.Lock()
	defer e.mu.Unlock()
	return append([]LogEntry{}, e.logs...)
}

func (e *EngineManager) ClearLogs() {
	e.mu.Lock()
	e.logs = []LogEntry{}
	e.mu.Unlock()
}

func (e *EngineManager) Snapshot() TunnelSnapshot {
	e.mu.Lock()
	defer e.mu.Unlock()
	cp := e.snap
	cp.RxHistory = append([]int64{}, e.snap.RxHistory...)
	cp.TxHistory = append([]int64{}, e.snap.TxHistory...)
	return cp
}

func (e *EngineManager) EnsureCoreBinary() (string, error) {
	e.mu.Lock()
	if e.corePath != "" {
		if _, err := os.Stat(e.corePath); err == nil {
			p := e.corePath
			e.mu.Unlock()
			return p, nil
		}
	}
	e.mu.Unlock()

	gzBytes, name, err := getEmbeddedSingBox()
	if err != nil {
		return "", err
	}
	sum := sha256.Sum256(gzBytes)
	short := hex.EncodeToString(sum[:6])
	cacheDir, err := os.UserCacheDir()
	if err != nil || cacheDir == "" {
		cacheDir = os.TempDir()
	}
	dir := filepath.Join(cacheDir, "IranVPN", "core", short)
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return "", err
	}
	outPath := filepath.Join(dir, name)
	if st, err := os.Stat(outPath); err == nil && st.Size() > 1_000_000 {
		e.mu.Lock()
		e.corePath = outPath
		e.mu.Unlock()
		return outPath, nil
	}

	gr, err := gzip.NewReader(bytes.NewReader(gzBytes))
	if err != nil {
		return "", err
	}
	defer gr.Close()
	tmp := outPath + ".tmp"
	f, err := os.OpenFile(tmp, os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0o700)
	if err != nil {
		return "", err
	}
	if _, err := io.Copy(f, gr); err != nil {
		_ = f.Close()
		_ = os.Remove(tmp)
		return "", err
	}
	_ = f.Close()
	if err := os.Rename(tmp, outPath); err != nil {
		return "", err
	}
	e.mu.Lock()
	e.corePath = outPath
	e.mu.Unlock()
	e.Log("INFO", "Core", fmt.Sprintf("Extracted %s (sing-box %s)", name, SingBoxVer))
	return outPath, nil
}

func (e *EngineManager) Connect(profileID string, allowOverQuota bool) error {
	data := e.vault.Snapshot()
	var prof *Profile
	for i := range data.Profiles {
		if data.Profiles[i].ID == profileID {
			cp := data.Profiles[i]
			prof = &cp
			break
		}
	}
	if prof == nil {
		return fmt.Errorf("profile not found")
	}
	if !IsCoreConnectable(prof.Protocol) {
		return fmt.Errorf("protocol %s cannot be started by embedded sing-box core", prof.Protocol)
	}
	if prof.Quota.IsExhausted() && !allowOverQuota {
		return fmt.Errorf("QUOTA_EXHAUSTED:%s", prof.Name)
	}

	corePath, err := e.EnsureCoreBinary()
	if err != nil {
		return err
	}

	e.Disconnect()

	mixedPort := pickFreePort(0)
	apiPort := pickFreePort(mixedPort)
	secretBytes := make([]byte, 16)
	_, _ = rand.Read(secretBytes)
	apiSecret := hex.EncodeToString(secretBytes)

	elevated := isProcessElevated()
	enableTUN := data.Preferences.FullTunnelMode && data.Preferences.UseTunWhenAdmin && elevated
	enableSysProxy := data.Preferences.FullTunnelMode && !enableTUN

	cfgMap, err := BuildSingBoxConfig(*prof, data.Preferences, mixedPort, apiPort, apiSecret, enableTUN)
	if err != nil {
		return err
	}
	cfgJSON, err := json.MarshalIndent(cfgMap, "", "  ")
	if err != nil {
		return err
	}
	tmpFile, err := os.CreateTemp("", "iranvpn-sb-*.json")
	if err != nil {
		return err
	}
	cfgPath := tmpFile.Name()
	_ = os.Chmod(cfgPath, 0o600)
	if _, err := tmpFile.Write(cfgJSON); err != nil {
		_ = tmpFile.Close()
		_ = os.Remove(cfgPath)
		return err
	}
	_ = tmpFile.Close()

	// Validate config strictly using sing-box check before launching
	if out, err := exec.Command(corePath, "check", "-c", cfgPath).CombinedOutput(); err != nil {
		_ = os.Remove(cfgPath)
		msg := RedactLog(strings.TrimSpace(string(out)))
		e.Log("ERROR", "ConfigCheck", msg)
		return fmt.Errorf("config validation failed: %s", msg)
	}

	routeMode := "Local Proxy Only"
	if enableTUN {
		routeMode = "TUN (Full Tunnel)"
	} else if enableSysProxy {
		routeMode = "System Proxy"
	}

	e.mu.Lock()
	e.snap = TunnelSnapshot{
		Phase:             "CONNECTING",
		ActiveProfileID:   prof.ID,
		ActiveProfileName: prof.Name,
		ActiveProtocol:    prof.Protocol,
		ActiveServer:      fmt.Sprintf("%s:%d", prof.Server, prof.Port),
		RouteMode:         routeMode,
		LocalSocksPort:    mixedPort,
		LocalHTTPPort:     mixedPort,
		ConnectedSinceMs:  nowMs(),
		RxHistory:         []int64{},
		TxHistory:         []int64{},
		IsElevated:        elevated,
	}
	e.mu.Unlock()

	cmd := exec.Command(corePath, "run", "-c", cfgPath)
	stdout, _ := cmd.StdoutPipe()
	cmd.Stderr = cmd.Stdout
	if err := cmd.Start(); err != nil {
		_ = os.Remove(cfgPath)
		e.setError(err.Error())
		return err
	}

	go func() {
		sc := bufio.NewScanner(stdout)
		for sc.Scan() {
			e.Log("INFO", "sing-box", sc.Text())
		}
	}()

	// Wait until local Mixed SOCKS5+HTTP port is listening
	if err := waitPort(mixedPort, 4500*time.Millisecond, cmd); err != nil {
		_ = cmd.Process.Kill()
		_, _ = cmd.Process.Wait()
		_ = os.Remove(cfgPath)
		e.setError(err.Error())
		return err
	}

	// Enable OS System Proxy cleanly when in non-admin Full Tunnel mode
	sysProxyApplied := false
	if enableSysProxy {
		if err := enableSystemProxy("127.0.0.1", mixedPort); err != nil {
			e.Log("WARN", "SysProxy", fmt.Sprintf("Could not set system proxy automatically: %v (use 127.0.0.1:%d manually)", err, mixedPort))
			routeMode = fmt.Sprintf("Local Proxy (127.0.0.1:%d)", mixedPort)
		} else {
			sysProxyApplied = true
			e.Log("INFO", "SysProxy", fmt.Sprintf("System proxy configured -> 127.0.0.1:%d", mixedPort))
		}
	}

	// Stamp lastUsedAt
	_ = e.vault.Update(func(v *VaultData) {
		for i := range v.Profiles {
			if v.Profiles[i].ID == prof.ID {
				v.Profiles[i].LastUsedAt = nowMs()
				break
			}
		}
		v.Preferences.SelectedProfileID = prof.ID
	})

	ctx, cancel := context.WithCancel(context.Background())
	e.mu.Lock()
	e.cmd = cmd
	e.cfgFile = cfgPath
	e.mixedPort = mixedPort
	e.apiPort = apiPort
	e.apiSecret = apiSecret
	e.sysProxyOn = sysProxyApplied
	e.tunEnabled = enableTUN
	e.stopStats = cancel
	e.prevRxTotal = 0
	e.prevTxTotal = 0
	e.snap.Phase = "CONNECTED"
	e.snap.RouteMode = routeMode
	e.mu.Unlock()

	e.Log("INFO", "Tunnel", fmt.Sprintf("Connected to %s (%s) via %s [127.0.0.1:%d]", prof.Name, prof.Protocol, routeMode, mixedPort))

	go e.watchExit(cmd, prof.ID)
	go e.statsLoop(ctx, prof.ID, mixedPort, apiPort, apiSecret)
	go e.fetchExitIPAsync(mixedPort)
	return nil
}

func (e *EngineManager) watchExit(cmd *exec.Cmd, profileID string) {
	_ = cmd.Wait()
	e.mu.Lock()
	if e.cmd != cmd {
		e.mu.Unlock()
		return
	}
	hold := e.vault.Snapshot().Preferences.KillSwitchHold
	cfg := e.cfgFile
	e.cfgFile = ""
	e.cmd = nil
	if e.stopStats != nil {
		e.stopStats()
		e.stopStats = nil
	}
	if cfg != "" {
		_ = os.Remove(cfg)
	}
	if hold {
		e.snap.Phase = "KILL_SWITCH_HOLD"
		e.snap.RouteMode = "Kill Switch Hold"
		e.snap.LastError = "Core exited unexpectedly — traffic held on proxy/kill-switch"
		e.mu.Unlock()
		e.Log("ERROR", "KillSwitch", "Tunnel dropped unexpectedly; keeping system proxy blocked to avoid IP leak.")
		return
	}
	wasSys := e.sysProxyOn
	e.sysProxyOn = false
	e.snap.Phase = "ERROR"
	e.snap.LastError = "Core exited unexpectedly"
	e.mu.Unlock()
	if wasSys {
		_ = disableSystemProxy()
	}
	e.Log("ERROR", "Tunnel", "Tunnel disconnected unexpectedly ("+profileID+")")
}

func (e *EngineManager) Disconnect() {
	e.mu.Lock()
	cancel := e.stopStats
	e.stopStats = nil
	cmd := e.cmd
	e.cmd = nil
	cfg := e.cfgFile
	e.cfgFile = ""
	wasSys := e.sysProxyOn
	e.sysProxyOn = false
	e.tunEnabled = false
	e.mixedPort = 0
	e.apiPort = 0
	e.snap = TunnelSnapshot{
		Phase:      "DISCONNECTED",
		RouteMode:  "Direct",
		RxHistory:  []int64{},
		TxHistory:  []int64{},
		IsElevated: isProcessElevated(),
	}
	e.mu.Unlock()

	if cancel != nil {
		cancel()
	}
	if cmd != nil && cmd.Process != nil {
		_ = cmd.Process.Kill()
		_, _ = cmd.Process.Wait()
	}
	if cfg != "" {
		_ = os.Remove(cfg)
	}
	if wasSys {
		_ = disableSystemProxy()
	}
	e.Log("INFO", "Tunnel", "Disconnected and cleaned up runtime config")
}

func (e *EngineManager) ActiveSocksAddr() string {
	e.mu.Lock()
	defer e.mu.Unlock()
	if e.snap.Phase == "CONNECTED" && e.mixedPort > 0 {
		return fmt.Sprintf("127.0.0.1:%d", e.mixedPort)
	}
	return ""
}

func (e *EngineManager) setError(msg string) {
	e.mu.Lock()
	e.snap.Phase = "ERROR"
	e.snap.LastError = RedactLog(msg)
	e.mu.Unlock()
}

func (e *EngineManager) statsLoop(ctx context.Context, profileID string, mixedPort, apiPort int, apiSecret string) {
	cli := &http.Client{Timeout: 1500 * time.Millisecond}
	ticker := time.NewTicker(1 * time.Second)
	defer ticker.Stop()

	var tick int
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
			tick++
			req, _ := http.NewRequestWithContext(ctx, "GET", fmt.Sprintf("http://127.0.0.1:%d/connections", apiPort), nil)
			req.Header.Set("Authorization", "Bearer "+apiSecret)
			resp, err := cli.Do(req)
			if err != nil {
				continue
			}
			var body struct {
				DownloadTotal int64 `json:"downloadTotal"`
				UploadTotal   int64 `json:"uploadTotal"`
			}
			_ = json.NewDecoder(resp.Body).Decode(&body)
			_ = resp.Body.Close()

			e.mu.Lock()
			dRx := body.DownloadTotal - e.prevRxTotal
			dTx := body.UploadTotal - e.prevTxTotal
			if dRx < 0 {
				dRx = 0
			}
			if dTx < 0 {
				dTx = 0
			}
			e.prevRxTotal = body.DownloadTotal
			e.prevTxTotal = body.UploadTotal
			e.snap.RxBytes = body.DownloadTotal
			e.snap.TxBytes = body.UploadTotal
			e.snap.RxBytesPerSec = dRx
			e.snap.TxBytesPerSec = dTx
			e.snap.RxHistory = append(e.snap.RxHistory, dRx)
			if len(e.snap.RxHistory) > 32 {
				e.snap.RxHistory = e.snap.RxHistory[len(e.snap.RxHistory)-32:]
			}
			e.snap.TxHistory = append(e.snap.TxHistory, dTx)
			if len(e.snap.TxHistory) > 32 {
				e.snap.TxHistory = e.snap.TxHistory[len(e.snap.TxHistory)-32:]
			}
			e.mu.Unlock()

			if dRx > 0 || dTx > 0 {
				e.RecordTrafficDelta(profileID, dRx, dTx)
			}

			// Probe tunnel latency every 8s via local SOCKS5 connect check
			if tick%8 == 1 {
				t0 := time.Now()
				if c, err := net.DialTimeout("tcp", fmt.Sprintf("127.0.0.1:%d", mixedPort), 2*time.Second); err == nil {
					_ = c.Close()
					ms := time.Since(t0).Milliseconds()
					e.mu.Lock()
					e.snap.LatencyMs = &ms
					e.mu.Unlock()
				}
			}
		}
	}
}

func (e *EngineManager) RecordTrafficDelta(profileID string, dRx, dTx int64) {
	if profileID == "" || (dRx <= 0 && dTx <= 0) {
		return
	}
	var hitLimit bool
	var warnMsg string
	var limitMsg string
	now := nowMs()
	e.mu.Lock()
	shouldFlush := (now - e.lastFlushMs) >= 3000
	e.mu.Unlock()

	_ = e.vault.Update(func(v *VaultData) {
		for i := range v.Profiles {
			if v.Profiles[i].ID == profileID {
				q := &v.Profiles[i].Quota
				q.UsedRxBytes += dRx
				q.UsedTxBytes += dTx
				if q.Enabled && q.LimitBytes() > 0 {
					if !q.WarnedThisCycle && q.IsNearLimit() {
						q.WarnedThisCycle = true
						pct := int((float64(q.UsedTotalBytes()) / float64(q.LimitBytes())) * 100)
						warnMsg = fmt.Sprintf("Data warning (%s): %d%% of %.1f %s used", v.Profiles[i].Name, pct, q.LimitValue, q.Unit)
						shouldFlush = true
					}
					if !q.LimitReached && q.UsedTotalBytes() >= q.LimitBytes() {
						q.LimitReached = true
						hitLimit = true
						limitMsg = fmt.Sprintf("Data limit reached (%s): %.1f %s. Stopped automatically.", v.Profiles[i].Name, q.LimitValue, q.Unit)
						shouldFlush = true
					}
				}
				break
			}
		}
	})
	if shouldFlush {
		e.mu.Lock()
		e.lastFlushMs = now
		e.mu.Unlock()
	}
	if warnMsg != "" {
		e.Log("WARN", "Quota", warnMsg)
		if e.onAlert != nil {
			e.onAlert(warnMsg)
		}
	}
	if hitLimit {
		e.Log("ERROR", "Quota", limitMsg)
		if e.onAlert != nil {
			e.onAlert(limitMsg)
		}
		go e.stopForQuotaHold(limitMsg)
	}
}

func (e *EngineManager) stopForQuotaHold(msg string) {
	hold := e.vault.Snapshot().Preferences.KillSwitchHold
	if !hold {
		e.Disconnect()
		e.mu.Lock()
		e.snap.LastError = msg
		e.mu.Unlock()
		return
	}
	e.mu.Lock()
	cancel := e.stopStats
	e.stopStats = nil
	cmd := e.cmd
	e.cmd = nil
	cfg := e.cfgFile
	e.cfgFile = ""
	e.mixedPort = 0
	e.snap.Phase = "KILL_SWITCH_HOLD"
	e.snap.RouteMode = "Kill Switch Hold"
	e.snap.LastError = msg
	e.mu.Unlock()
	if cancel != nil {
		cancel()
	}
	if cmd != nil && cmd.Process != nil {
		_ = cmd.Process.Kill()
		_, _ = cmd.Process.Wait()
	}
	if cfg != "" {
		_ = os.Remove(cfg)
	}
}

func (e *EngineManager) fetchExitIPAsync(mixedPort int) {
	socksAddr := fmt.Sprintf("127.0.0.1:%d", mixedPort)
	ip := fetchExitIP(socksAddr)
	if ip != "" {
		e.mu.Lock()
		if e.snap.Phase == "CONNECTED" {
			e.snap.ExitIP = ip
		}
		e.mu.Unlock()
		e.Log("INFO", "ExitIP", "Verified tunnel exit IP: "+ip)
	}
}

func (e *EngineManager) ProbeProfile(p Profile, tunnelHealth bool) (int64, string, bool, string) {
	if p.Server == "" || p.Port <= 0 {
		return 0, "NONE", false, "Missing server/port"
	}
	addr := net.JoinHostPort(p.Server, parsePortStr(p.Port))
	if tunnelHealth && p.Protocol == ProtoSOCKS5 {
		t0 := time.Now()
		c, err := net.DialTimeout("tcp", addr, 4*time.Second)
		if err != nil {
			return 0, "SOCKS5", false, err.Error()
		}
		defer c.Close()
		_ = c.SetDeadline(time.Now().Add(4 * time.Second))
		methods := []byte{0x05, 0x01, 0x00}
		if p.Username != "" {
			methods = []byte{0x05, 0x02, 0x00, 0x02}
		}
		if _, err := c.Write(methods); err != nil {
			return 0, "SOCKS5", false, err.Error()
		}
		rep := make([]byte, 2)
		if _, err := io.ReadFull(c, rep); err != nil || rep[0] != 0x05 || rep[1] == 0xFF {
			return 0, "SOCKS5", false, "SOCKS5 handshake rejected"
		}
		if rep[1] == 0x02 {
			auth := append([]byte{0x01, byte(len(p.Username))}, []byte(p.Username)...)
			auth = append(auth, byte(len(p.Password)))
			auth = append(auth, []byte(p.Password)...)
			_, _ = c.Write(auth)
			ares := make([]byte, 2)
			if _, err := io.ReadFull(c, ares); err != nil || ares[1] != 0x00 {
				return 0, "SOCKS5", false, "SOCKS5 auth failed"
			}
		}
		return time.Since(t0).Milliseconds(), "SOCKS5", true, "SOCKS5 handshake OK"
	}

	if tunnelHealth && IsCoreConnectable(p.Protocol) {
		corePath, err := e.EnsureCoreBinary()
		if err == nil {
			cfgMap, err := BuildSingBoxConfig(p, DefaultPreferences(), pickFreePort(0), pickFreePort(0), "health", false)
			if err == nil {
				b, _ := json.Marshal(cfgMap)
				tf, err := os.CreateTemp("", "iranvpn-chk-*.json")
				if err == nil {
					_, _ = tf.Write(b)
					_ = tf.Close()
					out, err := exec.Command(corePath, "check", "-c", tf.Name()).CombinedOutput()
					_ = os.Remove(tf.Name())
					if err != nil {
						return 0, "TUNNEL", false, "Config invalid: " + RedactLog(string(out))
					}
				}
			}
		}
	}

	t0 := time.Now()
	c, err := net.DialTimeout("tcp", addr, 4*time.Second)
	if err != nil {
		msg := "Unreachable"
		if ne, ok := err.(net.Error); ok && ne.Timeout() {
			msg = "Timeout"
		}
		return 0, "TCP", false, msg
	}
	_ = c.Close()
	ms := time.Since(t0).Milliseconds()
	label := "TCP"
	detail := fmt.Sprintf("TCP %dms", ms)
	if tunnelHealth {
		label = "TunnelCheck"
		detail = fmt.Sprintf("Config valid · TCP %dms", ms)
	}
	return ms, label, true, detail
}

func (e *EngineManager) StartBatchPing(ids []string) {
	e.mu.Lock()
	if e.batchCancel != nil {
		e.batchCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	e.batchCancel = cancel
	e.batchRunning = true
	e.batchDone = 0
	e.batchTotal = len(ids)
	e.mu.Unlock()

	go func() {
		sem := make(chan struct{}, 4)
		var wg sync.WaitGroup
		snap := e.vault.Snapshot()
		byID := map[string]Profile{}
		for _, p := range snap.Profiles {
			byID[p.ID] = p
		}
		for _, id := range ids {
			p, ok := byID[id]
			if !ok {
				e.mu.Lock()
				e.batchDone++
				e.mu.Unlock()
				continue
			}
			wg.Add(1)
			go func(prof Profile) {
				defer wg.Done()
				select {
				case sem <- struct{}{}:
				case <-ctx.Done():
					return
				}
				defer func() { <-sem }()
				ms, ptype, ok, detail := e.ProbeProfile(prof, false)
				_ = e.vault.Update(func(v *VaultData) {
					for i := range v.Profiles {
						if v.Profiles[i].ID == prof.ID {
							if ok {
								v.Profiles[i].LastLatencyMs = &ms
								v.Profiles[i].LastTestFailed = false
							} else {
								v.Profiles[i].LastLatencyMs = nil
								v.Profiles[i].LastTestFailed = true
							}
							v.Profiles[i].LastProbeType = ptype
							v.Profiles[i].LastTestDetail = detail
							v.Profiles[i].LastTestedAt = nowMs()
							break
						}
					}
				})
				e.mu.Lock()
				e.batchDone++
				e.mu.Unlock()
			}(p)
		}
		wg.Wait()
		e.mu.Lock()
		e.batchRunning = false
		e.batchCancel = nil
		e.mu.Unlock()
	}()
}

func (e *EngineManager) StopBatchPing() {
	e.mu.Lock()
	if e.batchCancel != nil {
		e.batchCancel()
		e.batchCancel = nil
	}
	e.batchRunning = false
	e.mu.Unlock()
}

func (e *EngineManager) BatchStatus() map[string]any {
	e.mu.Lock()
	defer e.mu.Unlock()
	return map[string]any{
		"running": e.batchRunning,
		"done":    e.batchDone,
		"total":   e.batchTotal,
	}
}

func pickFreePort(exclude int) int {
	for i := 0; i < 6; i++ {
		l, err := net.Listen("tcp", "127.0.0.1:0")
		if err == nil {
			p := l.Addr().(*net.TCPAddr).Port
			_ = l.Close()
			if p != exclude {
				return p
			}
		}
	}
	return 10808
}

func waitPort(port int, timeout time.Duration, cmd *exec.Cmd) error {
	deadline := time.Now().Add(timeout)
	for time.Now().Before(deadline) {
		if cmd.ProcessState != nil && cmd.ProcessState.Exited() {
			return fmt.Errorf("sing-box exited early")
		}
		c, err := net.DialTimeout("tcp", fmt.Sprintf("127.0.0.1:%d", port), 200*time.Millisecond)
		if err == nil {
			_ = c.Close()
			return nil
		}
		time.Sleep(120 * time.Millisecond)
	}
	return fmt.Errorf("timed out waiting for local port %d", port)
}

func isProcessElevated() bool {
	if runtime.GOOS == "windows" {
		// Check admin membership cleanly without cgo via fltmc/net session
		return exec.Command("net", "session").Run() == nil
	}
	return os.Geteuid() == 0
}
