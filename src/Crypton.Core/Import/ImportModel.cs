using System.Text;
using Crypton.Core.Model;

namespace Crypton.Core.Import;

public enum ImportFormat { BitwardenJson, BitwardenCsv, KeePassXml, KeePassCsv }

public static class ImportLimits
{
    public const long MaxFileBytes = 50L * 1024 * 1024;
    public const int MaxRecords = 50_000;
    public const int MaxFieldChars = 100_000;
}

public sealed class ImportedEntry
{
    public List<string> FolderPath { get; set; } = new();
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public List<string> Urls { get; set; } = new();
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public bool Favorite { get; set; }
    public DateTimeOffset? Created { get; set; }
    public DateTimeOffset? Modified { get; set; }
    public int SourceIndex { get; set; }
}

public sealed class ImportResult
{
    public ImportFormat Format { get; init; }
    public List<ImportedEntry> Entries { get; } = new();
    /// <summary>Boş olsa bile oluşturulacak klasör yolları.</summary>
    public List<List<string>> FolderPaths { get; } = new();
    /// <summary>Aktarılamayan veya dönüştürülen alanlar/kayıtlar için kullanıcıya gösterilen uyarılar.</summary>
    public List<string> Warnings { get; } = new();
    /// <summary>Okunamayan kayıtlar.</summary>
    public List<string> Errors { get; } = new();
    public int SkippedUnsupported { get; set; }

    public void AddFolderPath(IEnumerable<string> path)
    {
        var p = path.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList();
        if (p.Count > 0 && !FolderPaths.Any(f => f.SequenceEqual(p, StringComparer.CurrentCultureIgnoreCase))) FolderPaths.Add(p);
    }
}

internal static class ImportHelpers
{
    public static string Field(string? value, string name, ImportResult r, int index)
    {
        value ??= "";
        if (value.Length > ImportLimits.MaxFieldChars)
            throw new CryptonException($"Kayıt {index}: '{name}' alanı {ImportLimits.MaxFieldChars} karakter sınırını aşıyor.");
        return value;
    }

    public static void CheckCount(ImportResult r)
    {
        if (r.Entries.Count > ImportLimits.MaxRecords)
            throw new CryptonException($"Dosya {ImportLimits.MaxRecords} kayıt sınırını aşıyor.");
    }

    public static byte[] ReadLimited(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new CryptonException("Dosya bulunamadı.");
        if (fi.Length > ImportLimits.MaxFileBytes) throw new CryptonException("Dosya çok büyük (en fazla 50 MB).");
        if (fi.Length == 0) throw new CryptonException("Dosya boş.");
        return File.ReadAllBytes(path);
    }

    /// <summary>UTF-8 (BOM'lu/BOM'suz) veya UTF-16 okur; geçersiz UTF-8'de Windows-1254 (Türkçe) ile dener ve uyarır.</summary>
    public static string DecodeText(byte[] bytes, ImportResult r)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            r.Warnings.Add("Dosya geçerli UTF-8 değil; Windows-1254 (Türkçe) kodlamasıyla okundu. Karakterleri önizlemede kontrol edin.");
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    public static List<string> SplitPath(string? path, char sep = '/')
    {
        if (string.IsNullOrWhiteSpace(path)) return new();
        return path.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    public static void AppendNote(ImportedEntry e, string header, IEnumerable<(string key, string value)> items)
    {
        var lines = items.Where(i => !string.IsNullOrEmpty(i.value)).Select(i => $"{i.key}: {i.value}").ToList();
        if (lines.Count == 0) return;
        var sb = new StringBuilder(e.Notes);
        if (sb.Length > 0) sb.Append("\n\n");
        sb.Append('[').Append(header).Append("]\n").Append(string.Join("\n", lines));
        e.Notes = sb.ToString();
    }
}
