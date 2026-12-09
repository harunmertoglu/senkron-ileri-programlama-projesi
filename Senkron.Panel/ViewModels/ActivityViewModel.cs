using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Senkron.Panel.ViewModels;

public partial class ActivityViewModel : ObservableObject
{
    private const string AllSessions = "Tüm oturumlar";

    private readonly ActivityLog _log;

    // VİTRİN: filtreye göre süzülmüş, yeniden eskiye sıralı olay listesi
    public ICollectionView EventsView { get; }

    // Oturum seçim listesi: "Tüm oturumlar" + bilinen oturumlar
    public ObservableCollection<string> SessionOptions { get; } = new();

    // Filtreler
    [ObservableProperty]
    private string searchText = "";

    [ObservableProperty]
    private int selectedCategoryIndex;

    [ObservableProperty]
    private string selectedSession = AllSessions;

    [ObservableProperty]
    private DateTime? fromDate;

    [ObservableProperty]
    private DateTime? toDate;

    // Ekranda gösterilecek yazılar
    [ObservableProperty]
    private string shownText = "";

    [ObservableProperty]
    private string dateWarning = "";

    public ActivityViewModel(ActivityLog log)
    {
        _log = log;

        SessionOptions.Add(AllSessions);
        foreach (var session in _log.Sessions)
        {
            SessionOptions.Add(session);
        }

        // AYRI bir vitrin kuruyoruz: yeniden eskiye sıralı ve filtreli
        EventsView = new CollectionViewSource { Source = _log.Events }.View;
        EventsView.SortDescriptions.Add(
            new SortDescription(nameof(ActivityEvent.Time), ListSortDirection.Descending));
        EventsView.Filter = FilterEvent;

        // Deftere yeni olay yazılınca "Gösterilen: X / Y" yazısını yenile
        _log.Events.CollectionChanged += (_, _) => UpdateShownText();

        UpdateShownText();
    }

    // ---------- FİLTRE ----------

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedCategoryIndexChanged(int value) => ApplyFilter();

    partial void OnSelectedSessionChanged(string value) => ApplyFilter();

    partial void OnFromDateChanged(DateTime? value) => ApplyFilter();

    partial void OnToDateChanged(DateTime? value) => ApplyFilter();

    private bool FilterEvent(object item)
    {
        return item is ActivityEvent e && Matches(e);
    }

    // Bir olay seçili filtrelere uyuyor mu?
    private bool Matches(ActivityEvent e)
    {
        // 1) Bilgisayar adı
        if (!string.IsNullOrWhiteSpace(SearchText) &&
            !e.DeviceName.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 2) Tür
        ActivityCategory? wanted = SelectedCategoryIndex switch
        {
            1 => ActivityCategory.App,
            2 => ActivityCategory.Command,
            3 => ActivityCategory.Connection,
            _ => null
        };

        if (wanted != null && e.Category != wanted)
        {
            return false;
        }

        // 3) Oturum
        if (SelectedSession != AllSessions && e.SessionName != SelectedSession)
        {
            return false;
        }

        // 4) Tarih aralığı (yalnızca gün olarak karşılaştırılır)
        if (FromDate is DateTime fromDay && e.Time.Date < fromDay.Date)
        {
            return false;
        }

        if (ToDate is DateTime toDay && e.Time.Date > toDay.Date)
        {
            return false;
        }

        return true;
    }

    private void ApplyFilter()
    {
        DateWarning = FromDate is DateTime a && ToDate is DateTime b && a.Date > b.Date
            ? "Başlangıç tarihi bitiş tarihinden sonra olamaz."
            : "";

        EventsView.Refresh();
        UpdateShownText();
    }

    private void UpdateShownText()
    {
        int shown = _log.Events.Count(Matches);
        ShownText = $"Gösterilen: {shown} / {_log.Events.Count}";
    }

    // "Filtreleri Temizle" butonu
    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = "";
        SelectedCategoryIndex = 0;
        SelectedSession = AllSessions;
        FromDate = null;
        ToDate = null;
    }
}