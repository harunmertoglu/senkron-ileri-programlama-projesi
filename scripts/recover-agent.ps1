<#
.SYNOPSIS
    Standalone local administrator recovery script (works without management server).
    Reverts ONLY Senkron firewall rules and restores saved outbound firewall defaults.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$InstallDir = "C:\Program Files\Senkron\Agent"
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Bu kurtarma betiği Yönetici (Administrator) olarak çalıştırılmalıdır."
}

$exePath = Join-Path $InstallDir "Senkron.Agent.exe"
$agentRecovered = $false

if (Test-Path $exePath) {
    Write-Host "Senkron.Agent --recover çalıştırılıyor..."
    & $exePath --recover
    if ($LASTEXITCODE -eq 0) {
        $agentRecovered = $true
    } else {
        Write-Warning "Senkron.Agent --recover hata döndürdü ($LASTEXITCODE); saf PowerShell kurtarma uygulanacak."
    }
}

if (-not $agentRecovered) {
    Write-Host "Saf PowerShell acil kurtarma çalıştırılıyor..."

    $baselinePath = Join-Path (Join-Path $env:ProgramData "Senkron") "firewall-baseline.json"
    $fwPolicy = New-Object -ComObject HNetCfg.FwPolicy2

    if (Test-Path $baselinePath) {
        $baseline = Get-Content -Path $baselinePath -Raw | ConvertFrom-Json
        foreach ($p in $baseline.Profiles) {
            $fwPolicy.FirewallEnabled($p.Profile) = [bool]$p.FirewallEnabled
            $fwPolicy.DefaultOutboundAction($p.Profile) = [int]$p.DefaultOutboundAction
        }
        Write-Host "Kaydedilmiş güvenlik duvarı başlangıç durumu geri yüklendi."
    } else {
        # Fallback: set DefaultOutboundAction = Allow (1) on Domain(1), Private(2), Public(4) without disabling Firewall
        foreach ($prof in @(1, 2, 4)) {
            $fwPolicy.DefaultOutboundAction($prof) = 1
        }
        Write-Host "Başlangıç dosyası bulunamadı; giden varsayılan eylem Allow olarak ayarlandı."
    }

    # Remove ONLY rules belonging to Senkron
    $toRemove = @()
    foreach ($rule in $fwPolicy.Rules) {
        if ($rule.Grouping -eq "Senkron" -or ($rule.Name -and $rule.Name.StartsWith("Senkron_Allow_"))) {
            $toRemove += $rule.Name
        }
    }

    foreach ($name in ($toRemove | Select-Object -Unique)) {
        $fwPolicy.Rules.Remove($name)
        Write-Host "Kural kaldırıldı: $name"
    }

    if (Test-Path $baselinePath) {
        Remove-Item -Path $baselinePath -Force
    }
}

Write-Host "Yerel kurtarma tamamlandı." -ForegroundColor Green
