using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Services;

namespace Senkron.Panel.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly ISecurityService _security;
    private readonly Action _onSuccess;

    // Ekrana "parola kutusunu boşalt" demek için
    public event EventHandler? PasswordCleared;

    // Parola kutusu bu özelliği doldurur (kutu doğrudan bağlanamaz)
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string password = "";

    [ObservableProperty]
    private string errorText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    [NotifyPropertyChangedFor(nameof(LoginButtonText))]
    private bool isBusy;

    public string LoginButtonText => IsBusy ? "Giriş yapılıyor..." : "Giriş Yap";

    // security: giriş kontrolünü yapacak hizmet
    // onSuccess: giriş başarılı olunca çalışacak iş
    public LoginViewModel(ISecurityService security, Action onSuccess)
    {
        _security = security;
        _onSuccess = onSuccess;
    }

    private bool CanLogin() => !IsBusy && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task LoginAsync()
    {
        IsBusy = true;
        ErrorText = "";

        try
        {
            var result = await _security.LoginAsync(Password);

            // Başarılı da olsa başarısız da olsa parola kutusunu boşalt
            ClearPassword();

            if (result.Success)
            {
                _onSuccess();
            }
            else
            {
                ErrorText = result.Message;
            }
        }
        catch (Exception)
        {
            ClearPassword();
            ErrorText = "Giriş sırasında bir hata oluştu. Sunucuya ulaşılamıyor olabilir.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Çıkış yapılınca ekranı ilk haline getirir
    public void Reset()
    {
        ErrorText = "";
        ClearPassword();
    }

    private void ClearPassword()
    {
        Password = "";
        PasswordCleared?.Invoke(this, EventArgs.Empty);
    }
}