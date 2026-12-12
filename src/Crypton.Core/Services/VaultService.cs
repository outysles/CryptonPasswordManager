using Crypton.Core.Model;
using Crypton.Core.Security;
using Crypton.Core.Storage;
using Crypton.Core.Vault;

namespace Crypton.Core.Services;

public static class VaultLimits
{
    public const int MaxTitle = 512;
    public const int MaxUsername = 1024;
    public const int MaxPassword = 4096;
    public const int MaxUrl = 4096;
    public const int MaxUrls = 32;
    public const int MaxNotes = 100_000;
    public const int MaxTags = 64;
    public const int MaxTag = 64;
    public const int MaxFolderName = 256;
    public const int MaxEntries = 100_000;
    public const int MaxFolders = 20_000;
    public const int MaxFolderDepth = 32;
}

public static class Trash
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public static int DaysLeft(DateTimeOffset deletedAt, DateTimeOffset now) =>
        Math.Max(0, (int)Math.Ceiling((deletedAt + Retention - now).TotalDays));

    public static string ShortId(Guid id) => id.ToString("N")[..8].ToUpperInvariant();
}

/// <summary>Bu bilgisayardaki kasa. Tüm değişiklikler bir kopya üzerinde uygulanır, atomik kaydedilir, sonra yayınlanır.</summary>
public sealed class LocalVaultService
{
    private readonly VaultSession _session;
    private readonly BackupService? _backups;
    private readonly AppSettings? _settings;
    private readonly SecurityLog? _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LocalVaultService(VaultSession session, BackupService? backups = null, AppSettings? settings = null, SecurityLog? log = null)
    {
        _session = session;
        _backups = backups;
        _settings = settings;
        _log = log;
    }

    public event EventHandler? Changed;
    public VaultSession Session => _session;

    /// <summary>Testlerde zamanı ilerletmek için.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    public Task<VaultSnapshot> GetSnapshotAsync()
    {
        lock (_session) return Task.FromResult(VaultSnapshot.From(_session.Data));
    }

    public Task<long> SaveEntryAsync(VaultEntry entry) => MutateAsync(d =>
    {
        Validate(entry, d);
        var now = DateTimeOffset.UtcNow;
        var existing = d.Entries.FindIndex(e => e.Id == entry.Id);
        var copy = Clone(entry);
        copy.Modified = now;
        if (existing >= 0 && d.Entries[existing].IsDeleted)
            throw new CryptonException("Bu kayıt çöp kutusunda. Düzenlemek için önce geri getirin.");
        if (existing >= 0)
        {
            copy.Created = d.Entries[existing].Created;
            d.Entries[existing] = copy;
        }
        else
        {
            if (d.Entries.Count >= VaultLimits.MaxEntries) throw new CryptonException("Kayıt sayısı sınırına ulaşıldı.");
            copy.Created = now;
            d.Entries.Add(copy);
        }
    });

    /// <summary>Kaydı çöp kutusuna taşır (30 gün geri getirilebilir).</summary>
    public async Task<long> DeleteEntryAsync(Guid id)
    {
        var deletionId = Guid.NewGuid();
        var rev = await MutateAsync(d =>
        {
            var e = d.Entries.FirstOrDefault(x => x.Id == id && !x.IsDeleted) ?? throw new CryptonException("Kayıt bulunamadı.");
            e.DeletedAt = Clock();
            e.DeletionId = deletionId;
        }).ConfigureAwait(false);
        _log?.Write(SecurityEventType.ItemDeleted, true, $"1 kayıt çöp kutusuna taşındı. Silme no: {Trash.ShortId(deletionId)}");
        return rev;
    }

    public Task<long> SaveFolderAsync(VaultFolder folder) => MutateAsync(d =>
    {
        var name = (folder.Name ?? "").Trim();
        if (name.Length == 0) throw new CryptonException("Klasör adı boş olamaz.");
        if (name.Length > VaultLimits.MaxFolderName) throw new CryptonException("Klasör adı çok uzun.");
        if (name.Contains('/')) throw new CryptonException("Klasör adında '/' kullanılamaz.");
        if (folder.ParentId is Guid p)
        {
            if (d.Folders.All(f => f.Id != p || f.IsDeleted)) throw new CryptonException("Üst klasör bulunamadı.");
            if (d.GetSubtree(folder.Id).Contains(p)) throw new CryptonException("Klasör kendi alt klasörüne taşınamaz.");
            if (Depth(d, p) >= VaultLimits.MaxFolderDepth) throw new CryptonException("Klasör derinliği sınırı aşıldı.");
        }
        var existing = d.Folders.FindIndex(f => f.Id == folder.Id);
        if (existing >= 0 && d.Folders[existing].IsDeleted)
            throw new CryptonException("Bu klasör çöp kutusunda. Düzenlemek için önce geri getirin.");
        var copy = new VaultFolder { Id = folder.Id, ParentId = folder.ParentId, Name = name };
        if (existing >= 0) d.Folders[existing] = copy;
        else
        {
            if (d.Folders.Count >= VaultLimits.MaxFolders) throw new CryptonException("Klasör sayısı sınırına ulaşıldı.");
            d.Folders.Add(copy);
        }
    });

    /// <summary>Klasörü, alt klasörlerini ve içindeki kayıtları birlikte çöp kutusuna taşır.</summary>
    public async Task<long> DeleteFolderAsync(Guid id)
    {
        var deletionId = Guid.NewGuid();
        int folders = 0, entries = 0;
        var rev = await MutateAsync(d =>
        {
            if (!d.Folders.Any(f => f.Id == id && !f.IsDeleted)) throw new CryptonException("Klasör bulunamadı.");
            var subtree = d.GetSubtree(id);
            var now = Clock();
            foreach (var f in d.Folders.Where(f => subtree.Contains(f.Id) && !f.IsDeleted))
            {
                f.DeletedAt = now;
                f.DeletionId = deletionId;
                folders++;
            }
            foreach (var e in d.Entries.Where(e => e.FolderId is Guid fid && subtree.Contains(fid) && !e.IsDeleted))
            {
                e.DeletedAt = now;
                e.DeletionId = deletionId;
                entries++;
            }
        }).ConfigureAwait(false);
        _log?.Write(SecurityEventType.ItemDeleted, true, $"{folders} klasör ve {entries} kayıt çöp kutusuna taşındı. Silme no: {Trash.ShortId(deletionId)}");
        return rev;
    }

    /// <summary>
    /// Silme işlemini geri alır. Üst klasörü hâlâ çöp kutusunda olan klasörler köke,
    /// klasörü hâlâ çöp kutusunda olan kayıtlar "Klasörsüz"e geri gelir.
    /// </summary>
    public async Task<long> RestoreAsync(Guid deletionId)
    {
        int folders = 0, entries = 0;
        var rev = await MutateAsync(d =>
        {
            foreach (var f in d.Folders.Where(f => f.DeletionId == deletionId && f.IsDeleted))
            {
                f.DeletedAt = null; f.DeletionId = null;
                folders++;
            }
            foreach (var e in d.Entries.Where(e => e.DeletionId == deletionId && e.IsDeleted))
            {
                e.DeletedAt = null; e.DeletionId = null;
                entries++;
            }
            if (folders + entries == 0) throw new CryptonException("Çöp kutusunda bu silme işlemi bulunamadı (süresi dolmuş veya zaten geri getirilmiş olabilir).");
            var alive = d.Folders.Where(f => !f.IsDeleted).Select(f => f.Id).ToHashSet();
            foreach (var f in d.Folders.Where(f => !f.IsDeleted && f.ParentId is Guid p && !alive.Contains(p))) f.ParentId = null;
            foreach (var e in d.Entries.Where(e => !e.IsDeleted && e.FolderId is Guid fid && !alive.Contains(fid))) e.FolderId = null;
        }).ConfigureAwait(false);
        _log?.Write(SecurityEventType.ItemRestored, true, $"{folders} klasör ve {entries} kayıt geri getirildi. Silme no: {Trash.ShortId(deletionId)}");
        return rev;
    }

    /// <summary>Kalıcı silme. deletionId null ise tüm çöp kutusu boşaltılır.</summary>
    public async Task<long> PurgeAsync(Guid? deletionId)
    {
        int count = 0;
        var rev = await MutateAsync(d =>
        {
            count = d.Folders.RemoveAll(f => f.IsDeleted && (deletionId == null || f.DeletionId == deletionId))
                  + d.Entries.RemoveAll(e => e.IsDeleted && (deletionId == null || e.DeletionId == deletionId));
        }).ConfigureAwait(false);
        _log?.Write(SecurityEventType.ItemPurged, true,
            deletionId is Guid g ? $"{count} öğe kalıcı olarak silindi. Silme no: {Trash.ShortId(g)}" : $"Çöp kutusu boşaltıldı: {count} öğe kalıcı olarak silindi.");
        return rev;
    }

    private int PurgeExpired(VaultData d)
    {
        var limit = Clock() - Trash.Retention;
        return d.Folders.RemoveAll(f => f.DeletedAt < limit) + d.Entries.RemoveAll(e => e.DeletedAt < limit);
    }

    /// <summary>Kasa açılınca çağrılır: 30 günü dolan çöp kutusu öğeleri varsa kalıcı olarak siler.</summary>
    public async Task PurgeExpiredNowAsync()
    {
        var limit = Clock() - Trash.Retention;
        bool any;
        lock (_session) any = _session.Data.Folders.Any(f => f.DeletedAt < limit) || _session.Data.Entries.Any(e => e.DeletedAt < limit);
        if (any) await MutateAsync(_ => { }).ConfigureAwait(false);
    }

    /// <summary>İçe aktarma dahil tüm değişiklikler için tek kayıt yolu.</summary>
    public async Task<long> MutateAsync(Action<VaultData> change)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        long revision;
        int expired;
        try
        {
            VaultData candidate;
            lock (_session) candidate = _session.Data.Clone();
            change(candidate);
            expired = PurgeExpired(candidate);
            candidate.Revision++;
            await Task.Run(() =>
            {
                lock (_session) _session.Save(candidate);
            }).ConfigureAwait(false);
            revision = candidate.Revision;
            TryAutoBackup();
        }
        finally
        {
            _gate.Release();
        }
        if (expired > 0)
            _log?.Write(SecurityEventType.ItemPurged, true, $"30 günlük süresi dolan {expired} öğe çöp kutusundan otomatik olarak kalıcı silindi.");
        Changed?.Invoke(this, EventArgs.Empty);
        return revision;
    }

    public async Task ChangePasswordAsync(byte[] currentUtf8, byte[] newUtf8, Crypto.KdfParameters kdf)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                lock (_session) _session.ChangePassword(currentUtf8, newUtf8, kdf);
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public VaultData ReadData(Func<VaultData, VaultData> projection)
    {
        lock (_session) return projection(_session.Data);
    }

    private void TryAutoBackup()
    {
        if (_backups == null || _settings == null) return;
        try
        {
            if (_backups.IsAutoBackupDue(_settings.AutoBackupIntervalHours))
                _backups.CreateAutomatic("auto", _settings.AutoBackupKeep);
        }
        catch (Exception) { /* yedek alınamaması asıl kaydı geçersiz kılmaz; arayüz yedek listesinde görünür */ }
    }

    private static int Depth(VaultData d, Guid id)
    {
        var depth = 0;
        Guid? cur = id;
        while (cur is Guid c && depth < 1000)
        {
            depth++;
            cur = d.Folders.FirstOrDefault(f => f.Id == c)?.ParentId;
        }
        return depth;
    }

    public static void Validate(VaultEntry e, VaultData d)
    {
        if (string.IsNullOrWhiteSpace(e.Title)) throw new CryptonException("Başlık boş olamaz.");
        if (e.Title.Length > VaultLimits.MaxTitle) throw new CryptonException("Başlık çok uzun.");
        if ((e.Username?.Length ?? 0) > VaultLimits.MaxUsername) throw new CryptonException("Kullanıcı adı çok uzun.");
        if ((e.Password?.Length ?? 0) > VaultLimits.MaxPassword) throw new CryptonException("Şifre çok uzun.");
        if ((e.Notes?.Length ?? 0) > VaultLimits.MaxNotes) throw new CryptonException("Not çok uzun.");
        if ((e.Urls?.Count ?? 0) > VaultLimits.MaxUrls || (e.Urls?.Any(u => u.Length > VaultLimits.MaxUrl) ?? false))
            throw new CryptonException("URL sayısı veya uzunluğu sınırı aşıyor.");
        if ((e.Tags?.Count ?? 0) > VaultLimits.MaxTags || (e.Tags?.Any(t => t.Length > VaultLimits.MaxTag) ?? false))
            throw new CryptonException("Etiket sayısı veya uzunluğu sınırı aşıyor.");
        if (e.FolderId is Guid f && d.Folders.All(x => x.Id != f || x.IsDeleted)) throw new CryptonException("Seçilen klasör bulunamadı.");
    }

    public static VaultEntry Clone(VaultEntry e) => new()
    {
        Id = e.Id,
        FolderId = e.FolderId,
        Title = e.Title?.Trim() ?? "",
        Username = e.Username ?? "",
        Password = e.Password ?? "",
        Urls = (e.Urls ?? new()).Select(u => u.Trim()).Where(u => u.Length > 0).ToList(),
        Notes = e.Notes ?? "",
        Tags = (e.Tags ?? new()).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList(),
        Favorite = e.Favorite,
        Created = e.Created,
        Modified = e.Modified,
    };
}
