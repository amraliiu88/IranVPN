using System.Diagnostics;
using System.Net.Sockets;
using IranVPN.Core.Domain;

namespace IranVPN.Engines.Services;

public sealed record PingResult(string ProfileId, long? LatencyMs, string ProbeType, bool Ok, string Detail);

public sealed class PingService
{
    public async Task<PingResult> ProbeTcpAsync(VpnProfile p, CancellationToken ct = default)
    {
        if (p.Protocol == ProtocolId.SSR)
            return new(p.Id, null, "UNSUPPORTED", false, "SSR unsupported");
        if (string.IsNullOrWhiteSpace(p.Server))
            return new(p.Id, null, "TCP", false, "Missing server");

        var port = p.Port > 0 ? p.Port : ProtocolSpecs.DefaultPort(p.Protocol);
        try
        {
            using var tcp = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(4500));
            var sw = Stopwatch.StartNew();
            await tcp.ConnectAsync(p.Server.Trim(), port, timeout.Token);
            sw.Stop();
            return new(p.Id, sw.ElapsedMilliseconds, "TCP", true, $"{sw.ElapsedMilliseconds} ms (TCP)");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new(p.Id, null, "TCP", false, "Canceled");
        }
        catch (Exception ex)
        {
            return new(p.Id, null, "TCP", false, ex is OperationCanceledException ? "Timeout" : "Unreachable");
        }
    }

    public async Task<PingResult> ProbeActiveTunnelAsync(ConnectionSupervisor supervisor, string profileId, CancellationToken ct = default)
    {
        try
        {
            using var http = supervisor.CreateRoutedHttpClient(TimeSpan.FromSeconds(6));
            var sw = Stopwatch.StartNew();
            using var resp = await http.GetAsync("https://cp.cloudflare.com/generate_204", ct);
            sw.Stop();
            if ((int)resp.StatusCode is 204 or 200)
                return new(profileId, sw.ElapsedMilliseconds, "TUNNEL", true, $"{sw.ElapsedMilliseconds} ms (Tunnel HTTP 204)");
            return new(profileId, null, "TUNNEL", false, $"HTTP {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            return new(profileId, null, "TUNNEL", false, ex.Message);
        }
    }

    public async Task PingAllAsync(
        IReadOnlyList<VpnProfile> profiles,
        Action<PingResult, int, int> onProgress,
        CancellationToken ct = default,
        int maxConcurrency = 6)
    {
        using var sem = new SemaphoreSlim(Math.Clamp(maxConcurrency, 1, 10));
        var done = 0;
        var total = profiles.Count;

        var tasks = profiles.Select(async p =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var res = await ProbeTcpAsync(p, ct);
                var n = Interlocked.Increment(ref done);
                onProgress(res, n, total);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }
}
