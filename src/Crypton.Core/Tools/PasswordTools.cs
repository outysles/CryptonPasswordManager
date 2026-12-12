using System.Security.Cryptography;
using System.Text;
using Crypton.Core.Model;

namespace Crypton.Core.Tools;

public sealed class GeneratorOptions
{
    public int Length { get; set; } = 20;
    public bool Lowercase { get; set; } = true;
    public bool Uppercase { get; set; } = true;
    public bool Digits { get; set; } = true;
    public bool Symbols { get; set; } = true;
    public bool ExcludeAmbiguous { get; set; } = true;
}

/// <summary>Kriptografik rastgele sayı üreticisi (RandomNumberGenerator) kullanan şifre üretici.</summary>
public static class PasswordGenerator
{
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Digit = "0123456789";
    private const string Symbol = "!@#$%^&*()-_=+[]{};:,.?/~";
    private const string Ambiguous = "Il1O0o|`'\"";

    public static string Generate(GeneratorOptions o)
    {
        var length = Math.Clamp(o.Length, 4, 128);
        var groups = new List<string>();
        string Filter(string s) => o.ExcludeAmbiguous ? new string(s.Where(c => !Ambiguous.Contains(c)).ToArray()) : s;
        if (o.Lowercase) groups.Add(Filter(Lower));
        if (o.Uppercase) groups.Add(Filter(Upper));
        if (o.Digits) groups.Add(Filter(Digit));
        if (o.Symbols) groups.Add(Filter(Symbol));
        if (groups.Count == 0) throw new CryptonException("En az bir karakter grubu seçin.");
        var all = string.Concat(groups);
        var chars = new char[length];
        // Her seçili gruptan en az bir karakter, kalanı tüm havuzdan; sonra karıştır.
        for (var i = 0; i < length; i++)
        {
            var pool = i < groups.Count ? groups[i] : all;
            chars[i] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }
        for (var i = length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        var s = new string(chars);
        Array.Clear(chars);
        return s;
    }
}

public enum PasswordStrength { Empty, VeryWeak, Weak, Fair, Strong }

/// <summary>Tamamen cihaz içinde çalışan şifre değerlendirmesi; dış servise veri gönderilmez.</summary>
public static class PasswordAnalyzer
{
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456","123456789","12345678","password","qwerty","123123","111111","abc123","1234567","password1",
        "12345","1234567890","000000","iloveyou","1q2w3e4r","qwerty123","admin","letmein","welcome","monkey",
        "dragon","sunshine","princess","football","master","654321","superman","qazwsx","trustno1","passw0rd",
        "sifre","şifre","sifre123","parola","parola123","123qwe","galatasaray","fenerbahce","besiktas","trabzonspor",
        "istanbul","ankara","turkiye","türkiye","asdfgh","zxcvbn","q1w2e3r4","1qaz2wsx","aaaaaa","121212",
    };

    public static double EstimateEntropyBits(string p)
    {
        if (string.IsNullOrEmpty(p)) return 0;
        var pool = 0;
        if (p.Any(char.IsLower)) pool += 26;
        if (p.Any(char.IsUpper)) pool += 26;
        if (p.Any(char.IsDigit)) pool += 10;
        if (p.Any(c => !char.IsLetterOrDigit(c))) pool += 33;
        if (p.Any(c => c > 127)) pool += 20;
        var distinct = p.Distinct().Count();
        var effectiveLength = Math.Min(p.Length, distinct * 2.0);
        return effectiveLength * Math.Log2(Math.Max(pool, 2));
    }

    public static PasswordStrength Evaluate(string p)
    {
        if (string.IsNullOrEmpty(p)) return PasswordStrength.Empty;
        if (Common.Contains(p) || IsSequential(p)) return PasswordStrength.VeryWeak;
        var bits = EstimateEntropyBits(p);
        if (p.Length < 8 || bits < 35) return PasswordStrength.VeryWeak;
        if (p.Length < 10 || bits < 50) return PasswordStrength.Weak;
        if (bits < 70) return PasswordStrength.Fair;
        return PasswordStrength.Strong;
    }

    public static string ToText(PasswordStrength s) => s switch
    {
        PasswordStrength.Empty => "Boş",
        PasswordStrength.VeryWeak => "Çok zayıf",
        PasswordStrength.Weak => "Zayıf",
        PasswordStrength.Fair => "Orta",
        _ => "Güçlü",
    };

    private static bool IsSequential(string p)
    {
        if (p.Distinct().Count() <= 2) return true;
        var asc = 0;
        for (var i = 1; i < p.Length; i++)
            if (p[i] - p[i - 1] == 1) asc++;
        return asc >= p.Length - 2;
    }

    public sealed record Finding(Guid EntryId, string Title, string Problem);

    /// <summary>Zayıf ve tekrar kullanılan şifreleri bulur. Şifrelerin kendisi sonuçta yer almaz.</summary>
    public static List<Finding> Audit(IEnumerable<VaultEntry> entries)
    {
        var list = entries.ToList();
        var findings = new List<Finding>();
        var groups = list.Where(e => e.Password.Length > 0).GroupBy(e => e.Password, StringComparer.Ordinal)
            .Where(g => g.Count() > 1).ToList();
        foreach (var g in groups)
            foreach (var e in g)
                findings.Add(new Finding(e.Id, e.Title, $"Aynı şifre {g.Count()} kayıtta kullanılıyor"));
        foreach (var e in list)
        {
            var s = Evaluate(e.Password);
            if (s is PasswordStrength.VeryWeak or PasswordStrength.Weak)
                findings.Add(new Finding(e.Id, e.Title, "Şifre " + ToText(s).ToLowerInvariant()));
            else if (s == PasswordStrength.Empty)
                findings.Add(new Finding(e.Id, e.Title, "Şifre boş"));
        }
        return findings;
    }
}

public static class UrlSafety
{
    /// <summary>
    /// Yalnızca http/https ve geçerli bir ana bilgisayar adı içeren bağlantıları kabul eder.
    /// Şemasız alan adlarına https:// eklenir. Diğer tüm protokoller reddedilir.
    /// </summary>
    public static bool TryGetSafeUri(string? text, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.Length > 4096 || s.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return false;
        if (!s.Contains("://", StringComparison.Ordinal))
        {
            // "javascript:", "file:", "ms-settings:" gibi şemaları kesin olarak reddet.
            var colon = s.IndexOf(':');
            var slash = s.IndexOf('/');
            if (colon >= 0 && (slash < 0 || colon < slash) && !IsHostPort(s, colon)) return false;
            s = "https://" + s;
        }
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        if (string.IsNullOrEmpty(u.Host) || u.HostNameType == UriHostNameType.Unknown) return false;
        if (u.IsUnc || u.IsFile) return false;
        uri = u;
        return true;
    }

    private static bool IsHostPort(string s, int colon)
    {
        var rest = s[(colon + 1)..];
        var end = rest.IndexOf('/');
        var port = end >= 0 ? rest[..end] : rest;
        return port.Length is > 0 and <= 5 && port.All(char.IsAsciiDigit) && s[..colon].Contains('.');
    }

    public static string? HostOf(string? text) => TryGetSafeUri(text, out var u) ? u!.Host.ToLowerInvariant() : null;
}

/// <summary>Pano erişimi soyutlaması (testlerde sahte, uygulamada Windows panosu).</summary>
public interface IClipboardBackend
{
    /// <summary>Windows pano sıra numarası; pano içeriği her değiştiğinde artar.</summary>
    uint SequenceNumber { get; }
    /// <summary>Metni geçmişe ve bulut panosuna dahil edilmeme işaretleriyle panoya koyar.</summary>
    void SetSensitiveText(string text);
    void Clear();
}

/// <summary>
/// Kopyalanan hassas veriyi süre dolunca temizler; ancak yalnızca pano hâlâ bu uygulamanın koyduğu
/// içeriği taşıyorsa. Kullanıcının daha sonra kopyaladığı içeriğe dokunulmaz.
/// </summary>
public sealed class ClipboardGuard : IDisposable
{
    private readonly IClipboardBackend _backend;
    private readonly Action<Action> _dispatch;
    private uint? _ownedSequence;
    private Timer? _timer;
    private readonly object _gate = new();

    public ClipboardGuard(IClipboardBackend backend, Action<Action>? dispatch = null)
    {
        _backend = backend;
        _dispatch = dispatch ?? (a => a());
    }

    public void CopySensitive(string text, TimeSpan clearAfter)
    {
        lock (_gate)
        {
            _backend.SetSensitiveText(text);
            _ownedSequence = _backend.SequenceNumber;
            _timer?.Dispose();
            _timer = new Timer(_ => _dispatch(ClearIfOwned), null, clearAfter, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Pano hâlâ bizim içeriğimizi taşıyorsa temizler. Kilitlenme/çıkışta da çağrılır.</summary>
    public void ClearIfOwned()
    {
        lock (_gate)
        {
            if (_ownedSequence is uint seq && _backend.SequenceNumber == seq)
            {
                try { _backend.Clear(); } catch { /* pano başka bir program tarafından kilitli olabilir */ }
            }
            _ownedSequence = null;
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void Dispose() => ClearIfOwned();
}
