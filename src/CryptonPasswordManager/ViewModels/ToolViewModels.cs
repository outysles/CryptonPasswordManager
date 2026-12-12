using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Security;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Crypton.App.Mvvm;
using Crypton.App.Services;
using Crypton.Core.Import;
using Crypton.Core.Model;
using Crypton.Core.Security;
using Crypton.Core.Storage;
using Crypton.Core.Tools;
using Microsoft.Win32;

namespace Crypton.App.ViewModels;

// ------------------------------------------------------------------ İçe aktarma

public sealed class MappingRow : ObservableObject
{
    private CsvTarget _target;
    public MappingRow(string header, string sample, CsvTarget target)
    {
        Header = header;
        RawSample = sample;
        _target = target;
    }
    public string Header { get; }
    private string RawSample { get; }
    public CsvTarget Target
    {
        get => _target;
        set { if (Set(ref _target, value)) Raise(nameof(Sample)); }
    }
    public string Sample
    {
        get
        {
            var looksSecret = Target == CsvTarget.Password || Header.Contains("pass", StringComparison.OrdinalIgnoreCase)
                || Header.Contains("şifre", StringComparison.OrdinalIgnoreCase) || Header.Contains("parola", StringComparison.OrdinalIgnoreCase);
            if (looksSecret && RawSample.Length > 0) return "•••••• (gizli)";
            var s = RawSample.Replace('\n', ' ').Replace('\r', ' ');
            return s.Length > 40 ? s[..40] + "…" : s;
        }
    }
    public static IReadOnlyList<KeyValuePair<CsvTarget, string>> Targets { get; } = new[]
    {
        new KeyValuePair<CsvTarget, string>(CsvTarget.Title, "Başlık"),
        new(CsvTarget.Username, "Kullanıcı adı"),
        new(CsvTarget.Password, "Şifre"),
        new(CsvTarget.Url, "URL"),
        new(CsvTarget.Notes, "Notlar"),
        new(CsvTarget.Group, "Klasör/Grup (A/B/C)"),
        new(CsvTarget.Tags, "Etiketler"),
        new(CsvTarget.ExtraToNotes, "Notlara ek alan olarak ekle"),
        new(CsvTarget.Ignore, "Yoksay (aktarma)"),
    };
}

public sealed class ImportViewModel : ObservableObject, IDisposable
{
    private readonly AppController _app;
    private ImportFormat _format = ImportFormat.BitwardenJson;
    private string? _filePath;
    private CsvPrepared? _prepared;
    private ImportResult? _result;
    private ImportPreview? _preview;
    private DuplicateMode _mode = DuplicateMode.Skip;
    private bool _confirmUpdate;
    private string? _status;
    private bool _error;
    private bool _busy;

    public ImportViewModel(AppController app)
    {
        _app = app;
        Browse = new RelayCommand(BrowseFile, () => !Busy);
        Analyze = new AsyncCommand(AnalyzeAsync, () => !Busy && FilePath != null);
        ApplyMapping = new RelayCommand(BuildFromMapping, () => !Busy && _prepared != null);
        Import = new AsyncCommand(ImportAsync, () => !Busy && Preview != null && _result != null);
        Reset = new RelayCommand(Clear, () => !Busy);
    }

    public ImportFormat Format { get => _format; set { if (Set(ref _format, value)) Clear(); } }
    public string? FilePath { get => _filePath; set => Set(ref _filePath, value); }
    public ObservableCollection<MappingRow> Mappings { get; } = new();
    public bool ShowMapping => _prepared != null;
    public ImportPreview? Preview { get => _preview; set { Set(ref _preview, value); Raise(nameof(HasPreview)); } }
    public bool HasPreview => Preview != null;
    public DuplicateMode Mode { get => _mode; set { if (Set(ref _mode, value)) Raise(nameof(IsUpdateMode)); } }
    public bool IsUpdateMode => Mode == DuplicateMode.Update;
    public bool ConfirmUpdate { get => _confirmUpdate; set => Set(ref _confirmUpdate, value); }
    public string? Status { get => _status; set => Set(ref _status, value); }
    public bool StatusIsError { get => _error; set => Set(ref _error, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }

    public ICommand Browse { get; }
    public ICommand Analyze { get; }
    public ICommand ApplyMapping { get; }
    public ICommand Import { get; }
    public ICommand Reset { get; }

    private void Clear()
    {
        _prepared = null;
        _result = null;
        Preview = null;
        Mappings.Clear();
        Raise(nameof(ShowMapping));
        Status = null;
        ConfirmUpdate = false;
    }

    private void BrowseFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "İçe aktarılacak dosyayı seçin",
            Filter = Format switch
            {
                ImportFormat.BitwardenJson => "Bitwarden JSON (*.json)|*.json|Tüm dosyalar|*.*",
                ImportFormat.KeePassXml => "KeePass 2 XML (*.xml)|*.xml|Tüm dosyalar|*.*",
                _ => "CSV (*.csv;*.txt)|*.csv;*.txt|Tüm dosyalar|*.*",
            },
        };
        if (dlg.ShowDialog() == true)
        {
            Clear();
            FilePath = dlg.FileName;
        }
    }

    private async Task AnalyzeAsync()
    {
        if (FilePath == null) return;
        Clear();
        Busy = true;
        try
        {
            var path = FilePath;
            if (Format == ImportFormat.KeePassCsv)
            {
                _prepared = await Task.Run(() => KeePassCsvImporter.Prepare(path));
                var guess = KeePassCsvImporter.GuessMapping(_prepared.Headers);
                for (var i = 0; i < _prepared.Headers.Length; i++)
                    Mappings.Add(new MappingRow(_prepared.Headers[i], _prepared.Rows.Count > 0 && i < _prepared.Rows[0].Length ? _prepared.Rows[0][i] : "", guess[i]));
                Raise(nameof(ShowMapping));
                Status = $"{_prepared.Rows.Count} satır okundu (ayırıcı: {(_prepared.Delimiter == '\t' ? "sekme" : _prepared.Delimiter.ToString())}). Sütun eşlemesini kontrol edip \"Eşlemeyi uygula\"ya basın.";
                StatusIsError = false;
            }
            else
            {
                _result = await Task.Run(() => Format switch
                {
                    ImportFormat.BitwardenJson => BitwardenJsonImporter.Import(path),
                    ImportFormat.BitwardenCsv => BitwardenCsvImporter.Import(path),
                    _ => KeePassXmlImporter.Import(path),
                });
                BuildPreview();
            }
        }
        catch (Exception ex)
        {
            Status = "Dosya okunamadı: " + ErrorText.ToUserMessage(ex);
            StatusIsError = true;
            _app.Log.Write(SecurityEventType.ImportFailed, false, $"Biçim: {Format}. {ErrorText.ToUserMessage(ex)}");
        }
        finally
        {
            Busy = false;
        }
    }

    private void BuildFromMapping()
    {
        if (_prepared == null) return;
        try
        {
            _result = KeePassCsvImporter.Import(_prepared, Mappings.Select(m => m.Target).ToArray());
            BuildPreview();
        }
        catch (Exception ex)
        {
            Status = ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
    }

    private void BuildPreview()
    {
        var vault = _app.Vault;
        if (vault == null || _result == null) return;
        var data = vault.ReadData(d => d.Clone());
        Preview = ImportPlanner.Preview(data, _result);
        Status = "Önizleme hazır. Şifreler gösterilmez. Kontrol edip \"İçe aktar\"a basın.";
        StatusIsError = false;
    }

    private async Task ImportAsync()
    {
        var vault = _app.Vault;
        var result = _result;
        if (vault == null || result == null) return;
        if (Mode == DuplicateMode.Update && !ConfirmUpdate)
        {
            Status = "Mevcut kayıtları güncellemek için onay kutusunu işaretleyin.";
            StatusIsError = true;
            return;
        }
        Busy = true;
        try
        {
            // İçe aktarmadan önce şifreli yedek
            var backup = _app.Backups.CreateAutomatic("preimport", _app.Settings.AutoBackupKeep);
            _app.Log.Write(SecurityEventType.BackupCreated, true, "İçe aktarma öncesi otomatik yedek: " + Path.GetFileName(backup));
            ImportPlanner.ApplySummary? summary = null;
            var mode = Mode;
            await vault.MutateAsync(d => summary = ImportPlanner.Apply(d, result, mode));
            var s = summary!;
            var text = $"{s.Added} kayıt eklendi, {s.Updated} güncellendi, {s.Skipped} atlandı, {s.FoldersCreated} klasör oluşturuldu.";
            _app.Log.Write(SecurityEventType.ImportCompleted, true, $"Biçim: {Format}. {text} Uyarı: {result.Warnings.Count}, hata: {result.Errors.Count}.");
            Clear();
            FilePath = null;
            Status = "İçe aktarma tamamlandı: " + text +
                     "\n\nKaynak dosya şifrelerinizi açık metin olarak içeriyor. Uygulama dosyayı silmez veya kopyalamaz; artık gerekmiyorsa kendiniz silin " +
                     "(SSD'lerde silinen verinin kesin olarak yok edildiği garanti edilemez).";
            StatusIsError = false;
        }
        catch (Exception ex)
        {
            Status = "İçe aktarma YAPILMADI, mevcut kasa değişmedi: " + ErrorText.ToUserMessage(ex);
            StatusIsError = true;
            _app.Log.Write(SecurityEventType.ImportFailed, false, $"Biçim: {Format}. {ErrorText.ToUserMessage(ex)}");
        }
        finally
        {
            Busy = false;
        }
    }

    public void Dispose() => Clear();
}

// ------------------------------------------------------------------ Yedekleme

public sealed class BackupRow
{
    public BackupRow(BackupInfo b)
    {
        Info = b;
    }
    public BackupInfo Info { get; }
    public string Kind => Info.Kind switch
    {
        "auto" => "Otomatik",
        "preimport" => "İçe aktarma öncesi",
        "prerestore" => "Geri yükleme öncesi",
        "prepassword" => "Parola değişikliği öncesi (eski parolayla açılır)",
        _ => Info.Kind,
    };
    public string Date => Info.Created.ToString("dd.MM.yyyy HH:mm:ss");
    public string Size => $"{Info.Size / 1024.0:0.#} KB";
    public string Name => Path.GetFileName(Info.Path);
}

public sealed class BackupViewModel : ObservableObject
{
    private readonly AppController _app;
    private string? _status;
    private bool _error;
    private BackupRow? _selected;

    public BackupViewModel(AppController app)
    {
        _app = app;
        BackupNow = new RelayCommand(() => Run(() =>
        {
            var p = _app.Backups.CreateAutomatic("auto", _app.Settings.AutoBackupKeep);
            _app.Log.Write(SecurityEventType.BackupCreated, true, "Elle başlatılan otomatik yedek: " + Path.GetFileName(p));
            return "Yedek alındı: " + Path.GetFileName(p);
        }));
        SaveAs = new RelayCommand(() =>
        {
            var dlg = new SaveFileDialog
            {
                Title = "Şifreli yedeği kaydet",
                FileName = $"CryptonYedek-{DateTime.Now:yyyyMMdd-HHmm}.cpv",
                Filter = "Crypton kasa yedeği (*.cpv)|*.cpv",
            };
            if (dlg.ShowDialog() != true) return;
            Run(() =>
            {
                _app.Backups.CreateManual(dlg.FileName);
                _app.Log.Write(SecurityEventType.BackupCreated, true, "Kullanıcının seçtiği konuma manuel yedek.");
                return "Şifreli yedek kaydedildi: " + dlg.FileName;
            });
        });
        RestoreFile = new AsyncCommand(async () =>
        {
            var dlg = new OpenFileDialog { Title = "Geri yüklenecek yedeği seçin", Filter = "Crypton kasa yedeği (*.cpv)|*.cpv|Tüm dosyalar|*.*" };
            if (dlg.ShowDialog() == true) await RestoreAsync(dlg.FileName);
        });
        RestoreSelected = new AsyncCommand(() => RestoreAsync(Selected!.Info.Path), () => Selected != null);
        OpenFolder = new RelayCommand(() =>
        {
            Directory.CreateDirectory(_app.Paths.BackupDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_app.Paths.BackupDir}\"") { UseShellExecute = true });
        });
        Refresh();
    }

    public ObservableCollection<BackupRow> Backups { get; } = new();
    public BackupRow? Selected { get => _selected; set => Set(ref _selected, value); }
    public string? Status { get => _status; set => Set(ref _status, value); }
    public bool StatusIsError { get => _error; set => Set(ref _error, value); }
    public string BackupDir => _app.Paths.BackupDir;
    public ICommand BackupNow { get; }
    public ICommand SaveAs { get; }
    public ICommand RestoreFile { get; }
    public ICommand RestoreSelected { get; }
    public ICommand OpenFolder { get; }

    public void Refresh()
    {
        Backups.Clear();
        foreach (var b in _app.Backups.List()) Backups.Add(new BackupRow(b));
    }

    private void Run(Func<string> action)
    {
        try
        {
            Status = action();
            StatusIsError = false;
        }
        catch (Exception ex)
        {
            Status = "Yedek alınamadı: " + ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
        Refresh();
    }

    private async Task RestoreAsync(string path)
    {
        if (!Dialogs.Confirm("Yedekten geri yükle",
                $"\"{Path.GetFileName(path)}\" geri yüklenecek.\n\n" +
                "• Önce yedek, kendi ana parolasıyla tamamen çözülerek doğrulanır.\n" +
                "• Doğrulanırsa mevcut kasanın şifreli bir yedeği alınır, sonra geri yükleme yapılır.\n" +
                "• Kasa kilitlenir; geri yüklenen kasayı, yedeğin alındığı andaki ana parolayla açarsınız.",
                "Devam et")) return;
        using var pw = Dialogs.AskPassword("Yedeğin ana parolası", "Bu yedeğin oluşturulduğu andaki ana parolayı girin:");
        if (pw == null) return;
        using var buf = PasswordInput.ToUtf8(pw);
        var bytes = buf.Array;
        try
        {
            // Önce yalnızca doğrula (mevcut kasaya dokunmadan)
            await Task.Run(() =>
            {
                using var s = Crypton.Core.Vault.VaultSession.OpenBytes(path, File.ReadAllBytes(path), bytes);
            });
        }
        catch (Exception ex)
        {
            Status = "Geri yükleme YAPILMADI, mevcut kasa korunuyor: " + ErrorText.ToUserMessage(ex);
            StatusIsError = true;
            _app.Log.Write(SecurityEventType.BackupRestored, false, "Yedek doğrulanamadı: " + ErrorText.ToUserMessage(ex));
            return;
        }
        await _app.LockAsync("Yedekten geri yükleme için kilitlendi.");
        try
        {
            await Task.Run(() => _app.Backups.Restore(path, bytes, _app.Settings.AutoBackupKeep));
            _app.Log.Write(SecurityEventType.BackupRestored, true, "Yedek doğrulandı ve geri yüklendi; önceki kasanın yedeği alındı.");
            Dialogs.Info("Geri yükleme tamamlandı", "Yedek geri yüklendi. Kasayı, yedeğin ana parolasıyla açın.");
        }
        catch (Exception ex)
        {
            _app.Log.Write(SecurityEventType.BackupRestored, false, ErrorText.ToUserMessage(ex));
            Dialogs.Info("Geri yükleme başarısız", "Geri yükleme YAPILMADI, mevcut kasa korunuyor: " + ErrorText.ToUserMessage(ex), error: true);
        }
    }
}

// ------------------------------------------------------------------ Güvenlik olayları

public sealed class SecurityViewModel : ObservableObject
{
    private readonly AppController _app;
    public SecurityViewModel(AppController app)
    {
        _app = app;
        RefreshCommand = new RelayCommand(Refresh);
        Refresh();
    }
    public ObservableCollection<SecurityEvent> Events { get; } = new();
    public ICommand RefreshCommand { get; }
    public string LogPath => _app.Paths.SecurityLogFile;

    public void Refresh()
    {
        Events.Clear();
        foreach (var e in _app.Log.ReadAll().Take(2000)) Events.Add(e);
    }
}

// ------------------------------------------------------------------ Şifre sağlığı

public sealed class HealthViewModel : ObservableObject
{
    private readonly AppController _app;
    private string? _summary;
    public HealthViewModel(AppController app)
    {
        _app = app;
        RefreshCommand = new AsyncCommand(RefreshAsync);
    }
    public ObservableCollection<PasswordAnalyzer.Finding> Findings { get; } = new();
    public string? Summary { get => _summary; set => Set(ref _summary, value); }
    public ICommand RefreshCommand { get; }
    public void Refresh() => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        var svc = _app.Vault;
        if (svc == null) return;
        try
        {
            var snap = await svc.GetSnapshotAsync();
            snap.Entries.RemoveAll(e => e.IsDeleted);
            var findings = PasswordAnalyzer.Audit(snap.Entries);
            Findings.Clear();
            foreach (var f in findings.OrderBy(f => f.Title)) Findings.Add(f);
            Summary = findings.Count == 0
                ? $"{snap.Entries.Count} kayıt incelendi; zayıf veya tekrar kullanılan şifre bulunmadı."
                : $"{snap.Entries.Count} kayıt incelendi; {findings.Select(f => f.EntryId).Distinct().Count()} kayıtta sorun var. Değerlendirme yalnızca bu cihazda yapılır; dış servise veri gönderilmez.";
        }
        catch (Exception ex)
        {
            Summary = ErrorText.ToUserMessage(ex);
        }
    }
}

