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

Testler yerel HTTPS sunucusu ve geçici SQLite dosyası kullanır. Eşleştirme, tekli/toplu komut, quiz süresi, yeniden bağlantı, eşleştirme iptali ve yeniden başlatma sonrası kalıcılık doğrulanır. Ağ politikası sağlayıcısı simülasyon modunda çalışır.

## Öğretmen panelini başlatma

Windows ve .NET 10 SDK ile depo kökünde `dotnet run --project Senkron.Panel/Senkron.Panel.csproj` çalıştırın. Panel, Kestrel'i kendi sürecinde başlatır. İlk açılışta en az 12 karakterli panel parolasını belirleyin. Parola SQLite'ta rastgele salt ile PBKDF2-SHA256 özeti olarak saklanır.

Varsayılan adres `https://127.0.0.1:5443`. İki Windows bilgisayarıyla prova için paneli başlatmadan önce PowerShell'de `$env:SENKRON_BIND_ADDRESS = "192.168.1.10"` ayarına öğretmen bilgisayarının laboratuvar IP'sini yazın ve yerel ağdan TCP 5443 erişimini sağlayın. **Cihaz Ekle** ekranındaki adres ve SHA-256 sertifika parmak izini Agent'ın `--pair --server ... --code ... --thumbprint ...` komutunda kullanın. Her cihaz için ayrı kod üretin. Panelin TLS sertifikası Windows kullanıcısının kişisel sertifika deposunda saklanır. Aynı Windows hesabı, veritabanı, adres ve sertifika ile yeniden başlatıldığında cihazlar yeniden bağlanabilir. Adres veya sertifika değişirse cihazları tekrar eşleştirin.

**Cihazlar** ekranında hedef politikayı, cihazın bildirdiği durumu ve son komut sonucunu ayrı sütunlarda izleyin. Çevrimdışı bir cihaza kaydedilen hedef, cihaz tekrar bağlandığında ve süre hâlâ geçerliyse iletilir. Sınav modu ve kısıtlama içeren politikalar için süre girilir. Normal modu uygulayarak sınavı erken bitirin. **Modlar** ekranındaki kayıtlar SQLite'a yazılır. **Etkinlik Geçmişi** son 500 Agent olayı ve 500 yönetim komutunu gösterir. Eşleştirme iptali cihazın bağlantısını ve kimliğini kaldırır. Etkin kısıtlamalar cihazdaki bitiş saatine kadar sürebilir.
