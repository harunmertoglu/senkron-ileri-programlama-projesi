using CommunityToolkit.Mvvm.ComponentModel;

namespace Senkron.Panel.Models;

public partial class Device : ObservableObject
{
    [ObservableProperty]
    private string name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemainingText))]
    private bool isOnline;

    [ObservableProperty]
    private bool internetOpen = true;

    [ObservableProperty]
    private DateTime? lastSeen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    private string activeMode = "Normal";

    [ObservableProperty]
    private bool isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommandResultText))]
    private CommandStatus commandResult = CommandStatus.None;

    // Son komut başarısız olduysa nedenini tutar
    [ObservableProperty]
    private string? errorMessage;

    // Mod bitiş saati (sınav için). Boşsa bitiş zamanı yok.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemainingText))]
    private DateTime? modeEndsAt;

    // Mod uygulandıktan sonra internet tek başına değiştirildi mi?
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    private bool modeModified;

    public string CommandResultText => CommandResult switch
    {
        CommandStatus.NotSent => "Gönderilmedi (panele bağlı değil)",
        CommandStatus.Sent => "Gönderildi",
        CommandStatus.Applied => "Uygulandı",
        CommandStatus.Failed => "Başarısız",
        CommandStatus.TimedOut => "Zaman aşımı",
        _ => ""
    };

    // Tabloda görünen mod yazısı
    public string ModeText => ModeModified ? $"{ActiveMode} (değiştirilmiş)" : ActiveMode;

    // Tabloda görünen kalan süre yazısı
    public string RemainingText
    {
        get
        {
            if (ModeEndsAt is not DateTime endsAt)
            {
                return "";
            }

            TimeSpan left = endsAt - DateTime.Now;

            if (left > TimeSpan.Zero)
            {
                return left.TotalHours >= 1
                    ? left.ToString(@"h\:mm\:ss")
                    : left.ToString(@"mm\:ss");
            }

            // Süre dolmuş. Bağlıysa bilgisayar kendisi normale döner,
            // bağlı değilse panel bunu doğrulayamaz.
            return IsOnline ? "" : "Süre doldu (doğrulanamıyor)";
        }
    }

    // Saat ilerledikçe "kalan süre" yazısını yenilemek için (ViewModel çağırır)
    public void RefreshRemaining() => OnPropertyChanged(nameof(RemainingText));
}