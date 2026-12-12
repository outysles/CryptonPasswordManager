using System.Buffers.Binary;
using System.Security.Cryptography;
using Crypton.Core.Crypto;
using Crypton.Core.Model;

namespace Crypton.Core.Vault;

/// <summary>
/// Kasa dosya biçimi, sürüm 1 (tüm tamsayılar little-endian):
///
///   0   magic "CRYPTNV1"                 8
///   8   biçim sürümü (u16) = 1           2
///   10  KDF kimliği (u16) = 1 Argon2id   2
///   12  bellek KiB (u32)                 4
///   16  geçiş sayısı (u32)               4
///   20  paralellik (u32)                 4
///   24  salt                             16
///   40  sarmalama nonce'u                12
///   52  sarmalanmış veri anahtarı+etiket 48   (AES-256-GCM, AAD = bayt 0..52)
///   100 içerik nonce'u                   12
///   112 şifreli metin uzunluğu (u32)     4
///   116 şifreli metin + 16 bayt etiket        (AES-256-GCM, AAD = bayt 0..116)
///
/// Başlığın tamamı içerik şifrelemesine ek doğrulanmış veri (AAD) olarak bağlıdır;
/// KDF parametreleri, salt ve sürüm alanları ayrıca anahtar sarmalamasına bağlıdır.
/// </summary>
public static class VaultFile
{
    public static ReadOnlySpan<byte> Magic => "CRYPTNV1"u8;
    public const ushort FormatVersion = 1;
    public const ushort KdfArgon2id = 1;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int WrapAadLength = 52;
    public const int HeaderLength = 116;
    public const int MaxCiphertextLength = 256 * 1024 * 1024;

    public sealed class Header
    {
        public KdfParameters Kdf;
        public byte[] Salt = new byte[Argon2.SaltSize];
        public byte[] WrapNonce = new byte[NonceSize];
        public byte[] WrappedKey = new byte[Argon2.KeySize + TagSize];
    }

    /// <summary>Dosya baytlarını çözümler; sınır ve tutarlılık denetimlerinden geçmeyen dosyayı reddeder.</summary>
    public static Header ParseHeader(ReadOnlySpan<byte> file, out int ciphertextLength)
    {
        if (file.Length < HeaderLength + TagSize || !file[..8].SequenceEqual(Magic))
            throw new VaultFormatException("Bu dosya bir CryptonPasswordManager kasası değil veya bozuk.");
        var version = BinaryPrimitives.ReadUInt16LittleEndian(file[8..]);
        if (version != FormatVersion)
            throw new VaultFormatException($"Desteklenmeyen kasa biçimi sürümü ({version}).");
        if (BinaryPrimitives.ReadUInt16LittleEndian(file[10..]) != KdfArgon2id)
            throw new VaultFormatException("Desteklenmeyen anahtar türetme yöntemi.");
        var h = new Header
        {
            Kdf = new KdfParameters(
                BinaryPrimitives.ReadUInt32LittleEndian(file[12..]),
                BinaryPrimitives.ReadUInt32LittleEndian(file[16..]),
                BinaryPrimitives.ReadUInt32LittleEndian(file[20..])),
        };
        if (!h.Kdf.IsWithinBounds)
            throw new VaultFormatException("Kasa başlığındaki Argon2id parametreleri güvenli sınırların dışında; dosya reddedildi.");
        file.Slice(24, 16).CopyTo(h.Salt);
        file.Slice(40, NonceSize).CopyTo(h.WrapNonce);
        file.Slice(52, 48).CopyTo(h.WrappedKey);
        ciphertextLength = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(file[112..]), int.MaxValue);
        if (ciphertextLength > MaxCiphertextLength || file.Length != HeaderLength + ciphertextLength + TagSize)
            throw new VaultFormatException("Kasa dosyası eksik veya bozuk (uzunluk tutarsız).");
        return h;
    }

    public static byte[] BuildWrapAad(KdfParameters kdf, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> wrapNonce)
    {
        var aad = new byte[WrapAadLength];
        Magic.CopyTo(aad);
        BinaryPrimitives.WriteUInt16LittleEndian(aad.AsSpan(8), FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(aad.AsSpan(10), KdfArgon2id);
        BinaryPrimitives.WriteUInt32LittleEndian(aad.AsSpan(12), kdf.MemoryKiB);
        BinaryPrimitives.WriteUInt32LittleEndian(aad.AsSpan(16), kdf.Iterations);
        BinaryPrimitives.WriteUInt32LittleEndian(aad.AsSpan(20), kdf.Parallelism);
        salt.CopyTo(aad.AsSpan(24));
        wrapNonce.CopyTo(aad.AsSpan(40));
        return aad;
    }

    /// <summary>Yeni salt ve parola türetimli anahtarla veri anahtarını sarmalar.</summary>
    public static Header WrapDataKey(ReadOnlySpan<byte> passwordUtf8, KdfParameters kdf, ReadOnlySpan<byte> dataKey)
    {
        var h = new Header { Kdf = kdf };
        RandomNumberGenerator.Fill(h.Salt);
        RandomNumberGenerator.Fill(h.WrapNonce);
        using var kek = new SecretBuffer(Argon2.KeySize);
        Argon2.DeriveKey(passwordUtf8, h.Salt, kdf, kek.Span);
        var aad = BuildWrapAad(kdf, h.Salt, h.WrapNonce);
        using var gcm = new AesGcm(kek.Span, TagSize);
        gcm.Encrypt(h.WrapNonce, dataKey, h.WrappedKey.AsSpan(0, Argon2.KeySize), h.WrappedKey.AsSpan(Argon2.KeySize), aad);
        return h;
    }

    /// <summary>Paroladan veri anahtarını çözer. Başarısızlıkta <see cref="WrongPasswordException"/>.</summary>
    public static SecretBuffer UnwrapDataKey(Header h, ReadOnlySpan<byte> passwordUtf8)
    {
        using var kek = new SecretBuffer(Argon2.KeySize);
        Argon2.DeriveKey(passwordUtf8, h.Salt, h.Kdf, kek.Span);
        var aad = BuildWrapAad(h.Kdf, h.Salt, h.WrapNonce);
        var key = new SecretBuffer(Argon2.KeySize);
        try
        {
            using var gcm = new AesGcm(kek.Span, TagSize);
            gcm.Decrypt(h.WrapNonce, h.WrappedKey.AsSpan(0, Argon2.KeySize), h.WrappedKey.AsSpan(Argon2.KeySize), key.Span, aad);
            return key;
        }
        catch (AuthenticationTagMismatchException)
        {
            key.Dispose();
            throw new WrongPasswordException();
        }
    }

    /// <summary>
    /// Açık metni veri anahtarıyla şifreleyip tam dosya baytlarını üretir.
    /// Her kayıtta 96 bit yeni kriptografik rastgele nonce kullanılır.
    /// </summary>
    public static byte[] Encrypt(Header h, ReadOnlySpan<byte> dataKey, ReadOnlySpan<byte> plaintext)
    {
        if (plaintext.Length > MaxCiphertextLength) throw new CryptonException("Kasa içeriği çok büyük.");
        var file = new byte[HeaderLength + plaintext.Length + TagSize];
        var aad = BuildWrapAad(h.Kdf, h.Salt, h.WrapNonce);
        aad.CopyTo(file, 0);
        h.WrappedKey.CopyTo(file, 52);
        var nonce = file.AsSpan(100, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(112), (uint)plaintext.Length);
        using var gcm = new AesGcm(dataKey, TagSize);
        gcm.Encrypt(nonce, plaintext,
            file.AsSpan(HeaderLength, plaintext.Length),
            file.AsSpan(HeaderLength + plaintext.Length, TagSize),
            file.AsSpan(0, HeaderLength));
        return file;
    }

    /// <summary>İçeriği çözer. Etiket doğrulanmazsa hiçbir kısmi içerik döndürülmez.</summary>
    public static SecretBuffer Decrypt(ReadOnlySpan<byte> file, ReadOnlySpan<byte> dataKey)
    {
        ParseHeader(file, out var len);
        var plain = new SecretBuffer(len);
        try
        {
            using var gcm = new AesGcm(dataKey, TagSize);
            gcm.Decrypt(file.Slice(100, NonceSize), file.Slice(HeaderLength, len), file.Slice(HeaderLength + len, TagSize),
                plain.Span, file[..HeaderLength]);
            return plain;
        }
        catch (AuthenticationTagMismatchException)
        {
            plain.Dispose();
            throw new VaultIntegrityException();
        }
    }

    /// <summary>Test kancası: geçici dosya yazıldıktan sonra, değiştirmeden önce çağrılır (çökme benzetimi için).</summary>
    internal static Action<string>? BeforeReplaceHook;

    /// <summary>
    /// Önce geçici dosyaya yazar, diske boşaltır, geri okuyup doğrular, ardından atomik değiştirme uygular.
    /// Herhangi bir adımda hata olursa mevcut dosyaya dokunulmaz.
    /// </summary>
    public static void WriteAtomic(string path, byte[] content, Action<byte[]> verify)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(content);
                fs.Flush(flushToDisk: true);
            }
            var readBack = File.ReadAllBytes(tmp);
            if (!readBack.AsSpan().SequenceEqual(content)) throw new IOException("Geri okunan veri yazılanla aynı değil.");
            verify(readBack);
            BeforeReplaceHook?.Invoke(tmp);
            if (File.Exists(path))
                File.Replace(tmp, path, path + ".prev", ignoreMetadataErrors: true);
            else
                File.Move(tmp, path);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* geçici dosya bir sonraki kayıtta üzerine yazılır */ }
            throw;
        }
    }
}
