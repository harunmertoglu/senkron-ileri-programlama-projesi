using CommunityToolkit.Mvvm.ComponentModel;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Panel.Models;

public partial class ModeDefinition : ObservableObject
{
    private readonly PolicyState _profile;
    public string Name => _profile.ModeName;
    public bool IsLocked => Name == "Normal";
    public bool NeedsEndTime => _profile.ModeType == PolicyModeType.Exam || !InternetOpen || BlockedApps.Count > 0;

    public ModeDefinition(PolicyState profile)
    {
        _profile = profile;
        InternetOpen = profile.InternetAllowed;
        BlockedApps = profile.BlockedApplications.ToList();
    }

    public PolicyState CreateProfile() =>
        _profile with { InternetAllowed = InternetOpen, BlockedApplications = BlockedApps.ToArray() };

    // Bu iki bilgi mod ekranından düzenlenebilir
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(NeedsEndTime))]
    private bool internetOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(NeedsEndTime))]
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