//go:build darwin && arm64

package main

import _ "embed"

//go:embed assets/sing-box-darwin-arm64.gz
var sbDarwinARM64 []byte

func getEmbeddedSingBox() ([]byte, string, error) {
	return sbDarwinARM64, "sing-box", nil
}
