package main

import (
	"os/exec"
	"runtime"
)

// openAppWindow launches the local Liquid Glass UI in a frameless native app window
// when Chromium/Edge/Chrome/Brave is installed, falling back to the system default browser.
func openAppWindow(url string) {
	switch runtime.GOOS {
	case "windows":
		for _, bin := range []string{"msedge", "chrome", "brave"} {
			if err := exec.Command("cmd", "/c", "start", "", bin, "--app="+url, "--window-size=440,840").Start(); err == nil {
				return
			}
		}
		_ = exec.Command("rundll32", "url.dll,FileProtocolHandler", url).Start()
	case "darwin":
		for _, app := range []string{"Google Chrome", "Microsoft Edge", "Brave Browser", "Chromium"} {
			if err := exec.Command("open", "-na", app, "--args", "--app="+url, "--window-size=440,840").Start(); err == nil {
				return
			}
		}
		_ = exec.Command("open", url).Start()
	default:
		for _, bin := range []string{"google-chrome", "chromium", "chromium-browser", "brave-browser", "microsoft-edge"} {
			if p, err := exec.LookPath(bin); err == nil {
				if err := exec.Command(p, "--app="+url, "--window-size=440,840").Start(); err == nil {
					return
				}
			}
		}
		if p, err := exec.LookPath("xdg-open"); err == nil {
			_ = exec.Command(p, url).Start()
		}
	}
}
