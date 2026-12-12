using System.Windows;
using System.Windows.Controls;
using Crypton.App.ViewModels;

namespace Crypton.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private async void ChangePw_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm) return;
        await vm.ChangePasswordAsync(CurPw.SecurePassword, NewPw.SecurePassword, NewPw2.SecurePassword);
        CurPw.Clear();
        NewPw.Clear();
        NewPw2.Clear();
    }
}
