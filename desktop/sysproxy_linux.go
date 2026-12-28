//go:build linux

package main

import (
	"fmt"
	"os/exec"
	"strconv"
)

func enableSystemProxy(host string, port int) error {
	if _, err := exec.LookPath("gsettings"); err != nil {
		return fmt.Errorf("gsettings unavailable (set HTTP/SOCKS5 proxy to %s:%d manually or run with sudo for Full Tunnel TUN)", host, port)
	}
	ps := strconv.Itoa(port)
	if err := exec.Command("gsettings", "set", "org.gnome.system.proxy", "mode", "manual").Run(); err != nil {
		return err
	}
	_ = exec.Command("gsettings", "set", "org.gnome.system.proxy.http", "host", host).Run()
	_ = exec.Command("gsettings", "set", "org.gnome.system.proxy.http", "port", ps).Run()
	_ = exec.Command("gsettings", "set", "org.gnome.system.proxy.https", "host", host).Run()
	_ = exec.Command("gsettings", "set", "org.gnome.system.proxy.https", "port", ps).Run()
	_ = exec.Command("gsettings", "set", "org.gnome.system.proxy.socks", "host", host).Run()
	_ = exec.Command("gsettings", "set", "org.gnome.system.proxy.socks", "port", ps).Run()
	return nil
}

func disableSystemProxy() error {
	if _, err := exec.LookPath("gsettings"); err != nil {
		return nil
	}
	return exec.Command("gsettings", "set", "org.gnome.system.proxy", "mode", "none").Run()
}
