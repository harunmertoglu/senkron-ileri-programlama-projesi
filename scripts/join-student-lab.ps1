<#
.SYNOPSIS
    One-command setup for a Student Windows laptop during Wi-Fi / Phone Hotspot testing.
    Tests connectivity to the teacher server, publishes Agent & Tray if needed,
    installs & pairs SenkronAgent, configures the logged-in user's SID for WMI/Tray
    and starts Senkron.Tray. Browser launches are blocked with IFEO (no AppLocker needed).
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\scripts\join-student-lab.ps1 `
      -ServerUrl https://192.168.43.10:5443 -PairingCode A1B2C3D4E5F6 -Thumbprint <SHA256>
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$ServerUrl,

    [Parameter(Mandatory = $false)]
    [string]$PairingCode,

    [Parameter(Mandatory = $false)]
    [string]$Thumbprint,

    [Parameter(Mandatory = $false)]
    [switch]$Rebuild,

    [Parameter(Mandatory = $false)]
    [switch]$UpdateOnly,

    [Parameter(Mandatory = $false)]
    [switch]$NoTray
)

$ErrorActionPreference = "Stop"

# Require Administrator
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu betik Yonetici (Administrator) PowerShell ile calistirilmalidir."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$agentPublishDir = Join-Path $repoRoot "publish-win-x64"
$trayPublishDir = Join-Path $repoRoot "publish-tray"
$agentExeSrc = Join-Path $agentPublishDir "Senkron.Agent.exe"
$trayExeSrc = Join-Path $trayPublishDir "Senkron.Tray.exe"
$installDir = "C:\Program Files\Senkron\Agent"
$trayInstallDir = "C:\Program Files\Senkron\Tray"

Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "  SENKRON - Ogrenci Bilgisayari Hizli Kurulum (Test)  " -ForegroundColor Cyan
Write-Host "======================================================" -ForegroundColor Cyan

if ($UpdateOnly) {
    $Rebuild = $true
    Write-Host "`nMevcut eslestirme korunarak Agent ve Tray guncelleniyor..." -ForegroundColor Yellow
} else {
    # 1. Interactive prompts if parameters omitted
    if ([string]::IsNullOrWhiteSpace($ServerUrl)) {
        $ServerUrl = Read-Host "Ogretmen sunucu adresi (ornek: https://192.168.43.10:5443)"
    }
    $ServerUrl = $ServerUrl.Trim().TrimEnd("/")
    if ($ServerUrl -notmatch '^https://') {
        $ServerUrl = "https://$ServerUrl"
    }
    if ($ServerUrl -notmatch ':\d+$') {
        $ServerUrl = "${ServerUrl}:5443"
    }

    if ([string]::IsNullOrWhiteSpace($PairingCode)) {
        $PairingCode = Read-Host "Paneldeki 12 haneli eslestirme kodu"
    }
    $PairingCode = $PairingCode.Trim()

    if ([string]::IsNullOrWhiteSpace($Thumbprint)) {
        $Thumbprint = Read-Host "Sertifika SHA-256 parmak izi (opsiyonel, bos birakmak icin Enter)"
    }
    $Thumbprint = $Thumbprint.Trim()

    # 2. Pre-flight TCP connectivity test to teacher laptop
    $uri = [Uri]$ServerUrl
    Write-Host "`nOgretmen sunucusuna baglanti kontrol ediliyor ($($uri.Host):$($uri.Port))..." -ForegroundColor Yellow
    $tcpOk = $false
    try {
        $client = New-Object System.Net.Sockets.TcpClient
        $async = $client.BeginConnect($uri.Host, $uri.Port, $null, $null)
        if ($async.AsyncWaitHandle.WaitOne(3000, $false)) {
            $client.EndConnect($async)
            $tcpOk = $true
        }
        $client.Close()
    } catch {
        $tcpOk = $false
    }

    if (-not $tcpOk) {
        throw @"
Ogretmen bilgisayarina ulasilamadi ($($uri.Host):$($uri.Port))!
Kontrol edin:
  1) Iki laptop da ayni telefon hotspot'una / Wi-Fi agina bagli mi?
  2) Ogretmen laptopunda start-teacher-panel.ps1 Yonetici olarak calisiyor mu?
  3) Ogretmen laptopunda TCP $($uri.Port) gelen guvenlik duvari kurali acik mi?
"@
    }
    Write-Host "TCP baglantisi basarili ($($uri.Host):$($uri.Port))." -ForegroundColor Green
}

function Test-SourceNewerThan {
    # True when any source file is newer than the published exe (e.g. after git pull).
    param([string]$Exe, [string[]]$SourceDirs)
    if (-not (Test-Path $Exe)) { return $true }
    $built = (Get-Item $Exe).LastWriteTimeUtc
    foreach ($dir in $SourceDirs) {
        if (-not (Test-Path $dir)) { continue }
        $newer = Get-ChildItem -Path $dir -Recurse -File -Include *.cs, *.xaml, *.csproj, *.json, *.ps1 -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.LastWriteTimeUtc -gt $built } |
            Select-Object -First 1
        if ($newer) { return $true }
    }
    return $false
}

# 3. Publish Agent & Tray if missing, outdated (after git pull) or -Rebuild specified
$sharedSrc = Join-Path $repoRoot "src\Senkron.Shared"
if ($Rebuild -or (Test-SourceNewerThan -Exe $agentExeSrc -SourceDirs @((Join-Path $repoRoot "src\Senkron.Agent"), $sharedSrc))) {
    $agentProj = Join-Path $repoRoot "src\Senkron.Agent\Senkron.Agent.csproj"
    if (-not (Test-Path $agentProj)) {
        throw "Ne $agentExeSrc ne de kaynak proje ($agentProj) bulundu."
    }
    Write-Host "`nSenkron.Agent derleniyor..." -ForegroundColor Yellow
    & dotnet publish $agentProj -c Release -r win-x64 --self-contained true -o $agentPublishDir
    if ($LASTEXITCODE -ne 0) { throw "Senkron.Agent derlemesi basarisiz oldu." }
}

if (-not $NoTray -and ($Rebuild -or (Test-SourceNewerThan -Exe $trayExeSrc -SourceDirs @((Join-Path $repoRoot "src\Senkron.Tray"), $sharedSrc)))) {
    $trayProj = Join-Path $repoRoot "src\Senkron.Tray\Senkron.Tray.csproj"
    if (-not (Test-Path $trayProj)) {
        throw "Ne $trayExeSrc ne de kaynak proje ($trayProj) bulundu."
    }
    Write-Host "`nSenkron.Tray derleniyor..." -ForegroundColor Yellow
    & dotnet publish $trayProj -c Release -r win-x64 --self-contained true -o $trayPublishDir
    if ($LASTEXITCODE -ne 0) { throw "Senkron.Tray derlemesi basarisiz oldu." }
}

# 4. Detect active interactive desktop user's SID (so WMI, Activity History & Tray work immediately)
$studentSid = $null
$studentAccountLabel = $null
try {
    $loggedOnUser = (Get-CimInstance Win32_ComputerSystem).UserName
    if (-not [string]::IsNullOrWhiteSpace($loggedOnUser)) {
        $ntAccount = New-Object System.Security.Principal.NTAccount($loggedOnUser)
        $studentSid = $ntAccount.Translate([System.Security.Principal.SecurityIdentifier]).Value
        $studentAccountLabel = $loggedOnUser
    }
} catch {
    # Fall back to current identity below
}

if ([string]::IsNullOrWhiteSpace($studentSid)) {
    $currentId = [Security.Principal.WindowsIdentity]::GetCurrent()
    $studentSid = $currentId.User.Value
    $studentAccountLabel = $currentId.Name
}
Write-Host "`nAktif oturum kullanicisi: $studentAccountLabel (SID: $studentSid)" -ForegroundColor Cyan

# 5. Install (and pair unless -UpdateOnly) SenkronAgent service via official install-agent.ps1
$installScript = Join-Path $PSScriptRoot "install-agent.ps1"
$installParams = @{
    SourceDir  = $agentPublishDir
    InstallDir = $installDir
}
if (-not $UpdateOnly) {
    $installParams["ServerUrl"] = $ServerUrl
    $installParams["PairingCode"] = $PairingCode
    if (-not [string]::IsNullOrWhiteSpace($Thumbprint)) {
        $installParams["Thumbprint"] = $Thumbprint
    }
}
& $installScript @installParams

# 6. Configure StudentSid (WMI safety net + Tray pipe) and the blocked-app notifier in installed appsettings.json
$appSettingsPath = Join-Path $installDir "appsettings.json"
if (Test-Path $appSettingsPath) {
    $json = Get-Content -Path $appSettingsPath -Raw | ConvertFrom-Json
    if (-not $json.SenkronAgent) {
        $json | Add-Member -MemberType NoteProperty -Name "SenkronAgent" -Value ([PSCustomObject]@{})
    }
    # Settings from the retired AppLocker backend are removed so they cannot confuse later readers.
    foreach ($legacy in @("AppLockerStudentSid", "EnableAppLocker")) {
        if ($json.SenkronAgent.PSObject.Properties[$legacy]) { $json.SenkronAgent.PSObject.Properties.Remove($legacy) }
    }
    $json.SenkronAgent | Add-Member -MemberType NoteProperty -Name "StudentSid" -Value $studentSid -Force
    $json.SenkronAgent | Add-Member -MemberType NoteProperty -Name "AllowWmiFallback" -Value $true -Force
    $json.SenkronAgent | Add-Member -MemberType NoteProperty -Name "BlockedAppNotifierPath" -Value (Join-Path $trayInstallDir "Senkron.Tray.exe") -Force
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($appSettingsPath, ($json | ConvertTo-Json -Depth 10), $utf8NoBom)

    Write-Host "appsettings.json guncellendi (SID=$studentSid)." -ForegroundColor Green
    Write-Host "SenkronAgent hizmeti yeni ayarlarla yeniden baslatiliyor..." -ForegroundColor Yellow
    Restart-Service -Name "SenkronAgent"
    (Get-Service -Name "SenkronAgent").WaitForStatus("Running", [TimeSpan]::FromSeconds(15))
}

# 7. Install Senkron.Tray and start it on the student's desktop through a logon task.
#    The task starts the tray at every sign-in (also on battery: the default task settings
#    silently queue it on laptops), without administrator rights, and in the student's own
#    desktop session even when this script runs elevated or over a remote shell.
if (-not $NoTray -and (Test-Path $trayExeSrc)) {
    Get-Process -Name "Senkron.Tray" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path $trayInstallDir -Force | Out-Null
    Copy-Item -Path "$trayPublishDir\*" -Destination $trayInstallDir -Recurse -Force
    $trayExeInstalled = Join-Path $trayInstallDir "Senkron.Tray.exe"

    $trayTask = "SenkronStudentTray"
    $action = New-ScheduledTaskAction -Execute $trayExeInstalled
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $studentAccountLabel
    $taskPrincipal = New-ScheduledTaskPrincipal -UserId $studentAccountLabel -LogonType Interactive -RunLevel Limited
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
    Register-ScheduledTask -TaskName $trayTask -Action $action -Trigger $trigger -Principal $taskPrincipal -Settings $settings -Force | Out-Null
    Start-ScheduledTask -TaskName $trayTask

    $trayProcess = $null
    for ($i = 0; $i -lt 10 -and -not $trayProcess; $i++) {
        Start-Sleep -Milliseconds 500
        $trayProcess = Get-Process -Name "Senkron.Tray" -ErrorAction SilentlyContinue | Select-Object -First 1
    }
    if ($trayProcess) {
        Write-Host "Senkron.Tray baslatildi ve oturum acilisina eklendi ($studentAccountLabel)." -ForegroundColor Green
    } else {
        Write-Warning "Senkron.Tray baslatilamadi. Ogrenci oturumu acik mi? Gorev: $trayTask"
    }
}

# 8. Show the installed agent's readiness, so a problem is visible here and not only on the panel
$installedAgent = Join-Path $installDir "Senkron.Agent.exe"
if (Test-Path $installedAgent) {
    Write-Host "`nKurulu Agent durumu:" -ForegroundColor Cyan
    Push-Location $installDir
    try {
        $ErrorActionPreference = "Continue"
        & $installedAgent --status 2>&1 | ForEach-Object {
            $line = "$_"
            $color = if ($line -match ':\s*False\s*$') { "Red" } elseif ($line -match '^READY FOR EXAM\s*:\s*True') { "Green" } else { "Gray" }
            Write-Host "  $line" -ForegroundColor $color
        }
    } finally {
        $ErrorActionPreference = "Stop"
        Pop-Location
    }
}

Write-Host "`n======================================================" -ForegroundColor Green
Write-Host "  HAZIR! Bu bilgisayar Ogretmen Panelinde gorunmeli." -ForegroundColor Green
Write-Host "  Acil kurtarma  : powershell -ExecutionPolicy Bypass -File .\scripts\recover-agent.ps1" -ForegroundColor White
Write-Host "  Test sonu silme: powershell -ExecutionPolicy Bypass -File .\scripts\cleanup-lab-test.ps1" -ForegroundColor White
Write-Host "======================================================" -ForegroundColor Green
