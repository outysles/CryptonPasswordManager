using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Crypton.Core.Crypto;

namespace Crypton.App.Services;

public static class PasswordInput
{
    /// <summary>
    /// PasswordBox içeriğini, sabitlenmiş ve iş bitince sıfırlanan bir UTF-8 tamponuna dönüştürür.
    /// Ara karakter dizisi de sıfırlanır; ana parola hiçbir zaman string olarak tutulmaz.
    /// </summary>
    public static SecretBuffer ToUtf8(SecureString secure)
    {
        var ptr = Marshal.SecureStringToGlobalAllocUnicode(secure);
        var chars = GC.AllocateArray<char>(secure.Length, pinned: true);
        try
        {
            Marshal.Copy(ptr, chars, 0, chars.Length);
            var buffer = new SecretBuffer(Encoding.UTF8.GetByteCount(chars));
            Encoding.UTF8.GetBytes(chars, buffer.Span);
            return buffer;
        }
        finally
        {
            Array.Clear(chars);
            Marshal.ZeroFreeGlobalAllocUnicode(ptr);
        }
    }

    public static bool AreEqual(SecureString a, SecureString b)
    {
        using var x = ToUtf8(a);
        using var y = ToUtf8(b);
        return x.Span.SequenceEqual(y.Span);
    }
}
