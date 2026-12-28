package main

import (
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"embed"
	"encoding/hex"
	"encoding/json"
	"flag"
	"fmt"
	"io/fs"
	"net"
	"net/http"
	"os"
	"os/signal"
	"runtime"
	"strings"
	"sync"
	"syscall"
	"time"
)

//go:embed web/*
var webFS embed.FS

type AppServer struct {
	vault      *VaultStore
	engine     *EngineManager
	speed      *SpeedTestManager
	authToken  string
	mu         sync.Mutex
	alerts     []string
}

func (a *AppServer) pushAlert(msg string) {
	a.mu.Lock()
	a.alerts = append(a.alerts, msg)
	if len(a.alerts) > 20 {
		a.alerts = a.alerts[len(a.alerts)-20:]
	}
	a.mu.Unlock()
}

func (a *AppServer) popAlerts() []string {
	a.mu.Lock()
	defer a.mu.Unlock()
	out := a.alerts
	a.alerts = nil
	if out == nil {
		out = []string{}
	}
	return out
}

func (a *AppServer) requireAuth(next http.HandlerFunc) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		tok := r.Header.Get("X-IranVPN-Token")
		if tok == "" {
			if c, err := r.Cookie("iranvpn_sid"); err == nil {
				tok = c.Value
			}
		}
		if subtle.ConstantTimeCompare([]byte(tok), []byte(a.authToken)) != 1 {
			http.Error(w, "unauthorized", http.StatusUnauthorized)
			return
		}
		next(w, r)
	}
}

func writeJSON(w http.ResponseWriter, code int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.Header().Set("Cache-Control", "no-store")
	w.WriteHeader(code)
	_ = json.NewEncoder(w).Encode(v)
}

func readBodyJSON(r *http.Request, dst any) error {
	defer r.Body.Close()
	return json.NewDecoder(http.MaxBytesReader(nil, r.Body, 8*1024*1024)).Decode(dst)
}

func (a *AppServer) routes() http.Handler {
	mux := http.NewServeMux()
	sub, _ := fs.Sub(webFS, "web")
	fileSrv := http.FileServer(http.FS(sub))

	// Landing page verifies one-time launch token query param and stores HttpOnly SameSite=Strict cookie.
	mux.HandleFunc("/", func(w http.ResponseWriter, r *http.Request) {
		if qtok := r.URL.Query().Get("token"); qtok != "" {
			if subtle.ConstantTimeCompare([]byte(qtok), []byte(a.authToken)) == 1 {
				http.SetCookie(w, &http.Cookie{
					Name:     "iranvpn_sid",
					Value:    a.authToken,
					Path:     "/",
					HttpOnly: true,
					SameSite: http.SameSiteStrictMode,
				})
				http.Redirect(w, r, "/", http.StatusSeeOther)
				return
			}
			http.Error(w, "invalid token", http.StatusForbidden)
			return
		}
		if r.URL.Path == "/" || r.URL.Path == "/index.html" {
			if c, err := r.Cookie("iranvpn_sid"); err != nil || subtle.ConstantTimeCompare([]byte(c.Value), []byte(a.authToken)) != 1 {
				http.Error(w, "Open Iran VPN using the launched window URL containing ?token=...", http.StatusForbidden)
				return
			}
		}
		w.Header().Set("X-Content-Type-Options", "nosniff")
		w.Header().Set("Referrer-Policy", "no-referrer")
		fileSrv.ServeHTTP(w, r)
	})

	mux.HandleFunc("/api/state", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		snap := a.vault.Snapshot()
		writeJSON(w, 200, map[string]any{
			"appName":       AppName,
			"appVersion":    AppVersion,
			"singBoxVer":    SingBoxVer,
			"os":            runtime.GOOS,
			"arch":          runtime.GOARCH,
			"elevated":      isProcessElevated(),
			"families":      ProtocolFamilies,
			"profiles":      snap.Profiles,
			"subscriptions": snap.Subscriptions,
			"preferences":   snap.Preferences,
			"tunnel":        a.engine.Snapshot(),
			"batch":         a.engine.BatchStatus(),
			"speed":         a.speed.Progress(),
			"speedServers":  a.speed.Servers(),
			"alerts":        a.popAlerts(),
		})
	}))

	mux.HandleFunc("/api/connect", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			ID             string `json:"id"`
			AllowOverQuota bool   `json:"allowOverQuota"`
		}
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		if err := a.engine.Connect(req.ID, req.AllowOverQuota); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		writeJSON(w, 200, map[string]any{"ok": true, "tunnel": a.engine.Snapshot()})
	}))

	mux.HandleFunc("/api/disconnect", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		a.engine.Disconnect()
		writeJSON(w, 200, map[string]any{"ok": true, "tunnel": a.engine.Snapshot()})
	}))

	mux.HandleFunc("/api/import", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			Text string `json:"text"`
		}
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		existing := a.vault.Snapshot().Profiles
		rep := ParseBatch(req.Text, existing)
		var added []Profile
		for _, it := range rep.Items {
			if it.Status == "IMPORTED" && it.Profile != nil {
				added = append(added, *it.Profile)
			}
		}
		if len(added) > 0 {
			_ = a.vault.Update(func(v *VaultData) {
				v.Profiles = append(added, v.Profiles...)
				if v.Preferences.SelectedProfileID == "" {
					v.Preferences.SelectedProfileID = added[0].ID
				}
			})
		}
		a.engine.Log("INFO", "Import", fmt.Sprintf("imported=%d incomplete=%d dup=%d sub=%d invalid=%d incompat=%d",
			rep.Imported, rep.Incomplete, rep.Duplicates, rep.Subscriptions, rep.Invalid, rep.Incompatible))
		writeJSON(w, 200, rep)
	}))

	mux.HandleFunc("/api/profile/save", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var p Profile
		if err := readBodyJSON(r, &p); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		if strings.TrimSpace(p.Name) == "" {
			p.Name = p.Protocol + " " + p.Server
		}
		if p.Group == "" {
			p.Group = "Default"
		}
		if p.Quota.Unit != "GiB" {
			p.Quota.Unit = "GB"
		}
		if p.Quota.WarningPercent < 10 || p.Quota.WarningPercent > 99 {
			p.Quota.WarningPercent = 80
		}
		if p.ID == "" {
			p.ID = newID()
			p.CreatedAt = nowMs()
		}
		p.UpdatedAt = nowMs()
		_ = a.vault.Update(func(v *VaultData) {
			found := false
			for i := range v.Profiles {
				if v.Profiles[i].ID == p.ID {
					// Preserve live rx/tx counters unless explicitly reset
					p.Quota.UsedRxBytes = v.Profiles[i].Quota.UsedRxBytes
					p.Quota.UsedTxBytes = v.Profiles[i].Quota.UsedTxBytes
					p.Quota.ServerQuotaTotalBytes = v.Profiles[i].Quota.ServerQuotaTotalBytes
					p.Quota.ServerQuotaUsedBytes = v.Profiles[i].Quota.ServerQuotaUsedBytes
					p.Quota.ServerQuotaExpireAt = v.Profiles[i].Quota.ServerQuotaExpireAt
					p.Quota.LimitReached = p.Quota.Enabled && p.Quota.LimitBytes() > 0 && p.Quota.UsedTotalBytes() >= p.Quota.LimitBytes()
					v.Profiles[i] = p
					found = true
					break
				}
			}
			if !found {
				v.Profiles = append([]Profile{p}, v.Profiles...)
			}
			if v.Preferences.SelectedProfileID == "" {
				v.Preferences.SelectedProfileID = p.ID
			}
		})
		writeJSON(w, 200, map[string]any{"ok": true, "profile": p})
	}))

	mux.HandleFunc("/api/profile/delete", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ ID string `json:"id"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		_ = a.vault.Update(func(v *VaultData) {
			out := make([]Profile, 0, len(v.Profiles))
			for _, p := range v.Profiles {
				if p.ID != req.ID {
					out = append(out, p)
				}
			}
			v.Profiles = out
			if v.Preferences.SelectedProfileID == req.ID {
				v.Preferences.SelectedProfileID = ""
				if len(out) > 0 {
					v.Preferences.SelectedProfileID = out[0].ID
				}
			}
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profile/rename", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			ID   string `json:"id"`
			Name string `json:"name"`
		}
		if err := readBodyJSON(r, &req); err != nil || strings.TrimSpace(req.Name) == "" {
			writeJSON(w, 400, map[string]string{"error": "invalid name"})
			return
		}
		_ = a.vault.Update(func(v *VaultData) {
			for i := range v.Profiles {
				if v.Profiles[i].ID == req.ID {
					v.Profiles[i].Name = strings.TrimSpace(req.Name)
					v.Profiles[i].UpdatedAt = nowMs()
					break
				}
			}
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profile/duplicate", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ ID string `json:"id"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		_ = a.vault.Update(func(v *VaultData) {
			for _, p := range v.Profiles {
				if p.ID == req.ID {
					cp := p
					cp.ID = newID()
					cp.Name = p.Name + " (Copy)"
					cp.Quota.UsedRxBytes = 0
					cp.Quota.UsedTxBytes = 0
					cp.Quota.LimitReached = false
					cp.Quota.WarnedThisCycle = false
					cp.CreatedAt = nowMs()
					cp.UpdatedAt = nowMs()
					v.Profiles = append([]Profile{cp}, v.Profiles...)
					break
				}
			}
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profile/favorite", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ ID string `json:"id"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		_ = a.vault.Update(func(v *VaultData) {
			for i := range v.Profiles {
				if v.Profiles[i].ID == req.ID {
					v.Profiles[i].IsFavorite = !v.Profiles[i].IsFavorite
					break
				}
			}
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profile/reset-quota", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ ID string `json:"id"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		_ = a.vault.Update(func(v *VaultData) {
			for i := range v.Profiles {
				if v.Profiles[i].ID == req.ID {
					v.Profiles[i].Quota.UsedRxBytes = 0
					v.Profiles[i].Quota.UsedTxBytes = 0
					v.Profiles[i].Quota.LimitReached = false
					v.Profiles[i].Quota.WarnedThisCycle = false
					break
				}
			}
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profile/export", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ ID string `json:"id"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		for _, p := range a.vault.Snapshot().Profiles {
			if p.ID == req.ID {
				writeJSON(w, 200, map[string]string{"link": ExportShareLink(p)})
				return
			}
		}
		writeJSON(w, 404, map[string]string{"error": "not found"})
	}))

	mux.HandleFunc("/api/profiles/bulk-delete", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ IDs []string `json:"ids"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		drop := map[string]bool{}
		for _, id := range req.IDs {
			drop[id] = true
		}
		_ = a.vault.Update(func(v *VaultData) {
			out := make([]Profile, 0, len(v.Profiles))
			for _, p := range v.Profiles {
				if !drop[p.ID] {
					out = append(out, p)
				}
			}
			v.Profiles = out
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profiles/bulk-move", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			IDs   []string `json:"ids"`
			Group string   `json:"group"`
		}
		if err := readBodyJSON(r, &req); err != nil || strings.TrimSpace(req.Group) == "" {
			writeJSON(w, 400, map[string]string{"error": "invalid group"})
			return
		}
		set := map[string]bool{}
		for _, id := range req.IDs {
			set[id] = true
		}
		_ = a.vault.Update(func(v *VaultData) {
			for i := range v.Profiles {
				if set[v.Profiles[i].ID] {
					v.Profiles[i].Group = strings.TrimSpace(req.Group)
				}
			}
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/profiles/dedupe-preview", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		seen := map[string]bool{}
		var dups []Profile
		for _, p := range a.vault.Snapshot().Profiles {
			sum := sha256.Sum256([]byte(profileFingerprint(p)))
			k := hex.EncodeToString(sum[:])
			if seen[k] {
				dups = append(dups, p)
			} else {
				seen[k] = true
			}
		}
		writeJSON(w, 200, map[string]any{"duplicates": dups})
	}))

	mux.HandleFunc("/api/ping", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			ID           string `json:"id"`
			TunnelHealth bool   `json:"tunnelHealth"`
		}
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		var target *Profile
		for _, p := range a.vault.Snapshot().Profiles {
			if p.ID == req.ID {
				cp := p
				target = &cp
				break
			}
		}
		if target == nil {
			writeJSON(w, 404, map[string]string{"error": "not found"})
			return
		}
		ms, ptype, ok, detail := a.engine.ProbeProfile(*target, req.TunnelHealth)
		_ = a.vault.Update(func(v *VaultData) {
			for i := range v.Profiles {
				if v.Profiles[i].ID == target.ID {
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
		writeJSON(w, 200, map[string]any{"ok": ok, "latencyMs": ms, "probeType": ptype, "detail": detail})
	}))

	mux.HandleFunc("/api/ping-all", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ IDs []string `json:"ids"` }
		_ = readBodyJSON(r, &req)
		if len(req.IDs) == 0 {
			for _, p := range a.vault.Snapshot().Profiles {
				req.IDs = append(req.IDs, p.ID)
			}
		}
		a.engine.StartBatchPing(req.IDs)
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/ping-stop", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		a.engine.StopBatchPing()
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/select-fastest", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var best *Profile
		for _, p := range a.vault.Snapshot().Profiles {
			if p.LastTestFailed || p.LastLatencyMs == nil || p.Quota.IsExhausted() || !IsCoreConnectable(p.Protocol) {
				continue
			}
			if best == nil || *p.LastLatencyMs < *best.LastLatencyMs {
				cp := p
				best = &cp
			}
		}
		if best == nil {
			writeJSON(w, 200, map[string]any{"ok": false, "error": "No tested healthy server found yet. Run Ping All first."})
			return
		}
		_ = a.vault.Update(func(v *VaultData) { v.Preferences.SelectedProfileID = best.ID })
		writeJSON(w, 200, map[string]any{"ok": true, "profile": best})
	}))

	mux.HandleFunc("/api/sub/add", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			Name string `json:"name"`
			URL  string `json:"url"`
		}
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		if !strings.HasPrefix(strings.ToLower(strings.TrimSpace(req.URL)), "https://") {
			writeJSON(w, 400, map[string]string{"error": "Only HTTPS subscription URLs are allowed"})
			return
		}
		sub := Subscription{ID: newID(), Name: strings.TrimSpace(req.Name), URL: strings.TrimSpace(req.URL)}
		if sub.Name == "" {
			sub.Name = "Subscription"
		}
		_ = a.vault.Update(func(v *VaultData) { v.Subscriptions = append([]Subscription{sub}, v.Subscriptions...) })
		count, err := a.refreshSub(sub)
		if err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		writeJSON(w, 200, map[string]any{"ok": true, "count": count, "subscription": sub})
	}))

	mux.HandleFunc("/api/sub/refresh-all", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		total := 0
		for _, s := range a.vault.Snapshot().Subscriptions {
			if c, err := a.refreshSub(s); err == nil {
				total += c
			}
		}
		writeJSON(w, 200, map[string]any{"ok": true, "count": total})
	}))

	mux.HandleFunc("/api/sub/delete", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ ID string `json:"id"` }
		_ = readBodyJSON(r, &req)
		_ = a.vault.Update(func(v *VaultData) {
			out := []Subscription{}
			for _, s := range v.Subscriptions {
				if s.ID != req.ID {
					out = append(out, s)
				}
			}
			v.Subscriptions = out
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/prefs", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req Preferences
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		_ = a.vault.Update(func(v *VaultData) {
			// Keep history intact when updating toggles/settings
			if req.SpeedTestHistory == nil {
				req.SpeedTestHistory = v.Preferences.SpeedTestHistory
			}
			v.Preferences = req
		})
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/backup", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		raw, err := a.vault.ExportBackupJSON()
		if err != nil {
			writeJSON(w, 500, map[string]string{"error": err.Error()})
			return
		}
		w.Header().Set("Content-Type", "application/json")
		w.Header().Set("Content-Disposition", `attachment; filename="iran-vpn-backup.json"`)
		_, _ = w.Write([]byte(raw))
	}))

	mux.HandleFunc("/api/restore", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct{ JSON string `json:"json"` }
		if err := readBodyJSON(r, &req); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		snap, err := a.vault.ImportBackupJSON(req.JSON)
		if err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		writeJSON(w, 200, map[string]any{"ok": true, "count": len(snap.Profiles)})
	}))

	mux.HandleFunc("/api/vault/wipe", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		a.speed.Stop()
		a.engine.Disconnect()
		_ = a.vault.WipeAll()
		a.engine.ClearLogs()
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/speedtest/start", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		var req struct {
			ServerID  string `json:"serverId"`
			CustomURL string `json:"customUrl"`
			Duration  int    `json:"duration"`
		}
		_ = readBodyJSON(r, &req)
		dur := time.Duration(req.Duration) * time.Second
		if dur < 2*time.Second || dur > 20*time.Second {
			dur = 6 * time.Second
		}
		if err := a.speed.Start(a.engine, req.ServerID, req.CustomURL, dur); err != nil {
			writeJSON(w, 400, map[string]string{"error": err.Error()})
			return
		}
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/speedtest/stop", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		a.speed.Stop()
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/speedtest/discover", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		list, err := a.speed.DiscoverMLab(a.engine.ActiveSocksAddr())
		if err != nil {
			writeJSON(w, 200, map[string]any{"ok": false, "error": err.Error(), "servers": a.speed.Servers()})
			return
		}
		writeJSON(w, 200, map[string]any{"ok": true, "found": len(list), "servers": a.speed.Servers()})
	}))

	mux.HandleFunc("/api/speedtest/clear-history", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		_ = a.vault.Update(func(v *VaultData) { v.Preferences.SpeedTestHistory = []SpeedTestResult{} })
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	mux.HandleFunc("/api/logs", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, 200, map[string]any{"logs": a.engine.Logs()})
	}))

	mux.HandleFunc("/api/logs/clear", a.requireAuth(func(w http.ResponseWriter, r *http.Request) {
		a.engine.ClearLogs()
		writeJSON(w, 200, map[string]bool{"ok": true})
	}))

	return mux
}

func (a *AppServer) refreshSub(sub Subscription) (int, error) {
	meta, err := FetchSubscription(sub.URL)
	if err != nil {
		_ = a.vault.Update(func(v *VaultData) {
			for i := range v.Subscriptions {
				if v.Subscriptions[i].ID == sub.ID {
					v.Subscriptions[i].LastError = err.Error()
					break
				}
			}
		})
		return 0, err
	}
	existing := []Profile{}
	for _, p := range a.vault.Snapshot().Profiles {
		if p.SubscriptionID != sub.ID {
			existing = append(existing, p)
		}
	}
	rep := ParseBatch(meta.Body, existing)
	var added []Profile
	for _, it := range rep.Items {
		if it.Status == "IMPORTED" && it.Profile != nil {
			p := *it.Profile
			p.SubscriptionID = sub.ID
			p.Group = sub.Name
			p.Quota.ServerQuotaTotalBytes = meta.ServerTotal
			p.Quota.ServerQuotaUsedBytes = meta.ServerUsed
			p.Quota.ServerQuotaExpireAt = meta.ServerExpire
			added = append(added, p)
		}
	}
	_ = a.vault.Update(func(v *VaultData) {
		keep := []Profile{}
		for _, p := range v.Profiles {
			if p.SubscriptionID != sub.ID {
				keep = append(keep, p)
			}
		}
		v.Profiles = append(added, keep...)
		for i := range v.Subscriptions {
			if v.Subscriptions[i].ID == sub.ID {
				v.Subscriptions[i].LastUpdatedAt = nowMs()
				v.Subscriptions[i].LastCount = len(added)
				v.Subscriptions[i].LastError = ""
				break
			}
		}
	})
	return len(added), nil
}

func main() {
	showVer := flag.Bool("version", false, "Print version and exit")
	printArch := flag.Bool("print-arch", false, "Print OS/architecture and exit")
	noBrowser := flag.Bool("no-browser", false, "Do not automatically open UI window")
	port := flag.Int("port", 0, "Local UI port (default: random free loopback port)")
	dataDir := flag.String("data-dir", "", "Custom encrypted vault directory")
	cliSpeed := flag.Bool("speedtest", false, "Run resilient speed test in CLI mode and print JSON")
	flag.Parse()

	if *showVer {
		fmt.Printf("%s v%s (embedded sing-box %s) %s/%s\n", AppName, AppVersion, SingBoxVer, runtime.GOOS, runtime.GOARCH)
		return
	}
	if *printArch {
		fmt.Printf("%s/%s\n", runtime.GOOS, runtime.GOARCH)
		return
	}

	vault, err := OpenVault(*dataDir)
	if err != nil {
		fmt.Fprintf(os.Stderr, "Vault error: %v\n", err)
		os.Exit(1)
	}
	engine := NewEngineManager(vault)
	speed := NewSpeedTestManager()

	if *cliSpeed {
		if err := speed.Start(engine, "auto", "", 4*time.Second); err != nil {
			fmt.Fprintf(os.Stderr, "Speed test error: %v\n", err)
			os.Exit(1)
		}
		for {
			pr := speed.Progress()
			if pr.Stage == "COMPLETED" || pr.Stage == "ERROR" || pr.Stage == "CANCELLED" {
				b, _ := json.MarshalIndent(pr, "", "  ")
				fmt.Println(string(b))
				if pr.Stage == "ERROR" {
					os.Exit(1)
				}
				return
			}
			time.Sleep(250 * time.Millisecond)
		}
	}

	tb := make([]byte, 16)
	_, _ = rand.Read(tb)
	token := hex.EncodeToString(tb)

	app := &AppServer{
		vault:     vault,
		engine:    engine,
		speed:     speed,
		authToken: token,
	}
	engine.onAlert = app.pushAlert

	listenAddr := fmt.Sprintf("127.0.0.1:%d", *port)
	ln, err := net.Listen("tcp", listenAddr)
	if err != nil {
		fmt.Fprintf(os.Stderr, "Failed to bind %s: %v\n", listenAddr, err)
		os.Exit(1)
	}
	actualPort := ln.Addr().(*net.TCPAddr).Port
	launchURL := fmt.Sprintf("http://127.0.0.1:%d/?token=%s", actualPort, token)

	engine.Log("INFO", "App", fmt.Sprintf("%s v%s started on %s/%s (elevated=%v)", AppName, AppVersion, runtime.GOOS, runtime.GOARCH, isProcessElevated()))
	fmt.Printf("%s v%s running at %s\n", AppName, AppVersion, launchURL)
	fmt.Println("Press Ctrl+C to stop and cleanly restore system proxy.")

	srv := &http.Server{Handler: app.routes()}
	go func() {
		if err := srv.Serve(ln); err != nil && err != http.ErrServerClosed {
			fmt.Fprintf(os.Stderr, "HTTP server error: %v\n", err)
		}
	}()

	if !*noBrowser {
		go func() {
			time.Sleep(250 * time.Millisecond)
			openAppWindow(launchURL)
		}()
	}

	sigCh := make(chan os.Signal, 1)
	signal.Notify(sigCh, os.Interrupt, syscall.SIGTERM)
	<-sigCh
	fmt.Println("\nShutting down Iran VPN safely...")
	speed.Stop()
	engine.Disconnect()
	_ = srv.Close()
}
