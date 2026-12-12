using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Crypton.Core.Model;
using static Crypton.Core.Import.ImportHelpers;

namespace Crypton.Core.Import;

/// <summary>Bitwarden şifrelenmemiş JSON dışa aktarımı.</summary>
public static class BitwardenJsonImporter
{
    public static ImportResult Import(string path) => Parse(ReadLimited(path));

    public static ImportResult Parse(byte[] bytes)
    {
        var r = new ImportResult { Format = ImportFormat.BitwardenJson };
        var text = DecodeText(bytes, r);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32, AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            throw new CryptonException("Dosya geçerli bir JSON değil veya bozuk.");
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new CryptonException("Bitwarden JSON biçimi tanınmadı.");
            if (root.TryGetProperty("encrypted", out var enc) && enc.ValueKind == JsonValueKind.True)
                throw new CryptonException("Bu dosya şifreli bir Bitwarden dışa aktarımı. Şifreli Bitwarden JSON desteklenmiyor; Bitwarden'dan \"JSON\" (şifrelenmemiş) biçiminde dışa aktarın.");
            if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
                throw new CryptonException("Bitwarden JSON biçimi tanınmadı ('items' bulunamadı).");

            var folders = new Dictionary<string, List<string>>();
            if (root.TryGetProperty("folders", out var fs) && fs.ValueKind == JsonValueKind.Array)
                foreach (var f in fs.EnumerateArray())
                {
                    var id = Str(f, "id");
                    var path = SplitPath(Str(f, "name"));
                    if (id.Length > 0) folders[id] = path;
                    r.AddFolderPath(path);
                }
            var collections = new Dictionary<string, List<string>>();
            if (root.TryGetProperty("collections", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var c in cs.EnumerateArray())
                    collections[Str(c, "id")] = SplitPath(Str(c, "name"));

            int index = 0, cards = 0, identities = 0, other = 0, notes = 0, passkeys = 0, history = 0, customFields = 0, multiCollection = 0;
            foreach (var item in items.EnumerateArray())
            {
                index++;
                try
                {
                    var type = item.TryGetProperty("type", out var t) && t.TryGetInt32(out var ti) ? ti : 0;
                    if (type == 3) { cards++; continue; }
                    if (type == 4) { identities++; continue; }
                    if (type != 1 && type != 2) { other++; continue; }
                    var e = new ImportedEntry
                    {
                        SourceIndex = index,
                        Title = Field(Str(item, "name"), "name", r, index),
                        Notes = Field(Str(item, "notes"), "notes", r, index),
                        Favorite = item.TryGetProperty("favorite", out var fav) && fav.ValueKind == JsonValueKind.True,
                        Created = Date(item, "creationDate"),
                        Modified = Date(item, "revisionDate"),
                    };
                    var folderId = Str(item, "folderId");
                    if (folderId.Length > 0 && folders.TryGetValue(folderId, out var fp)) e.FolderPath = fp;
                    else if (item.TryGetProperty("collectionIds", out var cids) && cids.ValueKind == JsonValueKind.Array && cids.GetArrayLength() > 0)
                    {
                        var first = cids[0].GetString() ?? "";
                        if (collections.TryGetValue(first, out var cp)) { e.FolderPath = cp; r.AddFolderPath(cp); }
                        if (cids.GetArrayLength() > 1) multiCollection++;
                    }
                    if (type == 2) notes++;
                    if (type == 1 && item.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.Object)
                    {
                        e.Username = Field(Str(login, "username"), "username", r, index);
                        e.Password = Field(Str(login, "password"), "password", r, index);
                        if (login.TryGetProperty("uris", out var uris) && uris.ValueKind == JsonValueKind.Array)
                            foreach (var u in uris.EnumerateArray())
                            {
                                var uri = Field(Str(u, "uri"), "uri", r, index);
                                if (uri.Length > 0) e.Urls.Add(uri);
                            }
                        var totp = Str(login, "totp");
                        if (totp.Length > 0) AppendNote(e, "TOTP (Bitwarden'dan aktarıldı)", new[] { ("TOTP", totp) });
                        if (login.TryGetProperty("fido2Credentials", out var fido) && fido.ValueKind == JsonValueKind.Array && fido.GetArrayLength() > 0) passkeys++;
                    }
                    if (item.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array && fields.GetArrayLength() > 0)
                    {
                        customFields++;
                        AppendNote(e, "Özel alanlar", fields.EnumerateArray().Select(f => (Str(f, "name"), Field(Str(f, "value"), "field", r, index))));
                    }
                    if (item.TryGetProperty("passwordHistory", out var ph) && ph.ValueKind == JsonValueKind.Array && ph.GetArrayLength() > 0) history++;
                    if (string.IsNullOrWhiteSpace(e.Title)) e.Title = e.Urls.FirstOrDefault() ?? e.Username;
                    if (string.IsNullOrWhiteSpace(e.Title)) e.Title = "(Başlıksız)";
                    r.Entries.Add(e);
                    CheckCount(r);
                }
                catch (CryptonException ex) when (ex.Message.StartsWith("Kayıt", StringComparison.Ordinal))
                {
                    r.Errors.Add(ex.Message);
                }
            }
            if (cards > 0) { r.SkippedUnsupported += cards; r.Warnings.Add($"{cards} kart kaydı desteklenmediği için aktarılmadı."); }
            if (identities > 0) { r.SkippedUnsupported += identities; r.Warnings.Add($"{identities} kimlik kaydı desteklenmediği için aktarılmadı."); }
            if (other > 0) { r.SkippedUnsupported += other; r.Warnings.Add($"{other} bilinmeyen/desteklenmeyen türde kayıt (ör. SSH anahtarı) aktarılmadı."); }
            if (notes > 0) r.Warnings.Add($"{notes} güvenli not, yalnızca not alanı dolu kayıt olarak aktarılacak.");
            if (customFields > 0) r.Warnings.Add($"{customFields} kaydın özel alanları notlara eklendi.");
            if (passkeys > 0) r.Warnings.Add($"{passkeys} kayıttaki passkey (FIDO2) bilgisi desteklenmediği için aktarılmadı.");
            if (history > 0) r.Warnings.Add($"{history} kaydın şifre geçmişi aktarılmadı (yalnızca güncel şifre).");
            if (multiCollection > 0) r.Warnings.Add($"{multiCollection} kayıt birden fazla koleksiyonda; yalnızca ilk koleksiyon klasör olarak kullanıldı.");
        }
        return r;
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static DateTimeOffset? Date(JsonElement e, string name) =>
        DateTimeOffset.TryParse(Str(e, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}

/// <summary>Bitwarden CSV dışa aktarımı (bireysel kasa biçimi).</summary>
public static class BitwardenCsvImporter
{
    public static ImportResult Import(string path) => Parse(ReadLimited(path));

    public static ImportResult Parse(byte[] bytes)
    {
        var r = new ImportResult { Format = ImportFormat.BitwardenCsv };
        var rows = CsvParser.Parse(DecodeText(bytes, r));
        if (rows.Count == 0) throw new CryptonException("CSV dosyası boş.");
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        int Col(string n) => Array.IndexOf(header, n);
        int cName = Col("name"), cType = Col("type"), cFolder = Col("folder"), cFav = Col("favorite"), cNotes = Col("notes"),
            cFields = Col("fields"), cUri = Col("login_uri"), cUser = Col("login_username"), cPass = Col("login_password"), cTotp = Col("login_totp");
        if (cName < 0 || cPass < 0) throw new CryptonException("Bitwarden CSV başlık satırı tanınmadı ('name' ve 'login_password' sütunları gerekli).");
        int unsupported = 0, fieldsCount = 0, notes = 0;
        for (var i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            string Get(int c) => c >= 0 && c < row.Length ? row[c] : "";
            try
            {
                var type = Get(cType).Trim().ToLowerInvariant();
                if (type.Length > 0 && type != "login" && type != "note") { unsupported++; continue; }
                if (type == "note") notes++;
                var e = new ImportedEntry
                {
                    SourceIndex = i,
                    Title = Field(Get(cName), "name", r, i),
                    Username = Field(Get(cUser), "login_username", r, i),
                    Password = Field(Get(cPass), "login_password", r, i),
                    Notes = Field(Get(cNotes), "notes", r, i),
                    Favorite = Get(cFav).Trim() == "1",
                    FolderPath = SplitPath(Get(cFolder)),
                };
                foreach (var u in Get(cUri).Split(new[] { '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    e.Urls.Add(Field(u, "login_uri", r, i));
                var totp = Get(cTotp);
                if (totp.Length > 0) AppendNote(e, "TOTP (Bitwarden'dan aktarıldı)", new[] { ("TOTP", totp) });
                var fields = Get(cFields);
                if (fields.Length > 0)
                {
                    fieldsCount++;
                    AppendNote(e, "Özel alanlar", fields.Split('\n').Select(l =>
                    {
                        var idx = l.IndexOf(':');
                        return idx > 0 ? (l[..idx].Trim(), l[(idx + 1)..].Trim()) : ("Alan", l.Trim());
                    }));
                }
                if (string.IsNullOrWhiteSpace(e.Title)) e.Title = e.Urls.FirstOrDefault() ?? (e.Username.Length > 0 ? e.Username : "(Başlıksız)");
                r.AddFolderPath(e.FolderPath);
                r.Entries.Add(e);
                CheckCount(r);
            }
            catch (CryptonException ex) when (ex.Message.StartsWith("Kayıt", StringComparison.Ordinal))
            {
                r.Errors.Add(ex.Message);
            }
        }
        if (unsupported > 0) { r.SkippedUnsupported += unsupported; r.Warnings.Add($"{unsupported} desteklenmeyen türde kayıt (kart/kimlik vb.) aktarılmadı."); }
        if (notes > 0) r.Warnings.Add($"{notes} güvenli not, yalnızca not alanı dolu kayıt olarak aktarılacak.");
        if (fieldsCount > 0) r.Warnings.Add($"{fieldsCount} kaydın özel alanları notlara eklendi.");
        return r;
    }
}

/// <summary>KeePass 2 XML dışa aktarımı (şifrelenmemiş). DTD ve harici varlık çözümleme kapalıdır.</summary>
public static class KeePassXmlImporter
{
    public static ImportResult Import(string path) => Parse(ReadLimited(path));

    public static XmlReaderSettings SafeSettings => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 0,
        MaxCharactersInDocument = ImportLimits.MaxFileBytes * 2,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    };

    public static ImportResult Parse(byte[] bytes)
    {
        var r = new ImportResult { Format = ImportFormat.KeePassXml };
        XDocument doc;
        try
        {
            using var ms = new MemoryStream(bytes);
            using var reader = XmlReader.Create(ms, SafeSettings);
            doc = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new CryptonException($"XML dosyası okunamadı veya güvenlik nedeniyle reddedildi (satır {ex.LineNumber}).");
        }
        var rootEl = doc.Root;
        if (rootEl == null || rootEl.Name.LocalName != "KeePassFile")
            throw new CryptonException("KeePass 2 XML biçimi tanınmadı (kök öğe 'KeePassFile' değil). KDBX dosyaları desteklenmez; KeePass'ten 'KeePass XML (2.x)' olarak dışa aktarın.");
        var recycleId = rootEl.Element("Meta")?.Element("RecycleBinUUID")?.Value;
        var top = rootEl.Element("Root")?.Element("Group");
        if (top == null) throw new CryptonException("KeePass XML içinde kök grup bulunamadı.");
        var stats = new Stats();
        // En üst grup veritabanının kendisidir; adı klasör olarak kullanılmaz.
        Walk(top, new List<string>(), r, recycleId, stats, isRoot: true);
        if (stats.Recycle > 0) r.Warnings.Add($"Geri Dönüşüm Kutusu'ndaki {stats.Recycle} kayıt aktarılmadı.");
        if (stats.Attachments > 0) r.Warnings.Add($"{stats.Attachments} kayıttaki dosya ekleri desteklenmediği için aktarılmadı.");
        if (stats.History > 0) r.Warnings.Add($"{stats.History} kaydın geçmiş sürümleri aktarılmadı (yalnızca güncel sürüm).");
        if (stats.Custom > 0) r.Warnings.Add($"{stats.Custom} kaydın özel alanları notlara eklendi.");
        r.SkippedUnsupported += stats.Recycle;
        return r;
    }

    private sealed class Stats { public int Recycle, Attachments, History, Custom, Index; }

    private static void Walk(XElement group, List<string> path, ImportResult r, string? recycleId, Stats s, bool isRoot)
    {
        if (path.Count > 32) throw new CryptonException("KeePass XML grup derinliği çok fazla.");
        var uuid = group.Element("UUID")?.Value;
        if (!isRoot && recycleId != null && uuid == recycleId)
        {
            s.Recycle += group.Descendants("Entry").Count(en => en.Parent?.Name.LocalName != "History");
            return;
        }
        var current = isRoot ? path : path.Append(group.Element("Name")?.Value?.Trim() ?? "Grup").ToList();
        if (!isRoot) r.AddFolderPath(current);
        foreach (var en in group.Elements("Entry"))
        {
            s.Index++;
            try
            {
                r.Entries.Add(ParseEntry(en, current, r, s));
                CheckCount(r);
            }
            catch (CryptonException ex) when (ex.Message.StartsWith("Kayıt", StringComparison.Ordinal))
            {
                r.Errors.Add(ex.Message);
            }
        }
        foreach (var sub in group.Elements("Group")) Walk(sub, current, r, recycleId, s, isRoot: false);
    }

    private static ImportedEntry ParseEntry(XElement en, List<string> folder, ImportResult r, Stats s)
    {
        var e = new ImportedEntry { SourceIndex = s.Index, FolderPath = folder.ToList() };
        var extras = new List<(string, string)>();
        foreach (var str in en.Elements("String"))
        {
            var key = str.Element("Key")?.Value ?? "";
            var value = Field(str.Element("Value")?.Value, key, r, s.Index);
            switch (key)
            {
                case "Title": e.Title = value; break;
                case "UserName": e.Username = value; break;
                case "Password": e.Password = value; break;
                case "URL": if (value.Length > 0) e.Urls.Insert(0, value); break;
                case "Notes": e.Notes = value; break;
                default:
                    if ((key.StartsWith("URL", StringComparison.OrdinalIgnoreCase) || key.StartsWith("KP2A_URL", StringComparison.OrdinalIgnoreCase)) && value.Length > 0)
                        e.Urls.Add(value);
                    else if (value.Length > 0) extras.Add((key, value));
                    break;
            }
        }
        if (extras.Count > 0) { s.Custom++; AppendNote(e, "Özel alanlar", extras); }
        if (en.Elements("Binary").Any()) s.Attachments++;
        if (en.Element("History")?.Elements("Entry").Any() == true) s.History++;
        var tags = en.Element("Tags")?.Value;
        if (!string.IsNullOrWhiteSpace(tags))
            e.Tags = tags.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var times = en.Element("Times");
        if (DateTimeOffset.TryParse(times?.Element("CreationTime")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var c)) e.Created = c;
        if (DateTimeOffset.TryParse(times?.Element("LastModificationTime")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var m)) e.Modified = m;
        if (string.IsNullOrWhiteSpace(e.Title)) e.Title = e.Urls.FirstOrDefault() ?? (e.Username.Length > 0 ? e.Username : "(Başlıksız)");
        return e;
    }
}

public enum CsvTarget { Ignore, Title, Username, Password, Url, Notes, Group, Tags, ExtraToNotes }

public sealed class CsvPrepared
{
    public string[] Headers { get; init; } = Array.Empty<string>();
    public List<string[]> Rows { get; init; } = new();
    public char Delimiter { get; init; }
    public List<string> Warnings { get; init; } = new();
}

/// <summary>KeePass CSV (KeePass 2.x / KeePassXC / KeePass 1.x biçimleri) ve sütun eşleme.</summary>
public static class KeePassCsvImporter
{
    public static CsvPrepared Prepare(string path) => PrepareBytes(ReadLimited(path));

    public static CsvPrepared PrepareBytes(byte[] bytes)
    {
        var tmp = new ImportResult();
        var text = DecodeText(bytes, tmp);
        var delimiter = CsvParser.DetectDelimiter(text);
        var rows = CsvParser.Parse(text, delimiter);
        if (rows.Count == 0) throw new CryptonException("CSV dosyası boş.");
        return new CsvPrepared { Headers = rows[0], Rows = rows.Skip(1).ToList(), Delimiter = delimiter, Warnings = tmp.Warnings };
    }

    public static CsvTarget[] GuessMapping(string[] headers) => headers.Select(h =>
    {
        var n = h.Trim().ToLowerInvariant();
        return n switch
        {
            "title" or "account" or "başlık" or "baslik" or "name" => CsvTarget.Title,
            "username" or "user name" or "login name" or "login" or "kullanıcı adı" or "e-mail" or "email" => CsvTarget.Username,
            "password" or "şifre" or "parola" => CsvTarget.Password,
            "url" or "web site" or "website" or "uri" => CsvTarget.Url,
            "notes" or "comments" or "notlar" or "not" => CsvTarget.Notes,
            "group" or "grup" or "folder" or "klasör" => CsvTarget.Group,
            "tags" or "etiketler" => CsvTarget.Tags,
            "icon" or "last modified" or "created" or "creation time" or "last access" or "expires" or "uuid" => CsvTarget.Ignore,
            _ => CsvTarget.ExtraToNotes,
        };
    }).ToArray();

    public static ImportResult Import(CsvPrepared p, CsvTarget[] mapping)
    {
        if (mapping.Length != p.Headers.Length) throw new ArgumentException("Eşleme sütun sayısı uyuşmuyor.");
        if (!mapping.Contains(CsvTarget.Title) && !mapping.Contains(CsvTarget.Password))
            throw new CryptonException("En azından 'Başlık' veya 'Şifre' sütunu eşlenmelidir.");
        var r = new ImportResult { Format = ImportFormat.KeePassCsv };
        r.Warnings.AddRange(p.Warnings);
        var extraUsed = false;
        var ignoredWithData = new HashSet<string>();
        for (var i = 0; i < p.Rows.Count; i++)
        {
            var row = p.Rows[i];
            var index = i + 2;
            try
            {
                var e = new ImportedEntry { SourceIndex = index };
                var extras = new List<(string, string)>();
                if (row.Length > p.Headers.Length) r.Warnings.Add($"Satır {index}: başlıktan fazla sütun var; fazlası notlara eklendi.");
                for (var c = 0; c < row.Length; c++)
                {
                    var v = Field(row[c], c < p.Headers.Length ? p.Headers[c] : $"Sütun {c + 1}", r, index);
                    var target = c < mapping.Length ? mapping[c] : CsvTarget.ExtraToNotes;
                    var header = c < p.Headers.Length ? p.Headers[c] : $"Sütun {c + 1}";
                    switch (target)
                    {
                        case CsvTarget.Title: e.Title = v; break;
                        case CsvTarget.Username: e.Username = v; break;
                        case CsvTarget.Password: e.Password = v; break;
                        case CsvTarget.Url: if (v.Trim().Length > 0) e.Urls.Add(v.Trim()); break;
                        case CsvTarget.Notes: e.Notes = e.Notes.Length > 0 ? e.Notes + "\n" + v : v; break;
                        case CsvTarget.Group:
                            var parts = SplitPath(v.Replace('\\', '/'));
                            // KeePassXC "Root/..." ön ekini atar.
                            if (parts.Count > 1 && parts[0].Equals("Root", StringComparison.OrdinalIgnoreCase)) parts.RemoveAt(0);
                            else if (parts.Count == 1 && parts[0].Equals("Root", StringComparison.OrdinalIgnoreCase)) parts.Clear();
                            e.FolderPath = parts;
                            break;
                        case CsvTarget.Tags:
                            e.Tags = v.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                            break;
                        case CsvTarget.ExtraToNotes: if (v.Length > 0) { extras.Add((header, v)); extraUsed = true; } break;
                        case CsvTarget.Ignore: if (v.Length > 0) ignoredWithData.Add(header); break;
                    }
                }
                AppendNote(e, "Ek alanlar", extras);
                if (string.IsNullOrWhiteSpace(e.Title)) e.Title = e.Urls.FirstOrDefault() ?? (e.Username.Length > 0 ? e.Username : "(Başlıksız)");
                r.AddFolderPath(e.FolderPath);
                r.Entries.Add(e);
                CheckCount(r);
            }
            catch (CryptonException ex) when (ex.Message.StartsWith("Kayıt", StringComparison.Ordinal))
            {
                r.Errors.Add(ex.Message);
            }
        }
        if (extraUsed) r.Warnings.Add("Eşlenmemiş sütunlardaki veriler kayıtların notlarına eklendi.");
        if (ignoredWithData.Count > 0) r.Warnings.Add("Şu sütunlar 'Yoksay' olarak seçildi ve veri içeriyor; aktarılmayacak: " + string.Join(", ", ignoredWithData));
        return r;
    }
}
