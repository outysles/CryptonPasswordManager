using System.Diagnostics;
using System.Security;
using System.Windows.Input;
using Crypton.App.Mvvm;
using Crypton.App.Services;
using Crypton.Core.Model;
using Crypton.Core.Storage;

namespace Crypton.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppController _app;
    private string? _status;
    private bool _error;
    private bool _busy;

    public SettingsViewModel(AppController app)
    {
        _app = app;
        var s = app.Settings;
        InactivityMinutes = s.InactivityLockMinutes;
        ClipboardSeconds = s.ClipboardClearSeconds;
        RevealSeconds = s.RevealPasswordSeconds;
        CloseAction = s.CloseAction;
        BackupHours = s.AutoBackupIntervalHours;
        BackupKeep = s.AutoBackupKeep;
        Save = new RelayCommand(DoSave);
        OpenData = new RelayCommand(() => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_app.Paths.Root}\"") { UseShellExecute = true }));
    }

    private int _section;

    /// <summary>Alt menü: 0 Genel, 1 Ana parola, 2 Veriler.</summary>
    public int Section
    {
        get => _section;
        set
        {
            if (!Set(ref _section, value)) return;
            Status = null;
            Raise(nameof(IsGeneral));
            Raise(nameof(IsPassword));
            Raise(nameof(IsData));
        }
    }
    public bool IsGeneral => Section == 0;
    public bool IsPassword => Section == 1;
    public bool IsData => Section == 2;

    public int InactivityMinutes { get; set; }
    public int ClipboardSeconds { get; set; }
    public int RevealSeconds { get; set; }
    public CloseAction CloseAction { get; set; }
    public int BackupHours { get; set; }
    public int BackupKeep { get; set; }
    public string DataPath => _app.Paths.Root;
    public string KdfInfo => _app.Vault is { } v
        ? $"Argon2id: {v.Session.Kdf.MemoryKiB / 1024} MiB bellek, {v.Session.Kdf.Iterations} geçiş, paralellik {v.Session.Kdf.Parallelism}"
        : "";
    public static IReadOnlyList<KeyValuePair<CloseAction, string>> CloseActions { get; } = new[]
    {
        new KeyValuePair<CloseAction, string>(CloseAction.Ask, "Her seferinde sor"),
        new(CloseAction.MinimizeToTray, "Tepsiye küçült"),
        new(CloseAction.Exit, "Tamamen çık"),
    };
    public FieldState CurPwField { get; } = new();
    public FieldState NewPwField { get; } = new();
    public FieldState NewPw2Field { get; } = new();
    public string? Status { get => _status; set => Set(ref _status, value); }
    public bool StatusIsError { get => _error; set => Set(ref _error, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }
    public ICommand Save { get; }
    public ICommand OpenData { get; }

    private void DoSave()
    {
        var s = _app.Settings;
        s.InactivityLockMinutes = InactivityMinutes;
        s.ClipboardClearSeconds = ClipboardSeconds;
        s.RevealPasswordSeconds = RevealSeconds;
        s.CloseAction = CloseAction;
        s.AutoBackupIntervalHours = BackupHours;
        s.AutoBackupKeep = BackupKeep;
        try
        {
            _app.SaveSettings();
            Status = "Ayarlar kaydedildi.";
            StatusIsError = false;
        }
        catch (Exception ex)
        {
            Status = ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
    }

    public async Task ChangePasswordAsync(SecureString current, SecureString next, SecureString confirm)
    {
        CurPwField.Clear();
        NewPwField.Clear();
        NewPw2Field.Clear();
        if (current.Length == 0) CurPwField.Fail("Mevcut ana parola zorunludur.");
        if (next.Length == 0) NewPwField.Fail("Yeni ana parola zorunludur.");
        else if (next.Length < 10) NewPwField.Fail("Yeni ana parola en az 10 karakter olmalı.");
        if (confirm.Length == 0) NewPw2Field.Fail("Yeni ana parolayı tekrar girin.");
        else if (!NewPwField.HasError && !PasswordInput.AreEqual(next, confirm)) NewPw2Field.Fail("Yeni parolalar aynı değil.");
        if (CurPwField.HasError || NewPwField.HasError || NewPw2Field.HasError)
        {
            Status = "Ana parola DEĞİŞTİRİLMEDİ: zorunlu alanları kontrol edin.";
            StatusIsError = true;
            return;
        }
        Busy = true;
        Status = "Ana parola değiştiriliyor (Argon2id yeniden ölçülüyor)…";
        StatusIsError = false;
        try
        {
            await _app.ChangeMasterPasswordAsync(current, next);
            Status = "Ana parola değiştirildi. Not: Daha önce alınmış yedekler ve kopyalanmış kasa dosyaları ESKİ parolayla açılmaya devam eder.";
            Raise(nameof(KdfInfo));
        }
        catch (Exception ex)
        {
            Status = "Ana parola DEĞİŞTİRİLMEDİ: " + ErrorText.ToUserMessage(ex);
            StatusIsError = true;
        }
        finally
        {
            Busy = false;
        }
    }
}
