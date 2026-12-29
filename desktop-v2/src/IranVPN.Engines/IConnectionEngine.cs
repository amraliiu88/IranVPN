using IranVPN.Core.Domain;

namespace IranVPN.Engines;

public sealed record EngineStats(long RxBytes, long TxBytes, string VirtualIp = "", string Detail = "");

public sealed record EngineStartResult(
    string EngineName,
    int LocalMixedPort,
    bool IsTunActive,
    string RouteLabel,
    string Detail);

public interface IConnectionEngine : IAsyncDisposable
{
    string EngineId { get; }
    bool IsRunning { get; }

    Task<EngineStartResult> StartAsync(
        VpnProfile profile,
        AppPreferences prefs,
        Action<string, string, string> log,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default);

    Task<EngineStats> GetStatsAsync(CancellationToken ct = default);
    Task StopAsync();
}
