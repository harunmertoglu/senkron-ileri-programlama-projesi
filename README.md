# Senkron — Windows Laboratuvar Yönetim Sistemi

**Ders:** BM 201 İleri Programlama (Şube 1 / Grup 3)  
**Platform:** C# / .NET 10 (LTS) · Windows

## Çözüm Yapısı (`Senkron.slnx`)

| Proje | Açıklama |
|---|---|
| `src/Senkron.Shared` | Ortak komut, politika, cihaz durumu, eşleştirme ve etkinlik DTO'ları; SignalR (`ISenkronHub` / `ISenkronClient`) ve modül arayüzleri |
| `src/Senkron.Agent` | **Kişi 3** — Yönetici yetkili Windows Hizmeti (`.NET Worker Service`), TLS sertifika pinlemeli SignalR istemcisi, politika orkestratörü, sınav süresi/yeniden başlatma dayanıklılığı, Windows Defender Firewall API internet kısıtlaması ve yerel kurtarma CLI'ı |
| `src/Senkron.Server` | **Kişi 2** — WPF yönetim uygulamasının barındıracağı SignalR sunucu bileşeni, cihaz eşleştirme ve cihaz bazlı komut takibi |
| `tools/Senkron.MockServer` | **Kişi 3** bağımsız testleri için gömülü self-signed HTTPS + SignalR test sunucusu (etkileşimli konsol komutlarıyla) |
| `tests/Senkron.Agent.Tests` | TLS pinleme, Windows Firewall kural sırası/geri alma, politika orkestrasyonu, fail-safe rollback ve gerçek Kestrel/SignalR uçtan uca xUnit testleri |
| `scripts/` | Windows kurulum (`install-agent.ps1`), kaldırma (`uninstall-agent.ps1`), yerel kurtarma (`recover-agent.ps1`) ve bağımsız Firewall doğrulama (`test-firewall-standalone.ps1`) PowerShell betikleri |
| `docs/` | Proposal, Yol Haritası, kapsam incelemesi, görev dağılımı ve KVM Windows VM test rehberi |

## Hızlı Komutlar

```bash
# Birim ve uçtan uca SignalR testlerini çalıştır:
dotnet test Senkron.slnx

# Bağımsız test sunucusunu başlat (varsayılan port 5443):
dotnet run --project tools/Senkron.MockServer

# Windows x64 için self-contained Senkron.Agent çıktısı al:
dotnet publish src/Senkron.Agent/Senkron.Agent.csproj -c Release -r win-x64 --self-contained true -o publish-win-x64
```

## Kişi 4 Modüllerinin Entegrasyonu

`Senkron.Agent` şu üç arayüzü varsayılan no-op/bellek içi sınıflarla çalıştırır; Kişi 4 kendi modüllerini yazdığında `Program.cs` içindeki DI kayıtlarını değiştirmesi yeterlidir:

- `IAppRestrictionProvider` → AppLocker / WMI süreç kısıtlama
- `ITrayNotifier` → `Senkron.Tray` Named Pipe bildirim köprüsü
- `IEventCollector` → Yerel SQLite etkinlik tamponu

Windows KVM test ortamı ve adım adım doğrulama için bkz. `docs/gelistirme/kvm-windows-test-ortami.md`.

Kişi 2'nin uygulama sırası, sunucu akışı ve iki Agent ile bağlantı denemesi için bkz. [Sunucu ve haberleşme](docs/gelistirme/sunucu-ve-haberlesme.md).
