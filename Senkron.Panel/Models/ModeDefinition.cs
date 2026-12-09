using CommunityToolkit.Mvvm.ComponentModel;

namespace Senkron.Panel.Models;

public partial class ModeDefinition : ObservableObject
{
    // Bu üç bilgi sonradan değişmez
    public string Name { get; init; } = "";
    public bool NeedsEndTime { get; init; }
    public bool IsLocked { get; init; }

    // Bu iki bilgi mod ekranından düzenlenebilir
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private bool internetOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private List<string> blockedApps = new();

    // Modun tek satırlık açıklaması
    public string Summary => BuildSummary(InternetOpen, BlockedApps, NeedsEndTime);

    // Açıklama yazısını üretir. Hem gerçek mod hem de taslak için kullanılır.
    public static string BuildSummary(bool isInternetOpen, IEnumerable<string> apps, bool needsEndTime)
    {
        string internet = isInternetOpen ? "İnternet açık" : "İnternet kapalı";

        var appList = apps.ToList();
        string appsText = appList.Count > 0
            ? "Engellenen: " + string.Join(", ", appList)
            : "Engellenen uygulama yok";

        string time = needsEndTime ? " | Bitiş zamanıyla çalışır" : "";

        return $"{internet} | {appsText}{time}";
    }
}