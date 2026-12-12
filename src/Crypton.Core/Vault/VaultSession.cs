using Crypton.Core.Crypto;
using Crypton.Core.Model;

namespace Crypton.Core.Vault;

/// <summary>
/// Açık (kilidi çözülmüş) kasa. Bellekte yalnızca veri anahtarını tutar; ana parola ve
/// paroladan türetilen anahtar işlem bittikten hemen sonra temizlenir.
/// </summary>
public sealed class VaultSession : IDisposable
{
    private SecretBuffer? _dataKey;
    private VaultFile.Header _header;

    public string FilePath { get; }
    public VaultData Data { get; private set; }
    public KdfParameters Kdf => _header.Kdf;

    private VaultSession(string path, VaultFile.Header header, SecretBuffer key, VaultData data)
    {
        FilePath = path;
        _header = header;
        _dataKey = key;
        Data = data;
    }

    public static VaultSession Create(string path, ReadOnlySpan<byte> passwordUtf8, KdfParameters kdf)
    {
        if (File.Exists(path)) throw new CryptonException("Bu konumda zaten bir kasa var; üzerine yazılmadı.");
        var key = SecretBuffer.Random(Argon2.KeySize);
        try
        {
            var header = VaultFile.WrapDataKey(passwordUtf8, kdf, key.Span);
            var s = new VaultSession(path, header, key, new VaultData());
            s.Save(s.Data);
            return s;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public static VaultSession Open(string path, ReadOnlySpan<byte> passwordUtf8)
    {
        if (!File.Exists(path))
        {
            if (File.Exists(path + ".prev"))
                throw new CryptonException("Kasa dosyası bulunamadı ancak önceki sürüm (.prev) mevcut. Yedekten geri yükleyebilirsiniz.");
            throw new CryptonException("Kasa dosyası bulunamadı.");
        }
        var file = File.ReadAllBytes(path);
        return OpenBytes(path, file, passwordUtf8);
    }

    /// <summary>Dosya baytlarını parolayla doğrular ve çözer (yedek doğrulaması için de kullanılır).</summary>
    public static VaultSession OpenBytes(string path, byte[] file, ReadOnlySpan<byte> passwordUtf8)
    {
        var header = VaultFile.ParseHeader(file, out _);
        var key = VaultFile.UnwrapDataKey(header, passwordUtf8);
        try
        {
            using var plain = VaultFile.Decrypt(file, key.Span);
            var data = VaultJson.Deserialize(plain.Span);
            return new VaultSession(path, header, key, data);
        }
        catch (System.Text.Json.JsonException)
        {
            key.Dispose();
            throw new VaultFormatException("Kasa içeriği çözüldü ancak okunamadı.");
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private SecretBuffer Key => _dataKey ?? throw new CryptonException("Kasa kilitli.");

    /// <summary>
    /// Verilen içeriği şifreleyip atomik olarak kaydeder; başarılı olursa bellekteki veriyi değiştirir.
    /// Başarısızlıkta hem disk hem bellek önceki hâlinde kalır.
    /// </summary>
    public void Save(VaultData candidate)
    {
        var key = Key;
        var plain = VaultJson.Serialize(candidate);
        try
        {
            var file = VaultFile.Encrypt(_header, key.Span, plain);
            VaultFile.WriteAtomic(FilePath, file, written =>
            {
                using var check = VaultFile.Decrypt(written, key.Span);
            });
            Data = candidate;
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// Ana parolayı değiştirir: yeni salt ve yeni rastgele veri anahtarı üretilir, kasa yeniden şifrelenir.
    /// Eski yedekler ve önceden kopyalanmış kasa dosyaları eski parolayla açılmaya devam eder.
    /// </summary>
    public void ChangePassword(ReadOnlySpan<byte> currentPasswordUtf8, ReadOnlySpan<byte> newPasswordUtf8, KdfParameters newKdf)
    {
        var current = File.ReadAllBytes(FilePath);
        var h = VaultFile.ParseHeader(current, out _);
        using (VaultFile.UnwrapDataKey(h, currentPasswordUtf8)) { } // mevcut parola doğrulaması

        var newKey = SecretBuffer.Random(Argon2.KeySize);
        var newHeader = VaultFile.WrapDataKey(newPasswordUtf8, newKdf, newKey.Span);
        var plain = VaultJson.Serialize(Data);
        try
        {
            var file = VaultFile.Encrypt(newHeader, newKey.Span, plain);
            VaultFile.WriteAtomic(FilePath, file, written =>
            {
                using var check = VaultFile.Decrypt(written, newKey.Span);
            });
            // .prev dosyası eski parolayla şifreli; parola değişince geride bırakmıyoruz.
            try { File.Delete(FilePath + ".prev"); } catch { }
        }
        catch
        {
            newKey.Dispose();
            throw;
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain);
        }
        _dataKey?.Dispose();
        _dataKey = newKey;
        _header = newHeader;
    }

    public bool IsOpen => _dataKey != null;

    public void Dispose()
    {
        _dataKey?.Dispose();
        _dataKey = null;
        Data = new VaultData();
    }
}
