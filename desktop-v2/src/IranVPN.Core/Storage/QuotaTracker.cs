using IranVPN.Core.Domain;

namespace IranVPN.Core.Storage;

public enum QuotaCheckResult
{
    Ok,
    NearLimitWarning,
    Exhausted
}

public sealed class QuotaTracker
{
    private readonly VaultStore _vault;
    private string _activeProfileId = "";
    private long _lastSessionRx;
    private long _lastSessionTx;
    private readonly object _lock = new();

    public QuotaTracker(VaultStore vault) => _vault = vault;

    public void BeginSession(string profileId)
    {
        lock (_lock)
        {
            _activeProfileId = profileId;
            _lastSessionRx = 0;
            _lastSessionTx = 0;
        }
    }

    public void EndSession()
    {
        lock (_lock)
        {
            _activeProfileId = "";
            _lastSessionRx = 0;
            _lastSessionTx = 0;
        }
    }

    public QuotaCheckResult CanConnect(string profileId)
    {
        var p = _vault.Data.Profiles.FirstOrDefault(x => x.Id == profileId);
        if (p == null) return QuotaCheckResult.Ok;
        if (p.Quota.IsExhausted) return QuotaCheckResult.Exhausted;
        if (p.Quota.IsNearLimit) return QuotaCheckResult.NearLimitWarning;
        return QuotaCheckResult.Ok;
    }

    public QuotaCheckResult RecordSessionTotals(long totalSessionRx, long totalSessionTx)
    {
        long deltaRx, deltaTx;
        string pid;
        lock (_lock)
        {
            pid = _activeProfileId;
            if (string.IsNullOrEmpty(pid)) return QuotaCheckResult.Ok;
            deltaRx = Math.Max(0, totalSessionRx - _lastSessionRx);
            deltaTx = Math.Max(0, totalSessionTx - _lastSessionTx);
            _lastSessionRx = Math.Max(_lastSessionRx, totalSessionRx);
            _lastSessionTx = Math.Max(_lastSessionTx, totalSessionTx);
        }
        return AddDelta(pid, deltaRx, deltaTx);
    }

    public QuotaCheckResult AddDelta(string profileId, long deltaRx, long deltaTx)
    {
        if (string.IsNullOrEmpty(profileId) || (deltaRx <= 0 && deltaTx <= 0))
            return QuotaCheckResult.Ok;

        var result = QuotaCheckResult.Ok;
        _vault.Update(v =>
        {
            var p = v.Profiles.FirstOrDefault(x => x.Id == profileId);
            if (p == null) return;
            p.Quota.UsedRxBytes += Math.Max(0, deltaRx);
            p.Quota.UsedTxBytes += Math.Max(0, deltaTx);
            if (p.Quota.IsExhausted)
            {
                p.Quota.LimitReached = true;
                result = QuotaCheckResult.Exhausted;
            }
            else if (p.Quota.IsNearLimit && !p.Quota.WarnedThisCycle)
            {
                p.Quota.WarnedThisCycle = true;
                result = QuotaCheckResult.NearLimitWarning;
            }
        });
        return result;
    }

    public void ResetQuota(string profileId)
    {
        _vault.Update(v =>
        {
            var p = v.Profiles.FirstOrDefault(x => x.Id == profileId);
            if (p == null) return;
            p.Quota.UsedRxBytes = 0;
            p.Quota.UsedTxBytes = 0;
            p.Quota.LimitReached = false;
            p.Quota.WarnedThisCycle = false;
        });
    }
}
