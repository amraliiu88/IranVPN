package main

import (
	"crypto/aes"
	"crypto/cipher"
	"crypto/rand"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"sync"
)

// VaultStore encrypts profiles, subscriptions, and preferences with AES-256-GCM at rest.
// Note: On desktop OSes, the random 32-byte key lives in the user's private app-data directory
// (0600 permissions on Unix, per-user AppData profile on Windows). Android additionally wraps
// its key in hardware-backed Android Keystore.
type VaultStore struct {
	mu        sync.Mutex
	dir       string
	vaultPath string
	keyPath   string
	key       []byte
	data      VaultData
}

func defaultAppDir() string {
	if base, err := os.UserConfigDir(); err == nil && base != "" {
		return filepath.Join(base, "IranVPN")
	}
	home, _ := os.UserHomeDir()
	return filepath.Join(home, ".iran-vpn")
}

func OpenVault(dir string) (*VaultStore, error) {
	if dir == "" {
		dir = defaultAppDir()
	}
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return nil, err
	}
	vs := &VaultStore{
		dir:       dir,
		vaultPath: filepath.Join(dir, "vault.enc"),
		keyPath:   filepath.Join(dir, "vault.key"),
		data: VaultData{
			Version:       1,
			Profiles:      []Profile{},
			Subscriptions: []Subscription{},
			Preferences:   DefaultPreferences(),
		},
	}
	if err := vs.loadOrCreateKey(); err != nil {
		return nil, err
	}
	_ = vs.loadLocked()
	return vs, nil
}

func (v *VaultStore) loadOrCreateKey() error {
	if b, err := os.ReadFile(v.keyPath); err == nil && len(b) == 32 {
		v.key = b
		return nil
	}
	key := make([]byte, 32)
	if _, err := io.ReadFull(rand.Reader, key); err != nil {
		return err
	}
	tmp := v.keyPath + ".tmp"
	if err := os.WriteFile(tmp, key, 0o600); err != nil {
		return err
	}
	if err := os.Rename(tmp, v.keyPath); err != nil {
		_ = os.Remove(tmp)
		return err
	}
	v.key = key
	return nil
}

func (v *VaultStore) loadLocked() error {
	raw, err := os.ReadFile(v.vaultPath)
	if err != nil {
		return err
	}
	block, err := aes.NewCipher(v.key)
	if err != nil {
		return err
	}
	gcm, err := cipher.NewGCM(block)
	if err != nil {
		return err
	}
	ns := gcm.NonceSize()
	if len(raw) < ns {
		return errors.New("corrupt vault file")
	}
	plain, err := gcm.Open(nil, raw[:ns], raw[ns:], nil)
	if err != nil {
		return err
	}
	var parsed VaultData
	if err := json.Unmarshal(plain, &parsed); err != nil {
		return err
	}
	if parsed.Profiles == nil {
		parsed.Profiles = []Profile{}
	}
	if parsed.Subscriptions == nil {
		parsed.Subscriptions = []Subscription{}
	}
	if parsed.Preferences.Language == "" {
		parsed.Preferences = DefaultPreferences()
	}
	if parsed.Preferences.SpeedTestHistory == nil {
		parsed.Preferences.SpeedTestHistory = []SpeedTestResult{}
	}
	v.data = parsed
	return nil
}

func (v *VaultStore) saveLocked() error {
	plain, err := json.Marshal(v.data)
	if err != nil {
		return err
	}
	block, err := aes.NewCipher(v.key)
	if err != nil {
		return err
	}
	gcm, err := cipher.NewGCM(block)
	if err != nil {
		return err
	}
	nonce := make([]byte, gcm.NonceSize())
	if _, err := io.ReadFull(rand.Reader, nonce); err != nil {
		return err
	}
	ct := gcm.Seal(nonce, nonce, plain, nil)
	tmp := v.vaultPath + ".tmp"
	f, err := os.OpenFile(tmp, os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0o600)
	if err != nil {
		return err
	}
	if _, err := f.Write(ct); err != nil {
		_ = f.Close()
		return err
	}
	_ = f.Sync()
	if err := f.Close(); err != nil {
		return err
	}
	return os.Rename(tmp, v.vaultPath)
}

func (v *VaultStore) Snapshot() VaultData {
	v.mu.Lock()
	defer v.mu.Unlock()
	cp := v.data
	cp.Profiles = append([]Profile{}, v.data.Profiles...)
	cp.Subscriptions = append([]Subscription{}, v.data.Subscriptions...)
	cp.Preferences.SpeedTestHistory = append([]SpeedTestResult{}, v.data.Preferences.SpeedTestHistory...)
	return cp
}

func (v *VaultStore) Update(fn func(*VaultData)) error {
	v.mu.Lock()
	defer v.mu.Unlock()
	fn(&v.data)
	if v.data.Profiles == nil {
		v.data.Profiles = []Profile{}
	}
	if v.data.Subscriptions == nil {
		v.data.Subscriptions = []Subscription{}
	}
	return v.saveLocked()
}

func (v *VaultStore) ExportBackupJSON() (string, error) {
	v.mu.Lock()
	defer v.mu.Unlock()
	b, err := json.MarshalIndent(v.data, "", "  ")
	return string(b), err
}

func (v *VaultStore) ImportBackupJSON(raw string) (VaultData, error) {
	var parsed VaultData
	if err := json.Unmarshal([]byte(raw), &parsed); err != nil {
		return VaultData{}, fmt.Errorf("invalid backup JSON: %w", err)
	}
	if parsed.Profiles == nil {
		parsed.Profiles = []Profile{}
	}
	if parsed.Subscriptions == nil {
		parsed.Subscriptions = []Subscription{}
	}
	if parsed.Preferences.Language == "" {
		parsed.Preferences = DefaultPreferences()
	}
	v.mu.Lock()
	defer v.mu.Unlock()
	v.data = parsed
	if err := v.saveLocked(); err != nil {
		return VaultData{}, err
	}
	return v.data, nil
}

func (v *VaultStore) WipeAll() error {
	v.mu.Lock()
	defer v.mu.Unlock()
	v.data = VaultData{
		Version:       1,
		Profiles:      []Profile{},
		Subscriptions: []Subscription{},
		Preferences:   DefaultPreferences(),
	}
	_ = os.Remove(v.vaultPath)
	return v.saveLocked()
}
