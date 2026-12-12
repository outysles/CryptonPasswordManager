using System.Text.Json;
using System.Text.Json.Serialization;

namespace Crypton.Core.Model;

public sealed class VaultFolder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset? DeletedAt { get; set; }
    /// <summary>Aynı silme işleminde çöp kutusuna taşınan öğeler aynı kimliği paylaşır.</summary>
    public Guid? DeletionId { get; set; }
    [JsonIgnore] public bool IsDeleted => DeletedAt.HasValue;
}

public sealed class VaultEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? FolderId { get; set; }
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public List<string> Urls { get; set; } = new();
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public bool Favorite { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset Modified { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid? DeletionId { get; set; }
    [JsonIgnore] public bool IsDeleted => DeletedAt.HasValue;
}

public sealed class VaultData
{
    public int SchemaVersion { get; set; } = 1;
    public long Revision { get; set; }
    public List<VaultFolder> Folders { get; set; } = new();
    public List<VaultEntry> Entries { get; set; } = new();

    public VaultData Clone() => VaultJson.Deserialize(VaultJson.Serialize(this));

    /// <summary>Klasör ve tüm alt klasörlerinin kimlikleri.</summary>
    public HashSet<Guid> GetSubtree(Guid folderId)
    {
        var result = new HashSet<Guid> { folderId };
        bool added;
        do
        {
            added = false;
            foreach (var f in Folders)
                if (f.ParentId is Guid p && result.Contains(p) && result.Add(f.Id)) added = true;
        } while (added);
        return result;
    }

    public string GetFolderPath(Guid? folderId)
    {
        var parts = new List<string>();
        var guard = 0;
        while (folderId is Guid id && guard++ < 256)
        {
            var f = Folders.FirstOrDefault(x => x.Id == id);
            if (f == null) break;
            parts.Insert(0, f.Name);
            folderId = f.ParentId;
        }
        return string.Join("/", parts);
    }
}

/// <summary>Arayüze verilen kasa görünümü (kopya).</summary>
public sealed class VaultSnapshot
{
    public long Revision { get; set; }
    public List<VaultFolder> Folders { get; set; } = new();
    public List<VaultEntry> Entries { get; set; } = new();

    public static VaultSnapshot From(VaultData d)
    {
        var c = d.Clone();
        return new VaultSnapshot { Revision = c.Revision, Folders = c.Folders, Entries = c.Entries };
    }
}

public static class VaultJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        MaxDepth = 64,
    };

    public static byte[] Serialize(VaultData d) => JsonSerializer.SerializeToUtf8Bytes(d, Options);

    public static VaultData Deserialize(ReadOnlySpan<byte> utf8)
    {
        var d = JsonSerializer.Deserialize<VaultData>(utf8, Options) ?? throw new VaultFormatException("Kasa içeriği boş.");
        d.Folders ??= new();
        d.Entries ??= new();
        foreach (var e in d.Entries)
        {
            e.Urls ??= new();
            e.Tags ??= new();
            e.Title ??= "";
            e.Username ??= "";
            e.Password ??= "";
            e.Notes ??= "";
        }
        return d;
    }
}
