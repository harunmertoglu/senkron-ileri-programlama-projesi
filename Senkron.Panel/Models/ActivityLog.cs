using System.Collections.ObjectModel;

namespace Senkron.Panel.Models;

// Bütün olayların durduğu ORTAK DEFTER.
// Diğer ekranlar buraya yazar, Etkinlik ekranı buradan okur.
public class ActivityLog
{
    // Panelin kendi yaptığı işlerde "bilgisayar" sütununda görünen ad
    public const string PanelName = "Panel";

    // Bellekte en fazla bu kadar olay tutulur (en eskisi silinir)
    private const int MaxEvents = 5000;

    // ÖRNEK uygulama adları (gerçek olaylar öğrenci hizmetinden gelecek)
    private static readonly string[] SampleApps =
    {
        "Visual Studio Code", "Windows Terminal", "Not Defteri", "Chrome", "Edge"
    };

    public ObservableCollection<ActivityEvent> Events { get; } = new();

    // Bilinen oturum adları (en yenisi başta)
    public ObservableCollection<string> Sessions { get; } = new();

    // Panel şu an hangi oturumda?
    public string CurrentSession { get; }

    public ActivityLog()
    {
        CurrentSession = $"Oturum {DateTime.Now:dd.MM HH:mm} (güncel)";
        Sessions.Add(CurrentSession);
    }

    // Deftere yeni olay yazar. occurredAt verilmezse olay "şimdi" olmuştur.
    public void Add(string deviceName, ActivityCategory category, string detail,
                    DateTime? occurredAt = null)
    {
        var received = DateTime.Now;

        Events.Add(new ActivityEvent
        {
            Time = occurredAt ?? received,
            ReceivedAt = received,
            DeviceName = deviceName,
            Category = category,
            Detail = detail,
            SessionName = CurrentSession
        });

        // Defter dolarsa en eski olayı at
        if (Events.Count > MaxEvents)
        {
            Events.RemoveAt(0);
        }
    }

    // ---------- ÖRNEK GEÇMİŞ (sunucu gelince silinecek) ----------

    public void AddSampleHistory(int deviceCount)
    {
        var random = new Random();
        var now = DateTime.Now;
        var batch = new List<ActivityEvent>();

        // İki eski oturum: 3 saat önce ve yaklaşık 1 gün önce başlayan
        DateTime[] sessionStarts = { now.AddHours(-3), now.AddHours(-27) };

        foreach (var start in sessionStarts)
        {
            string sessionName = $"Oturum {start:dd.MM HH:mm}";
            Sessions.Add(sessionName);

            for (int i = 1; i <= deviceCount; i++)
            {
                string device = $"PC-{i:00}";

                // 1) Bilgisayar oturumun başında panele bağlandı
                DateTime connectedAt = start.AddSeconds(random.Next(0, 300));
                batch.Add(Make(device, ActivityCategory.Connection, "Panele bağlandı",
                               connectedAt, connectedAt, sessionName));

                // 2) Bazı bilgisayarlara mod komutu gitti
                if (random.Next(100) < 60)
                {
                    DateTime commandAt = start.AddMinutes(6).AddSeconds(random.Next(0, 60));
                    batch.Add(Make(device, ActivityCategory.Command, "Mod: Sınav → Uygulandı",
                                   commandAt, commandAt, sessionName));
                }

                // 3) Birkaç uygulama açılıp kapandı
                int appCount = random.Next(1, 4);
                for (int a = 0; a < appCount; a++)
                {
                    string app = SampleApps[random.Next(SampleApps.Length)];
                    DateTime openedAt = start.AddMinutes(random.Next(8, 70)).AddSeconds(random.Next(0, 60));
                    DateTime closedAt = openedAt.AddMinutes(random.Next(1, 15));

                    batch.Add(Make(device, ActivityCategory.App, $"{app} açıldı",
                                   openedAt, openedAt, sessionName));
                    batch.Add(Make(device, ActivityCategory.App, $"{app} kapandı",
                                   closedAt, closedAt, sessionName));
                }

                // 4) Bazı bilgisayarların bağlantısı kısa süre koptu
                if (random.Next(100) < 10)
                {
                    DateTime lostAt = start.AddMinutes(random.Next(20, 50));
                    DateTime backAt = lostAt.AddMinutes(random.Next(4, 9));
                    DateTime offlineAt = lostAt.AddMinutes(2);

                    batch.Add(Make(device, ActivityCategory.Connection, "Bağlantı koptu",
                                   lostAt, lostAt, sessionName));

                    // Bağlantı yokken oldu, panele ancak geri bağlanınca ulaştı
                    batch.Add(Make(device, ActivityCategory.App, "Visual Studio Code açıldı",
                                   offlineAt, backAt, sessionName));

                    batch.Add(Make(device, ActivityCategory.Connection, "Yeniden bağlandı",
                                   backAt, backAt, sessionName));
                }
            }
        }

        // Eskiden yeniye sıralayıp deftere yaz
        foreach (var item in batch.OrderBy(x => x.Time))
        {
            Events.Add(item);
        }
    }

    private static ActivityEvent Make(string device, ActivityCategory category, string detail,
                                      DateTime time, DateTime received, string session)
    {
        return new ActivityEvent
        {
            Time = time,
            ReceivedAt = received,
            DeviceName = device,
            Category = category,
            Detail = detail,
            SessionName = session
        };
    }
}