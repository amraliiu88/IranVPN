//go:build darwin

package main

import (
	"os"
	"path/filepath"
	"runtime"
	"syscall"
)

func main() {
	exe, err := os.Executable()
	if err != nil {
		os.Exit(1)
	}
	dir := filepath.Dir(exe)
	archDir := "arm64"
	if runtime.GOARCH == "amd64" {
		archDir = "x64"
	}
	target := filepath.Join(dir, archDir, "IranVPN")
	_ = syscall.Exec(target, append([]string{target}, os.Args[1:]...), os.Environ())
	os.Exit(1)
}
