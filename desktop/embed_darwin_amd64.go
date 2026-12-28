//go:build darwin && amd64

package main

import _ "embed"

//go:embed assets/sing-box-darwin-amd64.gz
var sbDarwinAMD64 []byte

func getEmbeddedSingBox() ([]byte, string, error) {
	return sbDarwinAMD64, "sing-box", nil
}
