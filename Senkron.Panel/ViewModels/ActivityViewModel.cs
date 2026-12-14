using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;

namespace Senkron.Panel.ViewModels;

public partial class ActivityViewModel : ObservableObject
{
    private const string AllSessions = "Tüm oturumlar";

    // Plain list (no change notifications): rows are replaced in one step and the view is
    // refreshed once. Changing an observable source inside DeferRefresh throws in WPF.
    private readonly List<ActivityEvent> _events = new();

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

    public ActivityViewModel()
    {
        SessionOptions.Add(AllSessions);
        EventsView = new CollectionViewSource { Source = _events }.View;
        EventsView.SortDescriptions.Add(
            new SortDescription(nameof(ActivityEvent.Time), ListSortDirection.Descending));
        EventsView.Filter = FilterEvent;
        UpdateShownText();
    }

    public void ReplaceRows(IReadOnlyList<ActivityEvent> rows)
    {
        if (_events.SequenceEqual(rows))
            return;

        _events.Clear();
        _events.AddRange(rows);

        var selected = SelectedSession;
        var sessions = rows.Select(row => row.SessionName).Where(name => name.Length > 0).Distinct().ToArray();
        if (!SessionOptions.Skip(1).SequenceEqual(sessions))
        {
            SessionOptions.Clear();
            SessionOptions.Add(AllSessions);
            foreach (var session in sessions)
                SessionOptions.Add(session);
            SelectedSession = sessions.Contains(selected) ? selected : AllSessions;
        }
        ApplyFilter();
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
            4 => ActivityCategory.System,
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
        int shown = _events.Count(Matches);
        ShownText = $"Gösterilen: {shown} / {_events.Count}";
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