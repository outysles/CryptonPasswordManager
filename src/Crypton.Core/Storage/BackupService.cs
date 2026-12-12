using Crypton.Core.Model;
using Crypton.Core.Vault;

namespace Crypton.Core.Storage;

public sealed record BackupInfo(string Path, DateTime Created, long Size, string Kind);

/// <summary>
/// Yedekler, kasa dosyasının şifreli kopyalarıdır; açık metin içermez.
/// Her yedek, alındığı andaki ana parolayla açılır.
/// </summary>
public sealed class BackupService
{
    private readonly AppPaths _paths;
    public BackupService(AppPaths paths) => _paths = paths;

    public string CreateAutomatic(string kind, int keep)
    {
        Directory.CreateDirectory(_paths.BackupDir);
        var name = $"{kind}_{DateTime.Now:yyyyMMdd-HHmmss-fff}.cpv";
        var dest = Path.Combine(_paths.BackupDir, name);
        CopyVerified(_paths.VaultFile, dest);
        Rotate(keep);
        return dest;
    }

    public bool IsAutoBackupDue(int intervalHours)
    {
        if (intervalHours <= 0) return true;
        var last = List().Where(b => b.Kind == "auto").Select(b => b.Created).DefaultIfEmpty(DateTime.MinValue).Max();
        return DateTime.Now - last >= TimeSpan.FromHours(intervalHours);
    }

    public void CreateManual(string destination) => CopyVerified(_paths.VaultFile, destination);

    public List<BackupInfo> List()
    {
        if (!Directory.Exists(_paths.BackupDir)) return new();
        return new DirectoryInfo(_paths.BackupDir).GetFiles("*.cpv")
            .Select(f => new BackupInfo(f.FullName, f.LastWriteTime, f.Length, f.Name.Split('_')[0]))
            .OrderByDescending(b => b.Created).ToList();
    }

    private void Rotate(int keep)
    {
        // Her türden (auto, preimport, prerestore, ...) en yeni 'keep' adet tutulur.
        foreach (var group in List().GroupBy(b => b.Kind))
            foreach (var old in group.Skip(keep))
                try { File.Delete(old.Path); } catch (IOException) { }
    }

    /// <summary>Kopyalar ve kopyanın biçimini ve baytlarını doğrular. Hedefe atomik yazılır.</summary>
    public static void CopyVerified(string source, string destination)
    {
        var bytes = File.ReadAllBytes(source);
        VaultFile.ParseHeader(bytes, out _);
        VaultFile.WriteAtomic(destination, bytes, written => VaultFile.ParseHeader(written, out _));
        try { File.Delete(destination + ".prev"); } catch { }
    }

    /// <summary>
    /// Yedeği parolasıyla tamamen çözerek doğrular, mevcut kasanın yedeğini alır ve ardından geri yükler.
    /// Doğrulama başarısız olursa mevcut kasaya dokunulmaz.
    /// </summary>
    public void Restore(string backupPath, ReadOnlySpan<byte> backupPasswordUtf8, int keep)
    {
        var bytes = File.ReadAllBytes(backupPath);
        using (VaultSession.OpenBytes(backupPath, bytes, backupPasswordUtf8)) { }
        if (File.Exists(_paths.VaultFile)) CreateAutomatic("prerestore", keep);
        VaultFile.WriteAtomic(_paths.VaultFile, bytes, written =>
        {
            if (!written.AsSpan().SequenceEqual(bytes)) throw new CryptonException("Geri yükleme doğrulanamadı.");
        });
    }
}
