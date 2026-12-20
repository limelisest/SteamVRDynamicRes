using System.Text.Json;

namespace SteamVRDynamicRes.Core.OpenVr;

public sealed record SteamVrResolutionBackup(
    bool HadManualOverride,
    bool OriginalManualOverride,
    bool HadSupersampleScale,
    float OriginalSupersampleScale,
    DateTimeOffset SavedAt);

/// <summary>
/// Persists the user's original SteamVR supersample settings before the tool makes any changes,
/// so even after an unexpected crash or power loss, the next launch can still restore them cleanly.
/// </summary>
public sealed class RestoreBackupStore
{
    private readonly string _path;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public RestoreBackupStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppContext.BaseDirectory, "steamvr-restore-backup.json");
    }

    public SteamVrResolutionBackup? Load()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<SteamVrResolutionBackup>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(SteamVrResolutionBackup backup)
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(backup, JsonOptions);
        File.WriteAllText(_path, json);
    }

    public void Clear()
    {
        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }
}
