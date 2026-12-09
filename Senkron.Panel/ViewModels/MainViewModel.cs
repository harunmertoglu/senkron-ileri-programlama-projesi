using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;
using Senkron.Panel.Services;

namespace Senkron.Panel.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public LoginViewModel LoginVm { get; }
    public DevicesViewModel DevicesVm { get; }
    public ModesViewModel ModesVm { get; }
    public ActivityViewModel ActivityVm { get; }
    public PairingViewModel PairingVm { get; }

    // Giriş yapıldı mı?
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoginVisible))]
    private bool isLoggedIn;

    // Giriş ekranı görünsün mü? (giriş yapılmadıysa)
    public bool IsLoginVisible => !IsLoggedIn;

    public MainViewModel()
    {
        // Ortak nesneler: hepsinden TEK bir tane oluşturulur
        var security = new MockSecurityService();
        var catalog = new ModeCatalog();
        var log = new ActivityLog();

        // Örnek geçmiş (sunucu gelince silinecek). 90 = cihaz sayısı
        log.AddSampleHistory(90);

        LoginVm = new LoginViewModel(security, () => IsLoggedIn = true);
        DevicesVm = new DevicesViewModel(catalog, log);
        ModesVm = new ModesViewModel(catalog, log);
        ActivityVm = new ActivityViewModel(log);
        PairingVm = new PairingViewModel(security, DevicesVm.Devices, log);
    }

    [RelayCommand]
    private void Logout()
    {
        IsLoggedIn = false;
        LoginVm.Reset();
        PairingVm.Reset();
    }
}