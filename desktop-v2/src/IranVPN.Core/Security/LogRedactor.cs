using System.Text.RegularExpressions;

namespace IranVPN.Core.Security;

public static partial class LogRedactor
{
    private static readonly Regex ReUuid = UuidRegex();
    private static readonly Regex ReKv = KvRegex();
    private static readonly Regex ReJson = JsonSecretRegex();
    private static readonly Regex RePem = PemKeyRegex();

    public static string Redact(string input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var s = RePem.Replace(input, "[REDACTED-PRIVATE-KEY]");
        s = ReUuid.Replace(s, "[REDACTED-UUID]");
        s = ReKv.Replace(s, "$1=[REDACTED]");
        s = ReJson.Replace(s, "\"$1\":\"[REDACTED]\"");
        return s.Length > 500 ? s[..500] + "..." : s;
    }

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex UuidRegex();

    [GeneratedRegex(@"(?i)(password|passwd|pwd|secret|token|cookie|private[_-]?key|psk|pre[_-]?shared[_-]?key|pbk|auth[_-]?str|webvpn)=([^&\s;""',]+)")]
    private static partial Regex KvRegex();

    [GeneratedRegex(@"(?i)""(password|passwd|secret|private_key|privateKey|pre_shared_key|presharedKey|uuid|token|cookie|auth_str|authStr|key)""\s*:\s*""[^""]*""")]
    private static partial Regex JsonSecretRegex();

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----")]
    private static partial Regex PemKeyRegex();
}
