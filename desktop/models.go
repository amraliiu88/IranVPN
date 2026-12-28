package main

import (
	"crypto/rand"
	"encoding/hex"
	"regexp"
	"strings"
	"time"
)

const (
	AppName    = "Iran VPN"
	AppVersion = "1.0.0"
	SingBoxVer = "1.14.11"
)

// Protocol types supported or documented transparently across Iran VPN.
const (
	ProtoVLESS       = "VLESS"
	ProtoVMess       = "VMESS"
	ProtoTrojan      = "TROJAN"
	ProtoShadowsocks = "SHADOWSOCKS"
	ProtoSSR         = "SHADOWSOCKSR"
	ProtoHysteria2   = "HYSTERIA2"
	ProtoTUIC        = "TUIC"
	ProtoWireGuard   = "WIREGUARD"
	ProtoOpenVPN     = "OPENVPN"
	ProtoOpenConnect = "OPENCONNECT"
	ProtoSSTP        = "SSTP"
	ProtoIKEv2       = "IKEV2_IPSEC"
	ProtoL2TPIPsec   = "L2TP_IPSEC"
	ProtoL2TP        = "L2TP"
	ProtoPPTP        = "PPTP"
	ProtoSSH         = "SSH"
	ProtoSOCKS5      = "SOCKS5"
	ProtoHTTPProxy   = "HTTP_PROXY"
	ProtoMTProto     = "MTPROTO"
)

type FamilyInfo struct {
	ID              string   `json:"id"`
	NameFa          string   `json:"nameFa"`
	NameEn          string   `json:"nameEn"`
	Color           string   `json:"color"`
	ShortCode       string   `json:"shortCode"`
	Protocols       []string `json:"protocols"`
	ImportMethods   []string `json:"importMethods"` // CLIPBOARD always first
	NoteFa          string   `json:"noteFa,omitempty"`
	NoteEn          string   `json:"noteEn,omitempty"`
	IsLegacyWarning bool     `json:"isLegacyWarning,omitempty"`
	FileHint        string   `json:"fileHint,omitempty"`
}

// ProtocolFamilies keeps the exact 16-family ordering specified by the user.
var ProtocolFamilies = []FamilyInfo{
	{ID: "V2RAY_XRAY", NameFa: "V2Ray / Xray", NameEn: "V2Ray / Xray", Color: "#3186FF", ShortCode: "V2", Protocols: []string{ProtoVLESS, ProtoVMess}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "SUBSCRIPTION", "MANUAL"}, FileHint: ".json, .txt, URI"},
	{ID: "WIREGUARD", NameFa: "WireGuard", NameEn: "WireGuard", Color: "#E0405A", ShortCode: "WG", Protocols: []string{ProtoWireGuard}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, FileHint: ".conf, .json"},
	{ID: "OPENVPN", NameFa: "OpenVPN", NameEn: "OpenVPN", Color: "#F38A20", ShortCode: "OV", Protocols: []string{ProtoOpenVPN}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, FileHint: ".ovpn, .json", NoteFa: "در دسکتاپ، در صورت نصب بودن openvpn سیستم اجرا می‌شود.", NoteEn: "On desktop, uses system openvpn binary when installed."},
	{ID: "SSTP", NameFa: "SSTP", NameEn: "SSTP (MS-SSTP)", Color: "#00A3D7", ShortCode: "SS", Protocols: []string{ProtoSSTP}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, NoteFa: "در ویندوز توسط RAS بومی پشتیبانی می‌شود؛ روی لینوکس/مک نیازمند sstpc است.", NoteEn: "Uses native OS RAS on Windows or sstpc on Linux/macOS."},
	{ID: "L2TP", NameFa: "L2TP", NameEn: "L2TP / IPsec", Color: "#7F8C9A", ShortCode: "L2", Protocols: []string{ProtoL2TPIPsec, ProtoL2TP}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, IsLegacyWarning: true, NoteFa: "پروتکل قدیمی؛ L2TP بدون IPsec فاقد رمزنگاری است.", NoteEn: "Legacy protocol; plain L2TP has no encryption."},
	{ID: "IKEV2", NameFa: "IKEv2", NameEn: "IKEv2 / IPsec", Color: "#34A853", ShortCode: "IK", Protocols: []string{ProtoIKEv2}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, NoteFa: "قابل استفاده با پروفایل IPsec بومی سیستم‌عامل.", NoteEn: "Managed via native OS IPsec/IKEv2 stack."},
	{ID: "CISCO", NameFa: "Cisco VPN", NameEn: "Cisco (AnyConnect / OpenConnect)", Color: "#049FD9", ShortCode: "OC", Protocols: []string{ProtoOpenConnect}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, NoteFa: "در دسکتاپ با نصب بودن openconnect اجرا می‌شود.", NoteEn: "Uses installed openconnect client on desktop."},
	{ID: "PPTP", NameFa: "PPTP (ناامن)", NameEn: "PPTP (Insecure)", Color: "#FC413D", ShortCode: "PP", Protocols: []string{ProtoPPTP}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "MANUAL"}, IsLegacyWarning: true, NoteFa: "هشدار امنیتی جدی: PPTP کاملاً منسوخ و ناامن است.", NoteEn: "CRITICAL: PPTP is cryptographically broken and insecure."},
	{ID: "TROJAN", NameFa: "Trojan", NameEn: "Trojan", Color: "#8E5FF5", ShortCode: "TR", Protocols: []string{ProtoTrojan}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "SUBSCRIPTION", "MANUAL"}, FileHint: ".json, .txt, URI"},
	{ID: "SHADOWSOCKS", NameFa: "Shadowsocks", NameEn: "Shadowsocks / SSR", Color: "#26A4E3", ShortCode: "SC", Protocols: []string{ProtoShadowsocks, ProtoSSR}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "SUBSCRIPTION", "MANUAL"}, FileHint: ".json, .txt, URI", NoteFa: "SSR منسوخ است و فقط جهت آگاهی/ذخیره نمایش داده می‌شود.", NoteEn: "SSR is legacy and stored for awareness only."},
	{ID: "HYSTERIA", NameFa: "Hysteria", NameEn: "Hysteria 2", Color: "#FF6B35", ShortCode: "H2", Protocols: []string{ProtoHysteria2}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "SUBSCRIPTION", "MANUAL"}, FileHint: ".json, .txt, hy2://"},
	{ID: "TUIC", NameFa: "TUIC", NameEn: "TUIC v5", Color: "#00B95C", ShortCode: "TU", Protocols: []string{ProtoTUIC}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "FILE", "SUBSCRIPTION", "MANUAL"}, FileHint: ".json, .txt, tuic://"},
	{ID: "SSH", NameFa: "SSH", NameEn: "SSH Tunnel", Color: "#5E6AD2", ShortCode: "SH", Protocols: []string{ProtoSSH}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "MANUAL"}, NoteFa: "فقط TCP را تونل می‌کند؛ بسته‌های UDP/STUN جهت جلوگیری از نشت WebRTC مسدود می‌شوند.", NoteEn: "TCP only; UDP/STUN blocked to prevent WebRTC leaks."},
	{ID: "SOCKS_HTTP", NameFa: "SOCKS / HTTP", NameEn: "SOCKS5 / HTTP Proxy", Color: "#00BFA5", ShortCode: "PX", Protocols: []string{ProtoSOCKS5, ProtoHTTPProxy}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "MANUAL"}},
	{ID: "MTPROTO", NameFa: "MTProto", NameEn: "MTProto (Telegram)", Color: "#2AABEE", ShortCode: "TG", Protocols: []string{ProtoMTProto}, ImportMethods: []string{"CLIPBOARD", "QR_CODE", "MANUAL"}, NoteFa: "مخصوص تلگرام است و سایر برنامه‌ها را تونل نمی‌کند.", NoteEn: "Dedicated to Telegram only; opens via tg://proxy."},
	{ID: "NPV_TUNNEL", NameFa: "NPV Tunnel", NameEn: "NPV Tunnel (Compatible)", Color: "#FFB300", ShortCode: "NP", Protocols: []string{ProtoVLESS, ProtoVMess, ProtoTrojan, ProtoSSH}, ImportMethods: []string{"CLIPBOARD", "FILE"}, FileHint: "NPVO1/NPVT1 unencrypted only", NoteFa: "فقط فرمت‌های غیررمزگذاری‌شده NPVO1/NPVT1 پشتیبانی می‌شوند؛ فایل‌های npvs1: رد می‌شوند.", NoteEn: "Only unencrypted NPVO1/NPVT1 configs supported; encrypted npvs1: rejected."},
}

func IsCoreConnectable(proto string) bool {
	switch proto {
	case ProtoVLESS, ProtoVMess, ProtoTrojan, ProtoShadowsocks, ProtoHysteria2, ProtoTUIC, ProtoWireGuard, ProtoSSH, ProtoSOCKS5, ProtoHTTPProxy:
		return true
	default:
		return false
	}
}

func ProtocolSupportsUDP(proto string) bool {
	switch proto {
	case ProtoVLESS, ProtoVMess, ProtoTrojan, ProtoShadowsocks, ProtoHysteria2, ProtoTUIC, ProtoWireGuard, ProtoSOCKS5:
		return true
	default:
		return false
	}
}

func FamilyForProtocol(proto string) string {
	switch proto {
	case ProtoVLESS, ProtoVMess:
		return "V2RAY_XRAY"
	case ProtoWireGuard:
		return "WIREGUARD"
	case ProtoOpenVPN:
		return "OPENVPN"
	case ProtoSSTP:
		return "SSTP"
	case ProtoL2TP, ProtoL2TPIPsec:
		return "L2TP"
	case ProtoIKEv2:
		return "IKEV2"
	case ProtoOpenConnect:
		return "CISCO"
	case ProtoPPTP:
		return "PPTP"
	case ProtoTrojan:
		return "TROJAN"
	case ProtoShadowsocks, ProtoSSR:
		return "SHADOWSOCKS"
	case ProtoHysteria2:
		return "HYSTERIA"
	case ProtoTUIC:
		return "TUIC"
	case ProtoSSH:
		return "SSH"
	case ProtoSOCKS5, ProtoHTTPProxy:
		return "SOCKS_HTTP"
	case ProtoMTProto:
		return "MTPROTO"
	default:
		return "V2RAY_XRAY"
	}
}

type DataQuota struct {
	Enabled               bool    `json:"enabled"`
	LimitValue            float64 `json:"limitValue"`
	Unit                  string  `json:"unit"` // "GB" (1e9) or "GiB" (1073741824)
	WarningPercent        int     `json:"warningPercent"`
	UsedRxBytes           int64   `json:"usedRxBytes"`
	UsedTxBytes           int64   `json:"usedTxBytes"`
	ServerQuotaTotalBytes *int64  `json:"serverQuotaTotalBytes,omitempty"`
	ServerQuotaUsedBytes  *int64  `json:"serverQuotaUsedBytes,omitempty"`
	ServerQuotaExpireAt   *int64  `json:"serverQuotaExpireAt,omitempty"`
	LimitReached          bool    `json:"limitReached"`
	WarnedThisCycle       bool    `json:"warnedThisCycle"`
}

func (q DataQuota) LimitBytes() int64 {
	unitBytes := float64(1_000_000_000)
	if strings.EqualFold(q.Unit, "GiB") {
		unitBytes = 1_073_741_824
	}
	if q.LimitValue <= 0 {
		return 0
	}
	return int64(q.LimitValue * unitBytes)
}

func (q DataQuota) UsedTotalBytes() int64 {
	return q.UsedRxBytes + q.UsedTxBytes
}

func (q DataQuota) IsExhausted() bool {
	lb := q.LimitBytes()
	return q.Enabled && lb > 0 && (q.LimitReached || q.UsedTotalBytes() >= lb)
}

func (q DataQuota) IsNearLimit() bool {
	lb := q.LimitBytes()
	if !q.Enabled || lb <= 0 || q.IsExhausted() {
		return false
	}
	pct := q.WarningPercent
	if pct < 10 || pct > 99 {
		pct = 80
	}
	return (float64(q.UsedTotalBytes())/float64(lb))*100.0 >= float64(pct)
}

type Profile struct {
	ID             string            `json:"id"`
	Name           string            `json:"name"`
	Group          string            `json:"group"`
	Protocol       string            `json:"protocol"`
	Server         string            `json:"server"`
	Port           int               `json:"port"`
	Username       string            `json:"username,omitempty"`
	Password       string            `json:"password,omitempty"`
	UUID           string            `json:"uuid,omitempty"`
	Secret         string            `json:"secret,omitempty"` // MTProto secret / PSK / SS key
	Method         string            `json:"method,omitempty"` // SS cipher / VMess security
	PrivateKey     string            `json:"privateKey,omitempty"`
	PublicKey      string            `json:"publicKey,omitempty"`     // WG Peer pubkey / REALITY pbk
	PresharedKey   string            `json:"presharedKey,omitempty"`  // WG PSK / IPsec PSK
	Address        string            `json:"address,omitempty"`       // WG local CIDR
	Transport      string            `json:"transport,omitempty"`     // tcp, ws, grpc, httpupgrade
	TLS            bool              `json:"tls"`
	SNI            string            `json:"sni,omitempty"`
	Host           string            `json:"host,omitempty"`
	Path           string            `json:"path,omitempty"`
	ServiceName    string            `json:"serviceName,omitempty"`
	Fingerprint    string            `json:"fingerprint,omitempty"`
	ALPN           string            `json:"alpn,omitempty"`
	Flow           string            `json:"flow,omitempty"`
	ShortID        string            `json:"shortId,omitempty"`
	Obfs           string            `json:"obfs,omitempty"`
	ObfsPassword   string            `json:"obfsPassword,omitempty"`
	CongestionCtrl string            `json:"congestionCtrl,omitempty"`
	UDPRelayMode   string            `json:"udpRelayMode,omitempty"`
	DNS            string            `json:"dns,omitempty"`
	MTU            int               `json:"mtu,omitempty"`
	AllowInsecure  bool              `json:"allowInsecure,omitempty"`
	Extra          map[string]string `json:"extra,omitempty"`
	RawConfig      string            `json:"rawConfig,omitempty"`
	Notes          string            `json:"notes,omitempty"`
	IsFavorite     bool              `json:"isFavorite"`
	SubscriptionID string            `json:"subscriptionId,omitempty"`
	LastLatencyMs  *int64            `json:"lastLatencyMs,omitempty"`
	LastProbeType  string            `json:"lastProbeType,omitempty"`
	LastTestFailed bool              `json:"lastTestFailed"`
	LastTestDetail string            `json:"lastTestDetail,omitempty"`
	LastTestedAt   int64             `json:"lastTestedAt,omitempty"`
	LastUsedAt     int64             `json:"lastUsedAt,omitempty"`
	CreatedAt      int64             `json:"createdAt"`
	UpdatedAt      int64             `json:"updatedAt"`
	Quota          DataQuota         `json:"quota"`
}

type Subscription struct {
	ID            string `json:"id"`
	Name          string `json:"name"`
	URL           string `json:"url"`
	LastUpdatedAt int64  `json:"lastUpdatedAt"`
	LastCount     int    `json:"lastCount"`
	LastError     string `json:"lastError,omitempty"`
}

type Preferences struct {
	Language              string            `json:"language"`  // "fa" or "en"
	ThemeMode             string            `json:"themeMode"` // "dark" (OLED #000000) or "light"
	MatteLowPowerMode     bool              `json:"matteLowPowerMode"`
	ReduceMotion          bool              `json:"reduceMotion"`
	FullTunnelMode        bool              `json:"fullTunnelMode"` // true = System Proxy / TUN (when elevated); false = Local Proxy Only
	UseTunWhenAdmin       bool              `json:"useTunWhenAdmin"`
	KillSwitchHold        bool              `json:"killSwitchHold"`
	AutoReconnect         bool              `json:"autoReconnect"`
	IPv6Mode              string            `json:"ipv6Mode"` // BLOCK_LEAK, ENABLED, DISABLED_ALLOW_BYPASS
	BypassLAN             bool              `json:"bypassLan"`
	GlobalDNS             string            `json:"globalDns"`
	GlobalMTU             int               `json:"globalMtu"`
	SelectedProfileID     string            `json:"selectedProfileId,omitempty"`
	MlabConsentGiven      bool              `json:"mlabConsentGiven"`
	SpeedTestCustomServer string            `json:"speedTestCustomServer,omitempty"`
	SpeedTestHistory      []SpeedTestResult `json:"speedTestHistory"`
}

func DefaultPreferences() Preferences {
	return Preferences{
		Language:          "en",
		ThemeMode:         "dark",
		FullTunnelMode:    true,
		UseTunWhenAdmin:   true,
		KillSwitchHold:    true,
		AutoReconnect:     true,
		IPv6Mode:          "BLOCK_LEAK",
		BypassLAN:         false,
		GlobalDNS:         "1.1.1.1,9.9.9.9",
		GlobalMTU:         1420,
		SpeedTestHistory:  []SpeedTestResult{},
	}
}

type SpeedTestServer struct {
	ID          string `json:"id"`
	Machine     string `json:"machine"`
	City        string `json:"city,omitempty"`
	Country     string `json:"country,omitempty"`
	DownloadURL string `json:"downloadUrl"`
	UploadURL   string `json:"uploadUrl,omitempty"`
	IsCustom    bool   `json:"isCustom,omitempty"`
	Provider    string `json:"provider"` // "ndt7", "cloudflare", "http_dl"
}

type SpeedTestResult struct {
	ID                string   `json:"id"`
	TimestampMs       int64    `json:"timestampMs"`
	ServerName        string   `json:"serverName"`
	City              string   `json:"city,omitempty"`
	Country           string   `json:"country,omitempty"`
	ExitIP            string   `json:"exitIp,omitempty"`
	VpnActive         bool     `json:"vpnActive"`
	VpnProfileName    string   `json:"vpnProfileName,omitempty"`
	RouteLabel        string   `json:"routeLabel"`
	DownloadMbps      float64  `json:"downloadMbps"`
	UploadMbps        float64  `json:"uploadMbps"`
	PingMs            *float64 `json:"pingMs,omitempty"`
	JitterMs          *float64 `json:"jitterMs,omitempty"`
	PacketLossPercent *float64 `json:"packetLossPercent,omitempty"`
	BytesDownloaded   int64    `json:"bytesDownloaded"`
	BytesUploaded     int64    `json:"bytesUploaded"`
	EngineLabel       string   `json:"engineLabel"`
}

type SpeedTestProgress struct {
	Stage             string    `json:"stage"` // IDLE, LOCATING, PINGING, DOWNLOADING, UPLOADING, COMPLETED, CANCELLED, ERROR
	CurrentMbps       float64   `json:"currentMbps"`
	DownloadMbps      float64   `json:"downloadMbps"`
	UploadMbps        float64   `json:"uploadMbps"`
	PingMs            *float64  `json:"pingMs,omitempty"`
	JitterMs          *float64  `json:"jitterMs,omitempty"`
	PacketLossPercent *float64  `json:"packetLossPercent,omitempty"`
	BytesDownloaded   int64     `json:"bytesDownloaded"`
	BytesUploaded     int64     `json:"bytesUploaded"`
	ElapsedFraction   float64   `json:"elapsedFraction"`
	Server            string    `json:"server,omitempty"`
	City              string    `json:"city,omitempty"`
	Country           string    `json:"country,omitempty"`
	ExitIP            string    `json:"exitIp,omitempty"`
	EngineLabel       string    `json:"engineLabel,omitempty"`
	Error             string    `json:"error,omitempty"`
	SeriesMbps        []float64 `json:"seriesMbps,omitempty"`
}

type VaultData struct {
	Version       int            `json:"version"`
	Profiles      []Profile      `json:"profiles"`
	Subscriptions []Subscription `json:"subscriptions"`
	Preferences   Preferences    `json:"preferences"`
}

type LogEntry struct {
	Timestamp string `json:"timestamp"`
	Level     string `json:"level"`
	Tag       string `json:"tag"`
	Message   string `json:"message"`
}

type TunnelSnapshot struct {
	Phase             string  `json:"phase"` // DISCONNECTED, CONNECTING, CONNECTED, RECONNECTING, KILL_SWITCH_HOLD, ERROR
	ActiveProfileID   string  `json:"activeProfileId,omitempty"`
	ActiveProfileName string  `json:"activeProfileName,omitempty"`
	ActiveProtocol    string  `json:"activeProtocol,omitempty"`
	ActiveServer      string  `json:"activeServer,omitempty"`
	RouteMode         string  `json:"routeMode"` // "TUN (Full Tunnel)", "System Proxy", "Local Proxy Only", "Kill Switch Hold", "Direct"
	LocalSocksPort    int     `json:"localSocksPort,omitempty"`
	LocalHTTPPort     int     `json:"localHttpPort,omitempty"`
	ConnectedSinceMs  int64   `json:"connectedSinceMs,omitempty"`
	RxBytes           int64   `json:"rxBytes"`
	TxBytes           int64   `json:"txBytes"`
	RxBytesPerSec     int64   `json:"rxBytesPerSec"`
	TxBytesPerSec     int64   `json:"txBytesPerSec"`
	RxHistory         []int64 `json:"rxHistory"`
	TxHistory         []int64 `json:"txHistory"`
	LatencyMs         *int64  `json:"latencyMs,omitempty"`
	ExitIP            string  `json:"exitIp,omitempty"`
	LastError         string  `json:"lastError,omitempty"`
	IsElevated        bool    `json:"isElevated"`
}

type ImportItem struct {
	Status        string   `json:"status"` // IMPORTED, INCOMPLETE, DUPLICATE, INVALID, INCOMPATIBLE, SUBSCRIPTION
	Protocol      string   `json:"protocol,omitempty"`
	Name          string   `json:"name,omitempty"`
	Reason        string   `json:"reason,omitempty"`
	MissingFields []string `json:"missingFields,omitempty"`
	URL           string   `json:"url,omitempty"`
	Profile       *Profile `json:"profile,omitempty"`
}

type BatchImportReport struct {
	Items         []ImportItem `json:"items"`
	Imported      int          `json:"imported"`
	Incomplete    int          `json:"incomplete"`
	Duplicates    int          `json:"duplicates"`
	Invalid       int          `json:"invalid"`
	Incompatible  int          `json:"incompatible"`
	Subscriptions int          `json:"subscriptions"`
}

func newID() string {
	var b [12]byte
	_, _ = rand.Read(b[:])
	return hex.EncodeToString(b[:])
}

func nowMs() int64 {
	return time.Now().UnixMilli()
}

var (
	reUUID   = regexp.MustCompile(`(?i)[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}`)
	reSecret = regexp.MustCompile(`(?i)(password|passwd|pwd|secret|token|private[_-]?key|psk|pre[_-]?shared[_-]?key|pbk|auth)=([^&\s;"',]+)`)
	reJSONSec = regexp.MustCompile(`(?i)"(password|secret|private_key|privateKey|pre_shared_key|presharedKey|uuid|token|key)"\s*:\s*"[^"]*"`)
)

// RedactLog removes passwords, UUIDs, keys, and tokens from diagnostic logs.
func RedactLog(s string) string {
	out := reUUID.ReplaceAllString(s, "[REDACTED-UUID]")
	out = reSecret.ReplaceAllString(out, `$1=[REDACTED]`)
	out = reJSONSec.ReplaceAllString(out, `"$1":"[REDACTED]"`)
	if len(out) > 400 {
		out = out[:400] + "..."
	}
	return out
}
