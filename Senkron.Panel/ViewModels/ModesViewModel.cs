using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;

namespace Senkron.Panel.ViewModels;

public partial class ModesViewModel : ObservableObject
{
    // Ortak mod defteri (Cihazlar ekranıyla aynı nesne)
    private readonly ModeCatalog _catalog;

    // Soldaki mod listesi
    public ObservableCollection<ModeDefinition> Modes => _catalog.Modes;

    // TASLAK: formda yapılan değişiklikler Kaydet'e basılana kadar burada durur
    public ObservableCollection<string> DraftApps { get; } = new();

    // Listede seçili mod
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditable))]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    [NotifyPropertyChangedFor(nameof(EndTimeInfo))]
    private ModeDefinition? selectedMode;

    // Taslakta internet açık mı?
    [ObservableProperty]
    private bool draftInternetOpen;

    // "Uygulama ekle" kutusuna yazılan ad
    [ObservableProperty]
    private string newAppName = "";

    // Engellenen uygulamalar listesinde seçili ad
    [ObservableProperty]
    private string? selectedApp;

    // Kaydedildi / kaydedilmemiş değişiklik var gibi bilgi yazısı
    [ObservableProperty]
    private string statusText = "";

    // Seçili mod kilitli mi? (Normal)
    public bool IsLocked => SelectedMode?.IsLocked == true;

    // Seçili mod düzenlenebilir mi?
    public bool IsEditable => SelectedMode != null && !SelectedMode.IsLocked;

    // Bitiş zamanı bilgi yazısı
    public string EndTimeInfo
    {
        get
        {
            if (SelectedMode == null)
            {
                return "";
            }

            return "Sınav modu ve tüm kısıtlamalar süreyle uygulanır. Süre dolunca öğrenci cihazı Normal moda döner.";
        }
    }

    // Taslak, kayıtlı moddan farklı mı?
    public bool HasChanges
    {
        get
        {
            if (SelectedMode is not { IsLocked: false } mode)
            {
                return false;
            }

            return DraftInternetOpen != mode.InternetOpen
                || !DraftApps.SequenceEqual(mode.BlockedApps);
        }
    }

    // Kaydedilmemiş değişiklik varken mod listesi kilitlenir
    public bool CanChangeSelection => !HasChanges;

    // Taslağın tek satırlık önizlemesi
    public string PreviewText =>
        SelectedMode == null
            ? ""
            : ModeDefinition.BuildSummary(DraftInternetOpen, DraftApps, SelectedMode.CreateProfile().ModeType == Senkron.Shared.Enums.PolicyModeType.Exam || !DraftInternetOpen || DraftApps.Count > 0);

    // Taslakta hiçbir kısıtlama kalmıyorsa uyarı
    public string WarningText
    {
        get
        {
            if (!IsEditable)
            {
                return "";
            }

            return DraftInternetOpen && DraftApps.Count == 0
                ? "Dikkat: Bu ayarlarla bu modda hiçbir kısıtlama kalmıyor (internet açık, engellenen uygulama yok)."
                : "";
        }
    }

    public ModesViewModel(ModeCatalog catalog)
    {
        _catalog = catalog;

        // Taslak listesi değişince (ekle/kaldır) durumu yenile
        DraftApps.CollectionChanged += (_, _) => RefreshChangeState();

        // Başlangıçta ilk mod (Normal) seçili olsun
        SelectedMode = Modes[0];
    }

    // ---------- TASLAK YÖNETİMİ ----------

    // Mod seçimi değişince taslağı yeni modun ayarlarıyla doldur
    partial void OnSelectedModeChanged(ModeDefinition? value) => LoadDraft();

    partial void OnDraftInternetOpenChanged(bool value) => RefreshChangeState();

    partial void OnNewAppNameChanged(string value) => AddAppCommand.NotifyCanExecuteChanged();

    partial void OnSelectedAppChanged(string? value) => RemoveAppCommand.NotifyCanExecuteChanged();

    // Taslağı seçili modun kayıtlı ayarlarıyla doldurur
    private void LoadDraft()
    {
        DraftApps.Clear();

        if (SelectedMode != null)
        {
            DraftInternetOpen = SelectedMode.InternetOpen;

            foreach (var app in SelectedMode.BlockedApps)
            {
                DraftApps.Add(app);
            }
        }

        NewAppName = "";
        SelectedApp = null;

        RefreshChangeState();
        StatusText = "";
    }

    // Taslak değişince ekrandaki ilgili yazıları ve butonları yeniler
    private void RefreshChangeState()
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(CanChangeSelection));
        OnPropertyChanged(nameof(PreviewText));
        OnPropertyChanged(nameof(WarningText));

        SaveCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        AddAppCommand.NotifyCanExecuteChanged();
        RemoveAppCommand.NotifyCanExecuteChanged();

        if (HasChanges)
        {
            StatusText = "Kaydedilmemiş değişiklikler var.";
        }
    }

    // ---------- UYGULAMA LİSTESİ ----------

    private bool CanAddApp()
    {
        if (!IsEditable || string.IsNullOrWhiteSpace(NewAppName))
        {
            return false;
        }

        // Aynı ad iki kez eklenemez (büyük/küçük harf fark etmez)
        return !DraftApps.Contains(NewAppName.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    [RelayCommand(CanExecute = nameof(CanAddApp))]
    private void AddApp()
    {
        DraftApps.Add(NewAppName.Trim());
        NewAppName = "";
    }

    private bool CanRemoveApp() => IsEditable && SelectedApp != null;

    [RelayCommand(CanExecute = nameof(CanRemoveApp))]
    private void RemoveApp()
    {
        DraftApps.Remove(SelectedApp!);
    }

    // ---------- KAYDET / VAZGEÇ ----------

    private bool CanSave() => HasChanges;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var mode = SelectedMode!;

        try
        {
            var apps = DraftApps.ToList();
            _catalog.Save(mode, DraftInternetOpen, apps);
            mode.InternetOpen = DraftInternetOpen;
            mode.BlockedApps = apps;
            RefreshChangeState();
            StatusText = "Kaydedildi. Yeni ayarlar bir sonraki mod komutunda uygulanır.";
        }
        catch (Exception)
        {
            StatusText = "Mod kaydedilemedi. Düzenlemeniz korunuyor.";
        }
    }

    private bool CanCancel() => HasChanges;

    // Taslağı atar, kayıtlı ayarları geri yükler
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        LoadDraft();
    }
}