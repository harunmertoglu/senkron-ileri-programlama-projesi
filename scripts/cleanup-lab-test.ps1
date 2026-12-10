<#
.SYNOPSIS
    Safely cleans up everything installed during Wi-Fi / Hotspot testing on either a
    Student laptop (reverts firewall, removes SenkronAgent + Senkron.Tray + %ProgramData%\Senkron)
    or a Teacher laptop (removes inbound TCP 5443 firewall rule).
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\scripts\cleanup-lab-test.ps1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [int]$Port = 5443
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu temizlik betigi Yonetici (Administrator) PowerShell ile calistirilmalidir."
}

Write-Host "======================================================" -ForegroundColor Cyan
Write-Host "  SENKRON - Test Sonrasi Guvenli Temizlik             " -ForegroundColor Cyan
Write-Host "======================================================" -ForegroundColor Cyan

# 1. Stop any running Senkron.Tray process
$trayProcs = Get-Process -Name "Senkron.Tray" -ErrorAction SilentlyContinue
if ($trayProcs) {
    Write-Host "Senkron.Tray kapatiliyor..." -ForegroundColor Yellow
    $trayProcs | Stop-Process -Force -ErrorAction SilentlyContinue
}

# 2. Remove Tray scheduled task & files if present
$uninstallTray = Join-Path $PSScriptRoot "uninstall-kisi4-tray.ps1"
if (Test-Path $uninstallTray) {
    & $uninstallTray
}

# 3. Revert policies & uninstall SenkronAgent service + purge %ProgramData%\Senkron
$hasAgent = (Get-Service -Name "SenkronAgent" -ErrorAction SilentlyContinue) -or
            (Test-Path "C:\Program Files\Senkron\Agent") -or
            (Test-Path (Join-Path $env:ProgramData "Senkron"))
if ($hasAgent) {
    $uninstallAgent = Join-Path $PSScriptRoot "uninstall-agent.ps1"
    if (Test-Path $uninstallAgent) {
        & $uninstallAgent -PurgeData
    }
} else {
    Write-Host "Bu bilgisayarda kurulu SenkronAgent bulunmadi." -ForegroundColor DarkGray
}

# 4. Remove teacher inbound firewall rule if present
$fwRuleName = "Senkron Management Server $Port"
$teacherRule = Get-NetFirewallRule -DisplayName $fwRuleName -ErrorAction SilentlyContinue
if ($teacherRule) {
    Remove-NetFirewallRule -DisplayName $fwRuleName
    Write-Host "Ogretmen guvenlik duvari kurali kaldirildi: $fwRuleName" -ForegroundColor Green
}

Write-Host "`nTemizlik tamamlandi. Bilgisayariniz test oncesi haline donduruldu." -ForegroundColor Green
