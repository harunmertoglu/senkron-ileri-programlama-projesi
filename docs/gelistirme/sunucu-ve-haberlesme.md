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

## Sunucu akışı

1. Öğretmen bilgisayarındaki uygulama `DeviceRegistry.GeneratePairingCode()` ile on dakika geçerli tek kullanımlık kod üretir.
2. Agent eşleştirme uç noktasına HTTPS üzerinden başvurur. Sunucu cihaz kimliği ve token verir. Veritabanına token'ın SHA-256 özeti yazılır.
3. Agent SignalR'a bağlanır. `ManagementHub` bağlantıyı doğrulayıp cihazın gönderdiği son durumu kaydeder.
4. Öğretmen uygulaması `PolicyDispatcher.SendPolicyAsync` ile hedef cihazlara ortak `PolicyState` gönderir. Hedef politika seçilen kayıtlı cihazlar için kaydedilir. Çevrimiçi her cihaza ayrı `CommandId` atanır. Komutun sonucu Agent yanıt verince kaydedilir.
5. Yeniden bağlanan Agent `ReportCurrentStateAsync` üzerinden mevcut politikasını bildirir. Hedef politika hâlâ geçerliyse ve güncelleme gerekiyorsa sunucu yeni bir komut oluşturur. Quiz'in ilk `ExpiresAtUtc` değeri korunur. Süre dolduğunda Agent yerel olarak normal moda döner.

`DeviceRegistry.GetDevices()` panelin okuyacağı cihaz listesini, `PolicyDispatcher.GetCommand()` komutun takip durumunu verir. `PolicyDispatch.CommandId` boşsa hedefin etkin bağlantısı yoktur. `TimedOut`, sunucunun iki dakika içinde sonuç alamadığını belirtir. Geçerli bir yanıt sonradan ulaşırsa kayıt gerçek sonucuyla güncellenir.

## Kayıtlar ve WPF bağlantısı

Sunucu varsayılan olarak `%LOCALAPPDATA%\Senkron\Server\senkron.db` dosyasını kullanır. Panel özel bir konum için `AddSenkronServer(databasePath)` çağırabilir. Cihaz kaydı, hedef politika, komut sonucu, etkinlik ve mod profili SQLite'a yazılır. Cihazlar sunucu açılışında çevrimdışı görünür. Agent aynı adres, TLS sertifikası ve veritabanı kullanıldığında kayıtlı kimliğiyle tekrar bağlanabilir.

| WPF işlemi | Sunucu metodu |
| --- | --- |
| Eşleştirme kodunu göster | `DeviceRegistry.GeneratePairingCode()` |
| Cihazları ve Agent'ın bildirdiği durumu listele | `DeviceRegistry.GetDevices()` |
| Kayıtlı profilleri listele veya kaydet | `PolicyProfiles.List()` / `PolicyProfiles.Save(profile)` |
| Modu uygula veya quiz'i bitir | `PolicyDispatcher.SendPolicyAsync(ids, policy)` / `SendPolicyAsync(ids, PolicyState.Normal(newVersion))` |
| Hedef politikayı ve komut sonucunu göster | `PolicyDispatcher.GetDesiredPolicy(deviceId)` / `PolicyDispatcher.GetCommand(commandId)` |
| Bir cihazın komut ve etkinlik geçmişini listele | `PolicyDispatcher.GetRecentCommands(deviceId)` / `DeviceRegistry.GetRecentEvents(deviceId)` |

Yeni bir politika uygularken seçili cihazlar için `GetLatestPolicyVersion(deviceId)` ile son sürümleri okuyup en büyük değerin bir fazlasını kullanın. Quiz'e ortak bir `SessionId` ve UTC bitiş zamanı verin. Profil kaydederken bu oturum alanları temizlenir. Çevrimdışı cihaza atanan normal mod, bir sonraki bağlantıda iletilir. `SyncEventsAsync`, SQLite işlemi tamamlanınca paketi onaylar. Aynı cihaz ve etkinlik kimliği tekrar gelirse tek kayıt tutulur.

## Entegrasyon testlerini çalıştırma

```bash
dotnet test Senkron.slnx --filter FullyQualifiedName~ManagementServerIntegrationTests
```

Testler yerel HTTPS sunucusu ve geçici SQLite dosyası kullanır. Eşleştirme, tekli/toplu komut, yeniden bağlantıda güncel politika, süresi dolan quiz, normal moda dönüş ve yeniden başlatma sonrası kalıcılık doğrulanır. Ağ politikası sağlayıcısı simülasyon modunda çalışır. WPF paneli, kendi sürecindeki HTTPS sunucusuna `AddSenkronServer()` ve `MapSenkronServer()` kayıtlarını ekler.
