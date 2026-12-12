using System.Security;
using System.Windows.Input;
using Crypton.App.Mvvm;
using Crypton.App.Services;
using Crypton.Core.Model;

namespace Crypton.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private object? _current;
    public AppController App { get; }

    public object? Current
    {
        get => _current;
        set
        {
            if (_current is IDisposable d && !ReferenceEquals(_current, value)) d.Dispose();
            Set(ref _current, value);
        }
    }

    public ICommand LockCommand { get; }

    public MainViewModel(AppController app)
    {
        App = app;
        LockCommand = new AsyncCommand(() => App.LockAsync("Kullanıcı kilitledi."), () => App.IsUnlocked);
        app.Locked += reason => Current = new UnlockViewModel(this, reason);
        app.UnlockedEvent += () => Current = new WorkspaceViewModel(this);
        Current = App.VaultExists ? new UnlockViewModel(this, null) : new SetupViewModel(this);
    }
}

/// <summary>İlk kullanım: bu bilgisayar için yeni kasa oluşturma.</summary>
public sealed class SetupViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string? _error;
    private string? _status;
    private bool _busy;
    private bool _understood;

    public SetupViewModel(MainViewModel main) => _main = main;

    public string? Error { get => _error; set => Set(ref _error, value); }
    public string? Status { get => _status; set => Set(ref _status, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }
    public bool Understood
    {
        get => _understood;
        set { if (Set(ref _understood, value) && value) UnderstoodField.Clear(); }
    }
    public FieldState PwField { get; } = new();
    public FieldState Pw2Field { get; } = new();
    public FieldState UnderstoodField { get; } = new();

    /// <summary>Parolalar SecureString olarak gelir, string'e çevrilmez.</summary>
    public async Task CreateVaultAsync(SecureString pw, SecureString confirm)
    {
        Error = null;
        PwField.Clear();
        Pw2Field.Clear();
        UnderstoodField.Clear();
        if (pw.Length == 0) PwField.Fail("Ana parola zorunludur.");
        else if (pw.Length < 10) PwField.Fail("Ana parola en az 10 karakter olmalı. Birkaç kelimeden oluşan uzun bir parola önerilir.");
        if (confirm.Length == 0) Pw2Field.Fail("Ana parolayı tekrar girin.");
        else if (!PwField.HasError && !PasswordInput.AreEqual(pw, confirm)) Pw2Field.Fail("Parolalar aynı değil.");
        if (!Understood) UnderstoodField.Fail("Devam etmek için bu uyarıyı onaylamanız gerekiyor.");
        if (PwField.HasError || Pw2Field.HasError || UnderstoodField.HasError) return;
        Busy = true;
        Status = "Bu bilgisayar için Argon2id parametreleri ölçülüyor ve kasa oluşturuluyor…";
        try
        {
            await _main.App.CreateVaultAsync(pw);
        }
        catch (Exception ex)
        {
            Error = ErrorText.ToUserMessage(ex);
        }
        finally
        {
            Busy = false;
            Status = null;
        }
    }
}

public sealed class UnlockViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string? _error;
    private bool _busy;

    public UnlockViewModel(MainViewModel main, string? reason)
    {
        _main = main;
        Reason = reason;
    }

    public string? Reason { get; }
    public string? Error { get => _error; set => Set(ref _error, value); }
    public bool Busy { get => _busy; set => Set(ref _busy, value); }
    public FieldState PwField { get; } = new();

    public async Task UnlockAsync(SecureString password)
    {
        if (Busy) return;
        Error = null;
        PwField.Clear();
        if (password.Length == 0)
        {
            PwField.Fail("Ana parola zorunludur.");
            return;
        }
        Busy = true;
        try
        {
            await _main.App.UnlockAsync(password);
        }
        catch (Exception ex)
        {
            Error = ErrorText.ToUserMessage(ex);
        }
        finally
        {
            Busy = false;
        }
    }
}

public sealed class WorkspaceViewModel : ObservableObject, IDisposable
{
    private int _selectedTab;

    public WorkspaceViewModel(MainViewModel main)
    {
        App = main.App;
        Vault = new VaultViewModel(App);
        Trash = new TrashViewModel(App);
        Import = new ImportViewModel(App);
        Backup = new BackupViewModel(App);
        Security = new SecurityViewModel(App);
        Health = new HealthViewModel(App);
        Settings = new SettingsViewModel(App);
    }

    public AppController App { get; }
    public VaultViewModel Vault { get; }
    public TrashViewModel Trash { get; }
    public ImportViewModel Import { get; }
    public BackupViewModel Backup { get; }
    public SecurityViewModel Security { get; }
    public HealthViewModel Health { get; }
    public SettingsViewModel Settings { get; }

    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!Set(ref _selectedTab, value)) return;
            // 0 Kasa, 1 Çöp Kutusu, 2 İçe Aktarma, 3 Yedekleme, 4 Güvenlik, 5 Şifre Sağlığı, 6 Ayarlar
            if (value == 1) _ = Trash.RefreshAsync();
            if (value == 3) Backup.Refresh();
            if (value == 4) Security.Refresh();
            if (value == 5) Health.Refresh();
        }
    }

    public void Dispose()
    {
        Vault.Dispose();
        Trash.Dispose();
        Import.Dispose();
    }
}
