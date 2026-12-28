//go:build linux && arm64

package main

import _ "embed"

//go:embed assets/sing-box-linux-arm64.gz
var sbLinuxARM64 []byte

func getEmbeddedSingBox() ([]byte, string, error) {
	return sbLinuxARM64, "sing-box", nil
}
