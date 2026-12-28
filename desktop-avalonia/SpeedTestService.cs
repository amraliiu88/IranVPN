using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IranVPN;

public sealed record SpeedTestServer(
    string Id,
    string Machine,
    string City,
    string Country,
    string DownloadUrl,
    string UploadUrl,
    string Provider, // "ndt7", "cloudflare", "http_dl"
    bool IsCustom = false);

public sealed class SpeedTestProgress
{
    public string Stage { get; set; } = "IDLE"; // IDLE, LOCATING, PINGING, DOWNLOADING, UPLOADING, COMPLETED, CANCELLED, ERROR
    public double CurrentMbps { get; set; }
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double? PingMs { get; set; }
    public double? JitterMs { get; set; }
    public double? PacketLossPercent { get; set; }
    public long BytesDownloaded { get; set; }
    public long BytesUploaded { get; set; }
    public double ElapsedFraction { get; set; }
    public string Server { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";
    public string ExitIp { get; set; } = "";
    public string EngineLabel { get; set; } = "";
    public string Error { get; set; } = "";
    public List<double> SeriesMbps { get; set; } = [];
}

public sealed class SpeedTestService
{
    private const string Ndt7LocateUrl = "https://locate.measurementlab.net/v2/nearest/ndt/ndt7";
    private const string Ndt7Proto = "net.measurementlab.ndt.v7";
    private const string CfDownUrl = "https://speed.cloudflare.com/__down?bytes=25000000";
    private const string CfUpUrl = "https://speed.cloudflare.com/__up";
    private const string CfTraceUrl = "https://speed.cloudflare.com/cdn-cgi/trace";
    private const string CacheFlyUrl = "https://cachefly.cachefly.net/10mb.test";
    private const string OvhProofUrl = "https://proof.ovh.net/files/10Mb.dat";

    public static readonly SpeedTestServer[] BuiltinServers =
    [
        new("cloudflare-edge", "speed.cloudflare.com", "Anycast Edge", "", CfDownUrl, CfUpUrl, "cloudflare"),
        new("cachefly-10mb", "cachefly.cachefly.net", "Anycast CDN (DL)", "", CacheFlyUrl, "", "http_dl"),
        new("ovh-10mb", "proof.ovh.net", "Roubaix (DL)", "FR", OvhProofUrl, "", "http_dl")
    ];

    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private SpeedTestProgress _progress = new();
    public List<SpeedTestServer> Servers { get; private set; } = [.. BuiltinServers];
    public event Action<SpeedTestProgress>? OnProgress;

    public SpeedTestProgress GetProgress() { lock (_lock) return _progress; }

    public void Stop()
    {
        lock (_lock) { _cts?.Cancel(); _cts = null; }
    }

    private void Emit(SpeedTestProgress p)
    {
        lock (_lock) _progress = p;
        OnProgress?.Invoke(p);
    }

    public static async Task<Stream> DialTcpAsync(string host, int port, string socksAddr, CancellationToken ct)
    {
        var tcp = new TcpClient();
        if (string.IsNullOrEmpty(socksAddr))
        {
            await tcp.ConnectAsync(host, port, ct);
            return tcp.GetStream();
        }
        var sp = socksAddr.Split(':');
        await tcp.ConnectAsync(sp[0], int.Parse(sp[1]), ct);
        var stream = tcp.GetStream();
        await stream.WriteAsync(new byte[] { 0x05, 0x01, 0x00 }, ct);
        var rep = new byte[2];
        await stream.ReadExactlyAsync(rep, ct);
        if (rep[0] != 0x05 || rep[1] != 0x00) throw new IOException("SOCKS5 greeting rejected");
        var hb = Encoding.ASCII.GetBytes(host);
        var req = new byte[5 + hb.Length + 2];
        req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x03; req[4] = (byte)hb.Length;
        Buffer.BlockCopy(hb, 0, req, 5, hb.Length);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(5 + hb.Length), (ushort)port);
        await stream.WriteAsync(req, ct);
        var hdr = new byte[4];
        await stream.ReadExactlyAsync(hdr, ct);
        if (hdr[1] != 0x00) throw new IOException($"SOCKS5 CONNECT failed ({hdr[1]})");
        int skip = hdr[3] switch
        {
            1 => 6,
            4 => 18,
            3 => await ReadLenByteAsync(stream, ct) + 2,
            _ => 0
        };
        if (skip > 0) await stream.ReadExactlyAsync(new byte[skip], ct);
        return stream;
    }

    private static async Task<int> ReadLenByteAsync(Stream s, CancellationToken ct)
    {
        var b = new byte[1];
        await s.ReadExactlyAsync(b, ct);
        return b[0];
    }

    public static HttpClient CreateHttpClient(string socksAddr, TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(8),
            SslOptions = { EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13 },
            ConnectCallback = async (ctx, ct) =>
            {
                return await DialTcpAsync(ctx.DnsEndPoint.Host, ctx.DnsEndPoint.Port, socksAddr, ct);
            }
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    public static async Task<string> FetchExitIpAsync(string socksAddr)
    {
        try
        {
            using var cli = CreateHttpClient(socksAddr, TimeSpan.FromSeconds(5));
            var txt = await cli.GetStringAsync(CfTraceUrl);
            foreach (var ln in txt.Split('\n'))
                if (ln.StartsWith("ip=")) return ln[3..].Trim();
        }
        catch { }
        try
        {
            using var cli = CreateHttpClient(socksAddr, TimeSpan.FromSeconds(5));
            var ip = (await cli.GetStringAsync("https://api.ipify.org")).Trim();
            if (ip.Length is >= 7 and <= 45) return ip;
        }
        catch { }
        return "";
    }

    public async Task StartAsync(SingBoxEngine engine, VaultStore vault, string serverId = "auto", string customUrl = "", int durationSec = 7)
    {
        Stop();
        var snap = engine.GetSnapshot();
        if (snap.Phase == "KILL_SWITCH_HOLD")
        {
            Emit(new SpeedTestProgress { Stage = "ERROR", Error = "Kill Switch is holding traffic. Disconnect VPN first." });
            return;
        }

        var vpnActive = snap.Phase == "CONNECTED";
        var socksAddr = engine.ActiveSocksAddr;
        var routeLabel = vpnActive ? $"VPN · {snap.ActiveProfileName} ({snap.RouteMode})" : "Direct Internet";
        var cts = new CancellationTokenSource();
        lock (_lock) _cts = cts;
        var dur = TimeSpan.FromSeconds(Math.Clamp(durationSec, 3, 15));

        Emit(new SpeedTestProgress { Stage = "LOCATING" });

        await Task.Run(async () =>
        {
            try
            {
                var candidates = new List<SpeedTestServer>();
                if (!string.IsNullOrWhiteSpace(customUrl))
                {
                    candidates.Add(MakeCustomNdt7(customUrl));
                }
                else if (!string.IsNullOrEmpty(serverId) && serverId != "auto")
                {
                    var match = Servers.FirstOrDefault(s => s.Id == serverId);
                    if (match == null) { Emit(new SpeedTestProgress { Stage = "ERROR", Error = "Selected server not found." }); return; }
                    candidates.Add(match);
                }
                else
                {
                    if (vault.Data.Preferences.MlabConsentGiven)
                    {
                        Emit(new SpeedTestProgress { Stage = "LOCATING", EngineLabel = "M-Lab NDT7" });
                        var ml = await TryDiscoverMlabAsync(socksAddr, cts.Token);
                        if (ml.Count > 0) candidates.Add(ml[0]);
                    }
                    candidates.AddRange(BuiltinServers);
                }

                Exception? lastErr = null;
                foreach (var srv in candidates)
                {
                    if (cts.IsCancellationRequested) break;
                    try
                    {
                        var res = srv.Provider == "ndt7"
                            ? await RunNdt7Async(srv, socksAddr, dur, vpnActive, routeLabel, snap.ExitIp, cts.Token)
                            : await RunHttpAsync(srv, socksAddr, dur, vpnActive, routeLabel, snap.ExitIp, cts.Token);

                        vault.Update(v =>
                        {
                            v.Preferences.SpeedTestHistory.Insert(0, res);
                            if (v.Preferences.SpeedTestHistory.Count > 50)
                                v.Preferences.SpeedTestHistory.RemoveRange(50, v.Preferences.SpeedTestHistory.Count - 50);
                        });
                        engine.Log("INFO", "SpeedTest", $"[{res.EngineLabel}] {routeLabel} DL={res.DownloadMbps:0.0} UL={res.UploadMbps:0.0} Mbps");
                        return;
                    }
                    catch (OperationCanceledException) when (cts.IsCancellationRequested) { break; }
                    catch (Exception ex) { lastErr = ex; }
                }

                if (cts.IsCancellationRequested) Emit(new SpeedTestProgress { Stage = "CANCELLED" });
                else Emit(new SpeedTestProgress { Stage = "ERROR", Error = lastErr?.Message ?? "All speed test servers unreachable." });
            }
            catch (Exception ex)
            {
                Emit(new SpeedTestProgress { Stage = "ERROR", Error = ex.Message });
            }
            finally { lock (_lock) _cts = null; }
        });
    }

    private async Task<List<SpeedTestServer>> TryDiscoverMlabAsync(string socksAddr, CancellationToken ct)
    {
        var list = new List<SpeedTestServer>();
        try
        {
            using var cli = CreateHttpClient(socksAddr, TimeSpan.FromSeconds(6));
            using var req = new HttpRequestMessage(HttpMethod.Get, Ndt7LocateUrl);
            req.Headers.UserAgent.ParseAdd("IranVPN-SpeedTest-Desktop/1.0");
            using var resp = await cli.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return list;
            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
            foreach (var r in results.EnumerateArray())
            {
                var machine = r.GetProperty("machine").GetString() ?? "";
                var loc = r.GetProperty("location");
                var city = loc.TryGetProperty("city", out var ce) ? ce.GetString() ?? "" : "";
                var country = loc.TryGetProperty("country", out var co) ? co.GetString() ?? "" : "";
                var urls = r.GetProperty("urls");
                var dl = urls.TryGetProperty("wss:///ndt/v7/download", out var dle) ? dle.GetString() ?? "" : "";
                var ul = urls.TryGetProperty("wss:///ndt/v7/upload", out var ule) ? ule.GetString() ?? "" : "";
                if (!string.IsNullOrEmpty(dl) && !string.IsNullOrEmpty(ul))
                    list.Add(new SpeedTestServer(machine, machine, city, country, dl, ul, "ndt7"));
            }
            if (list.Count > 0) Servers = [.. list, .. BuiltinServers];
        }
        catch { }
        return list;
    }

    private static SpeedTestServer MakeCustomNdt7(string raw)
    {
        var clean = raw.Trim().TrimEnd('/');
        if (clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) clean = "wss://" + clean[8..];
        else if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) clean = "ws://" + clean[7..];
        else if (!clean.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) && !clean.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            clean = "wss://" + clean;
        var u = new Uri(clean);
        var baseUri = $"{u.Scheme.ToLowerInvariant()}://{u.Authority}";
        return new SpeedTestServer($"custom-{u.Authority}", u.Authority, "Custom", "", $"{baseUri}/ndt/v7/download", $"{baseUri}/ndt/v7/upload", "ndt7", true);
    }

    private static async Task<(double? ping, double? jitter)> MeasureTcpPingAsync(string host, int port, string socksAddr, CancellationToken ct)
    {
        var rtts = new List<double>();
        for (int i = 0; i < 4 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                using var tc = CancellationTokenSource.CreateLinkedTokenSource(ct);
                tc.CancelAfter(3500);
                var sw = Stopwatch.StartNew();
                using var s = await DialTcpAsync(host, port, socksAddr, tc.Token);
                sw.Stop();
                rtts.Add(sw.Elapsed.TotalMilliseconds);
            }
            catch { }
        }
        if (rtts.Count == 0) return (null, null);
        var avg = Math.Round(rtts.Average(), 2);
        double jit = 0;
        if (rtts.Count >= 2)
        {
            double js = 0;
            for (int i = 1; i < rtts.Count; i++) js += Math.Abs(rtts[i] - rtts[i - 1]);
            jit = Math.Round(js / (rtts.Count - 1), 2);
        }
        return (avg, jit);
    }

    private async Task<SpeedTestResult> RunHttpAsync(SpeedTestServer srv, string socksAddr, TimeSpan dur, bool vpnActive, string routeLabel, string knownIp, CancellationToken ct)
    {
        var engineName = srv.Id switch
        {
            "cloudflare-edge" => "Cloudflare Edge HTTPS",
            "cachefly-10mb" => "CacheFly CDN (DL)",
            "ovh-10mb" => "OVH Proof (DL)",
            _ => "HTTPS Speed Test"
        };
        var u = new Uri(srv.DownloadUrl);
        Emit(new SpeedTestProgress { Stage = "PINGING", Server = srv.Machine, City = srv.City, Country = srv.Country, ExitIp = knownIp, EngineLabel = engineName });
        var (ping, jitter) = await MeasureTcpPingAsync(u.Host, u.Port > 0 ? u.Port : (u.Scheme == "https" ? 443 : 80), socksAddr, ct);
        if (ping == null) throw new IOException($"Unreachable: {u.Host}");

        using var cli = CreateHttpClient(socksAddr, dur + TimeSpan.FromSeconds(8));
        var city = srv.City; var country = srv.Country; var exitIp = knownIp;
        long dlBytes = 0, ulBytes = 0;
        var samples = new List<double>();
        var buf = new byte[65536];

        var sw = Stopwatch.StartNew();
        var lastEmit = sw.ElapsedMilliseconds;
        while (sw.Elapsed < dur && !ct.IsCancellationRequested)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, srv.DownloadUrl);
            req.Headers.UserAgent.ParseAdd("IranVPN-SpeedTest-Desktop/1.0");
            using var resp = await cli.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) { if (dlBytes == 0) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}"); break; }
            if (string.IsNullOrEmpty(exitIp) && resp.Headers.TryGetValues("cf-meta-ip", out var ipV)) exitIp = ipV.FirstOrDefault() ?? "";
            if (resp.Headers.TryGetValues("city", out var cV)) city = cV.FirstOrDefault() ?? city;
            if (resp.Headers.TryGetValues("country", out var coV)) country = coV.FirstOrDefault() ?? country;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            int n;
            while (sw.Elapsed < dur && !ct.IsCancellationRequested && (n = await stream.ReadAsync(buf, ct)) > 0)
            {
                dlBytes += n;
                if (sw.ElapsedMilliseconds - lastEmit >= 180)
                {
                    var mbps = (dlBytes * 8.0) / (Math.Max(sw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
                    samples.Add(mbps); if (samples.Count > 48) samples.RemoveAt(0);
                    Emit(new SpeedTestProgress
                    {
                        Stage = "DOWNLOADING", CurrentMbps = mbps, DownloadMbps = mbps, PingMs = ping, JitterMs = jitter,
                        BytesDownloaded = dlBytes, ElapsedFraction = Math.Min(1, sw.Elapsed.TotalSeconds / dur.TotalSeconds),
                        Server = srv.Machine, City = city, Country = country, ExitIp = exitIp, EngineLabel = engineName, SeriesMbps = [.. samples]
                    });
                    lastEmit = sw.ElapsedMilliseconds;
                }
            }
        }
        ct.ThrowIfCancellationRequested();
        if (dlBytes == 0) throw new IOException("Zero bytes downloaded.");
        var dlMbps = (dlBytes * 8.0) / (Math.Max(sw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
        if (string.IsNullOrEmpty(exitIp)) exitIp = await FetchExitIpAsync(socksAddr);

        double ulMbps = 0;
        if (!string.IsNullOrEmpty(srv.UploadUrl))
        {
            samples.Clear();
            var payload = RandomNumberGenerator.GetBytes(512 * 1024);
            var usw = Stopwatch.StartNew();
            while (usw.Elapsed < dur && !ct.IsCancellationRequested)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, srv.UploadUrl)
                    {
                        Content = new ByteArrayContent(payload)
                    };
                    req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                    using var resp = await cli.SendAsync(req, ct);
                    if (!resp.IsSuccessStatusCode) break;
                    ulBytes += payload.Length;
                    var mbps = (ulBytes * 8.0) / (Math.Max(usw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
                    samples.Add(mbps); if (samples.Count > 48) samples.RemoveAt(0);
                    Emit(new SpeedTestProgress
                    {
                        Stage = "UPLOADING", CurrentMbps = mbps, DownloadMbps = dlMbps, UploadMbps = mbps,
                        PingMs = ping, JitterMs = jitter, BytesDownloaded = dlBytes, BytesUploaded = ulBytes,
                        ElapsedFraction = Math.Min(1, usw.Elapsed.TotalSeconds / dur.TotalSeconds),
                        Server = srv.Machine, City = city, Country = country, ExitIp = exitIp, EngineLabel = engineName, SeriesMbps = [.. samples]
                    });
                }
                catch { break; }
            }
            ulMbps = (ulBytes * 8.0) / (Math.Max(usw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
        }

        var res = new SpeedTestResult
        {
            ServerName = srv.Machine, City = city, Country = country, ExitIp = exitIp,
            VpnActive = vpnActive, RouteLabel = routeLabel,
            DownloadMbps = Math.Round(dlMbps, 2), UploadMbps = Math.Round(ulMbps, 2),
            PingMs = ping, JitterMs = jitter, BytesDownloaded = dlBytes, BytesUploaded = ulBytes,
            EngineLabel = engineName
        };
        Emit(new SpeedTestProgress
        {
            Stage = "COMPLETED", DownloadMbps = res.DownloadMbps, UploadMbps = res.UploadMbps,
            PingMs = ping, JitterMs = jitter, BytesDownloaded = dlBytes, BytesUploaded = ulBytes,
            ElapsedFraction = 1, Server = srv.Machine, City = city, Country = country, ExitIp = exitIp,
            EngineLabel = engineName, SeriesMbps = [.. samples]
        });
        return res;
    }

    private async Task<SpeedTestResult> RunNdt7Async(SpeedTestServer srv, string socksAddr, TimeSpan dur, bool vpnActive, string routeLabel, string knownIp, CancellationToken ct)
    {
        var engineName = srv.IsCustom ? "NDT7 (Custom Server)" : "M-Lab NDT7";
        var u = new Uri(srv.DownloadUrl);
        Emit(new SpeedTestProgress { Stage = "PINGING", Server = srv.Machine, City = srv.City, Country = srv.Country, ExitIp = knownIp, EngineLabel = engineName });
        var (ping, jitter) = await MeasureTcpPingAsync(u.Host, u.Port > 0 ? u.Port : (u.Scheme == "wss" ? 443 : 80), socksAddr, ct);
        if (ping == null) throw new IOException($"Unreachable: {u.Host}");

        long dlBytes = 0, ulBytes = 0;
        double? lossPct = null;
        await using (var dl = await DialWsAsync(srv.DownloadUrl, socksAddr, ct))
        {
            var sw = Stopwatch.StartNew();
            var lastEmit = sw.ElapsedMilliseconds;
            var buf = new byte[65536];
            while (sw.Elapsed < dur && !ct.IsCancellationRequested)
            {
                var (op, len) = await ReadWsFrameAsync(dl, buf, ct);
                if (op == 2) dlBytes += len;
                else if (op == 1)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(buf.AsMemory(0, len));
                        if (doc.RootElement.TryGetProperty("TCPInfo", out var ti) &&
                            ti.TryGetProperty("BytesSent", out var bs) && bs.GetInt64() > 0 &&
                            ti.TryGetProperty("BytesRetrans", out var br))
                            lossPct = Math.Round(br.GetInt64() * 100.0 / bs.GetInt64(), 2);
                    }
                    catch { }
                }
                else if (op == 9) await WriteWsFrameAsync(dl, 10, buf.AsMemory(0, len), ct);
                else if (op == 8) break;

                if (sw.ElapsedMilliseconds - lastEmit >= 180)
                {
                    var mbps = (dlBytes * 8.0) / (Math.Max(sw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
                    Emit(new SpeedTestProgress
                    {
                        Stage = "DOWNLOADING", CurrentMbps = mbps, DownloadMbps = mbps, PingMs = ping, JitterMs = jitter,
                        PacketLossPercent = lossPct, BytesDownloaded = dlBytes,
                        ElapsedFraction = Math.Min(1, sw.Elapsed.TotalSeconds / dur.TotalSeconds),
                        Server = srv.Machine, City = srv.City, Country = srv.Country, ExitIp = knownIp, EngineLabel = engineName
                    });
                    lastEmit = sw.ElapsedMilliseconds;
                }
            }
            var dlMbps = (dlBytes * 8.0) / (Math.Max(sw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
            try { await WriteWsFrameAsync(dl, 8, new byte[] { 0x03, 0xE8 }, CancellationToken.None); } catch { }

            await using var ul = await DialWsAsync(srv.UploadUrl, socksAddr, ct);
            var chunk = RandomNumberGenerator.GetBytes(32 * 1024);
            var usw = Stopwatch.StartNew();
            lastEmit = usw.ElapsedMilliseconds;
            while (usw.Elapsed < dur && !ct.IsCancellationRequested)
            {
                await WriteWsFrameAsync(ul, 2, chunk, ct);
                ulBytes += chunk.Length;
                if (usw.ElapsedMilliseconds - lastEmit >= 180)
                {
                    var mbps = (ulBytes * 8.0) / (Math.Max(usw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
                    Emit(new SpeedTestProgress
                    {
                        Stage = "UPLOADING", CurrentMbps = mbps, DownloadMbps = dlMbps, UploadMbps = mbps,
                        PingMs = ping, JitterMs = jitter, PacketLossPercent = lossPct,
                        BytesDownloaded = dlBytes, BytesUploaded = ulBytes,
                        ElapsedFraction = Math.Min(1, usw.Elapsed.TotalSeconds / dur.TotalSeconds),
                        Server = srv.Machine, City = srv.City, Country = srv.Country, ExitIp = knownIp, EngineLabel = engineName
                    });
                    lastEmit = usw.ElapsedMilliseconds;
                }
            }
            var ulMbps = (ulBytes * 8.0) / (Math.Max(usw.Elapsed.TotalSeconds, 0.05) * 1_000_000.0);
            var res = new SpeedTestResult
            {
                ServerName = srv.Machine, City = srv.City, Country = srv.Country, ExitIp = knownIp,
                VpnActive = vpnActive, RouteLabel = routeLabel,
                DownloadMbps = Math.Round(dlMbps, 2), UploadMbps = Math.Round(ulMbps, 2),
                PingMs = ping, JitterMs = jitter, PacketLossPercent = lossPct,
                BytesDownloaded = dlBytes, BytesUploaded = ulBytes, EngineLabel = engineName
            };
            Emit(new SpeedTestProgress
            {
                Stage = "COMPLETED", DownloadMbps = res.DownloadMbps, UploadMbps = res.UploadMbps,
                PingMs = ping, JitterMs = jitter, PacketLossPercent = lossPct,
                BytesDownloaded = dlBytes, BytesUploaded = ulBytes, ElapsedFraction = 1,
                Server = srv.Machine, City = srv.City, Country = srv.Country, ExitIp = knownIp, EngineLabel = engineName
            });
            return res;
        }
    }

    private static async Task<Stream> DialWsAsync(string rawUrl, string socksAddr, CancellationToken ct)
    {
        var u = new Uri(rawUrl);
        var isTls = u.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase);
        Stream s = await DialTcpAsync(u.Host, u.Port > 0 ? u.Port : (isTls ? 443 : 80), socksAddr, ct);
        if (isTls)
        {
            var ssl = new SslStream(s, leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = u.Host }, ct);
            s = ssl;
        }
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var req = $"GET {u.PathAndQuery} HTTP/1.1\r\nHost: {u.Authority}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: {Ndt7Proto}\r\nUser-Agent: IranVPN-SpeedTest-Desktop/1.0\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(req), ct);
        var sb = new StringBuilder();
        var b = new byte[1];
        while (sb.Length < 8192)
        {
            await s.ReadExactlyAsync(b, ct);
            sb.Append((char)b[0]);
            if (sb.Length >= 4 && sb.ToString(sb.Length - 4, 4) == "\r\n\r\n") break;
        }
        var first = sb.ToString().Split("\r\n")[0];
        if (!first.Contains(" 101 ")) throw new IOException($"WebSocket upgrade failed: {first}");
        return s;
    }

    private static async Task<(int op, int len)> ReadWsFrameAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        var h = new byte[2];
        await s.ReadExactlyAsync(h, ct);
        int op = h[0] & 0x0F;
        bool masked = (h[1] & 0x80) != 0;
        long len = h[1] & 0x7F;
        if (len == 126) { var ext = new byte[2]; await s.ReadExactlyAsync(ext, ct); len = BinaryPrimitives.ReadUInt16BigEndian(ext); }
        else if (len == 127) { var ext = new byte[8]; await s.ReadExactlyAsync(ext, ct); len = (long)BinaryPrimitives.ReadUInt64BigEndian(ext); }
        var mask = new byte[4];
        if (masked) await s.ReadExactlyAsync(mask, ct);
        int toRead = (int)Math.Min(len, buf.Length);
        await s.ReadExactlyAsync(buf.AsMemory(0, toRead), ct);
        if (masked) for (int i = 0; i < toRead; i++) buf[i] ^= mask[i & 3];
        if (len > toRead)
        {
            var rem = len - toRead;
            var drop = new byte[4096];
            while (rem > 0) { var r = await s.ReadAsync(drop.AsMemory(0, (int)Math.Min(rem, drop.Length)), ct); if (r <= 0) break; rem -= r; }
        }
        return (op, toRead);
    }

    private static async Task WriteWsFrameAsync(Stream s, int op, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var len = payload.Length;
        var mask = RandomNumberGenerator.GetBytes(4);
        using var ms = new MemoryStream(14 + len);
        ms.WriteByte((byte)(0x80 | op));
        if (len < 126) ms.WriteByte((byte)(0x80 | len));
        else if (len <= 65535) { ms.WriteByte(0xFE); var e = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(e, (ushort)len); ms.Write(e); }
        else { ms.WriteByte(0xFF); var e = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(e, (ulong)len); ms.Write(e); }
        ms.Write(mask);
        var span = payload.Span;
        var masked = new byte[len];
        for (int i = 0; i < len; i++) masked[i] = (byte)(span[i] ^ mask[i & 3]);
        ms.Write(masked);
        await s.WriteAsync(ms.ToArray(), ct);
    }
}
