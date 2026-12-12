using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using Crypton.App.Services;

namespace Crypton.Tests;

public class UiTests
{
    private sealed class Model : INotifyPropertyChanged
    {
        private string _password = "";
        public string Password
        {
            get => _password;
            set { _password = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Password))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static void Sta(Action a)
    {
        Exception? failure = null;
        var t = new Thread(() => { try { a(); } catch (Exception ex) { failure = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (failure != null) throw new Exception("STA testi başarısız", failure);
    }

    [Fact]
    public void Shake_TriggerIncrement_StartsAnimationAndSetsError()
    {
        Sta(() =>
        {
            var box = new TextBox();
            Shake.SetTrigger(box, 0);
            Assert.False(box.RenderTransform is System.Windows.Media.TranslateTransform);
            Shake.SetTrigger(box, 1);
            var t = Assert.IsType<System.Windows.Media.TranslateTransform>(box.RenderTransform);
            if (System.Windows.SystemParameters.ClientAreaAnimation)
                Assert.True(t.HasAnimatedProperties);
            Shake.Flag(box);
            Assert.True(Shake.GetHasError(box));
            Shake.Clear(box);
            Assert.False(Shake.GetHasError(box));
        });
    }

    /// <summary>Kayıt düzenleyicideki PasswordBox: boş başlangıç değeriyle de kullanıcı girişi modele yazılmalı.</summary>
    [Fact]
    public void PasswordBoxHelper_EmptyInitialValue_UserInputReachesModel()
    {
        Sta(() =>
        {
            var model = new Model();
            var pb = new PasswordBox { DataContext = model };
            BindingOperations.SetBinding(pb, PasswordBoxHelper.BoundPasswordProperty, new Binding(nameof(Model.Password)) { Mode = BindingMode.TwoWay });
            pb.Password = "ornek-yazilan";
            Assert.Equal("ornek-yazilan", model.Password);

            model.Password = "uretilen-ornek";
            Assert.Equal("uretilen-ornek", pb.Password);
            pb.Password = "tekrar-yazilan";
            Assert.Equal("tekrar-yazilan", model.Password);
        });
    }
}
