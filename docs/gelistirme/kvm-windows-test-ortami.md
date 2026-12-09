# Fedora (KVM / virt-manager) ile Windows Test Ortamı ve Kişi 3 Çalışma Rehberi

Bu rehber, **Kişi 3 (Öğrenci hizmeti ve internet kontrolü)** bileşenlerinin Fedora üzerinde geliştirilip KVM içindeki izole bir Windows sanal makinesinde güvenle test edilmesi için hazırlanmıştır.

---

## 1. Fedora'da Derleme ve Windows Çıktısı Alma

Fedora üzerinde kurulu `.NET 10 SDK` ile Windows x64 çıktısı doğrudan alınabilir:

```bash
# Tüm birim ve SignalR entegrasyon testlerini Fedora'da çalıştır:
dotnet test Senkron.slnx

# Windows x64 için bağımsız (self-contained) Senkron.Agent çıktısı al:
dotnet publish src/Senkron.Agent/Senkron.Agent.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -o publish-win-x64
```

`publish-win-x64/` klasörü Windows makinesinde `.NET Runtime` kurulu olmasa bile doğrudan çalışır.

---

## 2. KVM / `virt-manager` ile Windows 11 Test VM Kurulumu

1. **Disk alanı kontrolü:** Windows 11 VM için en az ~40 GB boş alan önerilir (`df -h /`).
2. **ISO hazırlığı:**
   - Microsoft resmî **Windows 11 ISO** (veya Windows 11 Enterprise Evaluation ISO).
   - **VirtIO sürücü ISO'su** (`virtio-win.iso`) — disk/ağ performansı ve paylaşımlı klasör için.
3. **`virt-manager` üzerinden VM oluşturma:**
   - RAM: **4096–6144 MB**, CPU: **4 vCPU**, Disk: **45 GB** (qcow2).
   - Ağ: Varsayılan **`default` (NAT — `virbr0`)**. Bu ağda:
     - Fedora (host) genelde **`192.168.122.1`** IP'sini alır (`ip addr show virbr0` ile doğrulayın).
     - Windows VM hem dış internete hem Fedora'daki `Senkron.MockServer`'a (`https://192.168.122.1:5443`) erişebilir.
   - *(İsteğe bağlı)* Paylaşımlı klasör (`virtiofs`) ekleyerek `publish-win-x64` ve `scripts/` klasörlerini VM'e anında aktarabilirsiniz.
4. **Snapshot (Anlık Görüntü) Alın:**
   - Windows kurulumu bitince, Firewall testine geçmeden önce `virt-manager` → **Snapshots → Take Snapshot** (`clean-windows`) alın.
   - Bir şey ters giderse 2 saniyede temiz duruma dönebilirsiniz.

---

## 3. Fedora Güvenlik Duvarında Test Portunu Açma (Yalnızca `virbr0`)

Windows VM'in Fedora üzerinde çalışan `Senkron.MockServer` (`5443/tcp`) sunucusuna ulaşabilmesi için Fedora'da `libvirt` bölgesinde port açın:

```bash
sudo firewall-cmd --zone=libvirt --add-port=5443/tcp
# Kalıcı yapmak isterseniz --permanent ekleyip --reload yapın.
```

---

## 4. Test Senaryoları

### A) Bağımsız Firewall Kısıtlama ve Geri Alma Testi (Sunucusuz / MockServer ile)

1. Fedora'da `Senkron.MockServer`'ı başlatın:
   ```bash
   dotnet run --project tools/Senkron.MockServer -- --port 5443
   ```
2. Windows VM'de **Yönetici PowerShell** açıp doğrulama betiğini çalıştırın:
   ```powershell
   .\scripts\test-firewall-standalone.ps1 `
     -AgentExe .\publish-win-x64\Senkron.Agent.exe `
     -ManagementIp 192.168.122.1 `
     -ManagementPort 5443
   ```
   Beklenen sonuç:
   - Kısıtlama sırasında dış internet (`1.1.1.1:443`, tarayıcı) **engellenir**.
   - Yönetim sunucusu (`192.168.122.1:5443`) **erişilebilir kalır**.
   - Süre sonunda kurallar geri alınır, internet geri gelir ve kalan `Senkron` kuralı **0** olur.

### B) Uçtan Uca Windows Hizmeti + Eşleştirme + Sınav Modu + Yeniden Başlatma Testi

1. Fedora'daki `MockServer` konsolundan ekranda yazan eşleştirme kodunu (veya `pair` yazarak yeni kodu) alın.
2. Windows VM'de **Yönetici PowerShell** ile hizmeti kurup eşleştirin:
   ```powershell
   .\scripts\install-agent.ps1 `
     -SourceDir .\publish-win-x64 `
     -ServerUrl https://192.168.122.1:5443 `
     -PairingCode <KOD>
   ```
3. Fedora'daki `MockServer` konsolunda:
   - `list` → Windows VM'i `ONLINE` görün.
   - `restrict all 5` → 5 dakikalık sınav modu (internet kapalı) gönderin; VM'de internetin kesildiğini ve `list` komutunda cihazın hâlâ `ONLINE` olduğunu doğrulayın.
   - **Yeniden başlatma testi:** VM'i yeniden başlatın (`Restart-Computer`). Açıldıktan sonra hizmetin otomatik başladığını ve süre dolmadıysa kısıtlamayı sürdürdüğünü, 5 dakika dolunca (sunucu kapalı olsa bile) otomatik Normal moda döndüğünü doğrulayın.
   - `normal all` → Normal moda dönüşü doğrulayın.
4. Acil yerel kurtarma testi (sunucu kapalıyken):
   ```powershell
   .\scripts\recover-agent.ps1
   ```
5. Temiz kaldırma testi:
   ```powershell
   .\scripts\uninstall-agent.ps1 -PurgeData
   ```
