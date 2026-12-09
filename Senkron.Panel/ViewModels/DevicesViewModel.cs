using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;

namespace Senkron.Panel.ViewModels;

public partial class DevicesViewModel : ObservableObject
{
    // Yanlışlıkla çok uzun süre yazılmasın (örnek sınır, hocayla netleştirilecek)
    private const int MaxExamMinutes = 300;

    // Ortak mod defteri ve ortak olay defteri (dışarıdan verilir)
    private readonly ModeCatalog _catalog;
    private readonly ActivityLog _log;

    // DEPO: bütün bilgisayarların listesi
    public ObservableCollection<Device> Devices { get; } = new();

    // VİTRİN: arama ve filtreye göre süzülmüş görünüm
    public ICollectionView DevicesView { get; }

    // Kullanılabilir modlar: ortak defterden gelir
    public ObservableCollection<ModeDefinition> Modes => _catalog.Modes;

    // Ekranda gösterilecek yazılar
    [ObservableProperty]
    private string selectionText = "";

    [ObservableProperty]
    private string summaryText = "";

    [ObservableProperty]
    private string shownText = "";

    [ObservableProperty]
    private string retryButtonText = "Hatalıları Yeniden Dene";

    // Arama ve filtre
    [ObservableProperty]
    private string searchText = "";

    [ObservableProperty]
    private int selectedFilterIndex;

    // Mod seçimi
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEndTimeVisible))]
    [NotifyPropertyChangedFor(nameof(EndTimePreview))]
    [NotifyPropertyChangedFor(nameof(SelectedModeSummary))]
    [NotifyCanExecuteChangedFor(nameof(ApplyModeCommand))]
    private ModeDefinition? selectedMode;

    // Sınav süresi (dakika)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndTimePreview))]
    [NotifyCanExecuteChangedFor(nameof(ApplyModeCommand))]
    private int examMinutes = 40;

    // Bir komut işlenirken true olur, butonları kilitler
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CloseInternetCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenInternetCommand))]
    [NotifyCanExecuteChangedFor(nameof(RetryFailedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyModeCommand))]
    private bool isBusy;

    // Seçili mod bitiş zamanı istiyor mu? (süre kutusunu göstermek için)
    public bool IsEndTimeVisible => SelectedMode?.NeedsEndTime == true;

    // Seçili modun tek satırlık açıklaması
    public string SelectedModeSummary => SelectedMode?.Summary ?? "";

    // "Bitiş: 14:40" yazısı (süre kutusuna göre hesaplanır)
    public string EndTimePreview
    {
        get
        {
            if (!IsEndTimeVisible)
            {
                return "";
            }

            if (ExamMinutes < 1 || ExamMinutes > MaxExamMinutes)
            {
                return $"Süre 1-{MaxExamMinutes} dk olmalı";
            }

            return $"Bitiş: {DateTime.Now.AddMinutes(ExamMinutes):HH:mm}";
        }
    }

    // En son gönderilen komut (yeniden dene bunu tekrarlar)
    private DeviceCommand? _lastCommand;

    // Her saniye çalışan saat
    private readonly DispatcherTimer _timer;

    // Sahte hata mesajları (gerçekleri Kişi 3'ün hizmetinden gelecek)
    private static readonly string[] SampleErrors =
    {
        "Güvenlik duvarı kuralı eklenemedi",
        "Hizmet yönetici yetkisiyle çalışmıyor",
        "Başka bir komut işleniyor",
        "Kural uygulandı ama doğrulanamadı"
    };

    // Uygulama açılınca bir kere çalışır: sahte bilgisayarları üretir
    public DevicesViewModel(ModeCatalog catalog, ActivityLog log)
    {
        _catalog = catalog;
        _log = log;

        var random = new Random();

        for (int i = 1; i <= 90; i++)
        {
            bool online = random.Next(100) < 80;
            bool exam = random.Next(100) < 30;

            var device = new Device
            {
                Name = $"PC-{i:00}",
                IsOnline = online,
                InternetOpen = !exam,
                LastSeen = online ? DateTime.Now.AddSeconds(-random.Next(1, 30)) : null,
                ActiveMode = exam ? "Sınav" : "Normal",
                // Sınavdakilerin bitiş saati: 45 saniye ile 40 dakika arası
                ModeEndsAt = exam ? DateTime.Now.AddSeconds(random.Next(45, 2400)) : null
            };

            device.PropertyChanged += OnDevicePropertyChanged;
            Devices.Add(device);
        }

        // Vitrini kur
        DevicesView = CollectionViewSource.GetDefaultView(Devices);
        DevicesView.Filter = FilterDevice;

        // Bundan sonra listeye cihaz eklenirse ya da çıkarılırsa haberimiz olsun
        Devices.CollectionChanged += OnDevicesCollectionChanged;

        // Mod kutusunda başlangıçta "Normal" seçili olsun
        SelectedMode = Modes[0];

        UpdateSelectionText();
        UpdateSummaryText();
        UpdateShownText();

        // Saati başlat: her saniye OnTimerTick çalışır
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    // ---------- LİSTEYE CİHAZ EKLENİRSE / ÇIKARILIRSA ----------

    // Eşleştirme ekranı listeye cihaz ekleyebilir ya da çıkarabilir
    private void OnDevicesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Çıkarılan cihazların zilini dinlemeyi bırak
        if (e.OldItems != null)
        {
            foreach (Device removed in e.OldItems)
            {
                removed.PropertyChanged -= OnDevicePropertyChanged;
            }
        }

        // Eklenen cihazların zilini dinlemeye başla
        if (e.NewItems != null)
        {
            foreach (Device added in e.NewItems)
            {
                added.PropertyChanged += OnDevicePropertyChanged;
            }
        }

        UpdateSelectionText();
        UpdateSummaryText();
        UpdateShownText();

        CloseInternetCommand.NotifyCanExecuteChanged();
        OpenInternetCommand.NotifyCanExecuteChanged();
        ApplyModeCommand.NotifyCanExecuteChanged();
        RetryFailedCommand.NotifyCanExecuteChanged();
    }

    // ---------- SEÇİLİ MODUN AYARLARI DEĞİŞİNCE ----------

    // Seçili mod değişince: eski modu dinlemeyi bırak, yenisini dinlemeye başla
    partial void OnSelectedModeChanged(ModeDefinition? oldValue, ModeDefinition? newValue)
    {
        if (oldValue != null)
        {
            oldValue.PropertyChanged -= OnSelectedModePropertyChanged;
        }

        if (newValue != null)
        {
            newValue.PropertyChanged += OnSelectedModePropertyChanged;
        }
    }

    // Seçili modun ayarları Modlar ekranından değiştirilirse açıklama yazısını yenile
    private void OnSelectedModePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SelectedModeSummary));
    }

    // ---------- SAAT (her saniye) ----------

    private void OnTimerTick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;

        foreach (var device in Devices)
        {
            if (device.ModeEndsAt is not DateTime endsAt)
            {
                continue;
            }

            if (endsAt <= now && device.IsOnline)
            {
                // Süre doldu ve bilgisayar panele bağlı: bilgisayar normale döndüğünü bildirir
                ReturnToNormal(device);
            }
            else
            {
                device.RefreshRemaining();
            }
        }

        // "Bitiş: 14:40" yazısı da saat ilerledikçe değişir
        OnPropertyChanged(nameof(EndTimePreview));
    }

    // Sınav bitince bilgisayarın normale dönmesini taklit eder
    private void ReturnToNormal(Device device)
    {
        var normal = Modes.First(m => m.Name == "Normal");

        // Olay, sınavın bitiş saatinde olmuştur; panel bunu şimdi öğrendi
        _log.Add(device.Name, ActivityCategory.Command,
                 $"{device.ActiveMode} süresi doldu, bilgisayar Normal moda döndü",
                 device.ModeEndsAt);

        device.ActiveMode = normal.Name;
        device.InternetOpen = normal.InternetOpen;
        device.ModeEndsAt = null;
        device.ModeModified = false;
    }

    // ---------- ARAMA VE FİLTRE ----------

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterIndexChanged(int value) => ApplyFilter();

    // Bir bilgisayar vitrinde görünsün mü? (true = görünsün)
    private bool FilterDevice(object item)
    {
        if (item is not Device device)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SearchText) &&
            !device.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return SelectedFilterIndex switch
        {
            1 => device.IsOnline,
            2 => !device.IsOnline,
            3 => device.CommandResult == CommandStatus.Failed,
            4 => device.CommandResult == CommandStatus.TimedOut,
            _ => true
        };
    }

    // Vitrini yenile ve görünmeyen bilgisayarların seçimini kaldır
    private void ApplyFilter()
    {
        DevicesView.Refresh();

        foreach (var device in Devices)
        {
            if (device.IsSelected && !FilterDevice(device))
            {
                device.IsSelected = false;
            }
        }

        UpdateShownText();
    }

    private void UpdateShownText()
    {
        int shown = Devices.Count(d => FilterDevice(d));
        ShownText = $"Gösterilen: {shown} / {Devices.Count}";
    }

    // ---------- KART DEĞİŞİKLİKLERİNİ İZLEME ----------

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Device.IsSelected))
        {
            UpdateSelectionText();

            CloseInternetCommand.NotifyCanExecuteChanged();
            OpenInternetCommand.NotifyCanExecuteChanged();
            ApplyModeCommand.NotifyCanExecuteChanged();
        }
        else if (e.PropertyName == nameof(Device.CommandResult))
        {
            UpdateSummaryText();
            RetryFailedCommand.NotifyCanExecuteChanged();

            if (SelectedFilterIndex >= 3)
            {
                DevicesView.Refresh();
                UpdateShownText();
            }
        }
    }

    private void UpdateSelectionText()
    {
        int selected = Devices.Count(d => d.IsSelected);
        SelectionText = $"Seçili: {selected} / {Devices.Count}";
    }

    private void UpdateSummaryText()
    {
        int applied = Devices.Count(d => d.CommandResult == CommandStatus.Applied);
        int failed = Devices.Count(d => d.CommandResult == CommandStatus.Failed);
        int timedOut = Devices.Count(d => d.CommandResult == CommandStatus.TimedOut);
        int notSent = Devices.Count(d => d.CommandResult == CommandStatus.NotSent);
        int waiting = Devices.Count(d => d.CommandResult == CommandStatus.Sent);

        int retryable = failed + timedOut;
        RetryButtonText = retryable > 0
            ? $"Hatalıları Yeniden Dene ({retryable})"
            : "Hatalıları Yeniden Dene";

        if (applied + failed + timedOut + notSent + waiting == 0)
        {
            SummaryText = "Henüz komut gönderilmedi.";
            return;
        }

        string title = _lastCommand?.Title ?? "";

        SummaryText = $"Son komut ({title}):  {applied} uygulandı  |  {failed} başarısız  |  " +
                      $"{timedOut} zaman aşımı  |  {notSent} panele bağlı değil  |  " +
                      $"{waiting} cevap bekliyor";
    }

    // ---------- SEÇİM BUTONLARI ----------

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var device in Devices.Where(d => FilterDevice(d)))
        {
            device.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var device in Devices)
        {
            device.IsSelected = false;
        }
    }

    // ---------- KOMUT BUTONLARI ----------

    // Seçili ve panele bağlı en az bir bilgisayar var mı?
    private bool HasReachableSelection()
    {
        return Devices.Any(d => d.IsSelected && d.IsOnline);
    }

    private bool CanSendCommand() => !IsBusy && HasReachableSelection();

    [RelayCommand(CanExecute = nameof(CanSendCommand))]
    private Task CloseInternetAsync() =>
        SendToSelectedAsync(new DeviceCommand("İnterneti kapat", false, null, null));

    [RelayCommand(CanExecute = nameof(CanSendCommand))]
    private Task OpenInternetAsync() =>
        SendToSelectedAsync(new DeviceCommand("İnterneti aç", true, null, null));

    // "Modu Uygula" butonu ne zaman çalışabilir?
    private bool CanApplyMode()
    {
        if (IsBusy || SelectedMode == null)
        {
            return false;
        }

        if (SelectedMode.NeedsEndTime && (ExamMinutes < 1 || ExamMinutes > MaxExamMinutes))
        {
            return false;
        }

        return HasReachableSelection();
    }

    [RelayCommand(CanExecute = nameof(CanApplyMode))]
    private async Task ApplyModeAsync()
    {
        var mode = SelectedMode!;

        // Süreyi değil BİTİŞ SAATİNİ gönderiyoruz (yeniden denemede süre baştan başlamasın)
        DateTime? endsAt = mode.NeedsEndTime ? DateTime.Now.AddMinutes(ExamMinutes) : null;

        var command = new DeviceCommand($"Mod: {mode.Name}", mode.InternetOpen, mode.Name, endsAt);

        await SendToSelectedAsync(command);
    }

    private bool CanRetryFailed()
    {
        return !IsBusy
            && _lastCommand != null
            && Devices.Any(d => d.CommandResult is CommandStatus.Failed or CommandStatus.TimedOut);
    }

    // Hatalı bilgisayarlara SON komutu aynen tekrar gönderir
    [RelayCommand(CanExecute = nameof(CanRetryFailed))]
    private async Task RetryFailedAsync()
    {
        var targets = Devices
            .Where(d => d.CommandResult is CommandStatus.Failed or CommandStatus.TimedOut)
            .ToList();

        await RunCommandAsync(targets, _lastCommand!);
    }

    // Yeni komut: seçili bilgisayarlara gönder, eski sonuçları temizle
    private async Task SendToSelectedAsync(DeviceCommand command)
    {
        var targets = Devices.Where(d => d.IsSelected).ToList();

        foreach (var device in Devices)
        {
            device.CommandResult = CommandStatus.None;
            device.ErrorMessage = null;
        }

        await RunCommandAsync(targets, command);
    }

    // Verilen bilgisayarlara komutu gönderir ve cevapları bekler
    private async Task RunCommandAsync(List<Device> targets, DeviceCommand command)
    {
        IsBusy = true;

        try
        {
            _lastCommand = command;

            var reachable = targets.Where(d => d.IsOnline).ToList();
            var unreachable = targets.Where(d => !d.IsOnline).ToList();

            foreach (var device in unreachable)
            {
                device.ErrorMessage = "Bilgisayar panele bağlı değil, komut gönderilemedi";
                device.CommandResult = CommandStatus.NotSent;

                _log.Add(device.Name, ActivityCategory.Command,
                         $"{command.Title} → Gönderilmedi (panele bağlı değil)");
            }

            foreach (var device in reachable)
            {
                device.ErrorMessage = null;
                device.CommandResult = CommandStatus.Sent;
            }

            var tasks = reachable.Select(d => SimulateCommandAsync(d, command));
            await Task.WhenAll(tasks);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Öğrenci bilgisayarının cevabını taklit eder (sunucu gelince silinecek)
    private async Task SimulateCommandAsync(Device device, DeviceCommand command)
    {
        await Task.Delay(Random.Shared.Next(500, 3000));

        // Sınav süresi bitmişse komut artık geçerli değil: kısıtlama yeniden başlamasın
        if (command.ModeEndsAt is DateTime endsAt && endsAt <= DateTime.Now)
        {
            device.ErrorMessage = "Sınav süresi bitmiş, komut uygulanmadı";
            device.CommandResult = CommandStatus.Failed;

            _log.Add(device.Name, ActivityCategory.Command,
                     $"{command.Title} → Uygulanmadı: sınav süresi bitmiş");
            return;
        }

        int roll = Random.Shared.Next(100);

        if (roll < 85)
        {
            ApplyToDevice(device, command);
            device.ErrorMessage = null;
            device.CommandResult = CommandStatus.Applied;

            _log.Add(device.Name, ActivityCategory.Command, $"{command.Title} → Uygulandı");
        }
        else if (roll < 95)
        {
            string error = SampleErrors[Random.Shared.Next(SampleErrors.Length)];

            device.ErrorMessage = error;
            device.CommandResult = CommandStatus.Failed;

            _log.Add(device.Name, ActivityCategory.Command,
                     $"{command.Title} → Başarısız: {error}");
        }
        else
        {
            device.ErrorMessage = "Bilgisayardan cevap gelmedi, komutun uygulanıp uygulanmadığı bilinmiyor";
            device.CommandResult = CommandStatus.TimedOut;

            _log.Add(device.Name, ActivityCategory.Command,
                     $"{command.Title} → Zaman aşımı: uygulanıp uygulanmadığı bilinmiyor");
        }
    }

    // Başarılı komutun bilgisayarın durumuna etkisi
    private void ApplyToDevice(Device device, DeviceCommand command)
    {
        device.InternetOpen = command.InternetOpen;

        if (command.ModeName != null)
        {
            // Mod komutu: modu, bitiş saatini ve "değiştirilmiş" bilgisini güncelle
            device.ActiveMode = command.ModeName;
            device.ModeEndsAt = command.ModeEndsAt;
            device.ModeModified = false;
        }
        else
        {
            // Sadece internet komutu: modun ayarından farklıysa mod "değiştirilmiş" olur
            var mode = Modes.FirstOrDefault(m => m.Name == device.ActiveMode);
            device.ModeModified = mode != null && mode.InternetOpen != device.InternetOpen;
        }
    }
}