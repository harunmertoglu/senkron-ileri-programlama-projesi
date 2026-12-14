<#
.SYNOPSIS
    Senkron verilerini sifirlar; kurulumu kaldirmaz (kaldirmak icin test-temizle).
    Ogretmen: paneli kapatir, sunucu veritabanini (cihazlar, eslestirmeler, parola, modlar,
              gecmis) ve TLS sertifikasini siler. Sonraki ogretmen-baslat yeni parmak izi uretir.
    Ogrenci : kisitlamalari kaldirir (--recover), eslestirmeyi, politika durumunu ve olay
              kuyrugunu siler; Agent hizmeti eslestirme bekleyerek yeniden baslar.
    Bilgisayarda hangisi varsa onu (ikisi de varsa ikisini) sifirlar.
.PARAMETER Secim
    'onizle' yalnizca neyin silinecegini gosterir; 'evet' onay sormadan sifirlar.
.EXAMPLE
    .\sifirla
    .\sifirla onizle
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)][string]$Secim,
    # Set by the elevated relaunch: confirmation was already given, only the student part is left.
    [switch]$OgrenciAsamasi
)

$ErrorActionPreference = 'Stop'
$serverDir = Join-Path $env:LOCALAPPDATA 'Senkron\Server'
$agentDataDir = Join-Path $env:ProgramData 'Senkron'
$agentInstallDir = 'C:\Program Files\Senkron\Agent'
$agentExe = Join-Path $agentInstallDir 'Senkron.Agent.exe'
$certSubject = 'CN=Senkron Management TLS'

function Test-Yonetici {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-PanelSertifikalari {
    @(Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue | Where-Object { $_.Subject -eq $certSubject })
}

# Students see the panel's SHA-256 fingerprint (not the SHA-1 Thumbprint) when pairing.
function Get-ParmakIzi($cert) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return (($sha.ComputeHash($cert.RawData) | ForEach-Object { $_.ToString('X2') }) -join '') }
    finally { $sha.Dispose() }
}

function Invoke-OgretmenSifirlama {
    $panel = @(Get-Process -Name 'Senkron.Panel' -ErrorAction SilentlyContinue)
    if ($panel.Count -gt 0) {
        Write-Host 'Ogretmen paneli kapatiliyor...' -ForegroundColor Yellow
        $panel | Stop-Process -Force
        $panel | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
    }
    if (Test-Path $serverDir) {
        Remove-Item -LiteralPath $serverDir -Recurse -Force
        Write-Host "  Sunucu veritabani silindi: $serverDir" -ForegroundColor Green
    }
    foreach ($cert in Get-PanelSertifikalari) {
        Remove-Item -LiteralPath $cert.PSPath -DeleteKey -Force
        Write-Host "  TLS sertifikasi silindi: SHA-256 $(Get-ParmakIzi $cert)" -ForegroundColor Green
    }
    Write-Host 'OGRETMEN sifirlandi. .\ogretmen-baslat ile acinca yeni parola belirleyin; ogrenciler yeni parmak iziyle yeniden eslesmeli.' -ForegroundColor Green
}

function Invoke-OgrenciSifirlama {
    $svc = Get-Service -Name 'SenkronAgent' -ErrorAction SilentlyContinue
    if ($svc -and $svc.Status -ne 'Stopped') {
        Write-Host 'SenkronAgent hizmeti durduruluyor...' -ForegroundColor Yellow
        Stop-Service -Name 'SenkronAgent' -Force
        (Get-Service -Name 'SenkronAgent').WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }

    if (Test-Path $agentExe) {
        Write-Host 'Senkron kisitlamalari kaldiriliyor (--recover)...' -ForegroundColor Yellow
        # Run from the install folder so the installed appsettings.json (data folder etc.) is used.
        Push-Location $agentInstallDir
        try { & $agentExe --recover 2>&1 | Where-Object { "$_" -match '^Recovery|^Network|^Applications' } | ForEach-Object { Write-Host "  $_" }; $code = $LASTEXITCODE }
        finally { Pop-Location }
        if ($code -ne 0) {
            if ($svc) { Start-Service -Name 'SenkronAgent' }
            throw 'Kisitlamalar kaldirilamadi; veriler SILINMEDI (guvenlik duvari baslangic kaydi korunuyor). Once .\internet-geri-ac calistirin.'
        }
    }

    if (Test-Path $agentDataDir) {
        Get-ChildItem -LiteralPath $agentDataDir -Force | Remove-Item -Recurse -Force
        Write-Host "  Eslestirme, politika durumu ve olay kuyrugu silindi: $agentDataDir" -ForegroundColor Green
    }

    if ($svc) {
        Start-Service -Name 'SenkronAgent'
        Write-Host '  SenkronAgent hizmeti eslestirme bekleyerek yeniden baslatildi.' -ForegroundColor Green
    }
    Write-Host 'OGRENCI sifirlandi. Yeniden baglamak icin: .\ogrenci-katil' -ForegroundColor Green
}

if ($OgrenciAsamasi) {
    Invoke-OgrenciSifirlama
    exit 0
}

# --- What is on this computer? ------------------------------------------------------------
$certs = Get-PanelSertifikalari
$ogretmenVar = (Test-Path $serverDir) -or $certs.Count -gt 0
$agentSvc = Get-Service -Name 'SenkronAgent' -ErrorAction SilentlyContinue
$ogrenciVar = [bool]$agentSvc -or (Test-Path $agentDataDir)

Write-Host ''
Write-Host '  SENKRON - Sifirlama (kurulum kalir, veriler silinir)' -ForegroundColor Cyan
Write-Host '  ----------------------------------------------------' -ForegroundColor DarkGray
if ($ogretmenVar) {
    Write-Host '  OGRETMEN' -ForegroundColor DarkYellow
    if (Test-Path $serverDir) {
        $bytes = (Get-ChildItem -LiteralPath $serverDir -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
        Write-Host ("    Sunucu veritabani : {0} ({1:N0} KB) - cihazlar, eslestirmeler, parola, modlar, gecmis" -f $serverDir, ($bytes / 1KB))
    }
    foreach ($cert in $certs) { Write-Host "    TLS sertifikasi   : SHA-256 $(Get-ParmakIzi $cert)" }
    if (Get-Process -Name 'Senkron.Panel' -ErrorAction SilentlyContinue) { Write-Host '    Acik panel kapatilacak.' }
}
if ($ogrenciVar) {
    Write-Host '  OGRENCI' -ForegroundColor DarkYellow
    Write-Host ("    Agent hizmeti     : {0}" -f $(if ($agentSvc) { $agentSvc.Status } else { 'kurulu degil' }))
    $files = @(Get-ChildItem -LiteralPath $agentDataDir -Force -ErrorAction SilentlyContinue | ForEach-Object Name)
    Write-Host ("    Veri klasoru      : {0} ({1})" -f $agentDataDir, $(if ($files) { $files -join ', ' } else { 'bos' }))
    Write-Host '    Once tum Senkron kisitlamalari kaldirilir; eslestirme silinir.'
}
if (-not $ogretmenVar -and -not $ogrenciVar) {
    Write-Host '  Bu bilgisayarda sifirlanacak Senkron verisi yok.' -ForegroundColor Green
    exit 0
}
Write-Host ''

if ($Secim -eq 'onizle') {
    Write-Host 'Onizleme: hicbir sey silinmedi.' -ForegroundColor DarkGray
    exit 0
}
if ($Secim -ne 'evet') {
    $answer = Read-Host 'Yukaridakiler silinsin mi? (E/H)'
    if ($answer -notmatch '^[EeYy]') {
        Write-Host 'Iptal edildi; hicbir sey silinmedi.' -ForegroundColor DarkGray
        exit 0
    }
}

# Teacher data lives in this user's profile: reset it in this (non-elevated) session.
if ($ogretmenVar) { Invoke-OgretmenSifirlama }

if ($ogrenciVar) {
    if (Test-Yonetici) {
        Invoke-OgrenciSifirlama
    } else {
        Write-Host 'Ogrenci kismi icin yonetici izni gerekiyor. UAC penceresinde "Evet" deyin; yeni pencerede devam edecek.' -ForegroundColor Yellow
        $argumentLine = "-NoProfile -NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`" -OgrenciAsamasi"
        Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argumentLine
    }
}
