using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Senkron.Panel.ViewModels;

namespace Senkron.Panel.Views;

public partial class LoginScreen : UserControl
{
    public LoginScreen()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += OnIsVisibleChanged;
    }

    // ViewModel bağlanınca "parola kutusunu boşalt" zilini dinlemeye başla
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is LoginViewModel oldVm)
        {
            oldVm.PasswordCleared -= OnPasswordCleared;
        }

        if (e.NewValue is LoginViewModel newVm)
        {
            newVm.PasswordCleared += OnPasswordCleared;
        }
    }

    private void OnPasswordCleared(object? sender, EventArgs e)
    {
        PasswordInput.Clear();
    }

    // Parola kutusundaki değişikliği ViewModel'e taşır
    // (PasswordBox doğrudan {Binding} ile bağlanamaz)
    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel vm)
        {
            vm.Password = PasswordInput.Password;
        }
    }

    // Giriş ekranı görünür olunca imleç parola kutusunda olsun
    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            Dispatcher.InvokeAsync(() => { PasswordInput.Focus(); }, DispatcherPriority.Input);
        }
    }
}