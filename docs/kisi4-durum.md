# Kişi 4 – uygulama denetimi, olay tamponu ve öğrenci uyarısı

## Uygulama
- Agent'ın ortak IAppRestrictionProvider, ITrayNotifier ve IEventCollector sözleşmeleri kullanılır.
- Yerel SQLite kuyruğu olayları kalıcı sıralar, sunucudan ACK gelmeden silmez; kapasite 10.000, taşma kaydı mevcut.
- WMI 1 saniyelik örnekleme ile belirlenen yerel öğrenci SID'sinde yönetilen ders/sınav oturumları sırasında seçili uygulamaların açılış/kapanışını kaydeder. Çok kısa süreçler kaçabilir. Dosya içeriği, ekran, klavye, komut satırı veya internet geçmişi kaydedilmez.
- Ayrı, standart kullanıcı yetkisiyle çalışan Senkron.Tray ve tek yönlü, SID ile kısıtlanan named pipe; yalnız LocalSystem sahibi olan bildirim kanalı kabul edilir. Tarayıcıya kapatma isteği öğrencinin onayıyla gönderilir; kayıp veri riski nedeniyle zorla sonlandırma yapılmaz.
- AppLocker: yalnızca yerel yönetici tarafından açıkça etkinleştirildiğinde, belirtilen standart yerel öğrenci hesabı için chrome.exe ve msedge.exe yol kuralları; diğer EXE'ler ve imzalı paketli Windows uygulamaları için mevcut izin korunur. Yalnız başlangıçta yerel ve etkili AppLocker politikası boş olan, domain'e bağlı olmayan izolasyon VM'si desteklenir. Kurum kuralları varsa işlem reddedilir. Journal önce kaydedilir; geri alma mevcut kuralların Senkron kurallarıyla eşleşmesi halinde yapılır. Harici değişiklikte overwrite yapılmaz. Kural adı/yol kısıtlaması güvenli sınav garantisi değildir.
- WMI fallback bir açılış engellemesi değildir. Yerel AllowWmiFallback ayarı izin veriyorsa AppLocker uygulanamadığında, yalnız Senkron journal'ı temizlendikten sonra WMI devreye girer; başarısızlık panelde gizlenmez. Başarılı AppLocker doğrulaması olmadan AppRestrictionResult.Success true olmaz; panelin hazır olarak göstermemesi gerekir.
- Senkron.Tray oturum açılışında çalıştırılması için ayrı install/uninstall betikleri eklendi.

## Windows VM kurulumu (kişisel bilgisayar üzerinde politikayı denemeyin)
1. Snapshot alın; ayrı yönetici ve standart yerel test öğrenci hesabı oluşturun. Kurumsal/domain/MDM cihazı kullanmayın.
2. dotnet restore; dotnet build Senkron.slnx; dotnet test tests/Senkron.Agent.Tests.
3. Yönetici tarafından Agent/Tray publish ve kurulum: mevcut Agent kurulum belgesi; Tray için dotnet publish src/Senkron.Tray -c Release -r win-x64 --self-contained true -o publish-tray, ardından scripts/install-kisi4-tray.ps1 -StudentAccount <yerel-öğrenci> -PublishedTrayDirectory publish-tray.
4. Agent yapılandırmasında SenkronAgent:AppLockerStudentSid = kurulum betiğinin gösterdiği SID. AppLocker için SenkronAgent:EnableAppLocker = true, yalnız VM'de; AppIDSvc çalışıyor ve otomatik başlatılması yönetici tarafından doğrulanmış olmalı. Varsayılan false. Veri dizininin sahibi SYSTEM/Administrators ve ACL yalnız bu gruplar olmalıdır. Kurulumun ACL/owner kontrolünü ayrıca yapın. Home sürümünde AppLocker cmdlet'leri yoksa desteklenen Windows VM kullanın veya WMI fallback ile sınırlı demo yapın.
5. Önce scripts/test-kisi4-applocker-preview.ps1 çalıştırın (salt XML testidir). Öğrenci hesabında gerçek AppLocker deny denemesi, VS Code/terminal, öğrenci derlemesi, açık tarayıcıya uyarı, yeniden açma, normal moda dönüş ve offline deadline/reboot senaryoları ayrı ayrı doğrulanır.
6. Agent'ı durdurup yerel yönetici ile --recover çalıştırın; AppLocker geri alma hatasında journal korunur. Kurtarma doğrulanmadan uninstall/purge yapmayın. Harici politika değişikliklerini üzerine yazmayın.
7. GitHub Windows build/test ve XML preview testi gerçek Windows laboratuvarı politikasını doğrulamaz. Gerçek test hesabında AppLocker açılış reddi ve geri alma gözlem kaydı gereklidir.

Microsoft: https://learn.microsoft.com/powershell/module/applocker/set-applockerpolicy ; https://learn.microsoft.com/windows/security/application-security/application-control/windows-defender-application-control/applocker/requirements-to-use-applocker

## CI doğrulama kapsamı
- Gerçek WMI testine named-pipe üzerinden uyarı JSON'unun teslimi ve pipe sahibinin doğrulanması eklendi. CI aynı hesapta çalışır; ayrı LocalSystem hizmeti ve standart öğrenci GUI'siyle uçtan uca test yerine geçmez.
- AppLocker EXE kuralında Microsoft'un belgelenmiş Services/SystemApps uzantıları birlikte kullanılır. Deny kuralları yine yalnız ayrılmış öğrenci SID'sine yöneliktir; mevcut politikalı veya kurumsal cihazlar reddedilir. CI'da Windows sistem dosyaları yerine ayrı, zararsız bir öğrenci programı derlenip gerçek çalıştırma/engelleme denemesi yapılır. XML/politika kararı gerçek engelleme kanıtı değildir.
- Microsoft: https://learn.microsoft.com/windows/security/application-security/application-control/app-control-for-business/applocker/rule-collection-extensions
