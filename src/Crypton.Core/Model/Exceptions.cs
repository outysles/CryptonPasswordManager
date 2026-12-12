namespace Crypton.Core.Model;

/// <summary>Kullanıcıya gösterilebilir Türkçe mesaj taşıyan hata.</summary>
public class CryptonException : Exception
{
    public CryptonException(string message, Exception? inner = null) : base(message, inner) { }
}

public sealed class VaultFormatException : CryptonException
{
    public VaultFormatException(string message) : base(message) { }
}

/// <summary>Ana parola yanlış ya da başlık değiştirilmiş: anahtar sarmalayıcısı doğrulanamadı.</summary>
public sealed class WrongPasswordException : CryptonException
{
    public WrongPasswordException() : base("Ana parola yanlış ya da kasa başlığı değiştirilmiş.") { }
}

/// <summary>Anahtar doğru ama içerik doğrulama etiketi tutmuyor: dosya bozulmuş ya da değiştirilmiş.</summary>
public sealed class VaultIntegrityException : CryptonException
{
    public VaultIntegrityException() : base("Kasa bütünlük doğrulaması başarısız. Dosya bozulmuş veya değiştirilmiş; içerik gösterilmedi.") { }
}

public static class ErrorText
{
    private const int ErrorDiskFull = unchecked((int)0x80070070);
    private const int ErrorHandleDiskFull = unchecked((int)0x80070027);

    /// <summary>Hataları hassas veri içermeyen, anlaşılır Türkçe mesajlara çevirir.</summary>
    public static string ToUserMessage(Exception ex) => ex switch
    {
        CryptonException c => c.Message,
        UnauthorizedAccessException => "Dosyaya yazma/okuma izni yok. Klasör izinlerini veya dosyanın salt okunur olup olmadığını kontrol edin.",
        IOException io when io.HResult == ErrorDiskFull || io.HResult == ErrorHandleDiskFull => "Diskte yeterli boş alan yok. Kayıt yapılmadı; mevcut kasa korunuyor.",
        FileNotFoundException => "Dosya bulunamadı.",
        DirectoryNotFoundException => "Klasör bulunamadı.",
        IOException => "Dosya işlemi başarısız oldu (dosya başka bir program tarafından kullanılıyor olabilir). Mevcut kasa korunuyor.",
        TimeoutException => "İşlem zaman aşımına uğradı.",
        OperationCanceledException => "İşlem iptal edildi.",
        _ => "Beklenmeyen bir hata oluştu (" + ex.GetType().Name + ").",
    };
}
