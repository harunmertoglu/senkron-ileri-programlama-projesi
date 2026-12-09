#set document(
  title: "Senkron — Görev Dağılımı",
  author: "BM 201 İleri Programlama — Şube 1 / Grup 3",
)

#let accent = rgb("#1B6B4A")
#let mint-bg = rgb("#EDF7F2")
#let ink = rgb("#111827")
#let body-ink = rgb("#374151")
#let muted = rgb("#6B7280")
#let hairline = rgb("#E5E7EB")

#set page(
  paper: "a4",
  margin: (top: 17mm, bottom: 16mm, left: 19mm, right: 19mm),
  footer: context [
    #line(length: 100%, stroke: 0.5pt + hairline)
    #v(4pt)
    #set text(size: 8.5pt, fill: muted)
    #grid(
      columns: (1fr, auto),
      [SENKRON / BM 201 İLERİ PROGRAMLAMA],
      [#counter(page).display("1 / 1", both: true)],
    )
  ],
)

#set text(
  font: "Inter",
  size: 9.6pt,
  fill: body-ink,
  lang: "tr",
)

#set par(leading: 0.62em, justify: false)

#let feature-item(num, title, desc, last: false) = {
  grid(
    columns: (26pt, 1fr),
    column-gutter: 11pt,
    align: (left + top, left + top),
    box(
      width: 22pt,
      height: 22pt,
      fill: accent,
      radius: 4.5pt,
      align(center + horizon, text(size: 9.5pt, weight: "bold", fill: white, str(num))),
    ),
    [
      #text(size: 10.6pt, weight: "bold", fill: ink, title)
      #v(2pt)
      #text(size: 9.4pt, fill: body-ink, desc)
    ],
  )
  if not last {
    v(8pt)
    line(length: 100%, stroke: 0.5pt + hairline)
    v(8pt)
  }
}

#let role-row(kisi, title, desc, first-output, last: false) = {
  grid(
    columns: (132pt, 1fr),
    column-gutter: 13pt,
    align: (left + top, left + top),
    [
      #text(size: 7.8pt, weight: "bold", fill: accent, tracking: 0.5pt, kisi)
      #v(1.5pt)
      #text(size: 10.4pt, weight: "bold", fill: ink, title)
    ],
    [
      #text(size: 9.4pt, fill: body-ink)[#desc *İlk çıktı:* #first-output]
    ],
  )
  if not last {
    v(8.5pt)
    line(length: 100%, stroke: 0.5pt + hairline)
    v(8.5pt)
  }
}

// =========================== SAYFA 1 ===========================

#text(size: 8.2pt, weight: "bold", fill: accent, tracking: 0.6pt)[BM 201 İLERİ PROGRAMLAMA / ŞUBE 1 / GRUP 3]
#v(4pt)
#text(size: 28pt, weight: "bold", fill: ink)[Senkron]
#v(1pt)
#text(size: 13pt, fill: muted)[Windows Laboratuvar Yönetim Sistemi]

#v(8pt)
#text(size: 10pt, fill: body-ink)[
  Öğretim görevlisinin kişisel dizüstü bilgisayarından laboratuvardaki Windows öğrenci bilgisayarlarını tek panelden yönetmesini sağlayan merkezi sistemin görev paylaşım planıdır.
]

#v(14pt)
#text(size: 14.5pt, weight: "bold", fill: ink)[Projenin temel yapı taşları]
#v(11pt)

#feature-item(
  1,
  "Merkezi yönetim ve cihaz bağlantısı",
  "Kayıtlı öğrenci bilgisayarları yönetim paneline güvenli biçimde bağlanır. Öğretim görevlisi çevrimiçi cihazları görür, tek tek veya toplu seçerek komut gönderir ve sonucu her cihaz için ayrı izler.",
)

#feature-item(
  2,
  "İnternet erişiminin kontrolü",
  "Seçili öğrenci bilgisayarlarının dış internet erişimi kapatılıp açılabilir. İnternet kapalıyken yönetim bilgisayarıyla bağlantı kesilmez; işlem bitince sistem yalnızca kendi kurallarını geri alır.",
)

#feature-item(
  3,
  "Uygulama kullanımının yönetimi",
  "Ders dışı seçili uygulamalar (örneğin Chrome ve Edge) engellenir. VS Code, terminal, derleyiciler ve öğrencinin kendi yazdığı programlar çalışmaya devam eder; açık yasaklı uygulamalar uyarı sonrası kapatılır.",
)

#feature-item(
  4,
  "Hazır kullanım modları",
  "İnternet ve uygulama ayarları Sınav, Ders ve Normal modları altında birleştirilir. Sınav modu bir bitiş zamanıyla çalışır; bağlantı kopsa veya bilgisayar yeniden başlasa bile süre dolunca normale döner.",
)

#feature-item(
  5,
  "Genel etkinlik geçmişi",
  "Uygulama açılış/kapanışları, yönetim komutları ve bağlantı olayları kaydedilir ve panelde filtrelenebilir. Dosya içerikleri, klavye girdileri veya ekran görüntüleri toplanmaz.",
  last: true,
)

#v(14pt)
#block(
  width: 100%,
  fill: mint-bg,
  radius: 6pt,
  inset: (x: 13pt, y: 10pt),
)[
  #text(size: 9.6pt, weight: "bold", fill: accent)[Öncelik sırası ve kapsam]
  #v(3pt)
  #text(size: 9.2pt, fill: body-ink)[
    Geliştirme ve test önceliği sırasıyla: *bağlantı → internet kontrolü → uygulama kısıtlama → hazır modlar → etkinlik geçmişi* şeklindedir. Yapay zeka öneri bileşeni (TypeSafe Jev) temel sistem tamamlandıktan sonra değerlendirilir.
  ]
]

#pagebreak()

// =========================== SAYFA 2 ===========================

#text(size: 8.2pt, weight: "bold", fill: accent, tracking: 0.6pt)[SENKRON / PROJE EKİBİ]
#v(4pt)
#text(size: 24pt, weight: "bold", fill: ink)[Görev dağılımı]
#v(4pt)
#text(size: 9.6pt, fill: body-ink)[
  C\# ve .NET 10 ile ilerleyin. Roller temel bileşenler üzerinden birbirine en az bağımlı olacak şekilde ayrılmıştır; her kişi kendi alanının ilk çıktısını diğerlerini beklemeden hazırlayabilir.
]

#v(13pt)

#role-row(
  "KİŞİ 1",
  "Yönetim paneli",
  "Öğretim görevlisinin kullandığı WPF masaüstü arayüzü. Giriş ve eşleştirme ekranı, cihaz listesi, tekli/toplu işlem kontrolleri, hazır mod düzenleme ve etkinlik geçmişi ekranları.",
  "Örnek verilerle çalışan cihaz listesi, mod ve geçmiş ekranları.",
)

#role-row(
  "KİŞİ 2",
  "Sunucu ve haberleşme",
  "Panel içinde çalışan SignalR sunucusu, cihaz eşleştirme ve kimlik güvenliği, tekli/toplu komut sonuç takibi, mod ve etkinlik kayıtlarının SQLite veritabanında tutulması.",
  "İki test istemcisiyle bağlanıp komut, yanıt ve durum akışını yöneten sunucu.",
)

#role-row(
  "KİŞİ 3",
  "Öğrenci hizmeti ve internet kontrolü",
  "Öğrenci bilgisayarındaki Windows hizmeti, sunucuya güvenli bağlantı, sınav süresi/yeniden başlatma dayanıklılığı, güvenlik duvarıyla interneti kesme, geri alma ve kurulum betikleri.",
  "Test cihazında yönetim bağlantısını koruyarak interneti kapatıp geri açan hizmet.",
)

#role-row(
  "KİŞİ 4",
  "Uygulama kısıtlama, etkinlik ve uyarı",
  "Seçili uygulamaları engelleme (AppLocker ve yedek WMI), uygulama olaylarını yerel tamponda toplama ve öğrenci ekranında uyarı gösteren yardımcı uygulama.",
  "Test cihazında tarayıcıyı engelleyip VS Code'a izin veren, öğrenciye uyarı gösteren modül.",
  last: true,
)

#v(15pt)
#text(size: 14.5pt, weight: "bold", fill: ink)[Ortak çalışma ve birleştirme]
#v(8pt)

#text(size: 9.4pt, fill: body-ink)[
  *Ortak mesajlar.* Çalışmaya başlamadan önce cihaz durumu, komut, mod ve etkinlik mesajlarının ortak alanları üzerinde birlikte anlaşın. Böylece dört kişi aynı anda kendi bölümünü geliştirebilir.
]
#v(5pt)
#text(size: 9.4pt, fill: body-ink)[
  *Bağımsız doğrulama.* İnternet ve uygulama kısıtlamalarını ana projeye bağlamadan önce kontrollü bir Windows test cihazında (veya sanal makinede) deneyip temiz biçimde geri alınabildiğini doğrulayın.
]
#v(5pt)
#text(size: 9.4pt, fill: body-ink)[
  *Birleştirme ve prova.* İlk çalışan çıktılar hazır olunca bileşenleri tek çözümde birleştirin. Bir yönetim paneli ve iki Windows öğrenci bilgisayarıyla internet kontrolü, sınav modu, bağlantı kopması ve etkinlik geçmişini birlikte test edin.
]

#v(13pt)
#block(
  width: 100%,
  fill: mint-bg,
  radius: 6pt,
  inset: (x: 13pt, y: 10pt),
)[
  #text(size: 9.6pt, weight: "bold", fill: accent)[Ekip üyeleri]
  #v(3pt)
  #text(size: 9.2pt, fill: body-ink)[
    Zeliha Tuğçe Kalaylı · Tunahan Özcan · Meryem Betül Erdemci · Harun Raşit Mertoğlu \
    *Not:* Dört rol yaklaşık eşit iş yüküne sahiptir. İlk hafta sonunda internet ve uygulama kısıtlama yöntemleri test ortamında doğrulanıp kesinleştirilir.
  ]
]
