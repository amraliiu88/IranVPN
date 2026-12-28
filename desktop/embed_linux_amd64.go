//go:build linux && amd64

package main

import _ "embed"

//go:embed assets/sing-box-linux-amd64.gz
var sbLinuxAMD64 []byte

func getEmbeddedSingBox() ([]byte, string, error) {
	return sbLinuxAMD64, "sing-box", nil
}
