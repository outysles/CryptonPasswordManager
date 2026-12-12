using System.Diagnostics;
using System.Security.Cryptography;
using NSec.Cryptography;

namespace Crypton.Core.Crypto;

/// <summary>Argon2id parametreleri. Kasa başlığında sürümlü olarak saklanır.</summary>
public readonly record struct KdfParameters(uint MemoryKiB, uint Iterations, uint Parallelism)
{
    // Dosyadan okunan değerler için güvenli sınırlar.
    public const uint MinMemoryKiB = 19 * 1024;      // 19 MiB (OWASP asgari önerisi)
    public const uint MaxMemoryKiB = 1024 * 1024;    // 1 GiB
    public const uint MinIterations = 2;
    public const uint MaxIterations = 20;

    public bool IsWithinBounds =>
        MemoryKiB is >= MinMemoryKiB and <= MaxMemoryKiB &&
        Iterations is >= MinIterations and <= MaxIterations &&
        Parallelism == 1; // libsodium/NSec Argon2id paralellik 1 destekler

    /// <summary>Testler için hızlı ama sınırlar içinde kalan parametreler.</summary>
    public static KdfParameters TestFast => new(MinMemoryKiB, MinIterations, 1);
}

public static class Argon2
{
    public const int SaltSize = 16;
    public const int KeySize = 32;

    /// <summary>Paroladan 256 bit anahtar türetir. Çıktı, çağıranın temizlemesi gereken bir tampondur.</summary>
    public static void DeriveKey(ReadOnlySpan<byte> passwordUtf8, ReadOnlySpan<byte> salt, KdfParameters p, Span<byte> output)
    {
        if (!p.IsWithinBounds) throw new Model.VaultFormatException("Kasa anahtar türetme parametreleri güvenli sınırların dışında.");
        if (salt.Length != SaltSize || output.Length != KeySize) throw new ArgumentException("Geçersiz salt/anahtar boyu.");
        var alg = PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
        {
            DegreeOfParallelism = (int)p.Parallelism,
            MemorySize = p.MemoryKiB,
            NumberOfPasses = p.Iterations,
        });
        alg.DeriveBytes(passwordUtf8, salt, output);
    }

    /// <summary>
    /// Cihazda ölçerek parametre seçer: hedef yaklaşık 0,5-1 sn açılma süresi, 64-256 MiB bellek.
    /// </summary>
    public static KdfParameters Calibrate(TimeSpan? target = null)
    {
        var targetMs = (target ?? TimeSpan.FromMilliseconds(800)).TotalMilliseconds;
        uint memory = 256 * 1024;
        try
        {
            var available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (available > 0 && available < 4L * 1024 * 1024 * 1024) memory = 128 * 1024;
            if (available > 0 && available < 2L * 1024 * 1024 * 1024) memory = 64 * 1024;
        }
        catch { /* bellek bilgisi alınamazsa varsayılanla devam */ }

        uint iterations = 2;
        var ms = Measure(new KdfParameters(memory, iterations, 1));
        while (ms > targetMs * 1.6 && memory > 64 * 1024)
        {
            memory /= 2;
            ms = Measure(new KdfParameters(memory, iterations, 1));
        }
        if (ms < targetMs)
        {
            var scaled = (uint)Math.Round(iterations * targetMs / Math.Max(ms, 1));
            iterations = Math.Clamp(scaled, 2u, 10u);
        }
        return new KdfParameters(memory, iterations, 1);
    }

    private static double Measure(KdfParameters p)
    {
        Span<byte> salt = stackalloc byte[SaltSize];
        Span<byte> key = stackalloc byte[KeySize];
        RandomNumberGenerator.Fill(salt);
        var sw = Stopwatch.StartNew();
        DeriveKey("calibration"u8, salt, p, key);
        sw.Stop();
        CryptographicOperations.ZeroMemory(key);
        return sw.Elapsed.TotalMilliseconds;
    }
}

/// <summary>Sabit (GC tarafından taşınmayan) ve elden çıkarıldığında sıfırlanan bayt tamponu.</summary>
public sealed class SecretBuffer : IDisposable
{
    private byte[]? _data;

    public SecretBuffer(int length) => _data = GC.AllocateArray<byte>(length, pinned: true);

    public static SecretBuffer CopyOf(ReadOnlySpan<byte> source)
    {
        var b = new SecretBuffer(source.Length);
        source.CopyTo(b._data);
        return b;
    }

    public static SecretBuffer Random(int length)
    {
        var b = new SecretBuffer(length);
        RandomNumberGenerator.Fill(b._data);
        return b;
    }

    public Span<byte> Span => _data ?? throw new ObjectDisposedException(nameof(SecretBuffer));
    public byte[] Array => _data ?? throw new ObjectDisposedException(nameof(SecretBuffer));
    public int Length => _data?.Length ?? 0;

    public void Dispose()
    {
        if (_data != null) CryptographicOperations.ZeroMemory(_data);
        _data = null;
    }
}
