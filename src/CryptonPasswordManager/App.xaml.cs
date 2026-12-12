using System.Windows;
using System.Windows.Threading;
using Crypton.App.Mvvm;
using Crypton.App.Services;
using Crypton.App.ViewModels;
using Crypton.Core.Model;

namespace Crypton.App;

public partial class App : Application
{
    private Mutex? _single;
    private AppController? _controller;
    private TrayIcon? _tray;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Aynı veri klasörünü (aynı kasayı) iki örneğin açmasını engeller.
        var root = Crypton.Core.Storage.AppPaths.Default().Root.ToUpperInvariant();
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root)))[..16];
        _single = new Mutex(true, @"Local\CryptonPasswordManager." + key, out var first);
        if (!first)
        {
            MessageBox.Show("CryptonPasswordManager zaten çalışıyor. Sistem tepsisindeki simgeyi kullanın.", "CryptonPasswordManager",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Hata ayrıntıları (yığın izi, değerler) diske veya ağa yazılmaz; kullanıcıya yalnızca Türkçe özet gösterilir.
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Dialogs.Info("Hata", ErrorText.ToUserMessage(args.Exception), error: true);
        };
        AsyncCommand.ErrorHandler = ex => Dialogs.Info("Hata", ErrorText.ToUserMessage(ex), error: true);

        try
        {
            _controller = new AppController(Dispatcher);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Uygulama başlatılamadı: " + ErrorText.ToUserMessage(ex), "CryptonPasswordManager", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        var vm = new MainViewModel(_controller);
        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        _tray = new TrayIcon(ShowMain, () => _ = _controller.LockAsync("Tepsiden kilitlendi."), () => _ = ExitAsync());
        _controller.PropertyChanged += (_, _) => UpdateTray();
        UpdateTray();

        window.Closing += OnMainClosing;
        SessionEnding += async (_, _) => await ExitAsync();
        window.Show();
    }

    private void UpdateTray()
    {
        if (_controller == null || _tray == null) return;
        var state = _controller.IsUnlocked ? "Açık" : "Kilitli";
        _tray.SetStatus("Kasa " + state.ToLowerInvariant());
    }

    private void ShowMain()
    {
        var w = MainWindow;
        if (w == null) return;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private void OnMainClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting || _controller == null) return;
        e.Cancel = true;
        var action = _controller.Settings.CloseAction;
        if (action == Crypton.Core.Storage.CloseAction.Ask)
        {
            var (choice, remember) = Dialogs.AskClose();
            if (choice == null) return;
            action = choice.Value;
            if (remember)
            {
                _controller.Settings.CloseAction = action;
                _controller.SaveSettings();
            }
        }
        if (action == Crypton.Core.Storage.CloseAction.Exit)
        {
            _ = ExitAsync();
            return;
        }
        MainWindow!.Hide();
        _tray?.Balloon("CryptonPasswordManager tepside çalışıyor", "Tamamen çıkmak için tepsi menüsünde \"Tamamen çık\"ı seçin.");
    }

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            if (_controller != null) await _controller.ShutdownAsync();
        }
        catch (Exception) { /* kilitleme hatası çıkışı engellememeli */ }
        _tray?.Dispose();
        _tray = null;
        // Pencerenin kapanma olayı içinden çağrılmış olabiliriz; Close/Shutdown o olay bittikten sonra çalışmalı.
        _ = Dispatcher.BeginInvoke(() =>
        {
            try { MainWindow?.Close(); } catch (InvalidOperationException) { }
            Shutdown();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        try { _single?.ReleaseMutex(); } catch { }
        base.OnExit(e);
        // Arka planda süreç kalmasın (sistem olay iş parçacıkları vb.). Kasa bu noktada zaten kilitlenmiş durumda.
        Environment.Exit(e.ApplicationExitCode);
    }
}
