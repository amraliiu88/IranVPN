//go:build linux && 386

package main

import _ "embed"

//go:embed assets/sing-box-linux-386.gz
var sbLinux386 []byte

func getEmbeddedSingBox() ([]byte, string, error) {
	return sbLinux386, "sing-box", nil
}
