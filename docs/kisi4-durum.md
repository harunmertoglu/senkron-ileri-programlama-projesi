# Kişi 4 – uygulama denetimi, olay tamponu ve öğrenci uyarısı

## Uygulama
- Agent'ın ortak IAppRestrictionProvider, ITrayNotifier ve IEventCollector sözleşmeleri kullanılır.
- Yerel SQLite kuyruğu olayları kalıcı sıralar, sunucudan ACK gelmeden silmez; kapasite 10.000, taşma kaydı mevcut.
- WMI 1 saniyelik örnekleme ile belirlenen yerel öğrenci SID'sinde yönetilen ders/sınav oturumları sırasında seçili uygulamaların açılış/kapanışını kaydeder. Çok kısa süreçler kaçabilir. Dosya içeriği, ekran, klavye, komut satırı veya internet geçmişi kaydedilmez.
- Ayrı, standart kullanıcı yetkisiyle çalışan Senkron.Tray ve tek yönlü, SID ile kısıtlanan named pipe; yalnız LocalSystem sahibi olan bildirim kanalı kabul edilir.
- Senkron.Tray oturum açılışında çalıştırılması için ayrı install/uninstall betikleri eklendi.

## Uygulama engelleme: IFEO + WMI

Kısıtlı tarayıcılar (chrome, msedge, firefox, brave, opera) iki katmanda engellenir:

1. **Açılış engelleme (IFEO).** Agent, her kısıtlı uygulama için `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\<exe>` altına `Debugger` değeri yazar. Windows o uygulama yerine `Senkron.Tray.exe --blocked` komutunu başlatır ve öğrenciye "bu oturumda kısıtlandı" mesajı gösterilir. Tarayıcı hiç açılmaz.
   - Senkron yalnız kendi yazdığı kayıtları siler. Kayıtlar `SenkronBlocked=1` ile işaretlenir; anahtarı Senkron oluşturduysa ayrıca `SenkronCreatedKey=1` yazılır. Başka bir programın `Debugger` kaydı varsa üzerine yazılmaz ve işlem reddedilir.
   - Kayıtlar 64 bit ve 32 bit kayıt defteri görünümlerine yazılır. Ardından geri okunur; doğrulanamazsa tümü geri alınır.
   - Normal moda dönüşte, oturum süresi dolduğunda (sunucu bağlantısı olmasa bile), `--recover` komutunda ve `recover-agent.ps1` betiğinde kayıtlar silinir.
2. **WMI güvenlik ağı.** Kısıtlama uygulandığında açık olan tarayıcılar için öğrenci önce Tray'den uyarılır. Uyarı süresi (1–15 sn) dolunca tarayıcılar kapatılır; kaydedilmemiş veri kaybolabilir. Kısıtlama sürerken başlayan kısıtlı süreçler de kapatılır.
   - Adı değiştirilmiş kopyalar da (ör. `chrome.exe` → `abc.exe`) yakalanır: dosyanın sürüm bilgisindeki özgün ad (`OriginalFilename`) kontrol edilir.
   - IFEO uygulanamazsa ve `AllowWmiFallback` açıksa yalnız bu katman çalışır. O durumda panel cihazı "Hazır" göstermez.

Hazırlık (`IsReadyForExam`) üç koşula bakar: Agent yönetici olarak çalışıyor, Firewall API erişilebilir ve açılış engelleme (IFEO) yazılabilir.

Sınırlar: Bu bir engel listesidir, izin listesi değildir. Listede olmayan uygulamalar ve öğrencinin kendi derlediği programlar çalışmaya devam eder. IFEO dosya adına göre çalışır; adı değiştirilmiş bir kopya açılabilir, ancak WMI katmanı onu kapatır. IFEO kaydı makinenin tüm kullanıcılarını etkiler; bu yüzden yalnız kısıtlama süresince durur. Bu yapı genel bir güvenli sınav garantisi değildir.

### AppLocker neden kullanılmıyor?

Proje başında AppLocker yol kuralları denendi. Geliştirme sırasında ekip, AppLocker'ın bu proje için verimli olmadığına karar verdi ve kodu kaldırdı. Bu karar, kapsam belgesindeki "izin listesi uygun değilse teslim iddiası belirli ders dışı uygulamaların engellenmesine daraltılır" maddesine dayanır. Gerekçeler:

- **Ön koşullar:** Ayrı bir standart öğrenci hesabı, çalışan ve otomatik başlayan AppIDSvc gerekiyordu. Ayrıca yerel ve etkili AppLocker politikası boş, domain'e bağlı olmayan bir makine şarttı. Ekibin test ettiği kişisel laptoplar (Home sürümü, öğrencinin yönetici hesabı) bu koşulları karşılamadı. Sonuçta hiçbir cihaz "Hazır" olamadı.
- **Risk:** Hatalı bir AppLocker politikası, VS Code, terminal ya da derleyici gibi gerekli araçları da engelleyebilir. Ayrıca makinedeki kurum kurallarıyla çakışabilir; bu yüzden geri alma için ayrı bir journal mekanizması tutmak gerekiyordu.
- **Kazanç:** Projenin hedefi belirli tarayıcıları engellemektir. IFEO ve WMI bunu Windows'un her sürümünde, ek hesap veya hizmet gerektirmeden ve tamamen geri alınabilir şekilde sağlıyor.

## Windows test adımları
1. Mümkünse snapshot alın. Kurumsal, domain'e bağlı veya MDM yönetimindeki bir cihaz kullanmayın.
2. dotnet restore; dotnet build Senkron.slnx; dotnet test tests/Senkron.Agent.Tests.
3. Öğrenci laptopunda `.\ogrenci-katil` çalıştırın. Bu adım Agent ve Tray'i derleyip kurar. Ayrıca `StudentSid` ve `BlockedAppNotifierPath` ayarlarını `appsettings.json` içine yazar.
4. Panelde Sınav modunu uygulayın:
   - Açık tarayıcı uyarı sonrası kapanmalı.
   - Tarayıcıyı yeniden açmayı deneyin: tarayıcı açılmamalı, "Uygulama engellendi" mesajı çıkmalı.
   - Bunları terminalden (`start chrome`) ve adı değiştirilmiş bir kopyayla da deneyin.
   - VS Code ve terminal çalışmaya devam etmeli.
5. Normal moda dönün; tarayıcı tekrar açılmalı. Oturum süresinin dolmasını, Wi-Fi kapalıyken ve yeniden başlatmadan sonra ayrıca deneyin.
6. Kurtarma: Agent'ı durdurup yerel yönetici olarak `--recover` veya `.\internet-geri-ac` çalıştırın. Ardından `reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\chrome.exe"` komutunda `Debugger` değeri kalmamalıdır.
7. GitHub Windows build/test, IFEO yazma ve geri alma mantığını yalnız HKCU altındaki bir test anahtarında doğrular. Gerçek HKLM üzerindeki açılış engeli laboratuvar laptopunda gözlemlenmelidir.

Microsoft: https://learn.microsoft.com/windows-hardware/drivers/debugger/gflags-and-image-file-execution-options ; https://learn.microsoft.com/windows/win32/cimwin32prov/win32-process
