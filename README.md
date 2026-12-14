# Senkron — Windows Laboratuvar Yönetim Sistemi

**Ders:** BM 201 İleri Programlama (Şube 1 / Grup 3)  
**Ekip:** Zeliha Tuğçe Kalaylı · Tunahan Özcan · Meryem Betül Erdemci · Harun Raşit Mertoğlu  
**Platform:** C# / .NET 10 (LTS) · Windows

## Çözüm Yapısı (`Senkron.slnx`)

| Proje | Sorumlu | Açıklama |
|---|---|---|
| `Senkron.Panel` | **Kişi 1** | Öğretim görevlisi WPF (MVVM) yönetim paneli ve gömülü Kestrel/TLS sunucu barındırıcısı (`PanelHost`) |
| `src/Senkron.Server` | **Kişi 2** | SignalR yönetim sunucusu (`ManagementHub`), cihaz eşleştirme/iptal, PBKDF2 parola doğrulama, komut takibi ve SQLite kalıcılığı |
| `src/Senkron.Agent` | **Kişi 3 & 4** | Yönetici yetkili Windows Hizmeti (`.NET Worker Service`): TLS pinlemeli SignalR istemcisi, politika orkestratörü, sınav süresi/yeniden başlatma dayanıklılığı, Windows Defender Firewall API internet kısıtlaması (Kişi 3) + IFEO açılış engelleme ve WMI güvenlik ağı ile uygulama kısıtlama, yerel SQLite olay tamponu ve Named Pipe bildirimleri (Kişi 4) |
| `src/Senkron.Tray` | **Kişi 4** | Öğrenci oturumunda çalışan, yalnızca `LocalSystem` sahipli Named Pipe bildirimlerini kabul eden yardımcı uygulama |
| `src/Senkron.Shared` | **Ortak** | Komut, politika, cihaz durumu, eşleştirme ve etkinlik DTO'ları; SignalR (`ISenkronHub` / `ISenkronClient`) ve modül arayüzleri |
| `tools/Senkron.MockServer` | **Test Aracı** | Bağımsız Agent denemeleri için konsoldan yönetilen HTTPS + SignalR test sunucusu |
| `tests/Senkron.Agent.Tests` | **Test** | TLS pinleme, Windows Firewall kural sırası/geri alma, politika orkestrasyonu, yerel SQLite kuyruğu ve gerçek Kestrel/SignalR uçtan uca xUnit testleri |
| `scripts/` | **Operasyon** | Windows kurulum/kaldırma (`install-agent.ps1`, `uninstall-agent.ps1`, `install-kisi4-tray.ps1`, `uninstall-kisi4-tray.ps1`), acil kurtarma (`recover-agent.ps1`) ve doğrulama betikleri |

## Gerçek Gösterim Kısa Komutları

Depo kökünde çalıştırın (veya `.cmd` dosyasına çift tıklayın). Yönetici izni gerekirse UAC kendiliğinden istenir.

| Kim | Komut | Ne yapar? |
|---|---|---|
| Öğretmen | `.\ogretmen-baslat [IP]` | `git pull` + gerekirse derleme; açık paneli kapatıp hotspot IP adresinde yeniden başlatır, gelen TCP 5443 portunu açar |
| Öğrenci | `.\ogrenci-katil [ADRES KOD PARMAK-IZI]` | `git pull` + Agent/Tray kurar, panele eşleştirir, hazırlık durumunu gösterir |
| Öğrenci | `.\ogrenci-guncelle` | `git pull` + Agent/Tray'i yeniden derleyip kurar (eşleştirme korunur) |
| Öğrenci | `.\ogrenci-sunucu-degistir YENI-IP` | Öğretmenin IP'si değiştiyse eşleştirmeyi koruyarak yeni adrese geçer (sertifika doğrulanır) |
| Öğrenci | `.\ogrenci-durum` | Hizmet, Agent sürümü, hazırlık kontrolleri, aktif mod ve Tray durumunu gösterir |
| Öğrenci | `.\internet-geri-ac` | **Acil:** öğretmen kapalı olsa bile tüm kısıtlamaları kaldırır |
| Herkes | `.\sifirla [onizle]` | Verileri sıfırlar, kurulum kalır: öğretmende veritabanı + sertifika, öğrencide eşleştirme + durum (önce kısıtlamaları kaldırır) |
| Herkes | `.\test-temizle` | Test sonrası her şeyi kaldırır (onay ister) |
| Herkes | `.\komutlar` | Komut listesini gösterir |

## Geliştirici Komutları

```bash
# Tüm çözümü derle ve 80 otomatik testi çalıştır:
dotnet build Senkron.slnx
dotnet test tests/Senkron.Agent.Tests/Senkron.Agent.Tests.csproj --no-build

# Öğretmen yönetim panelini başlat (Windows):
# (Ağdaki öğrenci makineleri için önce: $env:SENKRON_BIND_ADDRESS = "192.168.1.10")
dotnet run --project Senkron.Panel/Senkron.Panel.csproj

# Windows x64 için self-contained dağıtım çıktıları al:
dotnet publish src/Senkron.Agent/Senkron.Agent.csproj -c Release -r win-x64 --self-contained true -o publish-win-x64
dotnet publish src/Senkron.Tray/Senkron.Tray.csproj -c Release -r win-x64 --self-contained true -o publish-tray
dotnet publish Senkron.Panel/Senkron.Panel.csproj -c Release -r win-x64 --self-contained true -o publish-panel
```

## Geliştirme ve Test Rehberleri

- **4 Windows Laptop + Telefon Hotspot Hızlı Test (1 Komutluk Betikler):** [docs/gelistirme/hotspot-test-rehberi.md](docs/gelistirme/hotspot-test-rehberi.md) (`scripts/start-teacher-panel.ps1`, `scripts/join-student-lab.ps1`, `scripts/cleanup-lab-test.ps1`)
- **Sunucu, haberleşme ve panel kullanımı:** [docs/gelistirme/sunucu-ve-haberlesme.md](docs/gelistirme/sunucu-ve-haberlesme.md)
- **Windows KVM VM kurulumu ve Firewall testleri:** [docs/gelistirme/kvm-windows-test-ortami.md](docs/gelistirme/kvm-windows-test-ortami.md)
- **Uygulama engelleme (IFEO + WMI, AppLocker neden kullanılmıyor), SQLite tamponu ve Tray kurulumu:** [docs/kisi4-durum.md](docs/kisi4-durum.md)
