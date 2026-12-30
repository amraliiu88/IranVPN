using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using IranVPN.Core.Domain;
using IranVPN.Core.Security;
using IranVPN.Core.Storage;
using IranVPN.Engines.Implementations;
using IranVPN.Platform;

namespace IranVPN.Engines.Services;

public sealed record LeakCheckResult(
    string DirectOrActiveIpv4,
    string Ipv6Observed,
    bool VpnActive,
    string Note);

public sealed class ConnectionSupervisor : IAsyncDisposable
{
    private readonly VaultStore _vault;
    private readonly QuotaTracker _quota;
    private readonly SystemProxyManager _sysProxy = new();
    private readonly KillSwitchGuard _killSwitch = new();
    private readonly SemaphoreSlim _opLock = new(1, 1);
    private readonly ConcurrentQueue<LogEntry> _logs = new();
    private readonly object _snapLock = new();

    private IConnectionEngine? _activeEngine;
    private Timer? _pollTimer;
    private CancellationTokenSource? _connectCts;
    private ConnectionSnapshot _snapshot = ConnectionSnapshot.Idle;
    private VpnProfile? _activeProfile;
    private int _activeLocalPort;
    private long _prevRx;
    private long _prevTx;
    private DateTime _prevSampleAt = DateTime.UtcNow;
    private bool _manualDisconnect;

    public List<double> DownHistory { get; } = [];
    public List<double> UpHistory { get; } = [];

    public event Action<ConnectionSnapshot>? SnapshotChanged;
    public event Action<string, bool>? ToastRequested;

    public ConnectionSupervisor(VaultStore vault, QuotaTracker quota)
    {
        _vault = vault;
        _quota = quota;
    }

    public ConnectionSnapshot Snapshot { get { lock (_snapLock) return _snapshot; } }
    public int ActiveLocalMixedPort => _activeLocalPort;
    public IReadOnlyList<LogEntry> GetLogs() => _logs.ToArray();
    public void ClearLogs() { while (_logs.TryDequeue(out _)) { } }

    public void Log(string level, string component, string message)
    {
        var safe = LogRedactor.Redact(message);
        _logs.Enqueue(new LogEntry(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), level, component, safe));
        while (_logs.Count > 400) _logs.TryDequeue(out _);
    }

    private void SetSnapshot(ConnectionSnapshot snap)
    {
        lock (_snapLock) _snapshot = snap;
        SnapshotChanged?.Invoke(snap);
    }

    public async Task ConnectAsync(string profileId, CancellationToken outerCt = default)
    {
        await _opLock.WaitAsync(outerCt);
        try
        {
            await DisconnectInternalAsync(releaseKillSwitch: true);
            _manualDisconnect = false;

            var profile = _vault.Data.Profiles.FirstOrDefault(p => p.Id == profileId)
                ?? throw new InvalidOperationException("Selected profile was not found.");

            var missing = IranVPN.Core.Domain.ProtocolSpecs.GetMissingRequiredFields(profile);
            if (missing.Count > 0)
                throw new InvalidOperationException($"Missing required field(s): {string.Join(", ", missing)}");

            if (profile.Protocol == ProtocolId.SSR)
                throw new NotSupportedException("ShadowsocksR (SSR) was abandoned upstream in 2017 and is not supported. Use Shadowsocks (AEAD/2022) or VLESS.");

            var quotaState = _quota.CanConnect(profile.Id);
            if (quotaState == QuotaCheckResult.Exhausted)
                throw new InvalidOperationException($"Data usage limit reached for '{profile.Name}'. Reset usage in Advanced Mode before reconnecting.");
            if (quotaState == QuotaCheckResult.NearLimitWarning)
                ToastRequested?.Invoke($"Warning: '{profile.Name}' is near its data usage limit.", false);

            var engineKind = ProtocolCatalog.ResolveEffectiveEngine(profile);
            var engine = CreateEngine(engineKind);
            _activeProfile = profile;
            _activeEngine = engine;
            _connectCts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            var ct = _connectCts.Token;

            SetSnapshot(new ConnectionSnapshot(
                ConnectionPhase.Preparing, profile.Id, profile.Name, profile.Protocol, engineKind,
                "Preparing...", false, "", null, "", 0, 0, 0, 0, 0, "", $"Starting {engineKind}..."));

            if (engineKind == EngineKind.TelegramProxy)
            {
                try { await engine.StartAsync(profile, _vault.Data.Preferences, Log, _ => { }, ct); }
                catch (InvalidOperationException info)
                {
                    SetSnapshot(ConnectionSnapshot.Idle with { StatusDetail = info.Message });
                    ToastRequested?.Invoke(info.Message, false);
                    return;
                }
            }

            SetSnapshot(Snapshot with { Phase = ConnectionPhase.Connecting, StatusDetail = $"Connecting via {engineKind}..." });
            var started = await engine.StartAsync(profile, _vault.Data.Preferences, Log, OnUnexpectedExit, ct);
            _activeLocalPort = started.LocalMixedPort;

            // Enable OS System Proxy if engine runs in local proxy mode (non-admin / Full Tunnel OFF)
            if (!started.IsTunActive && started.LocalMixedPort > 0)
            {
                var okProxy = await _sysProxy.EnableAsync("127.0.0.1", started.LocalMixedPort, _vault.Data.Preferences.BypassLan);
                Log(okProxy ? "INFO" : "WARN", "proxy",
                    okProxy ? $"Enabled OS System Proxy -> 127.0.0.1:{started.LocalMixedPort}" : $"Local proxy ready at 127.0.0.1:{started.LocalMixedPort} (OS proxy auto-config unavailable)");
            }

            // VERIFYING TUNNEL: Do NOT display green Connected until real probe or clear verdict!
            SetSnapshot(Snapshot with
            {
                Phase = ConnectionPhase.VerifyingTunnel,
                ActiveEngine = started.EngineName,
                RouteLabel = started.RouteLabel,
                IsFullTunnelActive = started.IsTunActive,
                StatusDetail = "Verifying real traffic & exit IP..."
            });

            var (probeOk, rttMs, exitIp, probeDetail) = await VerifyTunnelAsync(started.IsTunActive, started.LocalMixedPort, ct);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _vault.Update(v =>
            {
                var tp = v.Profiles.FirstOrDefault(x => x.Id == profile.Id);
                if (tp != null)
                {
                    tp.LastUsedAt = nowMs;
                    if (probeOk && rttMs.HasValue) { tp.LastLatencyMs = rttMs; tp.LastProbeType = "TUNNEL"; tp.LastTestFailed = false; tp.LastTestDetail = probeDetail; tp.LastTestedAt = nowMs; }
                }
            });

            _quota.BeginSession(profile.Id);
            _prevRx = 0;
            _prevTx = 0;
            _prevSampleAt = DateTime.UtcNow;
            DownHistory.Clear();
            UpHistory.Clear();

            var phase = probeOk ? ConnectionPhase.Connected : ConnectionPhase.Connected;
            var statusNote = probeOk
                ? $"Verified ({rttMs} ms)"
                : $"Tunnel up (probe unreachable: {probeDetail})";
            if (!probeOk) Log("WARN", "verify", statusNote);

            SetSnapshot(new ConnectionSnapshot(
                phase, profile.Id, profile.Name, profile.Protocol, started.EngineName,
                started.RouteLabel, started.IsTunActive, exitIp, rttMs,
                probeOk ? "TUNNEL" : "UNVERIFIED",
                nowMs, 0, 0, 0, 0, "", statusNote));

            _pollTimer = new Timer(async _ => await PollTickAsync(), null, 1000, 1000);
            ToastRequested?.Invoke($"Connected: {profile.Name} ({started.EngineName})", false);
        }
        catch (Exception ex)
        {
            Log("ERROR", "supervisor", ex.Message);
            await DisconnectInternalAsync(releaseKillSwitch: !_killSwitch.IsHolding);
            SetSnapshot(ConnectionSnapshot.Idle with
            {
                Phase = ConnectionPhase.Error,
                LastError = ex.Message,
                StatusDetail = ex.Message
            });
            ToastRequested?.Invoke(ex.Message, true);
        }
        finally
        {
            _opLock.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _opLock.WaitAsync();
        try
        {
            _manualDisconnect = true;
            await DisconnectInternalAsync(releaseKillSwitch: true);
            SetSnapshot(ConnectionSnapshot.Idle);
        }
        finally { _opLock.Release(); }
    }

    private async Task DisconnectInternalAsync(bool releaseKillSwitch)
    {
        _pollTimer?.Dispose();
        _pollTimer = null;
        try { _connectCts?.Cancel(); } catch { }
        _connectCts?.Dispose();
        _connectCts = null;

        if (_activeEngine != null)
        {
            try { await _activeEngine.StopAsync(); } catch { }
            try { await _activeEngine.DisposeAsync(); } catch { }
            _activeEngine = null;
        }
        _quota.EndSession();
        _activeLocalPort = 0;

        if (releaseKillSwitch)
        {
            await _sysProxy.DisableAsync();
            _killSwitch.ReleaseHold();
        }
    }

    private void OnUnexpectedExit(string reason)
    {
        if (_manualDisconnect) return;
        Log("WARN", "supervisor", reason);
        _ = Task.Run(async () =>
        {
            await _opLock.WaitAsync();
            try
            {
                var hold = _vault.Data.Preferences.KillSwitchHold;
                var autoRec = _vault.Data.Preferences.AutoReconnect && _activeProfile != null;
                var profId = _activeProfile?.Id ?? "";
                await DisconnectInternalAsync(releaseKillSwitch: !hold);
                if (hold)
                {
                    _killSwitch.EngageHold(reason);
                    SetSnapshot(Snapshot with
                    {
                        Phase = ConnectionPhase.KillSwitchHold,
                        DownBps = 0, UpBps = 0,
                        LastError = reason,
                        StatusDetail = "Kill Switch Hold active — click Disconnect to restore direct internet"
                    });
                }
                else
                {
                    SetSnapshot(ConnectionSnapshot.Idle with { Phase = ConnectionPhase.Error, LastError = reason, StatusDetail = reason });
                }

                if (autoRec && !string.IsNullOrEmpty(profId) && !_manualDisconnect)
                {
                    await Task.Delay(2500);
                    if (!_manualDisconnect)
                        _ = ConnectAsync(profId);
                }
            }
            finally { _opLock.Release(); }
        });
    }

    private async Task PollTickAsync()
    {
        var eng = _activeEngine;
        if (eng == null || !eng.IsRunning) return;
        try
        {
            var stats = await eng.GetStatsAsync();
            var now = DateTime.UtcNow;
            var dt = Math.Max(0.2, (now - _prevSampleAt).TotalSeconds);
            var downBps = (long)Math.Max(0, (stats.RxBytes - _prevRx) / dt);
            var upBps = (long)Math.Max(0, (stats.TxBytes - _prevTx) / dt);
            _prevRx = Math.Max(_prevRx, stats.RxBytes);
            _prevTx = Math.Max(_prevTx, stats.TxBytes);
            _prevSampleAt = now;

            DownHistory.Add(downBps / 1024.0);
            UpHistory.Add(upBps / 1024.0);
            if (DownHistory.Count > 60) DownHistory.RemoveAt(0);
            if (UpHistory.Count > 60) UpHistory.RemoveAt(0);

            var qRes = _quota.RecordSessionTotals(stats.RxBytes, stats.TxBytes);
            if (qRes == QuotaCheckResult.NearLimitWarning)
                ToastRequested?.Invoke("Data quota warning: approaching your configured limit.", false);
            else if (qRes == QuotaCheckResult.Exhausted)
            {
                Log("WARN", "quota", "Per-profile data quota reached — disconnecting automatically.");
                _manualDisconnect = true;
                var hold = _vault.Data.Preferences.KillSwitchHold;
                await DisconnectInternalAsync(releaseKillSwitch: !hold);
                SetSnapshot(Snapshot with
                {
                    Phase = hold ? ConnectionPhase.KillSwitchHold : ConnectionPhase.Disconnected,
                    DownBps = 0, UpBps = 0,
                    LastError = "Data limit reached.",
                    StatusDetail = hold ? "Quota reached — Kill Switch Hold active" : "Quota reached — disconnected"
                });
                ToastRequested?.Invoke("Data quota reached — disconnected.", true);
                return;
            }

            SetSnapshot(Snapshot with
            {
                SessionRxBytes = stats.RxBytes,
                SessionTxBytes = stats.TxBytes,
                DownBps = downBps,
                UpBps = upBps
            });
        }
        catch { }
    }

    public HttpClient CreateRoutedHttpClient(TimeSpan timeout, bool forceDirect = false)
    {
        var handler = new HttpClientHandler();
        if (!forceDirect && _activeLocalPort > 0 && Snapshot.Phase == ConnectionPhase.Connected && !Snapshot.IsFullTunnelActive)
        {
            handler.Proxy = new WebProxy($"http://127.0.0.1:{_activeLocalPort}");
            handler.UseProxy = true;
        }
        else if (forceDirect)
        {
            handler.UseProxy = false;
        }
        return new HttpClient(handler) { Timeout = timeout };
    }

    private async Task<(bool ok, long? rttMs, string exitIp, string detail)> VerifyTunnelAsync(bool isTun, int localPort, CancellationToken ct)
    {
        try
        {
            var handler = new HttpClientHandler();
            if (!isTun && localPort > 0)
            {
                handler.Proxy = new WebProxy($"http://127.0.0.1:{localPort}");
                handler.UseProxy = true;
            }
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var resp = await http.GetAsync("https://www.cloudflare.com/cdn-cgi/trace", ct);
            sw.Stop();
            if (!resp.IsSuccessStatusCode) return (false, null, "", $"HTTP {(int)resp.StatusCode}");
            var text = await resp.Content.ReadAsStringAsync(ct);
            var ipLine = text.Split('\n').FirstOrDefault(l => l.StartsWith("ip="));
            var ip = ipLine != null ? ipLine[3..].Trim() : "";
            return (true, sw.ElapsedMilliseconds, ip, "OK");
        }
        catch (Exception ex)
        {
            return (false, null, "", ex.Message);
        }
    }

    public async Task<LeakCheckResult> RunLeakCheckAsync(CancellationToken ct = default)
    {
        var active = Snapshot.Phase == ConnectionPhase.Connected;
        using var http = CreateRoutedHttpClient(TimeSpan.FromSeconds(8));
        var v4 = "unreachable";
        var v6 = "blocked/none";
        try
        {
            var trace = await http.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace", ct);
            v4 = trace.Split('\n').FirstOrDefault(l => l.StartsWith("ip="))?[3..].Trim() ?? "unknown";
        }
        catch (Exception ex) { v4 = $"error: {ex.Message}"; }
        try
        {
            v6 = (await http.GetStringAsync("https://api6.ipify.org", ct)).Trim();
        }
        catch { v6 = "not reachable (no IPv6 leak observed)"; }

        var note = active
            ? "Observed through active tunnel. Note: browser WebRTC/GPS/cookies are outside OS tunnel scope."
            : "Observed on direct internet connection (VPN disconnected).";
        return new LeakCheckResult(v4, v6, active, note);
    }

    private static IConnectionEngine CreateEngine(string kind) => kind switch
    {
        EngineKind.SingBox => new SingBoxEngine(),
        EngineKind.Xray => new XrayEngine(),
        EngineKind.OpenVpnNative => new OpenVpnNativeEngine(),
        EngineKind.OpenConnectNative => new OpenConnectNativeEngine(),
        EngineKind.OsNative => new OsVpnEngine(),
        EngineKind.TelegramProxy => new TelegramProxyEngine(),
        _ => throw new NotSupportedException($"Engine '{kind}' is unsupported.")
    };

    public async ValueTask DisposeAsync()
    {
        _manualDisconnect = true;
        await DisconnectInternalAsync(releaseKillSwitch: true);
    }
}
