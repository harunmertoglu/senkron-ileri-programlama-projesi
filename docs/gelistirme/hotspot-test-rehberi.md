# 4 Fiziksel Windows Laptop + Telefon Hotspot Hızlı Test Rehberi

Ethernet kablosu olmadan, **1 Öğretmen + 3 Öğrenci Windows laptopu** ve **1 telefon hotspot'u** ile tüm Senkron özelliklerini en pratik şekilde test etme rehberidir.

## Kısa Komutlar (depo kök klasöründe)

| Kim | Komut | Ne yapar? |
| :--- | :--- | :--- |
| Öğretmen | `.\ogretmen-baslat [IP]` | `git pull` yapar, kod değiştiyse paneli yeniden derler, açık paneli kapatıp hotspot IP adresinde yeniden başlatır, gelen TCP 5443 portunu açar. |
| Öğrenci | `.\ogrenci-katil [ADRES KOD PARMAK-IZI]` | `git pull` yapar, Agent + Tray kurar, öğretmen paneline eşleştirir ve sonunda hazırlık durumunu gösterir. |
| Öğrenci | `.\ogrenci-guncelle` | `git pull` yapar, Agent + Tray'i yeniden derleyip kurar; eşleştirme korunur. |
| Öğrenci | `.\ogrenci-sunucu-degistir YENI-IP` | Öğretmen laptopu hotspot'tan **farklı bir IP** aldıysa öğrenciyi yeni adrese taşır. Eşleştirme ve sabitlenmiş sertifika korunur; yeni adresteki sunucu aynı sertifikayı göstermezse hiçbir şey değişmez. |
| Öğrenci | `.\ogrenci-durum` | Hizmet, Agent sürümü (depodaki kodla aynı mı), hazırlık (yönetici / güvenlik duvarı / açılış engeli), aktif mod ve Tray durumunu gösterir. |
| Öğrenci | `.\internet-geri-ac` | **ACİL:** Öğretmen kapalı olsa bile tüm Senkron kısıtlamalarını kaldırır. |
| Herkes | `.\sifirla [onizle]` | Kurulumu bırakıp **verileri sıfırlar** (sıfırdan eşleştirme için). Öğretmende paneli kapatır, sunucu veritabanını (cihazlar, eşleştirmeler, parola, modlar, geçmiş) ve TLS sertifikasını siler. Öğrencide önce tüm kısıtlamaları kaldırır, sonra eşleştirmeyi, politika durumunu ve olay kuyruğunu siler. `onizle` yalnızca neyin silineceğini gösterir. |
| Herkes | `.\test-temizle` | Test bitince Agent, Tray, veri klasörü ve 5443 kuralını siler (onay ister). |
| Herkes | `.\komutlar` | Bu listeyi terminalde gösterir. |

- Komutlar yönetici izni gerektiriyorsa kendiliğinden **UAC** ister ve yeni pencerede devam eder; "Yönetici PowerShell" açmanıza gerek yoktur.
- `.cmd` dosyalarına Gezgin'de **çift tıklayarak** da çalıştırabilirsiniz. Parametre verilmezse eksik bilgiler sırayla sorulur.
- Arka planda `scripts\senkron-komut.ps1` aşağıdaki uzun betikleri çağırır; uzun komutlar da çalışmaya devam eder.
- `ogretmen-baslat`, `ogrenci-katil` ve `ogrenci-guncelle` önce kendileri `git pull` yapar; elle `git pull` gerekmez. İnternet yoksa uyarı verip mevcut kodla devam eder.

### Paneldeki "Hazırlık" sütunu

| Görünen | Anlamı | Ne yapılır? |
| :--- | :--- | :--- |
| **Hazır** | Yönetici yetkisi, güvenlik duvarı ve uygulama açılış engeli çalışıyor. | — |
| **Hazır değil** | Bu kontrollerden en az biri başarısız. | Hücrenin üzerine gelin: hangi kontrolün neden başarısız olduğu yazar. |
| **Agent eski** | Öğrenci laptopundaki Agent, paneldeki sürümden eski. | Öğrenci laptopunda `.\ogrenci-guncelle` |
| **Panel eski** | Panel, öğrenci Agent'ından eski. | Öğretmen laptopunda `.\ogretmen-baslat` |

> **Neden telefon hotspot'u?** Üniversite veya kafe Wi-Fi'larında **AP Isolation (İstemci İzolasyonu)** cihazların birbirini görmesini engeller. Kendi telefonunuzdan açacağınız Wi-Fi hotspot'u hem tüm laptopları aynı yerel ağa alır hem de gerçek internet kesme/açma testine imkân verir.

---

## 0. Ön Hazırlık (4 Laptopta da)

1. Telefonundan **Wi-Fi Hotspot** aç ve **4 Windows laptopun tamamını** bu hotspot'a bağla.
2. Repoyu 4 laptopta da güncel tut:
   ```powershell
   git pull origin main
   ```
   *(Alternatif: Sadece 1 laptopta derleyip `publish-panel`, `publish-win-x64`, `publish-tray` ve `scripts` klasörlerini USB ile diğerlerine kopyalayabilirsiniz — o zaman diğer laptoplarda `.NET SDK` kurulu olması gerekmez.)*

---

## 1. Öğretmen Laptopu (1. Laptop — Yönetici PowerShell)

Repo klasöründe PowerShell aç (veya `ogretmen-baslat.cmd` dosyasına çift tıkla):

```powershell
.\ogretmen-baslat
```

Bu betik otomatik olarak:
- Hotspot Wi-Fi IPv4 adresini (örn. `192.168.43.10`) algılar ve sana onaylatır,
- Öğretmen Windows Güvenlik Duvarında gelen **TCP 5443** portunu (`Public` + `Private` tüm profillerde) açar,
- `publish-panel` yoksa `Senkron.Panel`'i otomatik derler,
- `SENKRON_BIND_ADDRESS` ayarlayıp **Senkron Yönetim Panelini** başlatır.

Panel açıldığında:
1. İlk kez açılıyorsa en az **12 karakterlik** bir öğretmen parolası belirle ve giriş yap.
2. **Cihaz Ekle** sekmesine geçip **Yeni eşleştirme kodu oluştur** de.
3. Ekrandaki **Sunucu Adresi** (`https://...`), **12 Haneli Kod** ve **SHA-256 Parmak İzi** bilgilerini öğrenci laptoplarına ver. *(Her öğrenci laptopu için yeni tek kullanımlık kod üret!)*

---

## 2. Öğrenci Laptopları (2., 3., 4. Laptoplar — Yönetici PowerShell)

Her öğrenci laptopunda repo klasöründe PowerShell aç (veya `ogrenci-katil.cmd` dosyasına çift tıkla):

```powershell
.\ogrenci-katil
```

Betik sırayla **Sunucu Adresi**, **12 Haneli Kod** ve **SHA-256 Parmak İzi**ni sorar *(üçünü sırayla da verebilirsin: `.\ogrenci-katil https://192.168.43.10:5443 A1B2C3D4E5F6 <PARMAK-IZI>`)*. Kurulumdan sonra `.\ogrenci-durum` ile kontrol edebilirsin.

Bu betik otomatik olarak:
- Öğretmen laptopuna `5443` portundan ulaşılabildiğini doğrular,
- `publish-win-x64` ve `publish-tray` yoksa derler,
- Aktif Windows kullanıcısının SID'sini algılayıp `appsettings.json` içine yazar (WMI güvenlik ağı + Tray bildirimleri için); tarayıcı engeli IFEO ile yapıldığı için AppLocker veya ayrı öğrenci hesabı gerekmez,
- `SenkronAgent` Windows hizmetini kurup öğretmen sunucusuyla eşleştirir ve başlatır,
- `Senkron.Tray` öğrenci bildirim penceresini açar.

> **Not:** 3 öğrenci laptopu da kurulduğunda Öğretmen Panelindeki **Cihazlar** sekmesinde **3 cihaz birden `● Evet`** olarak görünmelidir!

---

## 3. 6 Dakikalık Canlı Test Senaryosu

| # | Ne Yapacaksın? | Beklenen Sonuç |
| :---: | :--- | :--- |
| **1** | **Toplu İnternet Kes:** Panelde 3 cihazı da seç → **İnterneti Kapat**. | 3 öğrenci laptopunda da tarayıcı sitelere **giremez**; buna rağmen Öğretmen Panelinde 3'ü de **`● Evet`** ve **`Uygulandı`** görünmeye devam eder! |
| **2** | **Tekil İstisna:** Sadece 1 öğrenciyi seç → **İnterneti Aç**. | Sadece o laptopta internet açılır; diğer 2 laptopta internet kapalı kalır. |
| **3** | **Sınav Modu + Tray + Geliştirme Araçları:** Bir öğrencide **Chrome/Edge** + **VS Code** açık bırak. Panelden **Sınav** modunu **3 dk** süreyle uygula. | Öğrencide `Senkron.Tray` tarayıcıyı kapatma uyarısı gösterir ve birkaç saniye sonra tarayıcı kapanır. Tarayıcıyı yeniden açmaya çalışınca açılmaz, **"Uygulama engellendi"** mesajı çıkar. VS Code ve terminal çalışmaya devam eder. Panelde cihaz **`Uygulandı`** ve hazırlık **`Hazır`** görünür. |
| **4** | **Çevrimdışı Süre & Reboot:** Sınav modu sürerken (örn. 2 dk kala) 1 öğrenci laptopunun **Wi-Fi'ını kapat** (veya yeniden başlat). | Panelde cihaz `○ Hayır` görünür ama öğrencide internet kesik kalır. 2 dakika dolduğunda Wi-Fi kapalı olsa bile kısıtlama **kendiliğinden kalkar**! |
| **5** | **Gecikmeli Etkinlik Geçmişi:** Öğrencinin Wi-Fi'ını tekrar aç; Panelde **Etkinlik Geçmişi** sekmesine bak. | Çevrimdışıyken açılan/kapanan uygulama ve komut olayları *"gecikmeli ulaştı"* bilgisiyle listelenir. |
| **6** | **Yetki İptali:** **Cihaz Ekle** sekmesinden bir cihazın yetkisini 2 adımla iptal et. | Cihazın bağlantısı anında kesilir ve tekrar bağlanamaz. |

---

## Bilgisayarlar Kapatılıp Açılınca

Yeniden eşleştirme **gerekmez**; iki taraf da kaldığı yerden devam eder.

| Olay | Ne olur? |
| :--- | :--- |
| Öğrenci bilgisayarı açılır | Agent hizmeti oturum açılmadan başlar, panele kendiliğinden bağlanır; Tray öğrenci oturum açınca (pilde de) açılır. |
| Sınav sürerken öğrenci yeniden başlatır | Açılışta kısıtlamalar yeniden uygulanır; bitiş saati **uzamaz**, süre dolunca kalkar. |
| Sınav süresi öğrenci kapalıyken dolar | Açılışta kısıtlamalar kaldırılır, Normal moda dönülür. |
| Öğretmen bilgisayarı yeniden başlar | `.\ogretmen-baslat` ile paneli açıp giriş yapın. Cihazlar, parola, modlar ve geçmiş korunur; sertifika aynı kalır. Öğrenciler panel açıldıktan birkaç saniye sonra kendiliğinden bağlanır. |
| Panel kapalıyken sınav sürüyor | Öğrencilerde devam eder ve süre dolunca kendiliğinden kalkar; süresi dolmuş sınav panel açılınca yeniden gönderilmez. |
| Öğretmenin IP adresi değişti | Öğrenciler eski adrese bağlanmaya çalışır. Her öğrencide `.\ogrenci-sunucu-degistir YENI-IP` çalıştırın (sınav kısıtlaması yokken). |

> İpucu: Telefon hotspot'u aynı cihaza genelde aynı IP'yi verir. Gösterimden önce `ogretmen-baslat`ın gösterdiği IP'nin eşleştirmedekiyle aynı olduğunu kontrol edin.

## 4. Acil Kurtarma ve Test Sonrası Temizlik

- **Herhangi bir öğrencide interneti anında geri açmak için (öğretmen laptopu kapalı olsa bile):**
  ```powershell
  .\internet-geri-ac
  ```
- **Kurulumu koruyup her şeyi sıfırdan eşleştirmek için (öğretmen ve öğrencilerde):**
  ```powershell
  .\sifirla onizle   # önce neyin silineceğine bakın
  .\sifirla
  ```
  *(Öğretmen sonra `.\ogretmen-baslat` ile yeni parola belirler; panel yeni bir sertifika ve parmak izi üretir. Öğrenciler `.\ogrenci-katil` ile yeni kod ve parmak iziyle eşleşir. Öğrencide kısıtlamalar kaldırılamazsa hiçbir veri silinmez.)*
- **Test bittikten sonra 4 laptopun tamamını (hem öğretmen hem öğrenci) tertemiz eski haline döndürmek için:**
  ```powershell
  .\test-temizle
  ```
  *(Öğrencide tüm Senkron kurallarını geri alır, `SenkronAgent` hizmetini, `Senkron.Tray`'i ve `%ProgramData%\Senkron` klasörünü siler; öğretmende gelen `5443` güvenlik duvarı kuralını kaldırır.)*
