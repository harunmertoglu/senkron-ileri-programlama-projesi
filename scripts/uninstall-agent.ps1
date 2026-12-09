<#
.SYNOPSIS
    Safely reverts all Senkron firewall restrictions, removes the SenkronAgent Windows Service,
    and preserves all pre-existing institutional firewall policies.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$InstallDir = "C:\Program Files\Senkron\Agent",

    [Parameter(Mandatory = $false)]
    [string]$ServiceName = "SenkronAgent",

    [Parameter(Mandatory = $false)]
    [switch]$PurgeData
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu betik Yönetici (Administrator) olarak çalıştırılmalıdır."
}

# 1. Always revert Senkron policies FIRST before removing service/files
$recoverScript = Join-Path $PSScriptRoot "recover-agent.ps1"
if (Test-Path $recoverScript) {
    Write-Host "Kaldırma öncesi tüm Senkron kısıtlamaları geri alınıyor..."
    & $recoverScript -InstallDir $InstallDir
}

# 2. Stop and delete Windows Service
$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne "Stopped") {
        Write-Host "$ServiceName durduruluyor..."
        Stop-Service -Name $ServiceName -Force
        $svc.WaitForStatus("Stopped", [TimeSpan]::FromSeconds(15))
    }
    Write-Host "$ServiceName hizmeti siliniyor..."
    sc.exe delete $ServiceName | Out-Null
} else {
    Write-Host "$ServiceName hizmeti zaten kurulu değil."
}

# 3. Remove binaries
if (Test-Path $InstallDir) {
    Write-Host "Program dosyaları temizleniyor: $InstallDir"
    Remove-Item -Path $InstallDir -Recurse -Force
}

# 4. Optionally purge %ProgramData%\Senkron
$dataDir = Join-Path $env:ProgramData "Senkron"
if ($PurgeData -and (Test-Path $dataDir)) {
    Write-Host "Yerel Senkron veri klasörü siliniyor: $dataDir"
    Remove-Item -Path $dataDir -Recurse -Force
}

Write-Host "Senkron.Agent güvenli biçimde kaldırıldı. Kurumsal güvenlik duvarı kuralları korundu." -ForegroundColor Green
