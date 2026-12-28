//go:build darwin

package main

import (
	"fmt"
	"os/exec"
	"strconv"
	"strings"
)

func activeMacNetworkServices() []string {
	out, err := exec.Command("networksetup", "-listallnetworkservices").Output()
	if err != nil {
		return []string{"Wi-Fi"}
	}
	var res []string
	for _, ln := range strings.Split(string(out), "\n") {
		ln = strings.TrimSpace(ln)
		if ln == "" || strings.HasPrefix(ln, "An asterisk") || strings.HasPrefix(ln, "*") {
			continue
		}
		if strings.Contains(ln, "Wi-Fi") || strings.Contains(ln, "Ethernet") || strings.Contains(ln, "USB") {
			res = append(res, ln)
		}
	}
	if len(res) == 0 {
		return []string{"Wi-Fi"}
	}
	return res
}

func enableSystemProxy(host string, port int) error {
	ps := strconv.Itoa(port)
	var lastErr error
	for _, svc := range activeMacNetworkServices() {
		if err := exec.Command("networksetup", "-setwebproxy", svc, host, ps).Run(); err != nil {
			lastErr = err
		}
		_ = exec.Command("networksetup", "-setsecurewebproxy", svc, host, ps).Run()
		_ = exec.Command("networksetup", "-setsocksfirewallproxy", svc, host, ps).Run()
		_ = exec.Command("networksetup", "-setproxybypassdomains", svc, "localhost", "127.0.0.1", "::1").Run()
	}
	if lastErr != nil {
		return fmt.Errorf("networksetup: %w", lastErr)
	}
	return nil
}

func disableSystemProxy() error {
	for _, svc := range activeMacNetworkServices() {
		_ = exec.Command("networksetup", "-setwebproxystate", svc, "off").Run()
		_ = exec.Command("networksetup", "-setsecurewebproxystate", svc, "off").Run()
		_ = exec.Command("networksetup", "-setsocksfirewallproxystate", svc, "off").Run()
	}
	return nil
}
