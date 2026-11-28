# Mantıksal ve teknik inceleme

Tarih: 6 Kasım 2026  
İncelenen belgeler: proje-kapsami.md ve proposal.md  
Sonuç: Kapsam v0.4 ve proposal bu inceleme doğrultusunda güncellendi.

Bu bir gereksinim ve mimari incelemesidir. Depoda uygulama kodu yoktur; Windows cihazında işlev, performans veya güvenlik testi yapılmamıştır. Teknik kaynaklar kontrol edilmiştir; kaynakların anlattığı bir yeteneğin laboratuvarda çalışacağı henüz kanıtlanmış değildir.

## Genel değerlendirme
Merkezi Windows laboratuvar yönetimi tutarlı bir proje fikridir. Yönetim laptopu, öğrenci bilgisayarındaki yetkili uygulama, komut haberleşmesi ve kayıt depolama bileşenleri ihtiyaçlarla uyumludur. C#/.NET bu yön için uygun bulunan teknoloji ailesidir; panel seçimi ve Windows denetim yöntemi henüz kesinleşmemiştir.

Dört haftalık prototip hedefi, ilk hafta kritik teknik deneylerin başarılı olması ve yeni özelliklerin kontrollü eklenmesi koşuluyla makul görünmektedir. Bu süre bir güvenli sınav ürününün bütün kaçış yollarını kapatacağına veya tüm laboratuvar ölçeğinde doğrulanacağına dair kanıt değildir.

## 1. Kritik: uygulama izin listesi ile öğrenci kodunun çalışması arasındaki gerilim
Önceki metin bir yandan yalnızca izin verilen araçların çalışmasını, diğer yandan terminal, .NET ve öğrenci programlarının çalışmasını istiyordu. Yeni derlenmiş bir program katı izin listesinde bulunmayabilir. Öğrenci programlarına geniş izin verilirse o programların ne yapacağı yalnızca editör adına bakılarak sınırlandırılamaz. Bu bir kelime seçimi meselesi değildir; teslim edilecek yeteneği değiştirir.

Düzeltme: Katı izin listesi, seçili uygulamaları engelleme ve başladıktan sonra süreç kapatma birbirinden ayrıldı. Dar bir prototipin güçlü bir denetim sistemi gibi sunulmaması açıkça yazıldı. Teslim kapsamının daraltılması ekip ve öğretim elemanıyla ayrıca değerlendirilmelidir.

İlk hafta kanıtı: Örnek proje derlenip çalışmalı; Chrome/Edge hem doğrudan hem terminalden denendiğinde tanımlanan kısıtlama uygulanmalı; açık tarayıcıyla quiz'e geçiş denenmelidir. Geliştirme araçlarının açık olması bütün amaç dışı davranışları önleme garantisi sağlamaz. Microsoft da bazı geliştirme araçlarının uygulama denetimini aşmak için kullanılabileceğini açıklamaktadır. [Microsoft teknik açıklaması](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/applications-that-can-bypass-appcontrol)

## 2. Kritik: interneti keserken yönetimi korumak yalnızca yerel ağa izin vermek değildir
Yönetim bağlantısını koruyarak doğrudan interneti kesmek teknik olarak mümkün bir hedeftir. Ancak genel engelleme kuralının üzerine yönetim izni eklemek çakışma yaratabilir. Windows'ta açık engelleme, çakışan izin kuralından önceliklidir. [Windows Firewall kuralları](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules)

Ayrıca yerel ağda proxy, ikinci ağ bağdaştırıcısı veya başka bir çıkış bulunabilir. Bu nedenle yalnızca bir web sitesinin açılmaması yeterli test değildir.

Düzeltme: IPv4/IPv6, açık bağlantılar, alternatif ağ yolları, gerekli altyapı istisnaları ve kurum kurallarıyla çakışma kabul senaryolarına eklendi. Laboratuvar ağı görülmeden belirli bir firewall uygulaması kesin çözüm ilan edilmedi.

## 3. Kritik: hocanın laptopu sistemin tek yönetim noktasıdır
Kişisel laptopun uykuya girmesi, kapanması veya ağ değiştirmesi olağan olaylardır. Politika bağlantı kopunca hemen kalkarsa öğrenci bağlantıyı keserek kısıtlamadan çıkabilir. Hiç kalkmazsa hoca erişemediğinde bilgisayar kısıtlı kalabilir. İki isteği bütün koşullarda aynı anda garanti etmek mümkün değildir; bir işletim tercihi gerekir.

Düzeltme: Önceden belirlenen oturum son tarihine kadar yerelde devam etme, sonra geri alma denemesi ve sunucudan bağımsız yetkili kurtarma önerildi. Bu davranış kesin kullanıcı kararı gibi yazılmadı. Yeniden başlatmanın quiz süresini baştan başlatmaması ve geri alma başarısızlığının görünmesi eklendi.

Açık karar: Oturum süresi, süre uzatma ve otomatik serbest bırakmanın quiz açısından kabul edilip edilmediği.

## 4. Yüksek: toplu komut gönderilmesi toplu başarı değildir
Bir sınıfta cihazların bir kısmı çevrimdışı olabilir. Ayrıca bir cihaz komutu uyguladıktan sonra yanıtı kaybolabilir. Böyle bir cihaz için hem “başarılı” hem “uygulanmadı” demek hatalıdır; gerçek durum bilinmiyordur.

Düzeltme: Cihaz bazında başarı/kısmi başarı/belirsizlik; istenen ve doğrulanan politika ayrımı; tekrarlandığında tersine dönmeyen hedef durum komutları; sürüm ve geçerlilik süresi eklendi. Quiz sona erdikten sonra gecikmiş komutun yeniden kısıtlama başlatmaması tanımlandı. Çevrimdışı cihazlar hazır sayılmıyor.

## 5. Yüksek: modlar ve tekil komutlar çelişebilir
Örnek: Quiz profili interneti kapatıyor; hoca tek bilgisayarda interneti açıyor; arka plandaki profil yeniden uygulanınca tekrar kapanıyor. Önceki belgeler hangi ayarın üstün geleceğini söylemiyordu.

Düzeltme: Tekil değişikliklerin etkin politikanın yeni sürümünü oluşturması önerildi. Kayıtlı profil düzenleme ile devam eden oturuma yeniden uygulama ayrıldı. Aynı anda birden fazla yöneticiyle yönetim ilk sürüme dahil edilmedi.

## 6. Yüksek: etkinlik geçmişinin anlamı ve kapsamı fazla genişlemeye açıktı
Kullanıcı genel etkinlik geçmişini istedi; belirli klasör takibi, yedi günlük saklama ve bütün sistemin izlenmesi ayrı ayrı onaylanmadı. Ayrıca uygulama açılışı bir öğrencinin hangi dosyayı okuduğunu kanıtlamaz; dosya değişikliği de kimin değiştirdiğini kanıtlamaz.

Düzeltme: Temel öneri uygulama/yönetim/bağlantı kayıtları; klasör izleme ise ek kapsam olarak ayrıldı. Yönetilen oturumla sınırlı toplama önerildi; olay zamanı ve sunucuya ulaşma zamanı ayrıldı. Cihaz kaydının öğrenci kimliği sayılmayacağı belirtildi.

Klasör izleme seçilirse derleme çıktıları çok sayıda bildirim üretir. FileSystemWatcher yinelenen bildirim ve tampon taşması üretebildiğinden filtreleme ve kayıp bildirimi gerekir. Bunlar eksiksiz adli kayıt olarak sunulamaz. [FileSystemWatcher belgesi](https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher)

## 7. Yüksek: yönetim yetkisi kurulmuş ve doğrulanmış bir yetkidir
Admin uygulamasının olması, ağdaki bütün bilgisayarlar üzerinde kendiliğinden yönetici yetkisi sağlamaz. Öğrenci bilgisayarında kurum izniyle kurulan hizmet ve standart öğrenci hesabı gerekir. Kişisel laptop ile laboratuvar ağı arasındaki erişim de henüz doğrulanmamıştır.

Düzeltme: Bunlar mevcut gerçekler olarak değil, ortam ön koşulları olarak yazıldı. Sunucu kimliği ve cihaz kimliği, iptal edilebilir kayıt bilgileri, sertifika doğrulaması ve hizmetin kabul ettiği sınırlı komutlar açıklandı. Kurtarma ve kaldırma, kurumun mevcut kurallarını korumalıdır.

Windows hizmeti kullanıcı arayüzüne doğrudan pencere açacak şekilde tasarlanmamalıdır; gerekiyorsa oturumdaki ayrı yardımcı uygulama kullanılmalıdır. Bu ayrım mimariye işlendi. [Microsoft Interactive Services](https://learn.microsoft.com/en-us/windows/win32/services/interactive-services)

## 8. Orta: yapay zekânın ürün katkısı henüz tanımlı değil
Jev yaklaşımı gerçekten yapılandırılmış karar çıktılarına uygundur. Ancak hocanın açıkça yasakladığı Chrome için modele “yasak mı?” diye sormak gereksiz maliyet, gecikme ve yanlış karar ihtimali getirir. Tip güvenliği, doğru karar garantisi değildir. [TypeSafe resmî dokümantasyonu](https://docs.typesafe.ai/introduction)

Düzeltme: Jev, temel kontrol yoluna bağımlılık oluşturmayan isteğe bağlı öneri bileşeni olarak korundu. Daha belirsiz örneklerde ek fayda gösterecek bir senaryo seçilmesi, kural tabanlı karşılaştırma ve öğretim elemanı etiketli ayrı değerlendirme verisi önerildi. Bir API entegrasyonu, ekip tarafından model eğitilmiş gibi sunulmayacak.

Öneri: Temel yönetim çalışmadan bu bileşene başlanmamalı. Dersin ileri programlama kazanımları için istemci–sunucu, hizmet, olaylar ve kayıt yönetimi zaten somut teknik içerik sağlıyor; hocanın değerlendirme sonucuna dair garanti verilemez.

## 9. Orta: kapsam ve takvim için karar sınırı gerekiyordu
Ek modlar yalnızca farklı ayar paketleriyse görece sınırlı iş olabilir. “Sunum modu” ekran yayını veya uzaktan ekran kontrolü anlamına gelirse bambaşka bir geliştirme alanı açılır. Genişletilebilir ürün fikri, dört haftada sınırsız özellik taahhüdü değildir.

Düzeltme: İlk hafta panel tercihi, haberleşme sözleşmesi ve kritik prototipler; ilk haftadan itibaren bütünleşme; son hafta hata düzeltme ve gösterim olarak plan netleştirildi. Aynı öğrenci hizmetine dokunan iki sorumluluk alanının ortak arayüz kullanması belirtildi. Ekip listesinin görev sırası gibi okunabilmesi düzeltildi; kişiye görev atanmadı.

## 10. Belge durumu ve kalan doğrulamalar
Ekip isimleri iki belgede de mevcut. Proposal ile kapsam dosyası, klasör izlemenin durumu, Windows ön koşulları, kısmi başarı, kurtarma ve isteğe bağlı yapay zekâ yönünden uyumlu hale getirildi. HTML kopyası da dosya olarak eşitlendi; kullanıcının kapattığı Lavish oturumu yeniden açılmadı.

Proposal, ilk proje önerisi olarak kullanılabilir. Ayrıntılı uygulama sözleşmesi henüz tamamlanmış değildir. Başlamadan önce öncelikle uygulama kısıtlamasının seviyesi ve quiz bitiş/kurtarma davranışı seçilmeli; ilk hafta kurulum/ağ izinleri, derleme uyumu ve geri alma gerçek Windows ortamında kanıtlanmalıdır. Dosya izleme, ek profiller ve yapay zekâ bu ana akışı geciktirmemelidir.
