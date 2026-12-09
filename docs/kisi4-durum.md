# Kişi 4 – uygulama denetimi, olay tamponu ve uyarı

Bu dal Kişi 2'nin ortak sözleşmelerini içeren 7884aa6 commit'i üzerine kurulmuştur. Ana dal değiştirilmemiştir.

## Eklenenler
- AgentModuleInterfaces.cs sözleşmelerine gerçek SQLite olay kuyruğu, WMI süreç taraması ve yerel tek yönlü named pipe bildirim sağlayıcısı.
- SQLite kuyruğu: kalıcı sıra numarası, aynı EventId için tek kayıt, sunucu onayı gelene kadar bekletme, 10.000 kayıt sınırı ve taşma olayı.
- Yönetilen oturumda seçili uygulama açılış/kapanış farklarının kaydı. WMI sorgusu saniyede bir yapıldığı için çok kısa ömürlü süreçler kaçabilir. Normal modda kişisel faaliyet kaydı yapılmaz.
- Öğrenci oturumunda ayrı Windows Forms Senkron.Tray uygulaması. Bildirimler yerel, tek yönlüdür; politika komutu kabul edilmez. Kullanıcı onayıyla yalnız kendi oturumundaki Chrome/Edge ana pencerelerine kapatma isteği gönderilir.
- Var olan AgentConnectionWorker kuyruk batch'lerini SignalR üzerinden gönderir. Kayıtlar mevcut ActivityEvent modelini kullanır.

## Sınırlar (henüz tamamlanmamış)
Bu dal tam AppLocker uygulaması değildir. WMI yöntemi açılışı önceden engellemez, zorla süreç sonlandırmaz, öğrenci uyarıyı reddederse tarayıcı açık kalabilir. Apply çağrısı mevcut tarayıcılar kapanmazsa başarısız döner. Sonraki açılışlarda uyarı verilir ancak sürekli hazır durum garantisi yoktur. WMI yöntemi yalnız Chrome/Edge kısıtlama örneğini destekler; VS Code/terminal/derleyicilere dokunmaz. Tek öğrenci oturumlu kontrollü laboratuvar/test VM hedeflenir. Tray otomatik başlatma, hizmet kurulum ACL'leri, pipe sunucu kimliğinin ek doğrulaması ve Windows testleri gereklidir. Kısıtlama temizliği kendi WMI durumunu sıfırlar, AppLocker/GPO'ya dokunmaz.

AppLocker otomasyonu ve doğrulanması açık görevdir. Kurum politikalarını değiştirmeden izole VM'de önce Audit only, sonra yalnız test öğrenci SID'sine yönelik EXE deny kuralları denenmelidir. İzin listesi öğrencinin derlediği programları engellememeli. Mevcut GPO veya yerel kurallar varsa yeni kuralları körlemesine birleştirmeyin/silmeyin. Microsoft: https://learn.microsoft.com/windows/security/application-security/application-control/app-control-for-business/applocker/working-with-applocker-rules

## Test
Windows, .NET 10 SDK, izinli test cihazı. İlk olarak dotnet restore ve dotnet build Senkron.slnx. Sonra dotnet test tests/Senkron.Agent.Tests. Öğrenci hesabında dotnet run --project src/Senkron.Tray; Agent mevcut README'deki eşleştirme yöntemiyle başlatılır. Kişi 2 sunucusundan süreli ders/sınav politikası gönderin. Önce kaydedilmemiş işleri kapatın. Tarayıcı uyarısı, normal moda dönüş, VS Code/terminal, olay kuyruğunun bağlantı kaybı/yeniden başlatma sonrası kalıcılığı, sunucu ACK ve olay filtreleri kontrol edilir. Son olarak AppLocker ve kurtarma ayrı VM'de doğrulanmalıdır.

Kodlar henüz Windows üzerinde derlenip test edilmemiştir. Bu doküman test sonucu değil, test planıdır.
