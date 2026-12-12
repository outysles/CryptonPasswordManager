using System.Text.Json;

namespace Crypton.Core.Storage;

public sealed class AppPaths
{
    public string Root { get; }
    public string VaultFile => Path.Combine(Root, "vault.cpv");
    public string BackupDir => Path.Combine(Root, "backups");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string SecurityLogFile => Path.Combine(Root, "security.log");

    public AppPaths(string root)
    {
        Root = root;
        Directory.CreateDirectory(Root);
    }

    /// <summary>%APPDATA%\CryptonPasswordManager. CRYPTON_DATA_DIR ortam değişkeniyle değiştirilebilir.</summary>
    public static AppPaths Default()
    {
        var overrideDir = Environment.GetEnvironmentVariable("CRYPTON_DATA_DIR");
        var root = string.IsNullOrWhiteSpace(overrideDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CryptonPasswordManager")
            : overrideDir;
        return new AppPaths(root);
    }
}

public enum CloseAction { Ask = 0, Exit = 1, MinimizeToTray = 2 }

/// <summary>Hassas veri içermeyen ayarlar.</summary>
public sealed class AppSettings
{
    public int InactivityLockMinutes { get; set; } = 5;
    public int ClipboardClearSeconds { get; set; } = 20;
    public int RevealPasswordSeconds { get; set; } = 10;
    public CloseAction CloseAction { get; set; } = CloseAction.Ask;
    public int AutoBackupKeep { get; set; } = 10;
    public int AutoBackupIntervalHours { get; set; } = 6;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
                if (s != null) return s.Normalize();
            }
        }
        catch (JsonException) { /* bozuk ayar dosyası: varsayılanlarla devam */ }
        return new AppSettings();
    }

    public AppSettings Normalize()
    {
        InactivityLockMinutes = Math.Clamp(InactivityLockMinutes, 1, 240);
        ClipboardClearSeconds = Math.Clamp(ClipboardClearSeconds, 5, 300);
        RevealPasswordSeconds = Math.Clamp(RevealPasswordSeconds, 3, 60);
        AutoBackupKeep = Math.Clamp(AutoBackupKeep, 1, 100);
        AutoBackupIntervalHours = Math.Clamp(AutoBackupIntervalHours, 0, 24 * 7);
        return this;
    }

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
