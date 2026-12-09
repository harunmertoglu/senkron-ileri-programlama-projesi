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

    public string LoginButtonText => IsBusy ? "Giriş yapılıyor..." : _passwordConfigured ? "Giriş Yap" : "Parolayı Oluştur";
    public string PasswordPrompt => _passwordConfigured ? "Yönetim paneli parolası" : "İlk kullanımda en az 12 karakterli bir parola belirleyin.";
    private bool _passwordConfigured;

    // security: giriş kontrolünü yapacak hizmet
    // onSuccess: giriş başarılı olunca çalışacak iş
    public LoginViewModel(ISecurityService security, Action onSuccess)
    {
        _security = security;
        _onSuccess = onSuccess;
        _passwordConfigured = security.IsPasswordConfigured;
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
                _passwordConfigured = true;
                OnPropertyChanged(nameof(PasswordPrompt));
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
            ErrorText = "Giriş tamamlanamadı.";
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