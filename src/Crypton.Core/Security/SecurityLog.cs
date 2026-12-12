using System.Text.Json;

namespace Crypton.Core.Security;

public enum SecurityEventType
{
    // Sayısal değerler günlük dosyasında saklanır; eski kayıtlar doğru okunsun diye sabit tutulur.
    UnlockFailed = 0,
    UnlockSucceeded = 1,
    Locked = 2,
    IntegrityFailure = 13,
    ImportCompleted = 14,
    ImportFailed = 15,
    BackupCreated = 16,
    BackupRestored = 17,
    PasswordChanged = 18,
    RateLimited = 19,
    ItemDeleted = 20,
    ItemRestored = 21,
    ItemPurged = 22,
}

public sealed class SecurityEvent
{
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;
    public SecurityEventType Type { get; set; }
    public bool Success { get; set; }
    /// <summary>Hassas veri içermeyen kısa açıklama. Parola, anahtar veya kayıt içeriği EKLENMEZ.</summary>
    public string? Detail { get; set; }

    public string TypeText => Type switch
    {
        SecurityEventType.UnlockFailed => "Başarısız kasa açma denemesi",
        SecurityEventType.UnlockSucceeded => "Kasa açıldı",
        SecurityEventType.Locked => "Kasa kilitlendi",
        SecurityEventType.IntegrityFailure => "Kasa bütünlük doğrulaması hatası",
        SecurityEventType.ImportCompleted => "İçe aktarma",
        SecurityEventType.ImportFailed => "İçe aktarma başarısız",
        SecurityEventType.BackupCreated => "Yedek oluşturuldu",
        SecurityEventType.BackupRestored => "Yedekten geri yükleme",
        SecurityEventType.PasswordChanged => "Ana parola değiştirildi",
        SecurityEventType.RateLimited => "Hız sınırı uygulandı",
        SecurityEventType.ItemDeleted => "Çöp kutusuna taşındı",
        SecurityEventType.ItemRestored => "Çöp kutusundan geri getirildi",
        SecurityEventType.ItemPurged => "Kalıcı olarak silindi",
        _ => "Eski sürüm olayı (" + (int)Type + ")",
    };

    public string ResultText => Success ? "Başarılı" : "Başarısız/Reddedildi";
}

/// <summary>
/// Boyut sınırlı ve döndürülen yerel olay günlüğü (JSON satırları).
/// Not: Yerel yönetici veya aynı kullanıcı hesabındaki bir program bu dosyayı değiştirebilir.
/// </summary>
public sealed class SecurityLog
{
    private readonly string _path;
    private readonly long _maxBytes;
    private readonly int _keepFiles;
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public event Action<SecurityEvent>? Logged;

    public SecurityLog(string path, long maxBytes = 512 * 1024, int keepFiles = 3)
    {
        _path = path;
        _maxBytes = maxBytes;
        _keepFiles = keepFiles;
    }

    public void Write(SecurityEventType type, bool success, string? detail = null)
    {
        var ev = new SecurityEvent
        {
            Type = type,
            Success = success,
            Detail = detail is { Length: > 300 } ? detail[..300] : detail,
        };
        lock (_gate)
        {
            try
            {
                Rotate();
                File.AppendAllText(_path, JsonSerializer.Serialize(ev, Json) + "\n");
            }
            catch (IOException) { /* günlük yazılamazsa uygulama çalışmaya devam eder */ }
            catch (UnauthorizedAccessException) { }
        }
        Logged?.Invoke(ev);
    }

    private void Rotate()
    {
        var fi = new FileInfo(_path);
        if (!fi.Exists || fi.Length < _maxBytes) return;
        for (var i = _keepFiles - 1; i >= 1; i--)
        {
            var src = i == 1 ? _path : $"{_path}.{i - 1}";
            var dst = $"{_path}.{i}";
            if (File.Exists(src)) File.Move(src, dst, overwrite: true);
        }
    }

    public List<SecurityEvent> ReadAll()
    {
        var list = new List<SecurityEvent>();
        lock (_gate)
        {
            for (var i = _keepFiles - 1; i >= 0; i--)
            {
                var p = i == 0 ? _path : $"{_path}.{i}";
                if (!File.Exists(p)) continue;
                foreach (var line in File.ReadLines(p))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var ev = JsonSerializer.Deserialize<SecurityEvent>(line, Json);
                        if (ev != null) list.Add(ev);
                    }
                    catch (JsonException) { }
                }
            }
        }
        list.Reverse();
        return list;
    }
}

/// <summary>Kayan pencere hız sınırlayıcı. Verileri silmez; yalnızca denemeleri geciktirir/reddeder.</summary>
public sealed class RateLimiter
{
    private readonly int _maxFailures;
    private readonly TimeSpan _window;
    private readonly TimeSpan _blockFor;
    private readonly Dictionary<string, (Queue<DateTime> fails, DateTime blockedUntil)> _state = new();
    private readonly object _gate = new();
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public RateLimiter(int maxFailures, TimeSpan window, TimeSpan blockFor)
    {
        _maxFailures = maxFailures;
        _window = window;
        _blockFor = blockFor;
    }

    public bool IsBlocked(string key, out TimeSpan remaining)
    {
        lock (_gate)
        {
            remaining = TimeSpan.Zero;
            if (!_state.TryGetValue(key, out var s)) return false;
            var now = Clock();
            if (s.blockedUntil > now)
            {
                remaining = s.blockedUntil - now;
                return true;
            }
            return false;
        }
    }

    public void RecordFailure(string key)
    {
        lock (_gate)
        {
            var now = Clock();
            if (!_state.TryGetValue(key, out var s)) s = (new Queue<DateTime>(), DateTime.MinValue);
            s.fails.Enqueue(now);
            while (s.fails.Count > 0 && now - s.fails.Peek() > _window) s.fails.Dequeue();
            if (s.fails.Count >= _maxFailures)
            {
                s.blockedUntil = now + _blockFor;
                s.fails.Clear();
            }
            _state[key] = s;
        }
    }

    public void RecordSuccess(string key)
    {
        lock (_gate) _state.Remove(key);
    }
}
