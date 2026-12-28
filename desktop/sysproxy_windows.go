//go:build windows

package main

import (
	"fmt"
	"os/exec"
	"syscall"
)

const (
	winRegKey                      = `HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings`
	internetOptionSettingsChanged  = 39
	internetOptionRefresh          = 37
)

func notifyWinInetProxyChanged() {
	wininet := syscall.NewLazyDLL("wininet.dll")
	proc := wininet.NewProc("InternetSetOptionW")
	if proc.Find() == nil {
		_, _, _ = proc.Call(0, internetOptionSettingsChanged, 0, 0)
		_, _, _ = proc.Call(0, internetOptionRefresh, 0, 0)
	}
}

func enableSystemProxy(host string, port int) error {
	addr := fmt.Sprintf("%s:%d", host, port)
	if err := exec.Command("reg", "add", winRegKey, "/v", "ProxyEnable", "/t", "REG_DWORD", "/d", "1", "/f").Run(); err != nil {
		return err
	}
	if err := exec.Command("reg", "add", winRegKey, "/v", "ProxyServer", "/t", "REG_SZ", "/d", addr, "/f").Run(); err != nil {
		return err
	}
	_ = exec.Command("reg", "add", winRegKey, "/v", "ProxyOverride", "/t", "REG_SZ", "/d", "localhost;127.*;10.*;172.16.*;192.168.*;<local>", "/f").Run()
	notifyWinInetProxyChanged()
	return nil
}

func disableSystemProxy() error {
	err := exec.Command("reg", "add", winRegKey, "/v", "ProxyEnable", "/t", "REG_DWORD", "/d", "0", "/f").Run()
	notifyWinInetProxyChanged()
	return err
}
