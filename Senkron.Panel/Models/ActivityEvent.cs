namespace Senkron.Panel.Models;

// Olayın türü (belgedeki üç tür)
public enum ActivityCategory
{
    App,        // uygulama açıldı / kapandı
    Command,    // yönetim komutu
    Connection  // bağlantı olayı
}

// Geçmişteki TEK BİR satır
public class ActivityEvent
{
    // Olay bilgisayarda ne zaman gerçekleşti?
    public DateTime Time { get; init; }

    // Kayıt panele ne zaman ulaştı?
    public DateTime ReceivedAt { get; init; }

    public string DeviceName { get; init; } = "";
    public ActivityCategory Category { get; init; }
    public string Detail { get; init; } = "";
    public string SessionName { get; init; } = "";

    // Tabloda görünen Türkçe tür adı
    public string CategoryText => Category switch
    {
        ActivityCategory.App => "Uygulama",
        ActivityCategory.Command => "Yönetim komutu",
        ActivityCategory.Connection => "Bağlantı",
        _ => ""
    };

    // Kayıt panele 1 dakikadan geç mi ulaştı?
    public bool IsDelayed => ReceivedAt - Time > TimeSpan.FromMinutes(1);

    public string DelayText =>
        IsDelayed ? $"{(ReceivedAt - Time).TotalMinutes:0} dk gecikmeli" : "";
}