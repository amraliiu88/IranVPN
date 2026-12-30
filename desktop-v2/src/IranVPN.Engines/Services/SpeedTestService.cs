using System.Diagnostics;
using System.Text.Json;
using IranVPN.Core.Domain;
using IranVPN.Core.Storage;

namespace IranVPN.Engines.Services;

public sealed record SpeedServerOption(string Id, string Label, string City, string Country, string DownloadUrl, string UploadUrl);

public sealed record SpeedProgress(
    string Stage,
    double LiveMbps,
    double DownloadMbps,
    double UploadMbps,
    double? PingMs,
    double? JitterMs,
    double? PacketLossPercent,
    string EngineName,
    string ExitIp,
    string RouteLabel);

public sealed class SpeedTestService
{
    public static readonly SpeedServerOption[] Servers =
    [
        new("auto", "Auto (Best Available)", "Auto", "Global", "", ""),
        new("cloudflare", "Cloudflare Edge HTTPS", "Anycast", "Global", "https://speed.cloudflare.com/__down?bytes=25000000", "https://speed.cloudflare.com/__up"),
        new("cachefly", "CacheFly Anycast CDN", "Anycast", "Global", "https://cachefly.cachefly.net/10mb.test", ""),
        new("ovh", "OVH Proof (Europe)", "Gravelines", "FR", "https://proof.ovh.net/files/10Mb.dat", ""),
        new("custom", "Custom HTTPS Server", "Custom", "User", "", "")
    ];

    public event Action<SpeedProgress>? Progress;
    private CancellationTokenSource? _cts;
    public bool IsRunning => _cts != null;

    public void Stop() { try { _cts?.Cancel(); } catch { } }

    public async Task<SpeedTestResult?> RunAsync(
        ConnectionSupervisor supervisor,
        VaultStore vault,
        QuotaTracker quota,
        string serverId,
        bool forceDirect = false,
        string? customUrl = null,
        CancellationToken outerCt = default)
    {
        Stop();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        var ct = _cts.Token;
        var tunnelConnected = supervisor.Snapshot.Phase == ConnectionPhase.Connected;
        var isFullTun = tunnelConnected && supervisor.Snapshot.IsFullTunnelActive;
        var bypassProxy = forceDirect && tunnelConnected && !isFullTun;
        var vpnActive = tunnelConnected && !bypassProxy;
        var routeLabel = bypassProxy
            ? "Direct (Bypasses VPN Proxy — Real IP Exposed)"
            : (forceDirect && isFullTun)
                ? $"Through VPN TUN ({supervisor.Snapshot.ActiveProfileName}) — disconnect for true Direct"
                : vpnActive
                    ? $"Through VPN ({supervisor.Snapshot.ActiveProfileName})"
                    : "Direct Internet (VPN Off)";

        long totalDown = 0, totalUp = 0;
        double dlMbps = 0, ulMbps = 0;
        double? pingMs = null, jitterMs = null, lossPct = null;
        string exitIp = "", engineUsed = "Cloudflare Edge HTTPS", city = "Anycast", country = "Global";

        try
        {
            using var http = supervisor.CreateRoutedHttpClient(TimeSpan.FromSeconds(18), forceDirect: bypassProxy);
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"IranVPN/{AppMeta.Version}");

            // 1. Exit IP check
            Progress?.Invoke(new("Measuring latency...", 0, 0, 0, null, null, null, engineUsed, exitIp, routeLabel));
            try
            {
                var tr = await http.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace", ct);
                exitIp = tr.Split('\n').FirstOrDefault(l => l.StartsWith("ip="))?[3..].Trim() ?? "";
            }
            catch { }

            // 2. Real Latency, Jitter & HTTP probe loss (5 samples) — recorded strictly when measured
            var samples = new List<double>();
            var fails = 0;
            for (var i = 0; i < 5; i++)
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    using var r = await http.GetAsync("https://cp.cloudflare.com/generate_204", ct);
                    sw.Stop();
                    if (r.IsSuccessStatusCode) samples.Add(sw.Elapsed.TotalMilliseconds);
                    else fails++;
                }
                catch { fails++; }
            }
            if (samples.Count > 0)
            {
                pingMs = samples.Average();
                if (samples.Count >= 2)
                {
                    var diffs = new List<double>();
                    for (var i = 1; i < samples.Count; i++) diffs.Add(Math.Abs(samples[i] - samples[i - 1]));
                    jitterMs = diffs.Average();
                }
            }
            if (samples.Count > 0 || fails > 0)
                lossPct = fails / 5.0 * 100.0;

            // 3. Legal open download cascade (M-Lab NDT7 locate if consented -> custom -> Cloudflare -> CacheFly -> OVH)
            var dlCandidates = new List<(string name, string url, string city, string country)>();
            var cleanCustom = (customUrl ?? "").Trim();
            if (serverId == "custom")
            {
                if (Uri.TryCreate(cleanCustom, UriKind.Absolute, out var cu) && cu.Scheme == "https")
                    dlCandidates.Add(("Custom HTTPS Server", cu.ToString(), cu.Host, "Custom"));
                else
                    throw new InvalidOperationException("Custom speed test server must be a valid https:// URL.");
            }
            else if (serverId == "auto" && vault.Data.Preferences.MlabConsentGiven)
            {
                try
                {
                    var loc = await http.GetStringAsync("https://locate.measurementlab.net/v2/nearest/ndt/ndt7", ct);
                    using var doc = JsonDocument.Parse(loc);
                    if (doc.RootElement.TryGetProperty("results", out var res) && res.GetArrayLength() > 0)
                    {
                        var first = res[0];
                        var mCity = first.TryGetProperty("location", out var lEl) && lEl.TryGetProperty("city", out var cEl) ? cEl.GetString() ?? "M-Lab" : "M-Lab";
                        var mCc = first.TryGetProperty("location", out var l2) && l2.TryGetProperty("country", out var ccEl) ? ccEl.GetString() ?? "" : "";
                        city = mCity; country = mCc;
                        engineUsed = "M-Lab NDT7 Locate + CDN";
                    }
                }
                catch { }
            }

            if (serverId == "cachefly") dlCandidates.Add(("CacheFly Anycast CDN", Servers[2].DownloadUrl, "Anycast", "Global"));
            else if (serverId == "ovh") dlCandidates.Add(("OVH Proof", Servers[3].DownloadUrl, "Gravelines", "FR"));
            else if (serverId != "custom")
            {
                dlCandidates.Add(("Cloudflare Edge HTTPS", Servers[1].DownloadUrl, "Anycast", "Global"));
                dlCandidates.Add(("CacheFly Anycast CDN", Servers[2].DownloadUrl, "Anycast", "Global"));
                dlCandidates.Add(("OVH Proof", Servers[3].DownloadUrl, "Gravelines", "FR"));
            }

            var buf = new byte[64 * 1024];
            foreach (var cand in dlCandidates)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var sw = Stopwatch.StartNew();
                    using var resp = await http.GetAsync(cand.url, HttpCompletionOption.ResponseHeadersRead, ct);
                    resp.EnsureSuccessStatusCode();
                    await using var s = await resp.Content.ReadAsStreamAsync(ct);
                    long bytes = 0;
                    int read;
                    while ((read = await s.ReadAsync(buf, ct)) > 0 && sw.Elapsed.TotalSeconds < 8)
                    {
                        bytes += read;
                        var sec = Math.Max(0.15, sw.Elapsed.TotalSeconds);
                        dlMbps = (bytes * 8.0) / sec / 1_000_000.0;
                        Progress?.Invoke(new("Testing Download...", dlMbps, dlMbps, 0, pingMs, jitterMs, lossPct, cand.name, exitIp, routeLabel));
                    }
                    if (bytes > 0)
                    {
                        totalDown += bytes;
                        engineUsed = cand.name; city = cand.city; country = cand.country;
                        break;
                    }
                }
                catch { }
            }

            // 4. Upload test (Cloudflare Edge HTTPS POST — skip for custom download-only URLs unless auto/cloudflare)
            if (serverId != "custom")
            {
                try
                {
                    var upPayload = new byte[4 * 1024 * 1024];
                    Random.Shared.NextBytes(upPayload);
                    Progress?.Invoke(new("Testing Upload...", 0, dlMbps, 0, pingMs, jitterMs, lossPct, engineUsed, exitIp, routeLabel));
                    var sw = Stopwatch.StartNew();
                    using var content = new ByteArrayContent(upPayload);
                    using var resp = await http.PostAsync(Servers[1].UploadUrl, content, ct);
                    sw.Stop();
                    if (resp.IsSuccessStatusCode)
                    {
                        totalUp = upPayload.Length;
                        ulMbps = (upPayload.Length * 8.0) / Math.Max(0.15, sw.Elapsed.TotalSeconds) / 1_000_000.0;
                    }
                }
                catch { }
            }

            if (vpnActive && !string.IsNullOrEmpty(supervisor.Snapshot.ActiveProfileId))
                quota.AddDelta(supervisor.Snapshot.ActiveProfileId, totalDown, totalUp);

            var result = new SpeedTestResult
            {
                ServerName = engineUsed,
                City = city,
                Country = country,
                ExitIp = exitIp,
                VpnActive = vpnActive,
                RouteLabel = routeLabel,
                DownloadMbps = Math.Round(dlMbps, 2),
                UploadMbps = Math.Round(ulMbps, 2),
                PingMs = pingMs.HasValue ? Math.Round(pingMs.Value, 1) : null,
                JitterMs = jitterMs.HasValue ? Math.Round(jitterMs.Value, 1) : null,
                PacketLossPercent = lossPct.HasValue ? Math.Round(lossPct.Value, 0) : null,
                BytesDownloaded = totalDown,
                BytesUploaded = totalUp,
                EngineLabel = engineUsed
            };

            vault.Update(v =>
            {
                v.Preferences.SpeedTestHistory.Insert(0, result);
                if (v.Preferences.SpeedTestHistory.Count > 25)
                    v.Preferences.SpeedTestHistory.RemoveRange(25, v.Preferences.SpeedTestHistory.Count - 25);
            });

            Progress?.Invoke(new("Completed", dlMbps, result.DownloadMbps, result.UploadMbps, result.PingMs, result.JitterMs, result.PacketLossPercent, engineUsed, exitIp, routeLabel));
            return result;
        }
        catch (OperationCanceledException)
        {
            Progress?.Invoke(new("Stopped", 0, dlMbps, ulMbps, pingMs, jitterMs, lossPct, engineUsed, exitIp, routeLabel));
            return null;
        }
        catch (Exception ex)
        {
            Progress?.Invoke(new($"Error: {ex.Message}", 0, dlMbps, ulMbps, pingMs, jitterMs, lossPct, engineUsed, exitIp, routeLabel));
            return null;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }
    }
}
