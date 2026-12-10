<#
.SYNOPSIS
    Starts the Senkron Teacher Panel (Senkron.Panel) ready for Wi-Fi / Phone Hotspot testing.
    Automatically detects the active Wi-Fi IPv4 address, opens TCP 5443 in Windows Firewall,
    publishes Senkron.Panel if needed, and launches the panel bound to that IP.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\scripts\start-teacher-panel.ps1
    powershell -ExecutionPolicy Bypass -File .\scripts\start-teacher-panel.ps1 -BindAddress 192.168.43.10
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$BindAddress,

    [Parameter(Mandatory = $false)]
    [int]$Port = 5443,

    [Parameter(Mandatory = $false)]
    [switch]$Rebuild
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$publishDir = Join-Path $repoRoot "publish-panel"
$panelExe = Join-Path $publishDir "Senkron.Panel.exe"
$panelProj = Join-Path $repoRoot "Senkron.Panel\Senkron.Panel.csproj"
$fwRuleName = "Senkron Management Server $Port"

function Test-IsAdmin {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-CandidateIPv4Addresses {
    $candidates = @()
    try {
        $configs = Get-NetIPConfiguration | Where-Object {
            $_.IPv4Address -and $_.NetAdapter.Status -eq "Up"
        }
        foreach ($cfg in $configs) {
            foreach ($ip in $cfg.IPv4Address) {
                $addr = $ip.IPAddress
                if ($addr -like "127.*" -or $addr -like "169.254.*") { continue }
                $alias = $cfg.InterfaceAlias
                $hasGateway = ($null -ne $cfg.IPv4DefaultGateway)
                $isVirtual = ($alias -match "vEthernet|WSL|Hyper-V|VirtualBox|VMware|Loopback|Tailscale|ZeroTier|Bluetooth")
                $isWifi = ($alias -match "Wi-Fi|WiFi|WLAN|Wireless|Kablosuz")
                $score = 0
                if ($isWifi) { $score += 100 }
                if ($hasGateway) { $score += 50 }
                if ($isVirtual) { $score -= 80 }
                $candidates += [PSCustomObject]@{
                    IP      = $addr
                    Alias   = $alias
                    Gateway = if ($hasGateway) { $cfg.IPv4DefaultGateway.NextHop } else { "-" }
                    Score   = $score
                }
            }
        }
    } catch {
        # Fallback if NetTCPIP module is unavailable
    }
    return $candidates | Sort-Object -Property Score -Descending
}

Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "  SENKRON - Ogretmen Paneli Hizli Baslatici (Hotspot) " -ForegroundColor Cyan
Write-Host "======================================================" -ForegroundColor Cyan

# 1. Pick Wi-Fi / Hotspot IPv4 address
if ([string]::IsNullOrWhiteSpace($BindAddress)) {
    $ips = @(Get-CandidateIPv4Addresses)
    if ($ips.Count -eq 0) {
        $BindAddress = Read-Host "Aktif yerel IP bulunamadi. Ogretmen IP adresini girin (ornek: 192.168.43.10)"
    } else {
        Write-Host "`nAlgilanan ag arayuzleri:" -ForegroundColor Yellow
        for ($i = 0; $i -lt $ips.Count; $i++) {
            $marker = if ($i -eq 0) { " [Onerilen]" } else { "" }
            Write-Host ("  [{0}] {1,-16} ({2}, Gateway: {3}){4}" -f ($i + 1), $ips[$i].IP, $ips[$i].Alias, $ips[$i].Gateway, $marker)
        }
        $choice = Read-Host "`nKullanilacak IP icin Enter'a basin (varsayilan: $($ips[0].IP)) veya numara/IP yazin"
        if ([string]::IsNullOrWhiteSpace($choice)) {
            $BindAddress = $ips[0].IP
        } elseif ($choice -match '^\d+$' -and [int]$choice -ge 1 -and [int]$choice -le $ips.Count) {
            $BindAddress = $ips[[int]$choice - 1].IP
        } else {
            $BindAddress = $choice.Trim()
        }
    }
}

$parsedIp = $null
if (-not [System.Net.IPAddress]::TryParse($BindAddress, [ref]$parsedIp)) {
    throw "Gecersiz IP adresi: $BindAddress"
}
Write-Host "`nSecilen sunucu adresi: https://${BindAddress}:${Port}" -ForegroundColor Green

# 2. Ensure inbound Firewall rule exists for TCP 5443 (Profile Any so Public hotspot works!)
$existingRule = Get-NetFirewallRule -DisplayName $fwRuleName -ErrorAction SilentlyContinue
if (-not $existingRule) {
    if (Test-IsAdmin) {
        Write-Host "Windows Guvenlik Duvari kurali ekleniyor (Gelen TCP $Port, Tum Profiller)..." -ForegroundColor Yellow
        New-NetFirewallRule -DisplayName $fwRuleName `
            -Direction Inbound -Protocol TCP -LocalPort $Port -Profile Any -Action Allow | Out-Null
        Write-Host "Guvenlik duvari kurali acildi: $fwRuleName" -ForegroundColor Green
    } else {
        Write-Warning "PowerShell Yonetici (Administrator) olarak acilmadigi icin TCP $Port gelen kurali otomatik eklenemedi."
        Write-Warning "Ogrenci bilgisayarlari baglanamazsa bu betigi Yonetici PowerShell ile calistirin."
    }
} else {
    Write-Host "Guvenlik duvari kurali zaten mevcut: $fwRuleName" -ForegroundColor DarkGray
}

# 3. Publish Senkron.Panel if missing or -Rebuild specified
if ($Rebuild -or -not (Test-Path $panelExe)) {
    if (-not (Test-Path $panelProj)) {
        throw "Ne $panelExe ne de kaynak proje ($panelProj) bulundu."
    }
    Write-Host "`nSenkron.Panel derleniyor (ilk seferde ~20-40 sn surebilir)..." -ForegroundColor Yellow
    & dotnet publish $panelProj -c Release -r win-x64 --self-contained true -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "Senkron.Panel derlemesi basarisiz oldu."
    }
}

# 4. Launch Panel bound to chosen IP
$env:SENKRON_BIND_ADDRESS = $BindAddress
Write-Host "`n======================================================" -ForegroundColor Green
Write-Host "  Panel baslatiliyor: https://${BindAddress}:${Port}" -ForegroundColor Green
Write-Host "  1) Giris yapin (ilk acilista min. 12 karakter parola)" -ForegroundColor White
Write-Host "  2) 'Cihaz Ekle' sekmesinden kod uretin" -ForegroundColor White
Write-Host "  3) Ogrenci laptoplarinda join-student-lab.ps1 calistirin" -ForegroundColor White
Write-Host "======================================================`n" -ForegroundColor Green

& $panelExe
