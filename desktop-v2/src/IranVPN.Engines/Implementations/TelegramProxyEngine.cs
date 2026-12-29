using IranVPN.Core.Domain;
using IranVPN.Platform;

namespace IranVPN.Engines.Implementations;

/// <summary>
/// Opens Telegram MTProto links directly inside the native Telegram client.
/// Explicitly NEVER pretends to be a system-wide VPN tunnel.
/// </summary>
public sealed class TelegramProxyEngine : IConnectionEngine
{
    public string EngineId => EngineKind.TelegramProxy;
    public bool IsRunning => false;

    public Task<EngineStartResult> StartAsync(
        VpnProfile profile,
        AppPreferences prefs,
        Action<string, string, string> log,
        Action<string> onUnexpectedExit,
        CancellationToken ct = default)
    {
        var uri = $"tg://proxy?server={Uri.EscapeDataString(profile.Server.Trim())}&port={profile.Port}&secret={Uri.EscapeDataString(profile.Secret.Trim())}";
        ProcessRunner.OpenUrlInBrowser(uri);
        log("INFO", "mtproto", "Launched tg://proxy link in Telegram (Telegram-only proxy, NOT a system-wide VPN).");
        throw new InvalidOperationException("Opened in Telegram! MTProto is a dedicated Telegram-only proxy, NOT a system-wide VPN tunnel.");
    }

    public Task<EngineStats> GetStatsAsync(CancellationToken ct = default) => Task.FromResult(new EngineStats(0, 0));
    public Task StopAsync() => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
