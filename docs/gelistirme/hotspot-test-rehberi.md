# 4 Fiziksel Windows Laptop + Telefon Hotspot Hızlı Test Rehberi

Ethernet kablosu olmadan, **1 Öğretmen + 3 Öğrenci Windows laptopu** ve **1 telefon hotspot'u** ile tüm Senkron özelliklerini en pratik şekilde test etme rehberidir.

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

Repo klasöründe **Yönetici (Administrator) PowerShell** aç ve tek komutu çalıştır:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\start-teacher-panel.ps1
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

Her öğrenci laptopunda repo klasöründe **Yönetici (Administrator) PowerShell** aç ve tek komutu çalıştır:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\join-student-lab.ps1
```

Betik sırayla **Sunucu Adresi**, **12 Haneli Kod** ve (opsiyonel) **SHA-256 Parmak İzi**ni sorar *(istersen parametre olarak da verebilirsin: `-ServerUrl https://192.168.43.10:5443 -PairingCode ... -Thumbprint ...`)*.

Bu betik otomatik olarak:
- Öğretmen laptopuna `5443` portundan ulaşılabildiğini doğrular,
- `publish-win-x64` ve `publish-tray` yoksa derler,
- Aktif Windows kullanıcısının SID'sini algılayıp `appsettings.json` içine yazar (**kişisel laptoplar için güvenli olması adına `EnableAppLocker: false` kalır**; WMI uyarı + Firewall + Etkinlik Geçmişi + Tray tam çalışır),
- `SenkronAgent` Windows hizmetini kurup öğretmen sunucusuyla eşleştirir ve başlatır,
- `Senkron.Tray` öğrenci bildirim penceresini açar.

> **Not:** 3 öğrenci laptopu da kurulduğunda Öğretmen Panelindeki **Cihazlar** sekmesinde **3 cihaz birden `● Evet`** olarak görünmelidir!

---

## 3. 6 Dakikalık Canlı Test Senaryosu

| # | Ne Yapacaksın? | Beklenen Sonuç |
| :---: | :--- | :--- |
| **1** | **Toplu İnternet Kes:** Panelde 3 cihazı da seç → **İnterneti Kapat**. | 3 öğrenci laptopunda da tarayıcı sitelere **giremez**; buna rağmen Öğretmen Panelinde 3'ü de **`● Evet`** ve **`Uygulandı`** görünmeye devam eder! |
| **2** | **Tekil İstisna:** Sadece 1 öğrenciyi seç → **İnterneti Aç**. | Sadece o laptopta internet açılır; diğer 2 laptopta internet kapalı kalır. |
| **3** | **Sınav Modu + Tray + Geliştirme Araçları:** Bir öğrencide **Chrome/Edge** + **VS Code** açık bırak. Panelden **Sınav** modunu **3 dk** süreyle uygula. | Öğrencide `Senkron.Tray` nazikçe tarayıcıyı kapatma uyarısı gösterir; VS Code ve terminal çalışmaya devam eder. *(Kişisel laptoplarda AppLocker kapalı olduğu için Panel'de dürüstçe `Kısmen uygulandı / Hazır değil` görünmesi beklenen doğru davranıştır.)* |
| **4** | **Çevrimdışı Süre & Reboot:** Sınav modu sürerken (örn. 2 dk kala) 1 öğrenci laptopunun **Wi-Fi'ını kapat** (veya yeniden başlat). | Panelde cihaz `○ Hayır` görünür ama öğrencide internet kesik kalır. 2 dakika dolduğunda Wi-Fi kapalı olsa bile kısıtlama **kendiliğinden kalkar**! |
| **5** | **Gecikmeli Etkinlik Geçmişi:** Öğrencinin Wi-Fi'ını tekrar aç; Panelde **Etkinlik Geçmişi** sekmesine bak. | Çevrimdışıyken açılan/kapanan uygulama ve komut olayları *"gecikmeli ulaştı"* bilgisiyle listelenir. |
| **6** | **Yetki İptali:** **Cihaz Ekle** sekmesinden bir cihazın yetkisini 2 adımla iptal et. | Cihazın bağlantısı anında kesilir ve tekrar bağlanamaz. |

---

## 4. Acil Kurtarma ve Test Sonrası Temizlik

- **Herhangi bir öğrencide interneti anında geri açmak için (öğretmen laptopu kapalı olsa bile):**
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\recover-agent.ps1
  ```
- **Test bittikten sonra 4 laptopun tamamını (hem öğretmen hem öğrenci) tertemiz eski haline döndürmek için:**
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\cleanup-lab-test.ps1
  ```
  *(Öğrencide tüm Senkron kurallarını geri alır, `SenkronAgent` hizmetini, `Senkron.Tray`'i ve `%ProgramData%\Senkron` klasörünü siler; öğretmende gelen `5443` güvenlik duvarı kuralını kaldırır.)*
