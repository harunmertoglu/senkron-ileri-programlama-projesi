# Laboratuvar Yönetim Sistemi — Proje Kapsamı

Sürüm: 0.4 · Tarih: 6 Kasım 2026 · Durum: Görüşmeye açık taslak

## 1. Projenin tanımı

Windows kullanılan bir üniversite bilgisayar laboratuvarındaki öğrenci bilgisayarlarının, öğretim elemanının kişisel Windows laptopundan merkezi olarak yönetilmesini sağlayan sistemdir. Admin bilgisayar, öğrenci bilgisayarları üzerinde yetkilendirilmiş yönetim işlemleri yapabilir. İnternet kontrolü, uygulama kısıtlamaları ve etkinlik geçmişi ilk teslimin temel örnekleridir; mimari süreç içinde yeni yönetim özellikleri ve hazır modlarla genişletilebilir. Ekip dört kişidir; geliştirme süresi yaklaşık dört haftadır. Yeni özellikler teslim takvimi ve kabul ölçütleri güncellenerek eklenir.

## 2. Kesinleşen ihtiyaçlar

- Yalnızca Windows hedeflenir. Programlama dili veya teknoloji konusunda ders kısıtı yoktur.
- Öğretim elemanı bir bilgisayarı, seçili bilgisayarları veya tüm kayıtlı bilgisayarları yönetebilir.
- İnternet erişimi kapatıldığında yönetim bilgisayarıyla bağlantı devam eder; uzaktan yeniden açılabilir.
- Admin, uygulama ve internet kısıtlamalarını ayarlayabilir; quiz modu önceden belirlenmiş ayarları birlikte uygular. Ders ve sunum gibi ek hazır modlar da eklenebilir. VS Code, terminal ve .NET yalnızca örnek ders araçlarıdır; izinler seçilen moda göre belirlenir.
- Genel etkinlik geçmişi tutulur; dosya içerikleri ve yazılan metinler izlenmez.
- Öncelikli sunum ortamı gerçek laboratuvardır. İzin verilmezse az sayıda bilgisayarla gösterim yapılır.
- Yapay zekâ veya makine öğrenmesi isteğe bağlıdır, teslim için zorunlu değildir.

## 3. Önerilen temel teslim kapsamı

Bu bölüm kesinleşen ihtiyaçları uygulanabilir gereksinimlere çeviren teknik öneridir; ayrıntıların tamamı kullanıcı tarafından onaylanmış değildir. C#/.NET uygun bulunan teknoloji yönüdür. Panel türü, uygulama denetimi yöntemi, dosya izleme ve oturum/kayıt süreleri henüz seçim beklemektedir. Genel ürün vizyonunun genişletilebilir olması, yeni özelliklerin dört haftalık ilk teslime kendiliğinden dahil olduğu anlamına gelmez.

### F1 — Bilgisayar kaydı ve durum takibi

Önceden kurulan öğrenci uygulaması yönetim sunucusuna bağlanır. Panel cihaz adını, bağlantı durumunu, son haberleşme zamanını, gönderilen politika ile cihazın doğruladığı mevcut politikayı ayrı gösterir. Cihazın bağlı olması, quiz için hazır olduğu anlamına gelmez; gerekli yetkiler ve kısıtlama bileşenlerinin uygunluğu ayrıca kontrol edilir. Kayıt, yönetici tarafından oluşturulan eşleştirme bilgisiyle yapılır; ağdaki rastgele cihazlar yönetilmez.

### F2 — İnternet erişiminin yönetimi

Hedef, öğrenci bilgisayarının doğrudan internet erişimini durdurmaktır; yönetim sunucusunun yerel adresi ve gerekli yönetim portu erişilebilir kalır. Ağ bağdaştırıcısı kapatılmaz. IPv4 ve IPv6 birlikte ele alınır. Yeni bağlantıların yanında önceden açık bağlantıların davranışı da sınanır. Genel bir engelleme kuralı üzerine izin kuralı eklemek yeterli kabul edilmez: Windows güvenlik duvarında açık engelleme kuralları çakışan izin kurallarından önceliklidir [1]. Politika, yönetim kanalını engellemeyen adres kapsamları veya mevcut izinleri de hesaba katan denetlenmiş bir varsayılan engelleme yaklaşımıyla prototipte doğrulanır. Kurumsal güvenlik duvarı politikaları gelişigüzel silinmez veya kapatılmaz; uygulanamayan bir kural başarı olarak raporlanmaz.

Yerel ağa izin vermek tek başına tam internet yalıtımı sağlamaz: yerel ağda bir proxy veya başka bir ağ çıkışı bulunabilir. Test ortamındaki ağ bağdaştırıcıları, adresler, DNS/DHCP gibi gerekli altyapı istisnaları ve yönetim bağlantısı ilk hafta belirlenir. IPv4/IPv6, açık bağlantılar ve alternatif ağ yolları test edilmeden “internet tamamen kapalı” iddiası verilmez. Başlangıç prototipi için yalnızca yönetim kanalı ve gerekli altyapıyı açık bırakan yaklaşım önerilir; diğer yerel kaynaklara erişim gerekip gerekmediği ayrıca kararlaştırılır.

### F3 — Ayarlanabilir politikalar ve hazır modlar

Admin panelinden izin verilen/kısıtlanan uygulamalar ve internet durumu seçilir. Bu ayarlar bir mod olarak kaydedilip seçili bilgisayarlara veya tüm bilgisayarlara uygulanabilir. İlk teslim için quiz modu ve kısıtlamaları geri alan normal mod hedeflenir. Ders ve sunum modları aynı ayar yapısından türetilebilecek ek profillerdir; ekran yayını gibi ayrıca geliştirme gerektiren özellikler bu isimlerle otomatik olarak kapsama girmez. Her modun kesin ayarları daha sonra belirlenir. VS Code zorunlu veya tek desteklenen editör değildir; aşağıdaki örnekler yalnızca kabul testini somutlaştırır. Hedef, ders için tanımlanan uygulamalarla çalışmayı sınırlandırmaktır. VS Code, gerekli Windows bileşenleri, terminal ve seçilen geliştirme araçları çalışır. Chrome ve Edge en az iki doğrulama örneğidir; terminalden başlatma da sınanır. Windows sürümü, güncellemeler, gerekli hizmetler ve kurum politikası görülmeden AppLocker veya başka bir uygulama denetimi yöntemi kesinleşmiş sayılmaz. AppLocker için yalnızca Enterprise edisyonunun gerektiği varsayılmaz; Microsoft güncel Windows sürümlerinde edisyon kısıtının kaldırıldığını belirtmektedir [4]. Sadece süreçleri sonradan kapatan bir prototip yapılırsa bu açıkça belirtilir; çalıştırmayı baştan engelleyen izin listesiyle eşdeğer gösterilmez. Tüm alt süreçlere otomatik izin verilmez. Geliştirme araçlarının öğrenci tarafından yazılan programları çalıştırabilmesi ayrıca sınanır: katı bir izin listesi yeni derlenmiş programları da engelleyebilir; bu programlara geniş izin vermek ise amaç dışı davranışların tamamını durdurmayı güçleştirir [2]. Projenin ölçülebilir iddiası, tanımlanan kuralları test edilen uygulamalarda uygulamaktır; genel bir güvenli sınav ortamı garantisi değildir.

İlk hafta, derleme ve öğrenci programlarını çalıştırmayla uyumlu politika denenir. İzin listesi yaklaşımı uygun değilse, teslim iddiası belirli ders dışı uygulamaların engellenmesi olarak daraltılır ve doküman güncellenir. Bu karar sessizce verilmez. Mod geçişinde hâlihazırda açık uygulamaların davranışı ayrıca tanımlanır; yeni açılışları engellemek açık uygulamayı otomatik kapatmakla aynı değildir. Kullanıcıya kaydetme fırsatı veren bir uyarı ve kapanmayan uygulama varsa cihazı “quiz için hazır değil” gösterme yaklaşımı önerilir. Zorla kapatmanın kaydedilmemiş veriyi kaybettirebileceği kabul edilir; sıfır veri kaybı vaat edilmez. Normal moda dönüş, kapanmış uygulamaların veya kaydedilmemiş dosyaların eski durumunu geri getirmez.

### F4 — Genel etkinlik geçmişi

İlk teslim için önerilen temel kayıtlar: öğrenci oturumundaki uygulama başlatma/kapanma bilgileri, yönetim komutları ve sonuçları, politika değişiklikleri ve bağlantı/kopma olayları. Kayıt toplama önerilen çalışma biçiminde yönetilen ders/quiz oturumuyla sınırlıdır; hocanın kişisel laptopundaki diğer faaliyetler izlenmez. Cihaz kimliği ve oturum kimliği tutulur; bunlar tek başına belirli bir öğrencinin kimliğini veya kopya çektiğini kanıtlamaz.

Seçilen ders klasöründe dosya oluşturma, değiştirme, silme ve yeniden adlandırma takibi ayrı bir kapsam önerisidir; kullanıcı henüz onaylamamıştır. Dosya değişikliği, dosyanın açıldığını veya hangi uygulamanın değiştirdiğini kanıtlamaz. Bu özellik seçilirse derleme çıktıları ve bağımlılık klasörleri (örneğin bin, obj, node_modules, .git) filtrelenir. FileSystemWatcher gibi yöntemlerde yinelenen bildirim ve tampon taşması oluşabileceğinden eksiksiz adli kayıt iddiası verilmez [6]. Gözlemci kaybı ile sunucuya aktarım kaybı ayrı raporlanır.

Kayıtlarda cihaz/oturum kimliği, olay kimliği, olayın cihazdaki zamanı, sunucuya ulaşma zamanı, olay türü ve kısa açıklama bulunur. Cihaz saatleri farklı olabileceğinden olay sırası gerektiğinde cihaz içi sıra numarasıyla değerlendirilir. Dosya içeriği, tuş kaydı, ekran görüntüsü, web geçmişi ve komut satırı argümanları toplanmaz. Panelde cihaz, oturum ve zaman aralığıyla filtreleme yapılır. Önerilen saklama süresi yedi gündür; bu süre sunucu ve öğrenci tarafındaki kopyalar için tanımlanır. Oturum ve saklama süreleri kullanıcı kararı beklemektedir.

### F5 — Komut sonuçları ve geri alma

Komutlar benzersiz kimlik, hedef cihaz, oturum kimliği, politika sürümü ve geçerlilik süresi taşır. Gönderildi, uygulandı, başarısız, zaman aşımı ve sonucu doğrulanamadı durumları ayrılır. Bağlantı kopması komutun uygulanmadığını kanıtlamaz; yeniden bağlanınca gerçek durum sorgulanır. Komutlar “interneti tersine çevir” yerine “internet kapalı olsun” gibi hedef durumu belirtir; aynı komut tekrar alındığında sonuç tersine dönmez.

Toplu işlemler her bilgisayarda aynı anda ve tümüyle başarılı olacağı varsayımıyla tasarlanmaz. Panel örneğin 18 başarılı, 2 başarısız, 1 çevrimdışı sonucunu gösterir; çevrimdışı veya doğrulanamayan cihaz quiz için hazır sayılmaz. Aynı cihazda ağ kısıtlaması uygulanıp uygulama kısıtlaması başarısız olursa kısmi durum açıkça gösterilir. Yeniden bağlanan cihaza eski komut kuyruğu körlemesine gönderilmez; yalnızca hâlâ geçerli oturumun en güncel politikası değerlendirilir. Bitmiş quiz'in kısıtlaması sonradan uygulanmaz.

İnternet ve uygulama ayarları bir etkin politika altında birlikte sürümlenir. Quiz içindeki tekil internet açma/kapama işlemi bu politikayı günceller; arka plandaki profil eski ayarı kendiliğinden geri getirmez. Politika değişikliği öncesi doğrulama yapılır; gerçek sonuç ölçülmeden “uygulandı” denmez.

Bağlantı kaybı için öneri: Quiz başlarken belirlenen son tarihe kadar yerel politika sürer; tek bağlantı kopuşu kısıtlamaları kaldırmaz. Süre bitiminde normal moda geçiş denenir; yeniden başlatma süreyi uzatmaz veya eski quiz'i baştan başlatmaz. Bu yaklaşım bağlantıyı keserek anında serbest kalmayı engeller, ancak uzun kopuş sonrası süre dolumunda quiz devam ediyorsa kısıtlama kalkabilir; bunun kabulü ve süre seçimi kullanıcı kararıdır. Laptopun kapanması, uykuya girmesi ve öğrenci bilgisayarının yeniden başlaması bu senaryoya dahildir.

Normal moda dönüş sistemin kendi ağ/uygulama değişikliklerini geri alır; mevcut kurum politikalarını silmez. İlk durum ve değişiklik bilgisi diskte korunur; yalnızca eski bir toplu yedeği geri yükleyerek daha sonra yapılmış kurum değişikliklerinin üzerine yazılmaz. Geri alma başarısızsa cihaz kısıtlı/belirsiz gösterilir; normal moda döndü denmez. Yöneticiye özel yerel kurtarma ve kaldırma yolu sunucudan bağımsız çalışır. Bir oturum kapatıldıktan sonra gecikmiş komutla yeniden açılamaz; gerçek yeni oturum ayrı kimlik taşır.

## 4. Mimari önerisi

Öğrenci bilgisayarı uygulaması: Her öğrenci bilgisayarında arka planda çalışan, admin bilgisayardan gelen yetkili komutları uygulayan ve etkinlik bilgilerini ileten programdır. Yapay zekâ anlamına gelmez.

Öğretim elemanının kişisel Windows laptopu admin bilgisayar olarak kullanılır; panel, komut sunucusu ve yerel veritabanı burada bulunur. Laptopun IP adresi değişebileceğinden bağlantı adresi yapılandırılabilir olmalı ve yeniden eşleştirme desteklenmelidir. Laptopun laboratuvar ağına erişimi ilk kurulumda doğrulanır. Her öğrenci bilgisayarında yetkili bir Windows hizmeti çalışması önerilir. Hizmet kullanıcı masaüstüne doğrudan pencere açmaz; durum/uyarı arayüzü gerekirse kullanıcı oturumunda çalışan ayrı yardımcı uygulamada gösterilir [5]. Yardımcı uygulama tek başına yönetici yetkili işlem başlatamaz; hizmetle yerel iletişimi de yetkilendirilir. Öğrenci tarafı sunucuya bağlantı kurar; komut sonuçları ve olaylar aynı güvenli kanal üzerinden aktarılır. Hizmetin yönetici yetkisi panelin her şeyi yapabileceği anlamına gelmez: yalnızca tanımlanan komutlar kabul edilir; genel amaçlı uzaktan kabuk teslim kapsamına girmez.

C#/.NET kullanıcı tarafından uygun bulunan teknoloji yönüdür. Kesin sürüm ve arayüz seçimi uygulama aşamasında netleştirilecektir. Panel için WPF veya yerel web arayüzü; haberleşme için TLS üzerinden kalıcı bağlantı; kayıtlar için SQLite değerlendirilebilir. Sürüm ve kütüphane seçimi uygulama aşamasında doğrulanır. Bulut veya harici internet hizmeti temel işlevler için gerekli değildir. Dört hafta için tek panel teknolojisi seçilir; WPF ile web arayüzünün ikisi birden geliştirilmez. Ayrıntılı veri modeli ve haberleşme sözleşmesi ilk haftada sabitlenir.

## 5. Çalışma koşulları

Öğrenci oturumlarının standart kullanıcı hesabıyla çalışması önerilen kurulumun ön koşuludur; laboratuvarın mevcut durumunun böyle olduğu henüz doğrulanmamıştır. Öğrenci uygulamasının kurulumu ve politika uygulaması için kurumun yetkilendirdiği yönetici erişimi gerekir. Bilgisayarlar yönetim sunucusuna yerel ağdan erişebilmelidir; aynı ağda görünmeleri tek başına yeterli değildir. Mevcut etki alanı/GPO kuralları ve Windows sürümleri ilk hafta kontrol edilir. Önerilen ilk sürümde tek yetkili yönetici ve tek etkin yönetim laptopu desteklenir. Birden fazla hocanın eşzamanlı yönetimi kapsamda değildir. Panel giriş gerektirir; cihaz kimliği ve sunucu kimliği karşılıklı doğrulanır, iletişim şifrelenir. IP veya bilgisayar adı tek başına güven unsuru sayılmaz. İlk eşleştirme, cihaz başına iptal edilebilir kimlik bilgisi üretir; ortak bir kayıt parolası kalıcı cihaz kimliği olarak kullanılmaz. Laptop adresi değişse de sunucunun kayıtlı kimliği denetlenir; sırf bağlanmak için sertifika doğrulaması kapatılmaz. Gerçek laboratuvara kurulum kurumun iznine bağlıdır; henüz izin alınmış kabul edilmez.

## 6. İlk teslimde taahhüt edilmeyen özellikler

Bu bölüm projenin gelecekteki yeteneklerini yasaklamaz. Bir aylık ilk sürümde neleri teslim etmeyi taahhüt etmediğimizi belirtir. Örneğin ekran yayını öğretmenin ekranını öğrencilere göstermesi, uzaktan masaüstü ise öğrencinin ekranını ve faresini yönetmesi demektir; bunlar ayrı geliştirmeler olarak eklenebilir. Şimdilik taahhüt edilmeyenler: ekran yayını ve uzaktan masaüstü; tuş veya dosya içeriği kaydı; tüm cihazlarda eksiksiz dosya açılma denetimi; internet sitesi bazında filtreleme; genel uzaktan terminal; dosya dağıtımı; Linux/macOS; öğrenci yöneticisine veya fiziksel müdahaleye karşı aşılmaz koruma; kesin kopya tespiti ve otomatik disiplin kararı. Terminal, derleyici ve öğrenci kodunun çalışması nedeniyle bütün amaç dışı davranışları önleme garantisi verilmez [2].

## 7. Başarı ölçütleri — önerilen hedefler

1. Bir yönetim laptopu ve iki ayrı Windows öğrenci bilgisayarı örneğiyle toplu kontrol önerilen kabul testidir. Kaynak kısıtlıysa öğrenci bilgisayarlarından biri sanal Windows makinesi olabilir; bu iki cihaz hedefi kullanıcı tarafından konmuş zorunluluk değil, toplu kontrolü sınama önerisidir; tek öğrenci bilgisayarıyla toplu yönetim kanıtlanmış sayılmaz.
2. Bağlı ve hazır cihazlarda internet kısıtlaması ve geri açma için önerilen hedef on saniyedir; ölçüm komutun sunucu tarafından kabulünden cihaz durumunun panelde doğrulanmasına kadardır. Gerçekleşen süre ve test ağı raporlanır. Yönetim bağlantısı sürer; açık bağlantılar, IPv4/IPv6 ve test ağındaki alternatif çıkışlar ayrıca sınanır.
3. Quiz modunda örnek .NET projesi VS Code terminalinden derlenir ve çalışır. Seçilen ders dışı uygulamalar hem doğrudan hem terminalden başlatma denemelerinde tanımlanan politikaya göre kısıtlanır. Süreç kapatma kullanıldıysa bunun gecikmesi ayrıca raporlanır.
4. Tanımlı örnek uygulama ve yönetim olayları doğru cihaz/oturum altında görünür; dosya içeriği kaydedilmez. Klasör olayları ancak bu ek kapsam seçilirse test edilir. Öğrenci uygulaması yeniden bağlanınca yerel tampon olayları kimlikleriyle yinelenmeden aktarır; tampon kapasitesi aşılırsa kayıp görünür biçimde raporlanır.
5. Bir cihazın bağlantısı kesildiğinde panel tanımlanan yoklama süresi içinde durumu fark eder; doğrulama gelmeyen komut başarılı görünmez. Tekrarlanan komut, yeniden bağlantı, normal moda dönüş ve yerel kurtarma senaryoları doğrulanır.
6. Laboratuvar ölçeğinde destek iddiası, gerçekten test edilen cihaz sayısıyla birlikte raporlanır; iki cihaz testi bütün sınıf ölçeği için kanıt sayılmaz.
7. İnternet kapalıyken yeniden bağlanma, komut uygulandıktan sonra onay mesajının kaybolması, kısmi toplu başarı, çakışan mod/tekil ayar, açık tarayıcı, laptop uyku/kapanma, öğrenci bilgisayarı yeniden başlatma, oturum süresi bitimi ve yerel kurtarma sınanır. Kapatılmış quiz'e ait gecikmiş komut reddedilir.
8. Yetkisiz bir yönetim istemcisi veya öğrenci oturumundaki yardımcı uygulama, hizmete yetkili komut kabul ettiremez. Kurulum/kaldırma sonrası kuruma ait mevcut kurallar korunur. Disk/tampon doluluğu ve izleyici hatası kayıtlarda görünür; sessiz veri kaybı başarılı izleme olarak sunulmaz.

## 8. Dört haftalık çalışma planı

- Hafta 1: Tek panel tercihi, veri/komut sözleşmesi, Windows sürümü ve izinler; haberleşme iskeleti; internet kısıtlaması ve yönetim bağlantısı prototipi; uygulama kısıtlaması fizibilitesi. Çıktı: iki Windows öğrenci bilgisayarı örneğiyle bağlantı, bağımsız geri alma denemesi ve uygulama denetimi için teknik kapsam kararı. Bu kritik deneyler başarısızsa ilgili teslim iddiası ekip ve öğretim elemanıyla yeniden değerlendirilir.
- Hafta 2: Cihaz paneli, tekli/toplu komutlar, internet kontrolü, sonuç takibi ve geri alma. Çıktı: uçtan uca yönetim akışı.
- Hafta 3: Quiz modu, etkinlik kayıtları, filtreleme ve bağlantı sonrası kayıt aktarımı. Çıktı: temel özelliklerin bütünleşmesi.
- Hafta 4: Gerçek Windows ortamında kabul senaryoları, kurtarma, kurulum/kaldırma, hata düzeltme, rapor ve sunum. Çıktı: gösterilebilir sürüm ve test bulguları.

## 9. Dört kişilik önerilen sorumluluk paylaşımı

- Üye 1: Windows öğrenci uygulaması, internet politikası ve geri alma.
- Üye 2: Sunucu, cihaz kimliği, haberleşme ve komut durumları.
- Üye 3: Yönetim paneli, cihaz seçimi ve geçmiş ekranları.
- Üye 4: Uygulama politikası prototipi, olay toplama ve bütünleşme senaryoları.

Ekip: Zeliha Tuğçe Kalaylı, Tunahan Özcan, Meryem Betül Erdemci ve Harun Raşit Mertoğlu. Numaralar isim sırasına karşılık gelmez; kişiye görev ataması henüz yapılmamıştır. Her üye kendi modülünün doğrulamasını ve açıklamasını yazar; bütünleşme ilk haftadan başlayarak ortak yürütülür. Öğrenci hizmetine dokunan Üye 1 ve Üye 4 ortak bir hizmet arayüzü kullanır; iki bağımsız hizmet yazılması hedeflenmez.

## 10. İsteğe bağlı yapay zekâ bileşeni — Jev / TypeSafe

Kastedilen yaklaşım TypeSafe AI'ın Jev modelidir. Resmî belgelere göre modele durum bilgisi ve tipleri önceden tanımlanmış sorular gönderilir; model seçenek, puan veya olasılık gibi yazılımın doğrudan kullanabileceği yapılandırılmış sonuçlar döndürür [3]. Çıktının beklenen tipe uyması, değerlendirmenin doğru olduğu anlamına gelmez.

Proje için önerilen kullanım: Hocanın tanımladığı quiz kuralları, uygulama adı ve gerekli sınırlı bağlam üzerinden uygulamanın dersle ilişkisini değerlendirmek. Örnek soru: “Bu uygulama bu quiz için uygun mu?” Önerilen çıktı seçenekleri: uygun, uygun değil, belirsiz. Bu kullanım senaryosu henüz kullanıcı tarafından seçilmiş değildir; örnek entegrasyon fikridir. Yalnızca uygulama adı yeterli kanıt olmayabilir; belirsiz durumlar öğretim elemanına gösterilir.

İlk prototipte model kararı panelde bir öneri olarak gösterilir; mevcut açık izin/engel kurallarını değiştirmez. Kesin kurallar normal kodla uygulanır. Daha sonra otomatik bir eylem istenirse hangi eylemlerin model çıktısına bağlanacağı ayrıca tanımlanır. Deneme verisinde doğru/yanlış sınıflandırma, belirsiz sonuç oranı, gecikme ve basit kural tabanlı yaklaşıma kıyasla katkısı değerlendirilir. Hazır model entegrasyonu, ekip tarafından bir model eğitilmiş gibi sunulmaz.

Model çağrısı admin laptopundan yapılacak şekilde tasarlanabilir; böylece öğrencilerin interneti kapalıyken adminin internet erişimi varsa değerlendirme yapılabilir. Dış API kullanılırsa bu özellik admin laptopunun internetine ve servis erişimine bağlı olur; temel yönetim işlevleri bu bağlantı olmadan da çalışır. Model erişilemediğinde mevcut kurallar sürer, model değerlendirmesi kullanılamıyor olarak gösterilir. Dosya içerikleri ve öğrenci kimlikleri gönderilmez; gönderilecek uygulama bağlamı uygulama öncesinde belirlenir. Model/sağlayıcı ve bu kullanım senaryosu kesinleştirilmemiştir. Hocanın açıkça izin verdiği veya engellediği uygulama için yapay zekâ çağrısı yapmak gereksizdir; ek fayda ancak daha belirsiz örneklerde, öğretim elemanının etiketlediği ayrı bir değerlendirme kümesiyle gösterilirse bu özellik geliştirilir. Yapay zekâ bileşeni ilk teslim için isteğe bağlıdır.

## 11. Kesinleşmesi gereken noktalar

Kullanıcı/ekip kararı gerekenler:

- Quiz için “yalnızca izinliler çalışır” düzeyinde denetim mi, seçili uygulamaları engelleyen prototip mi hedefleneceği. Bu iki teslim eşdeğer değildir; ikinci seçenek birincinin sessizce yerine konmaz.
- Dosya klasörü izlemenin ilk teslime dahil olup olmayacağı; temel uygulama/yönetim kayıtlarıyla başlanması önerisi.
- Bağlantı kopunca uygulanacak oturum son tarihi ve otomatik serbest bırakma davranışı; yedi günlük saklama önerisi.
- Hangi ek hazır profillerin gerçekten ilk teslimde yer alacağı ve ayarları; rol paylaşımı.
- Jev benzeri karar modelinin kullanım senaryosu, dış servise gönderilecek veri ve gerçekten katkı sağlayıp sağlamadığı.

İlk hafta teknik/kurumsal incelemeyle çözülecekler:

- Windows sürümü/güncellemeleri, öğrenci hesaplarının yetkileri, kurum kurulum izni ve mevcut GPO kuralları.
- Kişisel laptop ile laboratuvar cihazları arasında ağ erişimi, laptop adreslemesi, alternatif internet yolları ve gerekli altyapı istisnaları.
- Uygulama denetimi yöntemi, çalışan uygulamalara geçiş davranışı ve derleme/çalıştırma uyumu.
- Tek panel seçimi, test edilecek cihaz sayısı, performans/yoklama hedefleri ve hocanın varsa proposal biçimi.

## 12. Önerilen uçtan uca çalışma akışı

1. Kurum izni ve test ağı doğrulanır. Admin laptopundaki yönetim uygulaması kurulur; öğrenci uygulamaları yetkili kurulumla eklenir ve eşleştirilir.
2. Hoca giriş yapar; cihazların bağlantı ve hazırlık durumunu görür. Gerekli ders araçları önceden kurulur; örnek proje ve bağımlılıkları internet kesilmeden hazırlanır. Örneğin .NET derlemesinin çevrimiçi paket indirmesi gerekiyorsa kesinti sonrası hata ağ kontrolüyle karıştırılmaz.
3. Hoca quiz profilini, hedef cihazları ve oturum son tarihini seçer. Profil düzenlendiğinde etkin oturumun kendiliğinden değişmemesi; “yeniden uygula” ile yeni sürüm oluşturulması önerilir.
4. Cihazlar politikayı uygular ve gerçek sonucu döndürür. Panel tam/kısmi/başarısız sonuçları ayrı gösterir. Hoca eksik cihazları görerek quiz'i başlatma kararını verir; sistem tüm sınıfı hazır varsaymaz.
5. Oturum sırasında genel etkinlik kayıtları toplanır; tekil ayarlar etkin politikayı günceller. Kopan cihazın durumu doğrulanana kadar belirsizdir; politika oturum son tarihine göre yerelde sürer.
6. Hoca quiz'i bitirir veya önceden belirlenen süre dolar. Sistem kendi kısıtlamalarını geri alır; durum doğrulanır. Erişilemeyen bilgisayarın geri açıldığı iddia edilmez; yerel süre ve kurtarma mekanizması devrededir.
7. Kayıtlar belirlenen süre sonunda her iki taraftan temizlenir. Ders dışı sürekli izleme, öğrenci kimliği çıkarımı ve kesin kopya tespiti bu akışa dahil değildir.

## Kaynaklar

[1] Microsoft, Windows Firewall rules: https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules
[2] Microsoft, Applications that can bypass App Control: https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/applications-that-can-bypass-appcontrol

[3] TypeSafe, Introduction: https://docs.typesafe.ai/introduction

[4] Microsoft, Requirements to use AppLocker: https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/requirements-to-use-applocker
[5] Microsoft, Interactive Services: https://learn.microsoft.com/en-us/windows/win32/services/interactive-services
[6] Microsoft, FileSystemWatcher: https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher
