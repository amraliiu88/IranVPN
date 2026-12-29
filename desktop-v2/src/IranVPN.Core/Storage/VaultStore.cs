using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IranVPN.Core.Domain;

namespace IranVPN.Core.Storage;

/// <summary>
/// AES-256-GCM encrypted local vault with atomic writes (.tmp -> .bak -> replace),
/// automatic corruption recovery from backup, and seamless migration from v1.x vaults.
/// </summary>
public sealed class VaultStore
{
    private readonly object _lock = new();
    private readonly string _dataDir;
    private readonly string _vaultPath;
    private readonly string _backupPath;
    private readonly string _keyPath;
    private readonly byte[] _key;
    private readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public string DataDir => _dataDir;
    public string VaultFilePath => _vaultPath;
    public string LastLoadStatus { get; private set; } = "initialized";
    public VaultData Data { get; private set; } = new();

    public VaultStore(string? customDataDir = null)
    {
        _dataDir = string.IsNullOrWhiteSpace(customDataDir) ? AppPaths.DataDir : customDataDir;
        Directory.CreateDirectory(_dataDir);
        _vaultPath = Path.Combine(_dataDir, "vault.enc");
        _backupPath = Path.Combine(_dataDir, "vault.enc.bak");
        _keyPath = Path.Combine(_dataDir, "vault.key");
        _key = LoadOrCreateKey();
        LoadInternal();
        TryMigrateFromV1IfEmpty();
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(_keyPath))
        {
            var existing = File.ReadAllBytes(_keyPath);
            if (existing.Length == 32) return existing;
        }
        var key = RandomNumberGenerator.GetBytes(32);
        var tmp = _keyPath + ".tmp";
        File.WriteAllBytes(tmp, key);
        TryRestrictPermissions(tmp);
        File.Move(tmp, _keyPath, overwrite: true);
        TryRestrictPermissions(_keyPath);
        return key;
    }

    private void LoadInternal()
    {
        if (TryDecryptFile(_vaultPath, out var data))
        {
            Data = data;
            LastLoadStatus = "loaded";
            return;
        }
        if (TryDecryptFile(_backupPath, out var backupData))
        {
            Data = backupData;
            LastLoadStatus = "recovered_from_backup";
            SaveLocked();
            return;
        }
        Data = new VaultData();
        LastLoadStatus = File.Exists(_vaultPath) ? "corrupt_reset" : "new_vault";
    }

    private bool TryDecryptFile(string path, out VaultData data)
    {
        data = new VaultData();
        if (!File.Exists(path)) return false;
        try
        {
            var raw = File.ReadAllBytes(path);
            if (raw.Length < 28) return false;
            var nonce = raw[..12];
            var tag = raw[12..28];
            var ct = raw[28..];
            var pt = new byte[ct.Length];
            using var gcm = new AesGcm(_key, 16);
            gcm.Decrypt(nonce, ct, tag, pt);
            var parsed = JsonSerializer.Deserialize<VaultData>(Encoding.UTF8.GetString(pt), _jsonOpts);
            if (parsed == null) return false;
            Normalize(parsed);
            data = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void Normalize(VaultData d)
    {
        d.Profiles ??= [];
        d.Subscriptions ??= [];
        d.Preferences ??= new AppPreferences();
        d.Preferences.SpeedTestHistory ??= [];
        foreach (var p in d.Profiles)
        {
            p.Quota ??= new DataQuota();
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N")[..16];
            if (string.IsNullOrWhiteSpace(p.PreferredEngine)) p.PreferredEngine = EngineKind.Auto;
        }
    }

    private void TryMigrateFromV1IfEmpty()
    {
        if (Data.Profiles.Count > 0 || Data.Preferences.V1MigrationAttempted) return;
        try
        {
            var fallbackV1 = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "IranVPN");
            if (string.Equals(Path.GetFullPath(fallbackV1), Path.GetFullPath(_dataDir), StringComparison.OrdinalIgnoreCase))
                return;
            var oldVault = Path.Combine(fallbackV1, "vault.enc");
            var oldKey = Path.Combine(fallbackV1, "vault.key");
            if (!File.Exists(oldVault) || !File.Exists(oldKey)) return;
            var k = File.ReadAllBytes(oldKey);
            if (k.Length != 32) return;
            var raw = File.ReadAllBytes(oldVault);
            if (raw.Length < 28) return;
            var pt = new byte[raw.Length - 28];
            using var gcm = new AesGcm(k, 16);
            gcm.Decrypt(raw[..12], raw[28..], raw[12..28], pt);
            var parsed = JsonSerializer.Deserialize<VaultData>(Encoding.UTF8.GetString(pt), _jsonOpts);
            if (parsed?.Profiles is { Count: > 0 })
            {
                Normalize(parsed);
                parsed.Preferences.V1MigrationAttempted = true;
                parsed.SchemaVersion = 2;
                lock (_lock)
                {
                    Data = parsed;
                    SaveLocked();
                }
                LastLoadStatus = $"migrated_v1 ({parsed.Profiles.Count})";
            }
        }
        catch { }
    }

    public void Update(Action<VaultData> mutator)
    {
        lock (_lock)
        {
            mutator(Data);
            Normalize(Data);
            SaveLocked();
        }
    }

    public void Save()
    {
        lock (_lock) SaveLocked();
    }

    private void SaveLocked()
    {
        Data.SchemaVersion = 2;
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
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(buf);
            fs.Flush(flushToDisk: true);
        }
        TryRestrictPermissions(tmp);

        if (File.Exists(_vaultPath))
        {
            try { File.Copy(_vaultPath, _backupPath, overwrite: true); TryRestrictPermissions(_backupPath); } catch { }
        }
        File.Move(tmp, _vaultPath, overwrite: true);
        TryRestrictPermissions(_vaultPath);
    }

    public string ExportBackupJson()
    {
        lock (_lock)
        {
            return JsonSerializer.Serialize(Data, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true
            });
        }
    }

    public int ImportBackupJson(string json)
    {
        var parsed = JsonSerializer.Deserialize<VaultData>(json, _jsonOpts)
            ?? throw new InvalidDataException("Invalid backup JSON format.");
        Normalize(parsed);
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
            if (File.Exists(_backupPath)) File.Delete(_backupPath);
            SaveLocked();
        }
    }

    public static void TryRestrictPermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
    }
}
