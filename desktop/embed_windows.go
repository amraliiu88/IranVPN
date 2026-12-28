//go:build windows

package main

import (
	_ "embed"
	"os"
	"strings"
	"syscall"
	"unsafe"
)

//go:embed assets/sing-box-windows-386.exe.gz
var sbWin386 []byte

//go:embed assets/sing-box-windows-amd64.exe.gz
var sbWinAMD64 []byte

//go:embed assets/sing-box-windows-arm64.exe.gz
var sbWinARM64 []byte

const (
	imageFileMachineI386  uint16 = 0x014C
	imageFileMachineAMD64 uint16 = 0x8664
	imageFileMachineARM64 uint16 = 0xAA64
)

// detectWindowsNativeArch accurately identifies x86, x64, or ARM64 Windows even when running
// inside a 32-bit PE32 (windows/386) WOW64 process, via kernel32!IsWow64Process2 with env fallback.
func detectWindowsNativeArch() string {
	kernel32 := syscall.NewLazyDLL("kernel32.dll")
	proc := kernel32.NewProc("IsWow64Process2")
	if proc.Find() == nil {
		handle, err := syscall.GetCurrentProcess()
		if err == nil {
			var processMachine, nativeMachine uint16
			r1, _, _ := proc.Call(
				uintptr(handle),
				uintptr(unsafe.Pointer(&processMachine)),
				uintptr(unsafe.Pointer(&nativeMachine)),
			)
			if r1 != 0 {
				switch nativeMachine {
				case imageFileMachineARM64:
					return "arm64"
				case imageFileMachineAMD64:
					return "amd64"
				case imageFileMachineI386:
					return "386"
				}
			}
		}
	}
	pa := strings.ToUpper(os.Getenv("PROCESSOR_ARCHITEW6432"))
	if pa == "" {
		pa = strings.ToUpper(os.Getenv("PROCESSOR_ARCHITECTURE"))
	}
	switch {
	case strings.Contains(pa, "ARM64"):
		return "arm64"
	case strings.Contains(pa, "AMD64") || strings.Contains(pa, "X64"):
		return "amd64"
	default:
		return "386"
	}
}

func getEmbeddedSingBox() ([]byte, string, error) {
	arch := detectWindowsNativeArch()
	switch arch {
	case "arm64":
		return sbWinARM64, "sing-box-arm64.exe", nil
	case "amd64":
		return sbWinAMD64, "sing-box-amd64.exe", nil
	default:
		return sbWin386, "sing-box-386.exe", nil
	}
}
