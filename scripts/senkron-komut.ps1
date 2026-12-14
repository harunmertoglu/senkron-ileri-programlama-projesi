<#
.SYNOPSIS
    Gercek gosterim icin kisa komutlarin ortak calistiricisi.
    Depo kokundeki .cmd dosyalari (ogretmen-baslat, ogrenci-katil, ...) bu betigi cagirir.
    Yonetici izni gerekiyorsa UAC ile kendini yeni pencerede yeniden baslatir.
.EXAMPLE
    .\ogretmen-baslat
    .\ogrenci-katil https://192.168.43.10:5443 A1B2C3D4E5F6 <SHA256-PARMAK-IZI>
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)][string]$Komut = 'komutlar',
    [Parameter(Position = 1)][string]$Arg1,
    [Parameter(Position = 2)][string]$Arg2,
    [Parameter(Position = 3)][string]$Arg3,
    # Set by the elevated relaunch: the repository was already updated before UAC.
    [switch]$DepoGuncellendi
)

$ErrorActionPreference = 'Stop'
$agentInstallDir = 'C:\Program Files\Senkron\Agent'
$repoRoot = Split-Path $PSScriptRoot -Parent
# Commands that build and install code first update the repository, so no laptop runs an old build.
$guncelleyenKomutlar = @('ogretmen-baslat', 'ogrenci-katil', 'ogrenci-guncelle')

$komutlar = [ordered]@{
    'ogretmen-baslat'  = @{ Kim = 'OGRETMEN'; Aciklama = 'git pull + gerekirse derleme; acik paneli kapatip hotspot IP adresinde yeniden baslatir.'; Ornek = '.\ogretmen-baslat  [IP]' }
    'ogrenci-katil'    = @{ Kim = 'OGRENCI';  Aciklama = 'git pull + Agent/Tray kurar, ogretmen paneline eslestirir, hazirlik sonucunu gosterir.'; Ornek = '.\ogrenci-katil  [ADRES KOD PARMAK-IZI]' }
    'ogrenci-guncelle' = @{ Kim = 'OGRENCI';  Aciklama = 'git pull + Agent/Tray yeniden derlenip kurulur; eslestirme korunur.'; Ornek = '.\ogrenci-guncelle' }
    'ogrenci-sunucu-degistir' = @{ Kim = 'OGRENCI'; Aciklama = 'Ogretmenin IP adresi degistiyse eslestirmeyi koruyarak yeni adrese gecer.'; Ornek = '.\ogrenci-sunucu-degistir  YENI-IP' }
    'ogrenci-durum'    = @{ Kim = 'OGRENCI';  Aciklama = 'Hizmet, surum, hazirlik (yonetici/firewall/acilis engeli), mod ve Tray durumunu gosterir.'; Ornek = '.\ogrenci-durum' }
    'internet-geri-ac' = @{ Kim = 'OGRENCI';  Aciklama = 'ACIL: Ogretmen kapali olsa bile tum Senkron kisitlamalarini kaldirir.'; Ornek = '.\internet-geri-ac' }
    'sifirla'          = @{ Kim = 'HERKES';   Aciklama = 'Verileri sifirlar, kurulum kalir: ogretmende veritabani+sertifika, ogrencide eslestirme+durum.'; Ornek = '.\sifirla  [onizle]' }
    'test-temizle'     = @{ Kim = 'HERKES';   Aciklama = 'Test bitince her seyi siler: Agent, Tray, veri klasoru, 5443 kurali.'; Ornek = '.\test-temizle' }
    'komutlar'         = @{ Kim = 'HERKES';   Aciklama = 'Bu listeyi gosterir.'; Ornek = '.\komutlar' }
}

function Show-Komutlar {
    Write-Host ''
    Write-Host '  SENKRON - Gercek gosterim komutlari (depo kok klasorunde calistirin)' -ForegroundColor Cyan
    Write-Host '  ---------------------------------------------------------------------' -ForegroundColor DarkGray
    foreach ($name in $komutlar.Keys) {
        $k = $komutlar[$name]
        Write-Host ('  {0,-9} ' -f $k.Kim) -NoNewline -ForegroundColor DarkYellow
        Write-Host ('{0,-42}' -f $k.Ornek) -NoNewline -ForegroundColor Green
        Write-Host $k.Aciklama
    }
    Write-Host ''
    Write-Host '  Dosyalara Gezgin''de cift tiklayarak da calistirabilirsiniz; parametresiz' -ForegroundColor DarkGray
    Write-Host '  calisan komutlar eksik bilgileri sirayla sorar.' -ForegroundColor DarkGray
    Write-Host ''
}

function Test-Yonetici {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Update-Depo {
    if ($DepoGuncellendi) { return }
    if (-not (Get-Command git -ErrorAction SilentlyContinue) -or -not (Test-Path (Join-Path $repoRoot '.git'))) {
        Write-Warning 'git bulunamadi; depo guncellenmeden mevcut kodla devam ediliyor.'
        return
    }
    Write-Host 'Depo guncelleniyor (git pull)...' -ForegroundColor Yellow
    # git writes progress to stderr; Windows PowerShell would treat that as an error under 'Stop'.
    $ErrorActionPreference = 'Continue'
    $out = & git -C $repoRoot pull --ff-only 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -eq 0) {
        Write-Host ("  " + ($out | Select-Object -Last 1)) -ForegroundColor DarkGray
        Write-Host ("  Depo surumu: " + (& git -C $repoRoot log -1 --format='%h %s')) -ForegroundColor DarkGray
    } else {
        Write-Warning ("git pull yapilamadi; mevcut kodla devam ediliyor. Ayrinti:`n" + ($out -join "`n"))
    }
}

function Get-DepoCommit {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return $null }
    $ErrorActionPreference = 'Continue'
    $hash = & git -C $repoRoot rev-parse --short=7 HEAD 2>$null
    if ($LASTEXITCODE -eq 0) { return "$hash".Trim() } else { return $null }
}

function ConvertTo-QuotedArgument([string]$value) {
    return '"' + ($value -replace '"', '\"') + '"'
}

if (-not $komutlar.Contains($Komut)) {
    Write-Host "Bilinmeyen komut: $Komut" -ForegroundColor Red
    Show-Komutlar
    exit 1
}

if ($Komut -eq 'komutlar') {
    Show-Komutlar
    # Keep the window open when started by double-click from Explorer (powershell <- cmd <- explorer).
    try {
        $cmdPid = (Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId
        $launcherPid = (Get-CimInstance Win32_Process -Filter "ProcessId=$cmdPid").ParentProcessId
        if ((Get-Process -Id $launcherPid -ErrorAction Stop).ProcessName -eq 'explorer') {
            Read-Host 'Kapatmak icin Enter' | Out-Null
        }
    } catch { }
    exit 0
}

if ($Komut -eq 'sifirla') {
    # Teacher data is in the current user's profile, so this command elevates only for the
    # student part (inside the script), not up front.
    & (Join-Path $PSScriptRoot 'reset-senkron.ps1') $Arg1
    exit $LASTEXITCODE
}

if ($guncelleyenKomutlar -contains $Komut) {
    Update-Depo
}

# Every other command changes services, firewall or Program Files: elevate once via UAC.
if (-not (Test-Yonetici)) {
    Write-Host 'Yonetici izni gerekiyor. UAC penceresinde "Evet" deyin; komut yeni pencerede devam edecek.' -ForegroundColor Yellow
    $relaunch = @('-NoProfile', '-NoExit', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, $Komut)
    foreach ($value in @($Arg1, $Arg2, $Arg3)) {
        if (-not [string]::IsNullOrEmpty($value)) { $relaunch += $value }
    }
    if ($guncelleyenKomutlar -contains $Komut) { $relaunch += '-DepoGuncellendi' }
    $argumentLine = ($relaunch | ForEach-Object { ConvertTo-QuotedArgument $_ }) -join ' '
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argumentLine
    exit 0
}

switch ($Komut) {
    'ogretmen-baslat' {
        $params = @{}
        if ($Arg1) { $params.BindAddress = $Arg1 }
        & (Join-Path $PSScriptRoot 'start-teacher-panel.ps1') @params
    }

    'ogrenci-katil' {
        $params = @{}
        if ($Arg1) { $params.ServerUrl = $Arg1 }
        if ($Arg2) { $params.PairingCode = $Arg2 }
        if ($Arg3) { $params.Thumbprint = $Arg3 }
        & (Join-Path $PSScriptRoot 'join-student-lab.ps1') @params
    }

    'ogrenci-guncelle' {
        & (Join-Path $PSScriptRoot 'join-student-lab.ps1') -UpdateOnly
    }

    'ogrenci-durum' {
        $svc = Get-Service -Name 'SenkronAgent' -ErrorAction SilentlyContinue
        if (-not $svc) {
            Write-Host 'SenkronAgent hizmeti kurulu degil. Once .\ogrenci-katil calistirin.' -ForegroundColor Red
            exit 1
        }
        Write-Host ''
        Write-Host ("Hizmet (SenkronAgent) : {0}" -f $svc.Status) -ForegroundColor $(if ($svc.Status -eq 'Running') { 'Green' } else { 'Red' })
        $tray = Get-Process -Name 'Senkron.Tray' -ErrorAction SilentlyContinue
        Write-Host ("Ogrenci Tray penceresi: {0}" -f $(if ($tray) { 'Acik' } else { 'Kapali' })) -ForegroundColor $(if ($tray) { 'Green' } else { 'Yellow' })
        Write-Host ''
        # Run from the install folder so the installed appsettings.json (student SID etc.) is used.
        Push-Location $agentInstallDir
        try { $status = & (Join-Path $agentInstallDir 'Senkron.Agent.exe') --status 2>&1 | ForEach-Object { "$_" } }
        finally { Pop-Location }
        $status | ForEach-Object {
            $color = if ($_ -match ':\s*False\s*$') { 'Red' } elseif ($_ -match '^READY FOR EXAM\s*:\s*True') { 'Green' } else { 'Gray' }
            Write-Host $_ -ForegroundColor $color
        }

        # Is the installed agent built from this repository's current commit?
        $buildLine = $status | Where-Object { $_ -like 'Agent Build*' } | Select-Object -First 1
        $depoCommit = Get-DepoCommit
        Write-Host ''
        if (-not $buildLine) {
            Write-Host 'SURUM: Kurulu Agent eski (surum bilgisi yok). Calistirin: git pull, sonra .\ogrenci-guncelle' -ForegroundColor Red
        } elseif ($depoCommit -and $buildLine -notmatch [regex]::Escape($depoCommit)) {
            Write-Host "SURUM: Kurulu Agent bu depodaki koddan ($depoCommit) farkli. Calistirin: .\ogrenci-guncelle" -ForegroundColor Yellow
        } else {
            Write-Host "SURUM: Kurulu Agent depodaki kodla ayni ($depoCommit)." -ForegroundColor Green
        }
    }

    'ogrenci-sunucu-degistir' {
        if (-not (Test-Path (Join-Path $agentInstallDir 'Senkron.Agent.exe'))) {
            Write-Host 'Senkron Agent kurulu degil. Once .\ogrenci-katil calistirin.' -ForegroundColor Red
            exit 1
        }
        $adres = $Arg1
        if (-not $adres) { $adres = Read-Host 'Ogretmen panelinin yeni IP adresi (ornek 192.168.43.10)' }
        # Run from the install folder so the installed appsettings.json (data folder etc.) is used.
        Push-Location $agentInstallDir
        try { $out = & (Join-Path $agentInstallDir 'Senkron.Agent.exe') --set-server $adres 2>&1 | ForEach-Object { "$_" }; $code = $LASTEXITCODE }
        finally { Pop-Location }
        $out | Where-Object { $_ -notmatch '^\s*(info|warn|dbug):|^\s{6}' } | ForEach-Object { Write-Host $_ }
        if ($code -eq 3) { exit 0 }
        if ($code -ne 0) {
            Write-Host 'Adres DEGISTIRILMEDI. Ogretmen panelinin acik oldugunu ve IP adresini kontrol edin.' -ForegroundColor Red
            Write-Host 'Sinav kisitlamasi suruyorsa yeni adrese ulasilamaz: sure dolunca tekrar deneyin (acil durumda .\internet-geri-ac).' -ForegroundColor Yellow
            exit 1
        }
        Write-Host 'Agent hizmeti yeni adrese baglanmak icin yeniden baslatiliyor...' -ForegroundColor Yellow
        Restart-Service -Name 'SenkronAgent'
        Write-Host 'Tamam. Ogretmen panelinde bu bilgisayar birkac saniye icinde cevrimici gorunmeli.' -ForegroundColor Green
    }

    'internet-geri-ac' {
        # Run from the install folder so the installed appsettings.json (student SID etc.) is used.
        if (Test-Path $agentInstallDir) { Push-Location $agentInstallDir } else { Push-Location $PSScriptRoot }
        try { & (Join-Path $PSScriptRoot 'recover-agent.ps1') -InstallDir $agentInstallDir }
        finally { Pop-Location }
    }

    'test-temizle' {
        Write-Host 'Bu islem Senkron Agent hizmetini, Tray uygulamasini, %ProgramData%\Senkron klasorunu' -ForegroundColor Yellow
        Write-Host 've ogretmen 5443 guvenlik duvari kuralini kaldirir (once tum kisitlamalar geri alinir).' -ForegroundColor Yellow
        $answer = Read-Host 'Devam edilsin mi? (E/H)'
        if ($answer -notmatch '^[EeYy]') {
            Write-Host 'Iptal edildi.' -ForegroundColor DarkGray
            exit 0
        }
        & (Join-Path $PSScriptRoot 'cleanup-lab-test.ps1')
    }
}
