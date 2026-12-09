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
    private readonly DispatcherTimer _timer;

    // Kodun bilgileri
    private DateTimeOffset _codeExpiresAt;
    public string ServerUrl { get; }
    public string CertificateFingerprint { get; }

    // Sağdaki eşleştirilmiş cihaz listesinin AYRI vitrini
    public ICollectionView PairedView { get; }

    // ---------- KOD ----------

    public string? CurrentCode { get; private set; }

    public bool HasCode => CurrentCode != null;

    // Kod şu an kullanılabilir mi? (üretildi, kullanılmadı, süresi dolmadı)
    public bool IsCodeActive =>
        CurrentCode is { } code && _security.IsPairingCodeActive(code);

    public string CodeStatusText
    {
        get
        {
            if (CurrentCode == null)
            {
                return "Henüz kod üretilmedi.";
            }

            TimeSpan left = _codeExpiresAt - DateTimeOffset.UtcNow;

            if (left <= TimeSpan.Zero)
            {
                return "Kodun süresi doldu. Yeni bir kod üretin.";
            }

            if (!IsCodeActive)
                return "Bu kod kullanıldı veya iptal edildi. Yeni bir kod üretin.";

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
    [NotifyCanExecuteChangedFor(nameof(ConfirmRevokeCommand))]
    private bool isConfirmingRevoke;

    public string RevokeQuestion =>
        SelectedPairedDevice == null
            ? ""
            : $"{SelectedPairedDevice.Name} için eşleştirme iptal edilsin mi? Bu bilgisayar panele bir daha bağlanamaz; tekrar kullanmak için yeniden eşleştirmek gerekir. Etkin kısıtlamalar cihazdaki bitiş saatine kadar sürebilir.";

    public PairingViewModel(ISecurityService security,
                            ObservableCollection<Device> devices,
                            string serverUrl, string certificateFingerprint)
    {
        _security = security;
        _devices = devices;
        ServerUrl = serverUrl;
        CertificateFingerprint = certificateFingerprint;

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
    }

    private bool CanGenerateCode() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanGenerateCode))]
    private void GenerateCode()
    {
        IsBusy = true;
        StatusText = "";

        try
        {
            var result = _security.CreatePairingCode();

            // Yeni kod gelince eski kod geçersiz olur
            CurrentCode = result.Code;
            _codeExpiresAt = result.ExpiresAtUtc;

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

    private bool CanConfirmRevoke() => !IsBusy && IsConfirmingRevoke && SelectedPairedDevice != null;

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
            bool ok = await _security.RevokeDeviceAsync(device.Id);

            if (ok)
            {
                _devices.Remove(device);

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
        _security.CancelPairingCode();

        StatusText = "";
        SearchText = "";
        SelectedPairedDevice = null;
        IsConfirmingRevoke = false;

        RefreshCodeState();
    }
}