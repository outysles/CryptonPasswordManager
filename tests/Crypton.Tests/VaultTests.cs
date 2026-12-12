using Crypton.Core.Crypto;
using Crypton.Core.Model;
using Crypton.Core.Services;
using Crypton.Core.Storage;
using Crypton.Core.Vault;

namespace Crypton.Tests;

public class VaultTests
{
    private static VaultSession NewVaultWithSample(string path)
    {
        var s = VaultSession.Create(path, T.Pw(T.Master), T.Fast);
        var d = s.Data.Clone();
        var folder = new VaultFolder { Name = "GizliKlasörAdı-Örnek" };
        d.Folders.Add(folder);
        d.Entries.Add(new VaultEntry
        {
            FolderId = folder.Id,
            Title = "ÖrnekBankaBaşlık",
            Username = "ornek.kullanici@example.com",
            Password = "ÖrnekŞifre-Zx9!Qw7#",
            Urls = { "https://ornek-banka.example/giris" },
            Notes = "Çok satırlı\nörnek not ğüşiöç",
        });
        s.Save(d);
        return s;
    }

    [Fact]
    public void CorrectPassword_Opens_And_WrongPassword_IsRejected()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();

        using (var s = VaultSession.Open(path, T.Pw(T.Master)))
            Assert.Equal("ÖrnekŞifre-Zx9!Qw7#", s.Data.Entries.Single().Password);

        Assert.Throws<WrongPasswordException>(() => VaultSession.Open(path, T.Pw("yanlis-parola")));
        Assert.Throws<WrongPasswordException>(() => VaultSession.Open(path, T.Pw(T.Master + " ")));
    }

    [Fact]
    public void FileContainsNoPlaintext_ForPasswordUrlFolderUsernameNotes()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        var bytes = File.ReadAllBytes(path);
        foreach (var secret in new[] { "ÖrnekŞifre-Zx9!Qw7#", "ornek-banka.example", "GizliKlasörAdı-Örnek", "ornek.kullanici", "ÖrnekBankaBaşlık", "örnek not", T.Master })
            Assert.False(T.Contains(bytes, secret), $"Açık metin bulundu: {secret}");
    }

    [Theory]
    [InlineData(200)]   // şifreli metin
    [InlineData(-5)]    // içerik etiketi
    [InlineData(105)]   // içerik nonce'u
    public void TamperedCiphertext_IsRejected_WithoutPartialContent(int offset)
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        var bytes = File.ReadAllBytes(path);
        var i = offset >= 0 ? offset : bytes.Length + offset;
        bytes[i] ^= 0x01;
        File.WriteAllBytes(path, bytes);
        Assert.Throws<VaultIntegrityException>(() => VaultSession.Open(path, T.Pw(T.Master)));
    }

    [Theory]
    [InlineData(30)]  // salt
    [InlineData(60)]  // sarmalanmış anahtar
    [InlineData(45)]  // sarmalama nonce'u
    public void TamperedHeader_IsRejected(int offset)
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        var bytes = File.ReadAllBytes(path);
        bytes[offset] ^= 0x01;
        File.WriteAllBytes(path, bytes);
        Assert.ThrowsAny<CryptonException>(() => VaultSession.Open(path, T.Pw(T.Master)));
    }

    [Fact]
    public void KdfParameters_OutOfBounds_AreRejected_BeforeDerivation()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        var bytes = File.ReadAllBytes(path);
        BitConverter.GetBytes((uint)1).CopyTo(bytes, 12);            // 1 KiB bellek
        Assert.Throws<VaultFormatException>(() => VaultFile.ParseHeader(bytes, out _));
        BitConverter.GetBytes((uint)(64 * 1024 * 1024)).CopyTo(bytes, 12); // 64 GiB bellek
        Assert.Throws<VaultFormatException>(() => VaultFile.ParseHeader(bytes, out _));
        BitConverter.GetBytes((uint)(64 * 1024)).CopyTo(bytes, 12);
        BitConverter.GetBytes((uint)1000).CopyTo(bytes, 16);          // 1000 geçiş
        Assert.Throws<VaultFormatException>(() => VaultFile.ParseHeader(bytes, out _));
    }

    [Fact]
    public void ModifiedKdfField_WithinBounds_StillFailsAuthentication()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        var bytes = File.ReadAllBytes(path);
        BitConverter.GetBytes(KdfParameters.MinIterations + 1).CopyTo(bytes, 16);
        File.WriteAllBytes(path, bytes);
        Assert.Throws<WrongPasswordException>(() => VaultSession.Open(path, T.Pw(T.Master)));
    }

    [Fact]
    public void TruncatedFile_IsRejected()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length - 10)]);
        Assert.Throws<VaultFormatException>(() => VaultSession.Open(path, T.Pw(T.Master)));
    }

    [Fact]
    public void ChangePassword_NewWorks_OldRejected()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        using (var s = NewVaultWithSample(path))
        {
            Assert.Throws<WrongPasswordException>(() => s.ChangePassword(T.Pw("yanlis"), T.Pw("Yeni-Parola-Örnek-42"), T.Fast));
            s.ChangePassword(T.Pw(T.Master), T.Pw("Yeni-Parola-Örnek-42"), T.Fast);
            // Değişiklikten sonraki kayıt yeni anahtarla yapılır
            var d = s.Data.Clone();
            d.Entries[0].Title = "Güncellendi";
            s.Save(d);
        }
        Assert.Throws<WrongPasswordException>(() => VaultSession.Open(path, T.Pw(T.Master)));
        using var s2 = VaultSession.Open(path, T.Pw("Yeni-Parola-Örnek-42"));
        Assert.Equal("Güncellendi", s2.Data.Entries.Single().Title);
        // Değişiklikten sonra oluşan önceki sürüm dosyası da eski parolayla açılmamalı
        Assert.Throws<WrongPasswordException>(() => VaultSession.Open(path + ".prev", T.Pw(T.Master)));
    }

    [Fact]
    public void CrashDuringSave_PreservesPreviousIntactVault()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        using var s = NewVaultWithSample(path);
        var before = File.ReadAllBytes(path);
        var d = s.Data.Clone();
        d.Entries[0].Title = "Kaydedilmemeli";
        VaultFile.BeforeReplaceHook = _ => throw new IOException("benzetilmiş çökme");
        try
        {
            Assert.Throws<IOException>(() => s.Save(d));
        }
        finally
        {
            VaultFile.BeforeReplaceHook = null;
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal("ÖrnekBankaBaşlık", s.Data.Entries[0].Title); // bellek de eski hâlinde
        using var reopened = VaultSession.Open(path, T.Pw(T.Master));
        Assert.Equal("ÖrnekBankaBaşlık", reopened.Data.Entries[0].Title);
    }

    [Fact]
    public void LeftoverPartialTempFile_DoesNotAffectVault()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        File.WriteAllBytes(path + ".tmp", new byte[] { 1, 2, 3 }); // yarım kalmış yazma
        using var s = VaultSession.Open(path, T.Pw(T.Master));
        s.Save(s.Data.Clone());
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void EachSave_UsesFreshNonce()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        using var s = NewVaultWithSample(path);
        var n1 = File.ReadAllBytes(path)[100..112];
        s.Save(s.Data.Clone());
        var n2 = File.ReadAllBytes(path)[100..112];
        Assert.NotEqual(n1, n2);
    }

    [Fact]
    public void Create_DoesNotOverwriteExistingVault()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        NewVaultWithSample(path).Dispose();
        Assert.Throws<CryptonException>(() => VaultSession.Create(path, T.Pw("baska"), T.Fast));
        using var s = VaultSession.Open(path, T.Pw(T.Master));
        Assert.Single(s.Data.Entries);
    }

    [Fact]
    public async Task FailedMutation_LeavesDiskAndMemoryUnchanged()
    {
        using var dir = new TempDir();
        var path = dir.File("v.cpv");
        using var s = NewVaultWithSample(path);
        var svc = new LocalVaultService(s);
        var before = File.ReadAllBytes(path);
        await Assert.ThrowsAsync<CryptonException>(() => svc.SaveEntryAsync(new VaultEntry { Title = "" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.MutateAsync(d =>
        {
            d.Entries.Clear();
            throw new InvalidOperationException("içe aktarma hatası benzetimi");
        }));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Single(s.Data.Entries);
    }

    [Fact]
    public async Task FolderOperations_SubfoldersAndDeleteWithEntries()
    {
        using var dir = new TempDir();
        using var s = VaultSession.Create(dir.File("v.cpv"), T.Pw(T.Master), T.Fast);
        var svc = new LocalVaultService(s);
        var a = new VaultFolder { Name = "İş" };
        await svc.SaveFolderAsync(a);
        var b = new VaultFolder { Name = "Banka", ParentId = a.Id };
        await svc.SaveFolderAsync(b);
        await svc.SaveEntryAsync(new VaultEntry { Title = "Örnek", FolderId = b.Id });
        await Assert.ThrowsAsync<CryptonException>(() => svc.SaveFolderAsync(new VaultFolder { Id = a.Id, Name = "İş", ParentId = b.Id }));
        await svc.SaveFolderAsync(new VaultFolder { Id = b.Id, Name = "Bankalar", ParentId = a.Id });
        Assert.Equal("İş/Bankalar", s.Data.GetFolderPath(b.Id));
        await svc.DeleteFolderAsync(a.Id);
        Assert.All(s.Data.Folders, f => Assert.True(f.IsDeleted));
        Assert.All(s.Data.Entries, e => Assert.True(e.IsDeleted));
    }

    [Fact]
    public async Task Trash_FolderDelete_RestoresWholeBatch_AndLogsSummary()
    {
        using var dir = new TempDir();
        using var s = VaultSession.Create(dir.File("v.cpv"), T.Pw(T.Master), T.Fast);
        var log = new Crypton.Core.Security.SecurityLog(dir.File("security.log"));
        var svc = new LocalVaultService(s, null, new AppSettings(), log);
        var a = new VaultFolder { Name = "İş" };
        await svc.SaveFolderAsync(a);
        var b = new VaultFolder { Name = "Banka", ParentId = a.Id };
        await svc.SaveFolderAsync(b);
        var e1 = new VaultEntry { Title = "Örnek 1", FolderId = a.Id };
        var e2 = new VaultEntry { Title = "Örnek 2", FolderId = b.Id };
        await svc.SaveEntryAsync(e1);
        await svc.SaveEntryAsync(e2);

        await svc.DeleteFolderAsync(a.Id);
        var deletionId = s.Data.Folders.Single(f => f.Id == a.Id).DeletionId!.Value;
        Assert.All(s.Data.Entries, e => Assert.Equal(deletionId, e.DeletionId));
        await Assert.ThrowsAsync<CryptonException>(() => svc.SaveEntryAsync(new VaultEntry { Id = e1.Id, Title = "değişmemeli" }));

        await svc.RestoreAsync(deletionId);
        Assert.All(s.Data.Folders, f => Assert.False(f.IsDeleted));
        Assert.All(s.Data.Entries, e => Assert.False(e.IsDeleted));
        Assert.Equal("İş/Banka", s.Data.GetFolderPath(s.Data.Entries.Single(e => e.Id == e2.Id).FolderId));

        var events = log.ReadAll();
        var del = Assert.Single(events, x => x.Type == Crypton.Core.Security.SecurityEventType.ItemDeleted);
        Assert.Contains("2 klasör ve 2 kayıt", del.Detail);
        Assert.DoesNotContain("Örnek", del.Detail); // kayıt içeriği (başlık) düz metin günlüğe yazılmaz
        Assert.Single(events, x => x.Type == Crypton.Core.Security.SecurityEventType.ItemRestored);
    }

    [Fact]
    public async Task Trash_EntryWhoseFolderIsStillDeleted_RestoresToRoot()
    {
        using var dir = new TempDir();
        using var s = VaultSession.Create(dir.File("v.cpv"), T.Pw(T.Master), T.Fast);
        var svc = new LocalVaultService(s);
        var a = new VaultFolder { Name = "A" };
        await svc.SaveFolderAsync(a);
        var e = new VaultEntry { Title = "Örnek", FolderId = a.Id };
        await svc.SaveEntryAsync(e);
        await svc.DeleteEntryAsync(e.Id);
        var entryDeletion = s.Data.Entries[0].DeletionId!.Value;
        await svc.DeleteFolderAsync(a.Id);
        await svc.RestoreAsync(entryDeletion);
        var restored = s.Data.Entries.Single();
        Assert.False(restored.IsDeleted);
        Assert.Null(restored.FolderId);
        Assert.True(s.Data.Folders.Single().IsDeleted);
    }

    [Fact]
    public async Task Trash_ItemsOlderThan30Days_ArePurged_YoungerKept()
    {
        using var dir = new TempDir();
        using var s = VaultSession.Create(dir.File("v.cpv"), T.Pw(T.Master), T.Fast);
        var now = DateTimeOffset.UtcNow;
        var svc = new LocalVaultService(s) { Clock = () => now };
        var old = new VaultEntry { Title = "Eski" };
        var recent = new VaultEntry { Title = "Yeni" };
        await svc.SaveEntryAsync(old);
        await svc.SaveEntryAsync(recent);
        await svc.DeleteEntryAsync(old.Id);
        now = now.AddDays(20);
        await svc.DeleteEntryAsync(recent.Id);
        now = now.AddDays(10).AddHours(1); // "Eski" 30 gün 1 saat, "Yeni" 10 gün 1 saat
        await svc.PurgeExpiredNowAsync();
        Assert.DoesNotContain(s.Data.Entries, x => x.Id == old.Id);
        Assert.Contains(s.Data.Entries, x => x.Id == recent.Id && x.IsDeleted);
        // diske de yansıdı
        using var reopened = VaultSession.Open(s.FilePath, T.Pw(T.Master));
        Assert.Single(reopened.Data.Entries);
    }

    [Fact]
    public async Task Trash_ManualPurge_RemovesOnlyThatBatch()
    {
        using var dir = new TempDir();
        using var s = VaultSession.Create(dir.File("v.cpv"), T.Pw(T.Master), T.Fast);
        var svc = new LocalVaultService(s);
        var x = new VaultEntry { Title = "X" };
        var y = new VaultEntry { Title = "Y" };
        await svc.SaveEntryAsync(x);
        await svc.SaveEntryAsync(y);
        await svc.DeleteEntryAsync(x.Id);
        await svc.DeleteEntryAsync(y.Id);
        await svc.PurgeAsync(s.Data.Entries.Single(e => e.Id == x.Id).DeletionId);
        Assert.Single(s.Data.Entries);
        await svc.PurgeAsync(null);
        Assert.Empty(s.Data.Entries);
    }

    [Fact]
    public void BackupRestore_RestoresVerifiedBackup_AndBacksUpCurrent()
    {
        using var dir = new TempDir();
        var paths = new AppPaths(dir.Path);
        var backups = new BackupService(paths);
        using (var s = NewVaultWithSample(paths.VaultFile)) { }
        var manual = dir.File("elle-yedek.cpv");
        backups.CreateManual(manual);
        Assert.False(T.Contains(File.ReadAllBytes(manual), "ÖrnekŞifre-Zx9!Qw7#"));

        using (var s = VaultSession.Open(paths.VaultFile, T.Pw(T.Master)))
        {
            var d = s.Data.Clone();
            d.Entries.Clear();
            s.Save(d);
        }

        // Yanlış parolayla geri yükleme: mevcut kasa değişmez
        var current = File.ReadAllBytes(paths.VaultFile);
        Assert.Throws<WrongPasswordException>(() => backups.Restore(manual, T.Pw("yanlis"), 5));
        Assert.Equal(current, File.ReadAllBytes(paths.VaultFile));

        // Bozuk yedek: mevcut kasa değişmez
        var corrupt = dir.File("bozuk.cpv");
        var cb = File.ReadAllBytes(manual);
        cb[^3] ^= 0xFF;
        File.WriteAllBytes(corrupt, cb);
        Assert.Throws<VaultIntegrityException>(() => backups.Restore(corrupt, T.Pw(T.Master), 5));
        Assert.Equal(current, File.ReadAllBytes(paths.VaultFile));

        backups.Restore(manual, T.Pw(T.Master), 5);
        using var restored = VaultSession.Open(paths.VaultFile, T.Pw(T.Master));
        Assert.Single(restored.Data.Entries);
        Assert.Contains(backups.List(), b => b.Kind == "prerestore");
    }

    [Fact]
    public void AutoBackups_AreRotated()
    {
        using var dir = new TempDir();
        var paths = new AppPaths(dir.Path);
        NewVaultWithSample(paths.VaultFile).Dispose();
        var backups = new BackupService(paths);
        for (var i = 0; i < 6; i++) { backups.CreateAutomatic("auto", 3); Thread.Sleep(5); }
        Assert.Equal(3, backups.List().Count(b => b.Kind == "auto"));
    }

    [Fact]
    public void OlderVaultContent_WithDevicesAndDeletedBy_StillLoads()
    {
        var json = """
        {"schemaVersion":1,"revision":7,
         "folders":[{"id":"11111111-1111-1111-1111-111111111111","parentId":null,"name":"İş","deletedAt":null,"deletedBy":null,"deletionId":null}],
         "entries":[{"id":"22222222-2222-2222-2222-222222222222","folderId":"11111111-1111-1111-1111-111111111111","title":"Örnek","username":"u","password":"p",
                     "urls":[],"notes":"","tags":[],"favorite":false,"created":"2026-01-01T00:00:00+00:00","modified":"2026-01-01T00:00:00+00:00",
                     "deletedAt":"2026-12-01T00:00:00+00:00","deletedBy":"Eski-Laptop","deletionId":"33333333-3333-3333-3333-333333333333"}],
         "devices":[{"id":"44444444-4444-4444-4444-444444444444","name":"Eski-Masaustu","certificateFingerprint":"AB","revoked":false}]}
        """;
        var d = VaultJson.Deserialize(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Equal(7, d.Revision);
        Assert.Single(d.Folders);
        Assert.True(d.Entries.Single().IsDeleted);
        Assert.DoesNotContain("devices", System.Text.Encoding.UTF8.GetString(VaultJson.Serialize(d)));
    }

    [Fact]
    public void Calibrate_ReturnsParametersWithinBounds()
    {
        var p = Argon2.Calibrate(TimeSpan.FromMilliseconds(200));
        Assert.True(p.IsWithinBounds);
        Assert.True(p.MemoryKiB >= 64 * 1024);
    }
}
