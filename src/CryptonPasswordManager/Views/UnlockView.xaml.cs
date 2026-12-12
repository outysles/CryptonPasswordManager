using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Crypton.App.ViewModels;

namespace Crypton.App.Views;

public partial class UnlockView : UserControl
{
    public UnlockView()
    {
        InitializeComponent();
        Loaded += (_, _) => Pw.Focus();
    }

    private async Task UnlockAsync()
    {
        if (DataContext is not UnlockViewModel vm) return;
        await vm.UnlockAsync(Pw.SecurePassword);
        Pw.Clear();
        if (IsLoaded) Pw.Focus();
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e) => await UnlockAsync();

    private async void Pw_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await UnlockAsync();
    }
}
