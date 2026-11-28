# Proje Önerisi: Windows Laboratuvar Yönetim Sistemi

Ders: İleri Programlama

Ekip üyeleri:

- Zeliha Tuğçe Kalaylı
- Tunahan Özcan
- Meryem Betül Erdemci
- Harun Raşit Mertoğlu

Öngörülen süre: Yaklaşık bir ay  
Tarih: 6 Kasım 2026

## Problem ve amaç

Üniversite bilgisayar laboratuvarlarında ders veya uygulamalı sınav sırasında öğrenci bilgisayarlarının ayrı ayrı yönetilmesi öğretim elemanının iş yükünü artırmaktadır. İnternet erişiminin ve ders dışı uygulamaların merkezi biçimde yönetilememesi, ders düzeninin korunmasını zorlaştırmaktadır. Bu projenin amacı, Windows bilgisayarların tek bir yönetim panelinden izlenmesini ve tanımlı ders politikalarıyla yönetilmesini sağlayan bir sistem geliştirmektir.

## Projenin genel tanımı

Proje, öğretim elemanının kişisel Windows dizüstü bilgisayarını yönetim bilgisayarı olarak kullanarak laboratuvardaki öğrenci bilgisayarları üzerinde merkezi yönetim yetkisine sahip olmasını hedeflemektedir. Öğrenci bilgisayarlarında çalışan bir uygulama aracılığıyla yönetim bilgisayarıyla iletişim kurulması ve öğretim elemanının bu bilgisayarları tek tek veya toplu olarak yönetebilmesi amaçlanmaktadır.

Sistemin, dersin ihtiyaçlarına göre farklı yönetim işlemleri ve kullanım modları eklenebilecek biçimde geliştirilmesi planlanmaktadır. İnternet erişiminin yönetilmesi, uygulama kullanımının sınırlandırılması ve genel etkinlik geçmişinin görüntülenmesi projenin başlıca hedefleridir.

## Hedeflenen özellikler

- **Merkezi yönetim:** Laboratuvardaki bilgisayarların bağlantı durumlarını görüntüleme ve seçilen bilgisayarlar üzerinde tek bir panelden yönetim işlemleri gerçekleştirme.
- **İnternet erişiminin kontrolü:** Öğrenci bilgisayarlarının internet erişimini açıp kapatabilme ve bu sırada yönetim bilgisayarıyla iletişimi sürdürebilme.
- **Uygulama kullanımının yönetimi:** Ders için gerekli uygulamaların kullanılmasını desteklerken ders dışı uygulamalara yönelik kısıtlamalar tanımlayabilme. Örneğin bir programlama etkinliğinde VS Code, terminal ve derleyiciler kullanılabilirken tarayıcı kullanımının sınırlandırılması hedeflenmektedir.
- **Hazır kullanım modları:** Önceden belirlenen yönetim ayarlarını birlikte uygulayan bir quiz modu geliştirme; ders ve sunum gibi farklı kullanım senaryolarına yönelik ek modları değerlendirme.
- **Genel etkinlik geçmişi:** Bilgisayarlardaki uygulama kullanımı ve yönetim işlemleri gibi genel etkinlikleri görüntüleyebilme. Dosya içeriklerinin veya öğrencinin yazdığı metinlerin kaydedilmesi hedeflenmemektedir.

Bu özelliklerle öğretim elemanının laboratuvar üzerindeki kontrolünün artırılması, ders sırasında dikkat dağınıklığının azaltılması ve uygulamalı sınavların yönetiminin kolaylaştırılması amaçlanmaktadır.

## Genel teknik yaklaşım

Yalnızca Windows ortamına yönelik, istemci–sunucu yapısında bir sistem geliştirilmesi planlanmaktadır. Yönetim paneli öğretim elemanının bilgisayarında, yönetim işlemlerini yerine getiren öğrenci uygulaması ise laboratuvar bilgisayarlarında çalışacaktır.

Geliştirme için C#/.NET kullanılması düşünülmektedir. Yönetim arayüzü, bilgisayarlar arasındaki haberleşme ve etkinlik kayıtlarının saklanmasına ilişkin araçlar geliştirme sürecinde netleştirilecektir. Yetkilendirilmiş yönetim ve güvenli iletişim, tasarımda dikkate alınacak temel konular arasındadır.

## Çalışma planı

Yaklaşık dört haftalık çalışma süresinin ilk bölümünde gereksinimlerin belirlenmesi ve temel iletişim yapısının oluşturulması; devamında yönetim paneli, internet kontrolü, uygulama kısıtlamaları ve etkinlik geçmişinin geliştirilmesi planlanmaktadır. Son bölümün bütünleştirme, test, raporlama ve sunum hazırlığına ayrılması öngörülmektedir.

Dört kişilik ekipte çalışmaların öğrenci bilgisayarı uygulaması, haberleşme, yönetim arayüzü ve etkinlik yönetimi gibi alanlar üzerinden paylaşılması; bütünleştirme ve testlerin birlikte yürütülmesi düşünülmektedir.

## Beklenen çıktılar

Proje sonunda temel yönetim hedeflerini gösteren çalışan bir prototip, kaynak kodlar, proje raporu ve sunum hazırlanması hedeflenmektedir. Gösterimin öncelikle üniversitenin bilgisayar laboratuvarında yapılması; bu imkân sağlanamazsa daha az sayıda Windows bilgisayarıyla gerçekleştirilmesi düşünülmektedir.

Projenin ağ programlama, işletim sistemiyle etkileşim, kullanıcı arayüzü geliştirme, yetkilendirme ve veri yönetimi konularını bir araya getirmesi beklenmektedir.

## Olası yapay zekâ entegrasyonu

Geliştirme sürecinde, TypeSafe Jev benzeri yapılandırılmış karar çıktıları üreten yapay zekâ modellerinden yararlanma olasılığı değerlendirilecektir. Bu modellerin yönetim kararlarını destekleyen bir bileşen olarak sisteme katkı sağlaması düşünülebilir. Kullanım alanının proje ilerledikçe netleştirilmesi planlanmakta olup yapay zekâ entegrasyonu temel hedeflerin tamamlanmasına bağlı bir geliştirme seçeneğidir.
