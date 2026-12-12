using System.Security;
using System.Windows.Input;
using System.Windows.Threading;
using Crypton.App.Mvvm;
using Crypton.Core.Crypto;
using Crypton.Core.Model;
using Crypton.Core.Security;
using Crypton.Core.Services;
using Crypton.Core.Storage;
using Crypton.Core.Tools;
using Crypton.Core.Vault;
using Microsoft.Win32;

namespace Crypton.App.Services;

/// <summary>Uygulama durumu: bu bilgisayardaki kasa, kilitleme kuralları, pano ve yedekler.</summary>
public sealed class AppController : ObservableObject
{
    private readonly Dispatcher _ui;
    private readonly RateLimiter _unlockLimiter = new(5, TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(30));
    private readonly DispatcherTimer _inactivityTimer;
    private long _lastActivityTicks = Environment.TickCount64;
    private volatile VaultSession? _session;
    private int _locking;

    public AppPaths Paths { get; }
    public AppSettings Settings { get; }
    public SecurityLog Log { get; }
    public BackupService Backups { get; }
    public ClipboardGuard Clipboard { get; }
    public LocalVaultService? Vault { get; private set; }

    public event Action<string?>? Locked;
    public event Action? UnlockedEvent;

    public bool IsUnlocked => _session != null;
    public bool VaultExists => File.Exists(Paths.VaultFile);

    public AppController(Dispatcher ui)
    {
        _ui = ui;
        Paths = AppPaths.Default();
        Settings = AppSettings.Load(Paths.SettingsFile);
        Log = new SecurityLog(Paths.SecurityLogFile);
        Backups = new BackupService(Paths);
        Clipboard = new ClipboardGuard(new WpfClipboardBackend(), a => _ui.BeginInvoke(a));

        InputManager.Current.PreProcessInput += (_, e) =>
        {
            if (e.StagingItem.Input is MouseButtonEventArgs or KeyEventArgs or MouseWheelEventArgs) Touch();
        };
        _inactivityTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, async (_, _) =>
        {
            if (!IsUnlocked) return;
            var idle = Environment.TickCount64 - Interlocked.Read(ref _lastActivityTicks);
            if (idle > Settings.InactivityLockMinutes * 60_000L)
                await LockAsync("Hareketsizlik nedeniyle kilitlendi.");
        }, _ui);
        _inactivityTimer.Start();

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Touch() => Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);

    public void SaveSettings()
    {
        Settings.Normalize();
        Settings.Save(Paths.SettingsFile);
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff
            or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            _ui.BeginInvoke(async () => await LockAsync("Windows oturumu kilitlendi/kapandı."));
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Suspend) return;
        if (_ui.CheckAccess()) _ = LockAsync("Cihaz uyku moduna geçti.");
        else
        {
            try { _ui.InvokeAsync(() => LockAsync("Cihaz uyku moduna geçti.")).Task.Unwrap().Wait(TimeSpan.FromSeconds(4)); }
            catch (AggregateException) { }
        }
    }

    public async Task CreateVaultAsync(SecureString password)
    {
        using var pw = PasswordInput.ToUtf8(password);
        var bytes = pw.Array;
        var session = await Task.Run(() =>
        {
            var kdf = Argon2.Calibrate();
            return VaultSession.Create(Paths.VaultFile, bytes, kdf);
        });
        OnUnlocked(session);
    }

    public async Task UnlockAsync(SecureString password)
    {
        if (_unlockLimiter.IsBlocked("local", out var wait))
            throw new CryptonException($"Çok fazla hatalı deneme. {Math.Ceiling(wait.TotalSeconds)} saniye sonra tekrar deneyin.");
        using var pw = PasswordInput.ToUtf8(password);
        var bytes = pw.Array;
        VaultSession session;
        try
        {
            session = await Task.Run(() => VaultSession.Open(Paths.VaultFile, bytes));
        }
        catch (WrongPasswordException)
        {
            _unlockLimiter.RecordFailure("local");
            Log.Write(SecurityEventType.UnlockFailed, false, "Yanlış ana parola veya değiştirilmiş kasa başlığı.");
            throw;
        }
        catch (VaultIntegrityException)
        {
            Log.Write(SecurityEventType.IntegrityFailure, false, "Kasa içeriğinin doğrulama etiketi tutmadı.");
            throw;
        }
        catch (VaultFormatException ex)
        {
            Log.Write(SecurityEventType.IntegrityFailure, false, ex.Message);
            throw;
        }
        _unlockLimiter.RecordSuccess("local");
        OnUnlocked(session);
    }

    private void OnUnlocked(VaultSession session)
    {
        _session = session;
        Vault = new LocalVaultService(session, Backups, Settings, Log);
        var vault = Vault;
        _ = Task.Run(async () =>
        {
            try { await vault.PurgeExpiredNowAsync(); }
            catch (Exception) { /* bir sonraki kayıtta yeniden denenir */ }
        });
        Log.Write(SecurityEventType.UnlockSucceeded, true);
        Touch();
        Raise(nameof(IsUnlocked));
        UnlockedEvent?.Invoke();
    }

    public async Task ChangeMasterPasswordAsync(SecureString current, SecureString next)
    {
        var vault = Vault ?? throw new CryptonException("Kasa açık değil.");
        using var cur = PasswordInput.ToUtf8(current);
        using var nw = PasswordInput.ToUtf8(next);
        Backups.CreateAutomatic("prepassword", Settings.AutoBackupKeep);
        var kdf = await Task.Run(() => Argon2.Calibrate());
        try
        {
            await vault.ChangePasswordAsync(cur.Array, nw.Array, kdf);
        }
        catch (WrongPasswordException)
        {
            Log.Write(SecurityEventType.PasswordChanged, false, "Mevcut ana parola doğrulanamadı.");
            throw new CryptonException("Mevcut ana parola yanlış.");
        }
        Log.Write(SecurityEventType.PasswordChanged, true, "Yeni salt ve yeni veri anahtarı üretildi.");
    }

    /// <summary>Kilitler: pano temizlenir, veri anahtarı bellekte sıfırlanır, görünüm verisi bırakılır.</summary>
    public Task LockAsync(string? reason)
    {
        if (!IsUnlocked) return Task.CompletedTask;
        if (Interlocked.Exchange(ref _locking, 1) == 1) return Task.CompletedTask;
        try
        {
            Clipboard.ClearIfOwned();
            var session = _session;
            _session = null;
            Vault = null;
            session?.Dispose();
            Log.Write(SecurityEventType.Locked, true, reason);
            Raise(nameof(IsUnlocked));
            Locked?.Invoke(reason);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        finally
        {
            Interlocked.Exchange(ref _locking, 0);
        }
        return Task.CompletedTask;
    }

    public void CopySensitive(string text) =>
        Clipboard.CopySensitive(text, TimeSpan.FromSeconds(Settings.ClipboardClearSeconds));

    public async Task ShutdownAsync()
    {
        await LockAsync("Uygulama kapatıldı.");
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        Clipboard.Dispose();
    }
}
