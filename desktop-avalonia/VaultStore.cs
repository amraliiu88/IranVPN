using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IranVPN;

/// <summary>
/// AES-256-GCM encrypted local vault saved inside AppPaths.DataDir (Program Files\IranVPN\data\ on Windows).
/// Uses atomic write (temp + replace) so profiles and quotas survive crashes and restarts.
/// </summary>
public sealed class VaultStore
{
    private readonly object _lock = new();
    private readonly string _vaultPath;
    private readonly string _keyPath;
    private readonly byte[] _key;
    private readonly JsonSerializerOptions _jsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };
    public VaultData Data { get; private set; } = new();

    public VaultStore()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        _vaultPath = Path.Combine(AppPaths.DataDir, "vault.enc");
        _keyPath = Path.Combine(AppPaths.DataDir, "vault.key");
        _key = LoadOrCreateKey();
        LoadInternal();
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(_keyPath))
        {
            var existing = File.ReadAllBytes(_keyPath);
            if (existing.Length == 32) return existing;
        }
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(_keyPath, key);
        TryRestrictPermissions(_keyPath);
        return key;
    }

    private void LoadInternal()
    {
        if (!File.Exists(_vaultPath)) return;
        try
        {
            var raw = File.ReadAllBytes(_vaultPath);
            if (raw.Length < 28) return;
            var nonce = raw[..12];
            var tag = raw[12..28];
            var ct = raw[28..];
            var pt = new byte[ct.Length];
            using var gcm = new AesGcm(_key, 16);
            gcm.Decrypt(nonce, ct, tag, pt);
            var parsed = JsonSerializer.Deserialize<VaultData>(Encoding.UTF8.GetString(pt), _jsonOpts);
            if (parsed != null)
            {
                parsed.Profiles ??= [];
                parsed.Subscriptions ??= [];
                parsed.Preferences ??= new AppPreferences();
                parsed.Preferences.SpeedTestHistory ??= [];
                Data = parsed;
            }
        }
        catch
        {
            Data = new VaultData();
        }
    }

    public void Update(Action<VaultData> mutator)
    {
        lock (_lock)
        {
            mutator(Data);
            SaveLocked();
        }
    }

    public void Save()
    {
        lock (_lock) SaveLocked();
    }

    private void SaveLocked()
    {
        var pt = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Data, _jsonOpts));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ct = new byte[pt.Length];
        var tag = new byte[16];
        using var gcm = new AesGcm(_key, 16);
        gcm.Encrypt(nonce, pt, ct, tag);
        var buf = new byte[12 + 16 + ct.Length];
        Buffer.BlockCopy(nonce, 0, buf, 0, 12);
        Buffer.BlockCopy(tag, 0, buf, 12, 16);
        Buffer.BlockCopy(ct, 0, buf, 28, ct.Length);
        var tmp = _vaultPath + ".tmp";
        File.WriteAllBytes(tmp, buf);
        TryRestrictPermissions(tmp);
        File.Move(tmp, _vaultPath, overwrite: true);
    }

    public string ExportBackupJson()
    {
        lock (_lock)
        {
            return JsonSerializer.Serialize(Data, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true });
        }
    }

    public int ImportBackupJson(string json)
    {
        var parsed = JsonSerializer.Deserialize<VaultData>(json, _jsonOpts)
            ?? throw new InvalidDataException("Invalid backup JSON");
        parsed.Profiles ??= [];
        parsed.Subscriptions ??= [];
        parsed.Preferences ??= new AppPreferences();
        lock (_lock)
        {
            Data = parsed;
            SaveLocked();
            return Data.Profiles.Count;
        }
    }

    public void WipeAll()
    {
        lock (_lock)
        {
            Data = new VaultData();
            if (File.Exists(_vaultPath)) File.Delete(_vaultPath);
            SaveLocked();
        }
    }

    private static void TryRestrictPermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
    }
}
