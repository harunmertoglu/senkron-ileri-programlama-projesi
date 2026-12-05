# Kişi 2 · Sunucu ve haberleşme

[Proje yol haritası](../teslim/BM201_Sube1_Grup3_Senkron_Roadmap.pdf), öğretmen bilgisayarında WPF paneli, SignalR sunucusu ve SQLite veritabanı öngörüyor. Öğrenci tarafında `Senkron.Agent` bağlantıyı kuruyor ve `Senkron.Shared` içindeki komutları kullanıyor. `Senkron.Server` bu sözleşmeyi uygulayan, panelle aynı süreçte çalışabilecek sunucu kütüphanesi. `Senkron.MockServer` Agent'ın bağımsız denemeleri için kullanılabilir.

## Uygulama sırası

| Aşama | İş | Kabul ölçütü |
| --- | --- | --- |
| 1 · Bağlantı ve komut | HTTPS üzerinden tek kullanımlık kodla eşleştirme. Cihaz kimliğiyle SignalR bağlantısını kaydetme, son durumu alma ve tekli/toplu gönderim. | İki Agent bağlanır. Birine komut gönderilince yalnız o yanıt verir. Toplu işlemde sonuçlar ayrı görülür. Çevrimdışı hedefin komut kimliği boş kalır. |
| 2 · Oturum ve geri dönüş | Etkin politikayı cihaz başına tutma, quiz bitişini ortak UTC olarak gönderme, yeniden bağlantıda durum karşılaştırma ve normal moda dönüş. | Yeniden bağlanan cihaz hâlâ geçerli politikayı alır. Bitmiş oturumun komutu yeniden uygulanmaz. Normal moda dönüş cihazdan gelen sonuçla doğrulanır. |
| 3 · Kalıcılık | SQLite'ta cihaz/eşleştirme kayıtları, modlar, komut sonuçları ve etkinlikler. | Sunucu yeniden başlatıldığında eşleştirilmiş cihazlar tanınır. Tekrar iletilen etkinlikler olay kimliğiyle tekilleştirilir. Agent'a kayıt kalıcı olduktan sonra onay verilir. |
| 4 · Panel entegrasyonu | WPF cihaz listesi, eşleştirme, hedef seçimi, modlar ve komut sonucunun görünümü. | Panel beklenen politika ile Agent'ın doğruladığı durumu ayrı gösterir. Panel girişi ve yerel ağda kullanılan TLS sertifikası doğrulanır. |
| 5 · Laboratuvar provası | Yetkili ortamda iki Windows cihazıyla bağlantı, zaman aşımı, yeniden bağlanma ve geri alma. | Her cihazın sonucu bağımsız görünür. Açık quiz sırasında ve bitişten sonra bağlantı kesintisi senaryoları denenir. |

## İlk aşamanın akışı

1. Öğretmen bilgisayarındaki uygulama `DeviceRegistry.GeneratePairingCode()` ile on dakika geçerli tek kullanımlık kod üretir.
2. Agent eşleştirme uç noktasına HTTPS üzerinden başvurur. Sunucu cihaz kimliği ve token verir. Token'ın SHA-256 özeti bellekte tutulur.
3. Agent SignalR'a bağlanır. `ManagementHub` bağlantıyı doğrulayıp cihazın gönderdiği son durumu kaydeder.
4. Öğretmen uygulaması `PolicyDispatcher.SendPolicyAsync` ile hedef cihazlara ortak `PolicyState` gönderir. Her cihaza ayrı `CommandId` atanır. Komutun uygulanma sonucu, Agent yanıt verince kaydedilir.

`DeviceRegistry.GetDevices()` panelin okuyacağı cihaz listesini, `PolicyDispatcher.GetCommand()` komutun takip durumunu verir. `PolicyDispatch.CommandId` boşsa hedefin etkin bağlantısı yoktur. `TimedOut`, sunucunun iki dakika içinde sonuç alamadığını belirtir. Geçerli bir yanıt sonradan ulaşırsa kayıt gerçek sonucuyla güncellenir.

Bu aşamada kayıtlar bellektedir. Sunucu yeniden başlatılırsa yeniden eşleştirme gerekir. `ReportCurrentStateAsync` cihaz durumunu kaydeder ve `SyncEventsAsync` sıfır onay döndürür. Güncel politikanın yeniden bağlantıda iletilmesi ve olayların kalıcı onayı ikinci ve üçüncü aşamada tamamlanır.

## İlk demoyu çalıştırma

```bash
dotnet test Senkron.slnx --filter FullyQualifiedName~ManagementServerIntegrationTests
```

Test, geçici bir yerel HTTPS sunucusu ve iki gerçek Agent işçisi başlatır. İki ayrı cihaz kimliğiyle eşleştirme, kodun tekrar kullanılması, tekli/toplu komut, cihaz bazında sonuç ve çevrimdışı hedef denenir. Ağ politikası sağlayıcısı simülasyon modunda çalışır. WPF paneli bağlanırken `AddSenkronServer()` ve `MapSenkronServer()` kayıtları HTTPS yapılandırılmış ASP.NET Core sunucusuna eklenir.
