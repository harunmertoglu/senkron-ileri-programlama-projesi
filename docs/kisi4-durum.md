# Kişi 4 – uygulama denetimi, olay tamponu ve öğrenci uyarısı

## Uygulama
- Agent'ın ortak IAppRestrictionProvider, ITrayNotifier ve IEventCollector sözleşmeleri kullanılır.
- Yerel SQLite kuyruğu olayları kalıcı sıralar, sunucudan ACK gelmeden silmez; kapasite 10.000, taşma kaydı mevcut.
- WMI 1 saniyelik örnekleme ile belirlenen yerel öğrenci SID'sinde yönetilen ders/sınav oturumları sırasında seçili uygulamaların açılış/kapanışını kaydeder. Çok kısa süreçler kaçabilir. Dosya içeriği, ekran, klavye, komut satırı veya internet geçmişi kaydedilmez.
- Ayrı, standart kullanıcı yetkisiyle çalışan Senkron.Tray ve tek yönlü, SID ile kısıtlanan named pipe; yalnız LocalSystem sahibi olan bildirim kanalı kabul edilir. Tarayıcıya kapatma isteği öğrencinin onayıyla gönderilir; kayıp veri riski nedeniyle zorla sonlandırma yapılmaz.
- AppLocker, yerel yöneticinin etkinleştirdiği standart öğrenci hesabına Chrome ve Edge için yayıncı kuralları uygular. Kurallar Program Files altındaki dijital imzası doğrulanan tarayıcıların yayıncı, ürün ve dosya bilgilerini kullanır. Diğer EXE'ler ve imzalı paketli Windows uygulamaları çalışmaya devam eder.
- Prototip, yerel ve etkili AppLocker ilkesi boş olan, domain veya MDM yönetiminde bulunmayan izole Windows VM'lerini destekler. İlke yazılmadan önce kurtarma kaydı oluşturulur. Uygulama için Windows olay 8001 ile hedef tarayıcı kararları kontrol edilir. Geri almada yerel ve etkili ilkeler başlangıç durumuna dönünce kurtarma kaydı silinir.
- WMI fallback bir açılış engellemesi değildir. Yerel AllowWmiFallback ayarı izin veriyorsa AppLocker uygulanamadığında, yalnız Senkron journal'ı temizlendikten sonra WMI devreye girer; başarısızlık panelde gizlenmez. Başarılı AppLocker doğrulaması olmadan AppRestrictionResult.Success true olmaz; panelin hazır olarak göstermemesi gerekir.
- Senkron.Tray oturum açılışında çalıştırılması için ayrı install/uninstall betikleri eklendi.

## Windows VM kurulumu (kişisel bilgisayar üzerinde politikayı denemeyin)
1. Snapshot alın; ayrı yönetici ve standart yerel test öğrenci hesabı oluşturun. Kurumsal/domain/MDM cihazı kullanmayın.
2. dotnet restore; dotnet build Senkron.slnx; dotnet test tests/Senkron.Agent.Tests.
3. Yönetici tarafından Agent/Tray publish ve kurulum: mevcut Agent kurulum belgesi; Tray için dotnet publish src/Senkron.Tray -c Release -r win-x64 --self-contained true -o publish-tray, ardından scripts/install-kisi4-tray.ps1 -StudentAccount <yerel-öğrenci> -PublishedTrayDirectory publish-tray.
4. Chrome ve Edge'i makine genelinde kurun. Agent yapılandırmasında SenkronAgent:AppLockerStudentSid = kurulum betiğinin gösterdiği SID. AppLocker için SenkronAgent:EnableAppLocker = true, yalnız VM'de; AppIDSvc çalışıyor ve otomatik başlatılması yönetici tarafından doğrulanmış olmalı. Varsayılan false. Veri dizininin sahibi SYSTEM/Administrators ve ACL yalnız bu gruplar olmalıdır. Kurulumun ACL/owner kontrolünü ayrıca yapın. Home sürümünde AppLocker cmdlet'leri yoksa desteklenen Windows VM kullanın veya WMI fallback ile sınırlı demo yapın.
5. Önce `scripts/test-kisi4-applocker-preview.ps1` ile üretilen XML'i denetleyin. İzole VM'de yönetici PowerShell oturumundan `scripts/test-kisi4-applocker-live.ps1 -IsolatedVm` çalıştırın. Betik, geçici standart kullanıcı altında Chrome, Edge ve terminali açmayı dener. Uygulama sırasında tarayıcıların engellendiğini AppLocker olay 8004 ile, geri almadan sonra tarayıcıların yeniden çalıştığını başlatma sonucuyla doğrular. Ekip demosunda Agent üzerinden VS Code, açık tarayıcı uyarısı, süre sonu ve yeniden başlatma da denenir.
6. Agent'ı durdurup yerel yönetici ile --recover çalıştırın; AppLocker geri alma hatasında journal korunur. Kurtarma doğrulanmadan uninstall/purge yapmayın. Harici politika değişikliklerini üzerine yazmayın.
7. GitHub Windows build/test ve XML preview testi gerçek Windows laboratuvarı politikasını doğrulamaz. Gerçek test hesabında AppLocker açılış reddi ve geri alma gözlem kaydı gereklidir.

Microsoft: https://learn.microsoft.com/powershell/module/applocker/set-applockerpolicy ; https://learn.microsoft.com/windows/security/application-security/application-control/windows-defender-application-control/applocker/requirements-to-use-applocker

## Kişi 4 dalına entegrasyon
- `4a95d08` sürümünde doğrulanan AppLocker kaynakları ve canlı test betikleri bu dala aktarıldı. Kaynak CI: https://github.com/harunmertoglu/senkron-ileri-programlama-projesi/actions/runs/48502996412 (Windows Server 2022 ve 2025: gerçek Chrome/Edge engelleme, terminal izni, yeniden açma ve temiz journal).
- Bu dalın mevcut WMI ve canlı named-pipe testleri ile sadece bu dala yönelik CI tetikleyicisi korundu. Yeni birleşik commit için ayrı CI sonucu gerekir.
- Named-pipe testi aynı Windows hesabında uyarı mesajının iletimini ve pipe sahibini doğrular; LocalSystem hizmetinden gerçek öğrenci GUI'sine uçtan uca uyarı ve tarayıcı kapatma testi yerine geçmez.
- Yalnız izole VM'de kullanın. Yönetici AppIDSvc hizmetinin ve Windows PolicyConverter görevinin hazır olduğunu, cihazın MDM yönetiminde olmadığını önceden doğrulamalıdır. Prototip otomatik olarak MDM durumunu kesin olarak saptamaz. VS Code, öğrenci derlemesi ve açık tarayıcıya uyarı/kapama ekip provasına dahildir.
