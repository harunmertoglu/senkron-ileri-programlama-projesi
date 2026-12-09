using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;
using Senkron.Panel.Services;

namespace Senkron.Panel.ViewModels;

public partial class PairingViewModel : ObservableObject
{
    private readonly ISecurityService _security;
    private readonly ObservableCollection<Device> _devices;
    private readonly ActivityLog _log;
    private readonly DispatcherTimer _timer;

    // Üretilen en yüksek cihaz numarası (yeni cihaz bir sonrakini alır)
    private int _lastDeviceNumber;

    // Kodun bilgileri
    private DateTime _codeExpiresAt;
    private bool _codeUsed;

    // Sağdaki eşleştirilmiş cihaz listesinin AYRI vitrini
    public ICollectionView PairedView { get; }

    // ---------- KOD ----------

    public string? CurrentCode { get; private set; }

    public bool HasCode => CurrentCode != null;

    // Kod şu an kullanılabilir mi? (üretildi, kullanılmadı, süresi dolmadı)
    public bool IsCodeActive =>
        CurrentCode != null && !_codeUsed && DateTime.Now < _codeExpiresAt;

    public string CodeStatusText
    {
        get
        {
            if (CurrentCode == null)
            {
                return "Henüz kod üretilmedi.";
            }

            if (_codeUsed)
            {
                return "Bu kod kullanıldı. Her kod yalnızca bir kez kullanılabilir.";
            }

            TimeSpan left = _codeExpiresAt - DateTime.Now;

            if (left <= TimeSpan.Zero)
            {
                return "Kodun süresi doldu. Yeni bir kod üretin.";
            }

            return $"Geçerli. Kalan süre: {left.ToString(@"mm\:ss")}";
        }
    }

    // ---------- DİĞER VERİLER ----------

    [ObservableProperty]
    private string statusText = "";

    [ObservableProperty]
    private string searchText = "";

    [ObservableProperty]
    private string pairedCountText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GenerateCodeCommand))]
    [NotifyCanExecuteChangedFor(nameof(AskRevokeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRevokeCommand))]
    private bool isBusy;

    // Sağdaki listede seçili cihaz
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RevokeQuestion))]
    [NotifyCanExecuteChangedFor(nameof(AskRevokeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRevokeCommand))]
    private Device? selectedPairedDevice;

    // "Emin misiniz?" kutusu açık mı?
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskRevokeCommand))]
    private bool isConfirmingRevoke;

    public string RevokeQuestion =>
        SelectedPairedDevice == null
            ? ""
            : $"{SelectedPairedDevice.Name} için eşleştirme iptal edilsin mi? Bu bilgisayar panele bir daha bağlanamaz; tekrar kullanmak için yeniden eşleştirmek gerekir.";

    public PairingViewModel(ISecurityService security,
                            ObservableCollection<Device> devices,
                            ActivityLog log)
    {
        _security = security;
        _devices = devices;
        _log = log;

        // Mevcut en yüksek numarayı bul (PC-90 -> 90)
        foreach (var device in _devices)
        {
            if (device.Name.StartsWith("PC-")
                && int.TryParse(device.Name.Substring(3), out int number)
                && number > _lastDeviceNumber)
            {
                _lastDeviceNumber = number;
            }
        }

        // AYRI vitrin: Cihazlar ekranının filtresiyle karışmasın
        PairedView = new CollectionViewSource { Source = _devices }.View;
        PairedView.Filter = FilterPaired;

        _devices.CollectionChanged += (_, _) => UpdateCountText();
        UpdateCountText();

        // Kodun kalan süresi için her saniye çalışan saat
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            if (HasCode)
            {
                RefreshCodeState();
            }
        };
        _timer.Start();
    }

    // ---------- LİSTE ARAMA ----------

    partial void OnSearchTextChanged(string value) => PairedView.Refresh();

    private bool FilterPaired(object item)
    {
        if (item is not Device device)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(SearchText)
            || device.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateCountText()
    {
        PairedCountText = $"Eşleştirilmiş cihaz: {_devices.Count}";
    }

    // Seçim değişince açık onay kutusunu kapat
    partial void OnSelectedPairedDeviceChanged(Device? value)
    {
        IsConfirmingRevoke = false;
    }

    // ---------- KOD ÜRETME ----------

    // Kod bilgileri değişince ekrandaki ilgili yerleri yeniler
    private void RefreshCodeState()
    {
        OnPropertyChanged(nameof(CurrentCode));
        OnPropertyChanged(nameof(HasCode));
        OnPropertyChanged(nameof(IsCodeActive));
        OnPropertyChanged(nameof(CodeStatusText));

        CopyCodeCommand.NotifyCanExecuteChanged();
        SimulateDeviceUseCommand.NotifyCanExecuteChanged();
    }

    private bool CanGenerateCode() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanGenerateCode))]
    private async Task GenerateCodeAsync()
    {
        IsBusy = true;
        StatusText = "";

        try
        {
            var result = await _security.CreatePairingCodeAsync();

            // Yeni kod gelince eski kod geçersiz olur
            CurrentCode = result.Code;
            _codeExpiresAt = result.ExpiresAt;
            _codeUsed = false;

            // Kodun KENDİSİ geçmişe yazılmaz, yalnızca "üretildi" bilgisi yazılır
            _log.Add(ActivityLog.PanelName, ActivityCategory.Command,
                     "Eşleştirme kodu üretildi");

            RefreshCodeState();
        }
        catch (Exception)
        {
            StatusText = "Kod üretilemedi. Sunucuya ulaşılamıyor olabilir.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanCopyCode() => IsCodeActive;

    [RelayCommand(CanExecute = nameof(CanCopyCode))]
    private void CopyCode()
    {
        try
        {
            Clipboard.SetText(CurrentCode!);
            StatusText = "Kod panoya kopyalandı.";
        }
        catch (Exception)
        {
            StatusText = "Panoya kopyalanamadı. Kodu elle yazın.";
        }
    }

    // ---------- TEST ARACI (sunucu gelince kalkacak) ----------

    // Gerçekte öğrenci bilgisayarı kodu girince sunucu panele "cihaz eşleşti" der.
    // Burada bunu elle taklit ediyoruz.
    private bool CanSimulateDeviceUse() => IsCodeActive;

    [RelayCommand(CanExecute = nameof(CanSimulateDeviceUse))]
    private void SimulateDeviceUse()
    {
        _lastDeviceNumber++;
        string name = $"PC-{_lastDeviceNumber:00}";

        _devices.Add(new Device
        {
            Name = name,
            IsOnline = true,
            InternetOpen = true,
            LastSeen = DateTime.Now,
            ActiveMode = "Normal"
        });

        // Kod bir kez kullanıldı, artık geçersiz
        _codeUsed = true;

        _log.Add(name, ActivityCategory.Connection, "Cihaz eşleşti ve panele bağlandı");

        StatusText = $"{name} eşleşti ve Cihazlar listesine eklendi.";
        RefreshCodeState();
    }

    // ---------- EŞLEŞTİRMEYİ İPTAL ETME ----------

    private bool CanAskRevoke() =>
        !IsBusy && !IsConfirmingRevoke && SelectedPairedDevice != null;

    // 1. adım: "Eşleştirmeyi İptal Et" butonu onay kutusunu açar
    [RelayCommand(CanExecute = nameof(CanAskRevoke))]
    private void AskRevoke()
    {
        StatusText = "";
        IsConfirmingRevoke = true;
    }

    [RelayCommand]
    private void CancelRevoke()
    {
        IsConfirmingRevoke = false;
    }

    private bool CanConfirmRevoke() => !IsBusy && SelectedPairedDevice != null;

    // 2. adım: "Evet, iptal et"
    [RelayCommand(CanExecute = nameof(CanConfirmRevoke))]
    private async Task ConfirmRevokeAsync()
    {
        var device = SelectedPairedDevice;

        if (device == null)
        {
            return;
        }

        IsBusy = true;

        try
        {
            bool ok = await _security.RevokeDeviceAsync(device.Name);

            if (ok)
            {
                _devices.Remove(device);

                _log.Add(device.Name, ActivityCategory.Command,
                         "Cihaz kimliği panelden iptal edildi");

                StatusText = $"{device.Name} için eşleştirme iptal edildi ve cihaz listeden kaldırıldı.";
            }
            else
            {
                StatusText = $"{device.Name} için eşleştirme iptal edilemedi. Daha sonra tekrar deneyin.";
            }
        }
        catch (Exception)
        {
            StatusText = "İptal sırasında bir hata oluştu. Sunucuya ulaşılamıyor olabilir.";
        }
        finally
        {
            IsConfirmingRevoke = false;
            IsBusy = false;
        }
    }

    // ---------- ÇIKIŞ YAPILINCA ----------

    // Çıkışta açık kod geçersiz kılınır ve ekran sıfırlanır
    public void Reset()
    {
        CurrentCode = null;
        _codeUsed = false;

        StatusText = "";
        SearchText = "";
        SelectedPairedDevice = null;
        IsConfirmingRevoke = false;

        RefreshCodeState();
    }
}