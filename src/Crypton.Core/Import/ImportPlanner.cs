using Crypton.Core.Model;
using Crypton.Core.Services;

namespace Crypton.Core.Import;

public enum DuplicateMode
{
    /// <summary>Yinelenenleri atla (varsayılan).</summary>
    Skip,
    /// <summary>Yinelenenler için ayrı kayıt oluştur.</summary>
    CreateSeparate,
    /// <summary>Mevcut kaydı içe aktarılan verilerle güncelle (açık onay gerekir).</summary>
    Update,
}

public sealed record DuplicateInfo(int SourceIndex, string Title, string Username, string FolderPath);

public sealed class ImportPreview
{
    public int NewEntries { get; init; }
    public int NewFolders { get; init; }
    public List<DuplicateInfo> Duplicates { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public List<string> Errors { get; init; } = new();
    public int Total { get; init; }
}

/// <summary>İçe aktarma sonucunu kasaya uygulamayı planlar. Uygulama, kopya üzerinde tek bir atomik kayıtla yapılır.</summary>
public static class ImportPlanner
{
    private static string Key(string path, string title, string username) =>
        $"{path.Trim().ToLowerInvariant()}\u0001{title.Trim().ToLowerInvariant()}\u0001{username.Trim().ToLowerInvariant()}";

    private static string JoinPath(IEnumerable<string> p) => string.Join("/", p);

    public static ImportPreview Preview(VaultData data, ImportResult r)
    {
        var existing = data.Entries.Where(e => !e.IsDeleted).Select(e => Key(data.GetFolderPath(e.FolderId), e.Title, e.Username)).ToHashSet();
        var seen = new HashSet<string>();
        var dups = new List<DuplicateInfo>();
        foreach (var e in r.Entries)
        {
            var path = JoinPath(e.FolderPath);
            var k = Key(path, e.Title, e.Username);
            if (existing.Contains(k) || !seen.Add(k)) dups.Add(new DuplicateInfo(e.SourceIndex, e.Title, e.Username, path));
        }
        var existingPaths = data.Folders.Where(f => !f.IsDeleted).Select(f => data.GetFolderPath(f.Id).ToLowerInvariant()).ToHashSet();
        var newFolders = new HashSet<string>();
        foreach (var p in r.FolderPaths.Concat(r.Entries.Select(e => e.FolderPath)))
            for (var i = 1; i <= p.Count; i++)
            {
                var sub = JoinPath(p.Take(i)).ToLowerInvariant();
                if (!existingPaths.Contains(sub)) newFolders.Add(sub);
            }
        return new ImportPreview
        {
            Total = r.Entries.Count,
            NewEntries = r.Entries.Count - dups.Count,
            NewFolders = newFolders.Count,
            Duplicates = dups,
            Warnings = r.Warnings.ToList(),
            Errors = r.Errors.ToList(),
        };
    }

    public sealed record ApplySummary(int Added, int Updated, int Skipped, int FoldersCreated);

    /// <summary>Verilen kasa kopyası üzerinde içe aktarmayı uygular.</summary>
    public static ApplySummary Apply(VaultData data, ImportResult r, DuplicateMode mode)
    {
        int added = 0, updated = 0, skipped = 0, foldersCreated = 0;
        var now = DateTimeOffset.UtcNow;

        Guid? EnsureFolder(List<string> path)
        {
            Guid? parent = null;
            foreach (var raw in path)
            {
                var name = raw.Replace('/', '-').Trim();
                if (name.Length == 0) continue;
                if (name.Length > VaultLimits.MaxFolderName) name = name[..VaultLimits.MaxFolderName];
                var f = data.Folders.FirstOrDefault(x => !x.IsDeleted && x.ParentId == parent && string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (f == null)
                {
                    f = new VaultFolder { Name = name, ParentId = parent };
                    data.Folders.Add(f);
                    foldersCreated++;
                }
                parent = f.Id;
            }
            return parent;
        }

        foreach (var p in r.FolderPaths) EnsureFolder(p);
        var index = data.Entries.Where(e => !e.IsDeleted).GroupBy(e => Key(data.GetFolderPath(e.FolderId), e.Title, e.Username))
            .ToDictionary(g => g.Key, g => g.First());
        var seenInImport = new HashSet<string>();

        foreach (var ie in r.Entries)
        {
            var folderId = EnsureFolder(ie.FolderPath);
            var k = Key(JoinPath(ie.FolderPath.Select(x => x.Replace('/', '-').Trim())), ie.Title, ie.Username);
            var isDup = index.TryGetValue(k, out var existing) || !seenInImport.Add(k);
            var entry = new VaultEntry
            {
                FolderId = folderId,
                Title = Trunc(ie.Title, VaultLimits.MaxTitle),
                Username = Trunc(ie.Username, VaultLimits.MaxUsername),
                Password = Trunc(ie.Password, VaultLimits.MaxPassword),
                Urls = ie.Urls.Where(u => u.Length <= VaultLimits.MaxUrl).Take(VaultLimits.MaxUrls).ToList(),
                Notes = Trunc(ie.Notes, VaultLimits.MaxNotes),
                Tags = ie.Tags.Select(t => Trunc(t, VaultLimits.MaxTag)).Take(VaultLimits.MaxTags).ToList(),
                Favorite = ie.Favorite,
                Created = ie.Created ?? now,
                Modified = ie.Modified ?? now,
            };
            if (isDup)
            {
                if (mode == DuplicateMode.Skip) { skipped++; continue; }
                if (mode == DuplicateMode.Update && existing != null)
                {
                    existing.Password = entry.Password;
                    existing.Urls = entry.Urls.Count > 0 ? entry.Urls : existing.Urls;
                    existing.Notes = entry.Notes.Length > 0 ? entry.Notes : existing.Notes;
                    existing.Tags = existing.Tags.Union(entry.Tags, StringComparer.CurrentCultureIgnoreCase).ToList();
                    existing.Favorite |= entry.Favorite;
                    existing.Modified = now;
                    updated++;
                    continue;
                }
                if (mode == DuplicateMode.Update) { skipped++; continue; }
            }
            if (data.Entries.Count >= VaultLimits.MaxEntries) throw new CryptonException("Kasa kayıt sınırına ulaşıldı; içe aktarma iptal edildi.");
            data.Entries.Add(entry);
            index.TryAdd(k, entry);
            added++;
        }
        return new ApplySummary(added, updated, skipped, foldersCreated);
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max];
}
