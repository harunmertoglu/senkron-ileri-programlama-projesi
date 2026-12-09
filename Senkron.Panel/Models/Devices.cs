using CommunityToolkit.Mvvm.ComponentModel;

namespace Senkron.Panel.Models;

public partial class Device : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    [ObservableProperty]
    private bool isOnline;

    [ObservableProperty]
    private bool? internetOpen;

    [ObservableProperty]
    private DateTime? lastSeen;

    [ObservableProperty]
    private string modeText = "Durum bekleniyor";

    [ObservableProperty]
    private string desiredMode = "—";

    [ObservableProperty]
    private bool isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommandResultText))]
    private CommandStatus commandResult;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadinessText))]
    private bool? isReadyForExam;

    [ObservableProperty]
    private string? readinessWarning;

    public string ReadinessText => IsReadyForExam switch
    {
        true => "Hazır",
        false => "Hazır değil",
        null => "—"
    };

    public bool HasCurrentTarget { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemainingText))]
    private DateTimeOffset? modeEndsAt;

    public string CommandResultText => Describe(CommandResult);

    public static string Describe(CommandStatus status) => status switch
    {
        CommandStatus.PendingConnection => "Bağlantı bekliyor",
        CommandStatus.Sent => "Yanıt bekleniyor",
        CommandStatus.Applied => "Uygulandı",
        CommandStatus.PartiallyApplied => "Kısmen uygulandı",
        CommandStatus.Failed => "Başarısız",
        CommandStatus.TimedOut => "Zaman aşımı",
        CommandStatus.Unverified => "Doğrulanamadı",
        CommandStatus.Rejected => "Reddedildi",
        _ => ""
    };

    public string RemainingText
    {
        get
        {
            if (ModeEndsAt is not { } end)
                return "";

            var left = end - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
                return "Süre doldu, cihaz bildirimi bekleniyor";

            return left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"mm\:ss");
        }
    }

    public void RefreshRemaining() => OnPropertyChanged(nameof(RemainingText));
}
