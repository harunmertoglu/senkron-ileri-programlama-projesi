<#
.SYNOPSIS
    Installs Senkron.Agent as a Windows Service (LocalSystem) with locked-down data permissions.
.EXAMPLE
    .\install-agent.ps1 -SourceDir .\publish-win-x64 -ServerUrl https://192.168.122.1:5443 -PairingCode A1B2C3
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$SourceDir = "$PSScriptRoot\..\publish-win-x64",

    [Parameter(Mandatory = $false)]
    [string]$InstallDir = "C:\Program Files\Senkron\Agent",

    [Parameter(Mandatory = $false)]
    [string]$ServiceName = "SenkronAgent",

    [Parameter(Mandatory = $false)]
    [string]$ServerUrl,

    [Parameter(Mandatory = $false)]
    [string]$PairingCode,

    [Parameter(Mandatory = $false)]
    [string]$Thumbprint
)

$ErrorActionPreference = "Stop"

function Assert-Administrator {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Bu betik Yönetici (Administrator) olarak çalıştırılmalıdır."
    }
}

Assert-Administrator

$resolvedSource = (Resolve-Path $SourceDir).Path
$exeSource = Join-Path $resolvedSource "Senkron.Agent.exe"
if (-not (Test-Path $exeSource)) {
    throw "Senkron.Agent.exe bulunamadı: $exeSource. Önce 'dotnet publish src/Senkron.Agent -c Release -r win-x64 --self-contained true -o publish-win-x64' çalıştırın."
}

# Stop existing service if upgrading
$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host "Mevcut $ServiceName hizmeti durduruluyor..."
    if ($existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
        $existing.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(15))
    }
}

Write-Host "Dosyalar kopyalanıyor -> $InstallDir"
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -Path "$resolvedSource\*" -Destination $InstallDir -Recurse -Force

# Secure %ProgramData%\Senkron so standard student accounts cannot tamper with identity/state/baseline
$dataDir = Join-Path $env:ProgramData "Senkron"
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
Write-Host "Veri klasörü yetkileri sıkılaştırılıyor -> $dataDir"
# Locale-independent SID-based ACL and owner, checked before starting the service.
icacls $dataDir /setowner "*S-1-5-32-544" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Data directory owner could not be set." }
icacls $dataDir /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" /grant:r "*S-1-5-32-544:(OI)(CI)F" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Data directory ACL could not be set." }

$exePath = Join-Path $InstallDir "Senkron.Agent.exe"

# Optional one-time pairing
if (-not [string]::IsNullOrWhiteSpace($ServerUrl) -and -not [string]::IsNullOrWhiteSpace($PairingCode)) {
    Write-Host "Sunucu ile eşleştirme yapılıyor ($ServerUrl)..."
    $pairArgs = @("--pair", "--server", $ServerUrl, "--code", $PairingCode)
    if (-not [string]::IsNullOrWhiteSpace($Thumbprint)) {
        $pairArgs += @("--thumbprint", $Thumbprint)
    }
    & $exePath @pairArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Eşleştirme başarısız oldu (exit code: $LASTEXITCODE)."
    }
}

if (-not $existing) {
    Write-Host "Windows hizmeti kaydediliyor: $ServiceName"
    sc.exe create $ServiceName binPath= "`"$exePath`"" start= auto DisplayName= "Senkron Öğrenci Yönetim Hizmeti" | Out-Null
    sc.exe description $ServiceName "BM 201 Senkron laboratuvar yönetim sistemi öğrenci bilgisayarı hizmeti." | Out-Null
    # Auto-restart on unexpected crash (5s, 15s, 30s)
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/15000/restart/30000 | Out-Null
} else {
    sc.exe config $ServiceName binPath= "`"$exePath`"" start= auto | Out-Null
}

Write-Host "$ServiceName hizmeti başlatılıyor..."
Start-Service -Name $ServiceName
(Get-Service -Name $ServiceName).WaitForStatus("Running", [TimeSpan]::FromSeconds(15))
Write-Host "Kurulum tamamlandı. Hizmet durumu: $((Get-Service -Name $ServiceName).Status)" -ForegroundColor Green
