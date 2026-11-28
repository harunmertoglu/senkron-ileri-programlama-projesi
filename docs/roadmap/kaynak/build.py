#!/usr/bin/env python3
"""Senkron proje yol haritası: flat ODT (.fodt) üretir; soffice ile .odt ve .pdf'e çevrilir."""
import base64, struct, sys
from pathlib import Path
from xml.sax.saxutils import escape

HERE = Path(__file__).parent
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else HERE / "roadmap.fodt"

# ---------------------------------------------------------------- içerik yardımcıları
body = []

def esc(s):
    s = escape(s)
    # **kalın** işaretlemesi
    parts = s.split("**")
    return "".join(f'<text:span text:style-name="Bold">{p}</text:span>' if i % 2 else p for i, p in enumerate(parts))

def p(text, style="Body"):
    body.append(f'<text:p text:style-name="{style}">{esc(text)}</text:p>')

def h1(text):
    body.append(f'<text:h text:style-name="Heading1" text:outline-level="1">{esc(text)}</text:h>')

def h2(text):
    body.append(f'<text:h text:style-name="Heading2" text:outline-level="2">{esc(text)}</text:h>')

def bullets(items):
    body.append('<text:list text:style-name="Bullets">' + "".join(
        f'<text:list-item><text:p text:style-name="ListPara">{esc(i)}</text:p></text:list-item>' for i in items)
        + "</text:list>")

table_no = [0]
def table(caption, widths, header, rows, keep=True):
    table_no[0] += 1
    n = table_no[0]
    if body and body[-1].startswith('<text:p text:style-name="Body">'):
        body[-1] = body[-1].replace('style-name="Body"', 'style-name="BodyKeep"', 1)
    p(f"Tablo {n}. {caption}", "TableCaption")
    total = sum(widths)
    cols = "".join(f'<table:table-column table:style-name="T{n}.C{i}"/>' for i in range(len(widths)))
    colstyles.extend(
        f'<style:style style:name="T{n}.C{i}" style:family="table-column"><style:table-column-properties style:rel-column-width="{int(w*1000)}*"/></style:style>'
        for i, w in enumerate(widths))
    tablestyles.append(
        f'<style:style style:name="T{n}" style:family="table"><style:table-properties style:width="16.4cm" table:align="margins" fo:margin-bottom="0.12cm" style:may-break-between-rows="{"false" if keep else "true"}"/></style:style>')
    def row(cells, head=False):
        cs = "HeadCell" if head else "Cell"
        ps = "TableHead" if head else "TableText"
        return '<table:table-row table:style-name="Row">' + "".join(
            f'<table:table-cell table:style-name="{cs}" office:value-type="string"><text:p text:style-name="{ps}">{esc(c)}</text:p></table:table-cell>'
            for c in cells) + "</table:table-row>"
    body.append(f'<table:table table:name="Tablo{n}" table:style-name="T{n}">{cols}'
                f'<table:table-header-rows>{row(header, True)}</table:table-header-rows>'
                + "".join(row(r) for r in rows) + "</table:table>")

colstyles, tablestyles = [], []

def figure(png, caption, width_cm=16.4):
    data = png.read_bytes()
    w, h = struct.unpack(">II", data[16:24])
    hcm = width_cm * h / w
    b64 = base64.b64encode(data).decode()
    body.append(
        f'<text:p text:style-name="Figure"><draw:frame draw:style-name="FigFrame" draw:name="Sekil" text:anchor-type="as-char" '
        f'svg:width="{width_cm}cm" svg:height="{hcm:.3f}cm" draw:z-index="0"><draw:image>'
        f'<office:binary-data>{b64}</office:binary-data></draw:image></draw:frame></text:p>')
    p(caption, "FigureCaption")

# ---------------------------------------------------------------- belge içeriği
p("SENKRON", "Title")
p("Windows Laboratuvar Yönetim Sistemi", "Subtitle")
p("Proje Yol Haritası", "Subtitle2")
p("Ders: BM 201 İleri Programlama", "Meta")
p("Ekip üyeleri:", "Meta")
bullets(["Zeliha Tuğçe Kalaylı - 24118080082",
         "Tunahan Özcan - 24118080084",
         "Meryem Betül Erdemci - 24118080045",
         "Harun Raşit Mertoğlu - 24118080079"])
p("Tarih: 15 Kasım 2026", "MetaLast")

h1("Amaç:")
p("Bu belge, Senkron projesinin proposal aşamasında tanımlanan hedeflerinin hangi yöntem ve araçlarla "
  "gerçekleştirileceğini ve geliştirme sürecinin hangi sırayla yürütüleceğini açıklamaktadır. Projenin temel "
  "hedefleri; öğrenci bilgisayarlarının merkezi olarak yönetilmesi, internet erişiminin kontrolü, ders dışı "
  "uygulamaların kısıtlanması, hazır kullanım modları ve genel etkinlik geçmişinin tutulmasıdır.")

h1("Sistem Mimarisi:")
p("Sistem, istemci–sunucu yapısında iki ana bölümden oluşmaktadır. Öğretim görevlisinin dizüstü bilgisayarında "
  "yönetim paneli, yönetim sunucusu ve veritabanı tek bir uygulama olarak çalışacaktır. Laboratuvardaki her "
  "öğrenci bilgisayarında ise yönetim komutlarını uygulayan bir Windows hizmeti ve öğrenciye bilgilendirme "
  "mesajlarını gösteren küçük bir yardımcı uygulama bulunacaktır.")
p("Öğrenci bilgisayarları yönetim sunucusuna kendileri bağlanacak; komutlar, komut sonuçları ve etkinlik kayıtları "
  "bu şifreli bağlantı üzerinden iletilecektir. Panel, öğrenci bilgisayarına ulaşılması istenen durumu (örneğin "
  "“internet kapalı”) gönderecek; bu durumun uygulanıp uygulanmadığı ise öğrenci bilgisayarından gelen "
  "doğrulamayla gösterilecektir.")
figure(HERE / "mimari.png", "Şekil 1. Sistemin genel mimarisi", 14.0)
p("Yazılım, dört projeden oluşan tek bir .NET çözümü olarak geliştirilecektir: Senkron.Panel (yönetim paneli ve "
  "sunucu), Senkron.Agent (öğrenci bilgisayarı hizmeti), Senkron.Tray (öğrenci oturumundaki yardımcı uygulama) ve "
  "Senkron.Shared (iki tarafın ortak kullandığı komut ve veri tanımları).")

h1("Kullanılacak Teknolojiler ve Araçlar:")
p("Projenin tamamı C# dili ve .NET 10 platformu ile geliştirilecektir. Kullanılacak başlıca teknoloji ve araçlar "
  "Tablo 1'de verilmiştir.")
table("Kullanılacak teknolojiler ve araçlar", [3.2, 4.4, 6.4],
      ["Alan", "Teknoloji / Araç", "Kullanım Amacı"],
      [["Programlama dili ve platform", "C#, .NET 10 (LTS)", "Tüm bileşenlerin ortak dil ve platformla geliştirilmesi"],
       ["Yönetim paneli", "WPF, MVVM (CommunityToolkit.Mvvm)", "Öğretim görevlisinin kullanacağı masaüstü arayüzü"],
       ["Yönetim sunucusu", "ASP.NET Core (Kestrel)", "Panel ile aynı uygulama içinde çalışan sunucu"],
       ["Haberleşme", "SignalR, HTTPS (TLS), JSON", "Öğrenci bilgisayarlarıyla sürekli ve şifreli iki yönlü iletişim"],
       ["Öğrenci uygulaması", ".NET Worker Service (Windows hizmeti)", "Yönetim komutlarının yönetici yetkisiyle uygulanması"],
       ["Yardımcı uygulama", "WPF, Named Pipe", "Öğrenciye uyarı gösterilmesi ve hizmetle yerel iletişim"],
       ["İnternet kontrolü", "Windows Defender Firewall API", "Giden bağlantıların kısıtlanması"],
       ["Uygulama kısıtlama", "AppLocker, WMI", "Ders dışı uygulamaların engellenmesi ve izlenmesi"],
       ["Veri saklama", "SQLite, Entity Framework Core", "Cihaz, komut, mod ve etkinlik kayıtlarının saklanması"],
       ["Test", "xUnit, Hyper-V / VirtualBox", "Birim testleri ve çok bilgisayarlı senaryo testleri"],
       ["Geliştirme ve sürüm kontrolü", "Visual Studio 2026, Git, GitHub", "Kodun geliştirilmesi ve ekip içinde paylaşılması"]], keep=False)

h1("Özelliklerin Gerçekleştirilme Yöntemi:")
h2("Merkezi Yönetim ve Cihaz Takibi")
p("Öğrenci uygulaması kurulduktan sonra yönetim panelinin ürettiği tek kullanımlık eşleştirme koduyla sisteme "
  "kaydedilecektir. Kayıtlı bilgisayarlar açıldığında yönetim sunucusuna SignalR üzerinden bağlanacak ve düzenli "
  "aralıklarla durum bilgisi gönderecektir. Panelde her bilgisayarın bağlantı durumu, son iletişim zamanı ve "
  "uygulanan modu listelenecek; işlemler tek bir bilgisayara, seçili bilgisayarlara veya tüm bilgisayarlara "
  "uygulanabilecektir.")
p("Toplu işlemlerde sonuç her bilgisayar için ayrı izlenecektir. Her komut benzersiz bir kimlik taşıyacak ve "
  "“gönderildi”, “uygulandı”, “başarısız” veya “zaman aşımı” durumlarından biriyle panelde gösterilecektir. "
  "Bağlantısı kesilen bilgisayarlar yeniden bağlandığında güncel durumlarını bildirecektir.")
h2("İnternet Erişiminin Kontrolü")
p("İnternet erişimi Windows Defender Firewall kuralları ile kontrol edilecektir. İnternet kapatıldığında giden "
  "bağlantıların varsayılan davranışı engelleme olarak ayarlanacak; yönetim sunucusunun adresi ve gerekli ağ "
  "hizmetleri (DNS, DHCP) için izin kuralları tanımlanacaktır. Böylece öğrenci bilgisayarının internet erişimi "
  "kesilirken yönetim bilgisayarıyla iletişimi sürecektir. Kurallar .NET üzerinden Windows Firewall API'si ile "
  "uygulanacaktır.")
p("Sistemin eklediği kurallar ayrı bir grupta tutulacak ve internet yeniden açıldığında yalnızca bu kurallar "
  "kaldırılacaktır. Böylece laboratuvarda önceden tanımlı olan güvenlik duvarı kuralları etkilenmeyecektir.")
h2("Uygulama Kullanımının Yönetimi")
p("Ders dışı uygulamaların engellenmesi için Windows'un AppLocker özelliği kullanılacaktır. Bu yaklaşımda tüm "
  "uygulamaların çalışmasına izin verilecek, yalnızca seçilen uygulamalar (örneğin Chrome ve Edge) yayıncı "
  "bilgisine dayalı kurallarla engellenecektir. Bu sayede VS Code, terminal, derleyiciler ve öğrencinin kendi "
  "derlediği programlar çalışmaya devam ederken yasaklı uygulamalar dosya adı değiştirilse bile başlatılamayacaktır.")
p("AppLocker'ın kullanılamadığı durumlar için ikinci bir yöntem de geliştirilecektir. Bu yöntemde öğrenci "
  "uygulaması WMI aracılığıyla yeni başlatılan uygulamaları izleyecek ve yasaklı listede bulunanları kapatacaktır. "
  "Kısıtlama başladığında açık olan yasaklı uygulamalar için öğrenciye yardımcı uygulama üzerinden uyarı "
  "gösterilecek, kısa bir süre sonra bu uygulamalar kapatılacaktır.")
h2("Hazır Kullanım Modları")
p("Modlar; internet erişimi durumu ve engellenecek uygulamalar listesinden oluşan, adlandırılmış ayar grupları "
  "olarak tanımlanacaktır. İlk aşamada sınav, ders ve normal modlarının geliştirilmesi planlanmaktadır. Normal mod, "
  "sistemin yaptığı tüm kısıtlamaları kaldıracaktır. Modlar veritabanında saklanacak ve panelden düzenlenebilecektir.")
p("Sınav modu bir bitiş zamanıyla başlatılacaktır. Yönetim bilgisayarıyla bağlantı kesilse bile öğrenci "
  "bilgisayarı kısıtlamaları bu zamana kadar sürdürecek, süre dolduğunda normal moda dönecektir. Böylece "
  "bağlantının kesilmesi kısıtlamaları kaldırmak için kullanılamayacak, yönetim bilgisayarına ulaşılamadığında da "
  "bilgisayarlar süresiz olarak kısıtlı kalmayacaktır.")
h2("Genel Etkinlik Geçmişi")
p("Öğrenci uygulaması; uygulama açılış ve kapanışlarını, uygulanan yönetim komutlarını ve bağlantı olaylarını "
  "kaydedecektir. Uygulama olayları WMI ile izlenecektir. Kayıtlar önce öğrenci bilgisayarındaki yerel SQLite "
  "veritabanına yazılacak, bağlantı olduğunda yönetim sunucusuna aktarılacaktır. Böylece bağlantının kesildiği "
  "sürelerdeki olaylar kaybolmayacaktır.")
p("Panelde kayıtlar bilgisayar, oturum ve zaman aralığına göre filtrelenebilecektir. Dosya içerikleri, klavye "
  "girdileri, ekran görüntüleri ve web geçmişi kaydedilmeyecektir. Kayıtların belirli bir süre sonunda otomatik "
  "olarak silinmesi planlanmaktadır.")

h1("Güvenlik ve Yetkilendirme:")
p("Öğrenci bilgisayarındaki hizmet yönetici yetkisiyle çalışacağından yalnızca doğrulanmış yönetim bilgisayarından "
  "gelen komutları kabul edecektir. Bu amaçla aşağıdaki önlemlerin uygulanması planlanmaktadır:")
bullets(["Yönetim paneline giriş parola ile korunacak; parola PBKDF2 yöntemiyle özetlenerek saklanacaktır.",
         "Tüm iletişim TLS ile şifrelenecektir. Yönetim sunucusunun sertifikası eşleştirme sırasında öğrenci "
         "bilgisayarına kaydedilecek ve sonraki bağlantılarda doğrulanacaktır.",
         "Her öğrenci bilgisayarı eşleştirme sonrasında kendine özel bir kimlik bilgisi alacak; bu bilgi panelden "
         "iptal edilebilecektir.",
         "Hizmet yalnızca önceden tanımlanmış komut türlerini işleyecek; uzaktan komut satırı gibi genel amaçlı "
         "erişim sağlanmayacaktır.",
         "Öğrenci oturumundaki yardımcı uygulama yalnızca bildirim gösterecek, hizmete yönetim komutu "
         "gönderemeyecektir."])

h1("Test ve Doğrulama:")
p("Windows'a bağlı olmayan iş mantığı (komut durumları, mod yönetimi, kayıt aktarımı) xUnit ile birim testlerine "
  "tabi tutulacaktır. Çok bilgisayarlı senaryolar ise Hyper-V veya VirtualBox üzerinde kurulan, bir yönetim ve en "
  "az iki öğrenci bilgisayarından oluşan sanal Windows ağında test edilecektir. Başlıca kabul senaryoları "
  "şunlardır:")
bullets(["İnternetin kapatılıp açılması ve bu sırada yönetim bağlantısının sürmesi",
         "Sınav modunda tarayıcıların doğrudan ve terminal üzerinden başlatılamaması",
         "Sınav modunda örnek bir .NET projesinin VS Code terminalinden derlenip çalıştırılabilmesi",
         "Toplu komutlarda her bilgisayarın sonucunun ayrı ayrı doğru gösterilmesi",
         "Yönetim bilgisayarıyla bağlantı kesildiğinde kısıtlamaların sınav süresince sürmesi ve süre sonunda kalkması",
         "Öğrenci bilgisayarı yeniden başlatıldıktan sonra etkin modun korunması"])
p("Son gösterimin üniversitenin bilgisayar laboratuvarında yapılması hedeflenmektedir. Bu imkân sağlanamazsa "
  "gösterim sanal makineler ve daha az sayıda Windows bilgisayarıyla gerçekleştirilecektir.")

h1("Çalışma Takvimi:")
p("Geliştirme süreci dört haftaya bölünmüştür. Her haftanın sonunda çalışır durumda ve gösterilebilir bir çıktı "
  "elde edilmesi hedeflenmektedir. Haftalık plan Tablo 2'de verilmiştir.")
table("Haftalık çalışma planı", [1.4, 7.6, 5.0],
      ["Hafta", "Yapılacak Çalışmalar", "Beklenen Çıktı"],
      [["1. Hafta", "Proje yapısının ve kod deposunun kurulması; ortak komut ve veri tanımlarının belirlenmesi; "
        "SignalR bağlantısının kurulması; güvenlik duvarı ve AppLocker yöntemlerinin sanal makinelerde denenmesi",
        "İki öğrenci bilgisayarının panele bağlanması; internet ve uygulama kısıtlama yöntemlerinin doğrulanması"],
       ["2. Hafta", "Eşleştirme, TLS ve cihaz kimliği; cihaz listesi ekranı; tekli ve toplu komut gönderimi; internet "
        "kontrolü ve geri alma; komut sonuçlarının izlenmesi",
        "Panelden seçili bilgisayarların internet erişiminin kapatılıp açılabilmesi"],
       ["3. Hafta", "Uygulama kısıtlama; sınav, ders ve normal modları; etkinlik kayıtlarının toplanması ve geçmiş "
        "ekranı; öğrenci uyarıları",
        "Sınav modunun uçtan uca çalışması"],
       ["4. Hafta", "Kabul senaryolarının test edilmesi; kurulum ve kaldırma betikleri; hata düzeltmeleri; rapor ve "
        "sunum hazırlığı; zaman kalırsa yapay zeka bileşeni",
        "Gösterime hazır sürüm, proje raporu ve sunum"]])
p("Birinci haftanın sonunda internet kontrolü ve uygulama kısıtlama yöntemlerinin sanal makinelerde çalıştığı "
  "doğrulanacaktır. Bu denemelerin sonucuna göre gerekirse alternatif yöntemlere geçilecek ve kapsam öğretim "
  "görevlisiyle birlikte güncellenecektir.")

h1("Görev Dağılımı:")
p("Çalışmalar Tablo 3'te verilen dört alana ayrılmıştır. Ortak komut ve veri tanımları ilk hafta tüm ekip "
  "tarafından birlikte hazırlanacak; bütünleştirme ve testler birlikte yürütülecektir.")
table("Çalışma alanları", [4.6, 9.4],
      ["Alan", "Kapsadığı Çalışmalar"],
      [["Öğrenci uygulaması ve internet kontrolü", "Windows hizmeti, güvenlik duvarı kuralları, geri alma, kurulum ve kaldırma betikleri"],
       ["Sunucu ve haberleşme", "SignalR sunucusu, eşleştirme, güvenlik, komut takibi, veritabanı"],
       ["Yönetim paneli", "Cihaz listesi, toplu işlemler, mod düzenleme ve etkinlik geçmişi ekranları"],
       ["Uygulama kısıtlama ve etkinlik kayıtları", "AppLocker ve WMI yöntemleri, olay toplama, yardımcı uygulama"]])

h1("Riskler ve Alternatif Çözümler:")
p("Projenin en kritik noktaları Windows'a bağlı internet ve uygulama kısıtlama yöntemleridir. Öngörülen riskler "
  "ve bu durumlarda uygulanacak çözümler Tablo 4'te verilmiştir.")
table("Riskler ve alternatif çözümler", [6.4, 7.6],
      ["Risk", "Alternatif Çözüm"],
      [["AppLocker'ın laboratuvar bilgisayarlarında kullanılamaması", "WMI ile uygulama izleme ve kapatma yöntemine geçilmesi"],
       ["Güvenlik duvarı kurallarının yönetim bağlantısını da kesmesi", "Bağlantı belirli bir süre içinde doğrulanamazsa kuralların otomatik olarak geri alınması"],
       ["Laboratuvar bilgisayarlarına kurulum izni alınamaması", "Gösterimin sanal makineler ve daha az sayıda bilgisayarla yapılması"],
       ["Sınav sırasında derleme için internet gerekmesi (NuGet paketleri)", "Gerekli paketlerin sınavdan önce indirilmesi"],
       ["Takvimde gecikme yaşanması", "Öncelik sırasının korunması: internet kontrolü, uygulama kısıtlama, modlar, etkinlik geçmişi, yapay zeka"]])

h1("Yapay Zeka Entegrasyonu:")
p("Yapay zeka bileşeni, temel hedeflerin tamamlanmasından sonra geliştirilecek isteğe bağlı bir özelliktir. Bu "
  "kapsamda model eğitimi yapılmayacak; TypeSafe'in Jev modeli hazır bir servis olarak kullanılacaktır.")
p("Etkinlik geçmişinde öğretim görevlisinin izinli veya yasaklı olarak tanımlamadığı bir uygulama görüldüğünde "
  "panel, uygulamanın adı, yayıncısı ve sınav kuralları üzerinden modele bu uygulamanın sınava uygun olup "
  "olmadığını soracaktır. Model “uygun”, “uygun değil” veya “belirsiz” biçiminde yapılandırılmış bir yanıt "
  "döndürecek; bu yanıt panelde yalnızca öneri olarak gösterilecek ve kuralları kendiliğinden değiştirmeyecektir. "
  "Servis çağrısı yönetim bilgisayarından HttpClient ile yapılacak; öğrenci kimliği veya dosya içeriği "
  "gönderilmeyecektir.")
p("Bileşenin katkısı, öğretim görevlisinin etiketlediği örnek bir uygulama listesi üzerinde doğruluk oranı ve "
  "yanıt süresi ölçülerek değerlendirilecektir.")

# ---------------------------------------------------------------- şablon
NS = ('xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" '
      'xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" '
      'xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" '
      'xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" '
      'xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" '
      'xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0" '
      'xmlns:xlink="http://www.w3.org/1999/xlink" '
      'xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" '
      'xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"')

LANG = 'fo:language="tr" fo:country="TR"'
BORDER = "0.5pt solid #000000"

doc = f'''<?xml version="1.0" encoding="UTF-8"?>
<office:document {NS} office:version="1.3" office:mimetype="application/vnd.oasis.opendocument.text">
<office:font-face-decls>
 <style:font-face style:name="Noto Serif" svg:font-family="'Noto Serif'" style:font-family-generic="roman" style:font-pitch="variable"/>
</office:font-face-decls>
<office:styles>
 <style:default-style style:family="paragraph">
  <style:paragraph-properties fo:hyphenation-ladder-count="no-limit"/>
  <style:text-properties style:font-name="Noto Serif" fo:font-size="10.5pt" {LANG} fo:hyphenate="true" fo:hyphenation-remain-char-count="2" fo:hyphenation-push-char-count="2"/>
 </style:default-style>
 <style:style style:name="Standard" style:family="paragraph" style:class="text"/>
 <style:style style:name="Body" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="justify" fo:margin-top="0cm" fo:margin-bottom="0.16cm" fo:line-height="112%" fo:orphans="2" fo:widows="2"/>
 </style:style>
 <style:style style:name="BodyKeep" style:family="paragraph" style:parent-style-name="Body">
  <style:paragraph-properties fo:keep-with-next="always"/>
 </style:style>
 <style:style style:name="Title" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center" fo:margin-bottom="0.02cm"/>
  <style:text-properties fo:font-size="16pt" fo:font-weight="bold" fo:hyphenate="false"/>
 </style:style>
 <style:style style:name="Subtitle" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center" fo:margin-bottom="0.02cm"/>
  <style:text-properties fo:font-size="14pt" fo:hyphenate="false"/>
 </style:style>
 <style:style style:name="Subtitle2" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center" fo:margin-bottom="0.35cm"/>
  <style:text-properties fo:font-size="12pt" fo:font-style="italic" fo:hyphenate="false"/>
 </style:style>
 <style:style style:name="Meta" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:margin-bottom="0.12cm"/>
 </style:style>
 <style:style style:name="MetaLast" style:family="paragraph" style:parent-style-name="Meta">
  <style:paragraph-properties fo:margin-top="0.2cm" fo:margin-bottom="0.2cm"/>
 </style:style>
 <style:style style:name="Heading1" style:family="paragraph" style:parent-style-name="Standard" style:default-outline-level="1">
  <style:paragraph-properties fo:margin-top="0.32cm" fo:margin-bottom="0.08cm" fo:keep-with-next="always"/>
  <style:text-properties fo:font-size="12.5pt" fo:hyphenate="false"/>
 </style:style>
 <style:style style:name="Heading2" style:family="paragraph" style:parent-style-name="Standard" style:default-outline-level="2">
  <style:paragraph-properties fo:margin-top="0.16cm" fo:margin-bottom="0.06cm" fo:keep-with-next="always"/>
  <style:text-properties fo:font-size="10.5pt" fo:font-weight="bold" fo:hyphenate="false"/>
 </style:style>
 <style:style style:name="ListPara" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="justify" fo:margin-bottom="0.06cm" fo:line-height="112%"/>
 </style:style>
 <style:style style:name="TableCaption" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center" fo:margin-top="0.12cm" fo:margin-bottom="0.1cm" fo:keep-with-next="always"/>
  <style:text-properties fo:font-size="9.5pt" fo:font-style="italic"/>
 </style:style>
 <style:style style:name="FigureCaption" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center" fo:margin-top="0.06cm" fo:margin-bottom="0.25cm"/>
  <style:text-properties fo:font-size="9.5pt" fo:font-style="italic"/>
 </style:style>
 <style:style style:name="Figure" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center" fo:margin-top="0.15cm" fo:keep-with-next="always"/>
 </style:style>
 <style:style style:name="TableText" style:family="paragraph" style:parent-style-name="Standard">
  <style:text-properties fo:font-size="9.5pt" fo:hyphenate="true"/>
 </style:style>
 <style:style style:name="TableHead" style:family="paragraph" style:parent-style-name="TableText">
  <style:text-properties fo:font-weight="bold" fo:hyphenate="false"/>
 </style:style>
 <style:style style:name="Footer" style:family="paragraph" style:parent-style-name="Standard">
  <style:paragraph-properties fo:text-align="center"/>
  <style:text-properties fo:font-size="10pt"/>
 </style:style>
 <style:style style:name="Bold" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
 <text:list-style style:name="Bullets">
  <text:list-level-style-bullet text:level="1" text:bullet-char="•">
   <style:list-level-properties text:list-level-position-and-space-mode="label-alignment">
    <style:list-level-label-alignment text:label-followed-by="listtab" text:list-tab-stop-position="0.75cm" fo:text-indent="-0.4cm" fo:margin-left="0.75cm"/>
   </style:list-level-properties>
  </text:list-level-style-bullet>
 </text:list-style>
</office:styles>
<office:automatic-styles>
 <style:page-layout style:name="PL">
  <style:page-layout-properties fo:page-width="21cm" fo:page-height="29.7cm" fo:margin-top="1.6cm" fo:margin-bottom="1.2cm" fo:margin-left="2.3cm" fo:margin-right="2.3cm"/>
  <style:footer-style><style:header-footer-properties fo:min-height="0.6cm" fo:margin-top="0.4cm"/></style:footer-style>
 </style:page-layout>
 <style:style style:name="HeadCell" style:family="table-cell">
  <style:table-cell-properties fo:background-color="#e6e6e6" fo:padding="0.1cm" fo:border="{BORDER}" style:vertical-align="middle"/>
 </style:style>
 <style:style style:name="Cell" style:family="table-cell">
  <style:table-cell-properties fo:padding="0.1cm" fo:border="{BORDER}" style:vertical-align="top"/>
 </style:style>
 <style:style style:name="Row" style:family="table-row"><style:table-row-properties fo:keep-together="always"/></style:style>
 <style:style style:name="FigFrame" style:family="graphic">
  <style:graphic-properties style:vertical-pos="top" style:vertical-rel="baseline" fo:border="none"/>
 </style:style>
 {"".join(tablestyles)}
 {"".join(colstyles)}
</office:automatic-styles>
<office:master-styles>
 <style:master-page style:name="Standard" style:page-layout-name="PL">
  <style:footer><text:p text:style-name="Footer"><text:page-number text:select-page="current">1</text:page-number></text:p></style:footer>
 </style:master-page>
</office:master-styles>
<office:body><office:text>
{"".join(body)}
</office:text></office:body>
</office:document>
'''
OUT.write_text(doc, encoding="utf-8")
print("yazıldı:", OUT)
