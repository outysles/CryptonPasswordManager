using System.Text;
using Crypton.Core.Import;
using Crypton.Core.Model;

namespace Crypton.Tests;

public class ImportTests
{
    private static byte[] U8(string s) => Encoding.UTF8.GetBytes(s);

    private const string BitwardenJson = """
    {
      "encrypted": false,
      "folders": [
        { "id": "f1", "name": "İş/Bankalar" },
        { "id": "f2", "name": "Kişisel" }
      ],
      "items": [
        { "id": "1", "folderId": "f1", "type": 1, "name": "Örnek Banka Şube", "notes": "Satır 1\nSatır 2 \"tırnaklı\"\nğüşıöçĞÜŞİÖÇ",
          "favorite": true,
          "fields": [ { "name": "Müşteri No", "value": "12345", "type": 0 } ],
          "login": { "uris": [ { "uri": "https://banka.example" }, { "uri": "https://mobil.banka.example" } ],
                     "username": "çağrı@example.com", "password": "Örn3k-Şifre!", "totp": null },
          "creationDate": "2024-01-02T03:04:05Z", "revisionDate": "2025-01-02T03:04:05Z" },
        { "id": "2", "folderId": "f2", "type": 2, "name": "Güvenli Not", "notes": "Gizli not içeriği" },
        { "id": "3", "folderId": null, "type": 3, "name": "Kart", "card": { "number": "4111111111111111" } },
        { "id": "4", "folderId": null, "type": 4, "name": "Kimlik", "identity": {} },
        { "id": "5", "folderId": "f1", "type": 1, "name": "Örnek Banka Şube",
          "login": { "username": "çağrı@example.com", "password": "farkli" } }
      ]
    }
    """;

    [Fact]
    public void BitwardenJson_TurkishMultilineNestedFolders_UnsupportedReported()
    {
        var r = BitwardenJsonImporter.Parse(U8(BitwardenJson));
        Assert.Equal(3, r.Entries.Count);
        var e = r.Entries[0];
        Assert.Equal("Örnek Banka Şube", e.Title);
        Assert.Equal("çağrı@example.com", e.Username);
        Assert.Equal("Örn3k-Şifre!", e.Password);
        Assert.Equal(new[] { "İş", "Bankalar" }, e.FolderPath);
        Assert.Equal(2, e.Urls.Count);
        Assert.Contains("Satır 2 \"tırnaklı\"\nğüşıöçĞÜŞİÖÇ", e.Notes);
        Assert.Contains("Müşteri No: 12345", e.Notes);
        Assert.True(e.Favorite);
        Assert.Equal(2, r.SkippedUnsupported);
        Assert.Contains(r.Warnings, w => w.Contains("kart"));
        Assert.Contains(r.Warnings, w => w.Contains("kimlik"));
    }

    [Fact]
    public void BitwardenJson_Encrypted_IsRejectedClearly()
    {
        var ex = Assert.Throws<CryptonException>(() => BitwardenJsonImporter.Parse(U8("""{"encrypted": true, "encKeyValidation_DO_NOT_EDIT": "x", "data": "y"}""")));
        Assert.Contains("şifreli", ex.Message);
    }

    [Fact]
    public void CorruptFiles_AreRejected()
    {
        Assert.Throws<CryptonException>(() => BitwardenJsonImporter.Parse(U8("{ \"items\": [ { \"type\": 1, ")));
        Assert.Throws<CryptonException>(() => BitwardenCsvImporter.Parse(U8("name,login_password\n\"kapanmayan,tırnak\n")));
        Assert.Throws<CryptonException>(() => KeePassXmlImporter.Parse(U8("<KeePassFile><Root><Group>")));
        Assert.Throws<CryptonException>(() => KeePassXmlImporter.Parse(U8("<baska/>")));
        Assert.Throws<CryptonException>(() => BitwardenCsvImporter.Parse(U8("a,b,c\n1,2,3\n")));
    }

    [Fact]
    public void BitwardenCsv_QuotesMultilineAndFolders()
    {
        var csv = "folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp\r\n" +
                  "İş/Alt,1,login,\"Başlık, virgüllü\",\"Not satır 1\r\nNot \"\"satır\"\" 2\",,0,https://a.example,kullanıcı,\"p,a\"\"ss\",\r\n" +
                  ",,note,Sadece Not,içerik,,0,,,,\r\n" +
                  ",,card,Kart,,,0,,,,\r\n";
        var r = BitwardenCsvImporter.Parse(Encoding.UTF8.GetPreamble().Concat(U8(csv)).ToArray());
        Assert.Equal(2, r.Entries.Count);
        Assert.Equal("Başlık, virgüllü", r.Entries[0].Title);
        Assert.Equal("Not satır 1\r\nNot \"satır\" 2", r.Entries[0].Notes);
        Assert.Equal("p,a\"ss", r.Entries[0].Password);
        Assert.Equal(new[] { "İş", "Alt" }, r.Entries[0].FolderPath);
        Assert.Equal(1, r.SkippedUnsupported);
    }

    private const string KeePassXml = """
    <?xml version="1.0" encoding="utf-8" standalone="yes"?>
    <KeePassFile>
      <Meta><RecycleBinUUID>REC</RecycleBinUUID></Meta>
      <Root>
        <Group><UUID>ROOT</UUID><Name>Veritabanı</Name>
          <Entry><String><Key>Title</Key><Value>Kök Kayıt</Value></String><String><Key>Password</Key><Value>kök</Value></String></Entry>
          <Group><UUID>G1</UUID><Name>Eğlence</Name>
            <Group><UUID>G2</UUID><Name>Oyunlar ÇĞ</Name>
              <Entry>
                <String><Key>Title</Key><Value>Örnek Oyun</Value></String>
                <String><Key>UserName</Key><Value>oyuncu</Value></String>
                <String><Key>Password</Key><Value ProtectedInMemory="True">P@ss&lt;&gt;&amp;ş</Value></String>
                <String><Key>URL</Key><Value>https://oyun.example</Value></String>
                <String><Key>Notes</Key><Value>Birinci satır
    İkinci satır</Value></String>
                <String><Key>Güvenlik sorusu</Key><Value>cevap</Value></String>
                <Binary><Key>ek.txt</Key><Value Ref="0"/></Binary>
                <Tags>oyun;eğlence</Tags>
                <History><Entry><String><Key>Password</Key><Value>eski</Value></String></Entry></History>
              </Entry>
            </Group>
          </Group>
          <Group><UUID>REC</UUID><Name>Geri Dönüşüm Kutusu</Name>
            <Entry><String><Key>Title</Key><Value>Silinmiş</Value></String></Entry>
          </Group>
        </Group>
      </Root>
    </KeePassFile>
    """;

    [Fact]
    public void KeePassXml_SubfoldersTurkishMultiline_RecycleBinAndAttachmentsReported()
    {
        var r = KeePassXmlImporter.Parse(U8(KeePassXml));
        Assert.Equal(2, r.Entries.Count);
        var e = r.Entries.Single(x => x.Title == "Örnek Oyun");
        Assert.Equal(new[] { "Eğlence", "Oyunlar ÇĞ" }, e.FolderPath);
        Assert.Equal("P@ss<>&ş", e.Password);
        Assert.Contains("İkinci satır", e.Notes);
        Assert.Contains("Güvenlik sorusu: cevap", e.Notes);
        Assert.Equal(new[] { "oyun", "eğlence" }, e.Tags);
        Assert.Empty(r.Entries.Single(x => x.Title == "Kök Kayıt").FolderPath);
        Assert.Contains(r.Warnings, w => w.Contains("Geri Dönüşüm"));
        Assert.Contains(r.Warnings, w => w.Contains("ekleri"));
        Assert.Contains(r.Warnings, w => w.Contains("geçmiş"));
    }

    [Fact]
    public void KeePassXml_DtdAndExternalEntities_AreRejected()
    {
        var xxe = """
        <?xml version="1.0"?>
        <!DOCTYPE KeePassFile [ <!ENTITY xxe SYSTEM "file:///c:/windows/win.ini"> ]>
        <KeePassFile><Root><Group><Name>a</Name><Entry><String><Key>Title</Key><Value>&xxe;</Value></String></Entry></Group></Root></KeePassFile>
        """;
        Assert.Throws<CryptonException>(() => KeePassXmlImporter.Parse(U8(xxe)));
        var bomb = """
        <?xml version="1.0"?>
        <!DOCTYPE lolz [ <!ENTITY lol "lol"><!ENTITY lol2 "&lol;&lol;&lol;"> ]>
        <KeePassFile>&lol2;</KeePassFile>
        """;
        Assert.Throws<CryptonException>(() => KeePassXmlImporter.Parse(U8(bomb)));
    }

    [Fact]
    public void KeePassCsv_SemicolonDelimiter_MappingAndExtraColumns()
    {
        var csv = "\"Group\";\"Title\";\"Username\";\"Password\";\"URL\";\"Notes\";\"Özel\"\n" +
                  "\"Root/İş/Proje\";\"Sunucu ğ\";\"yönetici\";\"a;b\"\"c\";\"https://s.example\";\"satır1\nsatır2\";\"ek değer\"\n";
        var p = KeePassCsvImporter.PrepareBytes(U8(csv));
        Assert.Equal(';', p.Delimiter);
        var map = KeePassCsvImporter.GuessMapping(p.Headers);
        Assert.Equal(CsvTarget.Group, map[0]);
        Assert.Equal(CsvTarget.ExtraToNotes, map[6]);
        var r = KeePassCsvImporter.Import(p, map);
        var e = r.Entries.Single();
        Assert.Equal(new[] { "İş", "Proje" }, e.FolderPath);
        Assert.Equal("a;b\"c", e.Password);
        Assert.Contains("satır1\nsatır2", e.Notes);
        Assert.Contains("Özel: ek değer", e.Notes);
    }

    [Fact]
    public void KeePassCsv_TabDelimiter_Windows1254Fallback()
    {
        var enc = CodePagesEncodingProviderHelper.Get1254();
        var bytes = enc.GetBytes("Account\tLogin Name\tPassword\tWeb Site\tComments\nŞirket\tçalışan\tşifre\twww.s.example\tnot\n");
        var p = KeePassCsvImporter.PrepareBytes(bytes);
        Assert.Equal('\t', p.Delimiter);
        var r = KeePassCsvImporter.Import(p, KeePassCsvImporter.GuessMapping(p.Headers));
        Assert.Equal("Şirket", r.Entries.Single().Title);
        Assert.Equal("çalışan", r.Entries.Single().Username);
        Assert.Contains(r.Warnings, w => w.Contains("1254"));
    }

    [Fact]
    public void Duplicates_SkipCreateUpdate()
    {
        var data = new VaultData();
        var r = BitwardenJsonImporter.Parse(U8(BitwardenJson));

        var preview = ImportPlanner.Preview(data, r);
        Assert.Single(preview.Duplicates); // dosya içinde yinelenen
        Assert.Equal(3, preview.NewFolders); // İş, İş/Bankalar, Kişisel

        var skip = data.Clone();
        var s1 = ImportPlanner.Apply(skip, r, DuplicateMode.Skip);
        Assert.Equal(2, s1.Added);
        Assert.Equal(1, s1.Skipped);
        Assert.Equal(3, skip.Folders.Count);
        Assert.Equal("İş/Bankalar", skip.GetFolderPath(skip.Entries[0].FolderId));

        // İkinci içe aktarma: hepsi yinelenen
        var again = ImportPlanner.Preview(skip, r);
        Assert.Equal(3, again.Duplicates.Count);
        var sep = skip.Clone();
        var s2 = ImportPlanner.Apply(sep, r, DuplicateMode.CreateSeparate);
        Assert.Equal(3, s2.Added);
        Assert.Equal(0, s2.FoldersCreated);

        var upd = skip.Clone();
        var s3 = ImportPlanner.Apply(upd, r, DuplicateMode.Update);
        Assert.Equal(3, s3.Updated);
        Assert.Equal(2, upd.Entries.Count);
        Assert.Equal("farkli", upd.Entries.Single(x => x.Title == "Örnek Banka Şube").Password);
    }

    [Fact]
    public void Limits_FieldTooLong_IsReportedNotTruncatedSilently()
    {
        var longPw = new string('x', ImportLimits.MaxFieldChars + 1);
        var json = "{\"items\":[{\"type\":1,\"name\":\"a\",\"login\":{\"password\":\"" + longPw + "\"}},{\"type\":1,\"name\":\"b\"}]}";
        var r = BitwardenJsonImporter.Parse(U8(json));
        Assert.Single(r.Entries);
        Assert.Single(r.Errors);
    }
}

internal static class CodePagesEncodingProviderHelper
{
    public static Encoding Get1254()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1254);
    }
}
