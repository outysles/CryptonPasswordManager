global using System.IO;
using System.Text;
using Crypton.Core.Crypto;

namespace Crypton.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "crypton-test-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { }
    }
}

public static class T
{
    // Örnek veriler; gerçek parolalar değildir.
    public const string Master = "Örnek-AnaParola-Test-2026!";
    public static byte[] Pw(string s) => Encoding.UTF8.GetBytes(s);
    public static KdfParameters Fast => KdfParameters.TestFast;

    public static bool Contains(byte[] haystack, string needle) =>
        haystack.AsSpan().IndexOf(Encoding.UTF8.GetBytes(needle)) >= 0 ||
        haystack.AsSpan().IndexOf(Encoding.Unicode.GetBytes(needle)) >= 0;
}
