<#
.SYNOPSIS
    Standalone local administrator recovery script (works without management server).
    Reverts ONLY Senkron firewall rules, restores saved outbound firewall defaults and
    removes ONLY Senkron launch blocks (IFEO entries marked SenkronBlocked=1).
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

    # Remove ONLY launch blocks written by Senkron, in the 64-bit and 32-bit registry views
    $ifeoPath = "SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options"
    $views = @([Microsoft.Win32.RegistryView]::Registry64)
    if ([Environment]::Is64BitOperatingSystem) { $views += [Microsoft.Win32.RegistryView]::Registry32 }
    foreach ($view in $views) {
        $hklm = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, $view)
        try {
            $ifeo = $hklm.OpenSubKey($ifeoPath, $true)
            if ($null -eq $ifeo) { continue }
            foreach ($exe in $ifeo.GetSubKeyNames()) {
                $key = $ifeo.OpenSubKey($exe, $true)
                if ($null -eq $key) { continue }
                $owned = $key.GetValue("SenkronBlocked") -eq 1
                $created = $key.GetValue("SenkronCreatedKey") -eq 1
                if ($owned) {
                    foreach ($value in @("Debugger", "SenkronBlocked", "SenkronCreatedKey")) {
                        $key.DeleteValue($value, $false)
                    }
                }
                $empty = $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0
                $key.Close()
                if ($owned) {
                    if ($created -and $empty) { $ifeo.DeleteSubKey($exe, $false) }
                    Write-Host "Uygulama acilis engeli kaldirildi: $exe ($view)"
                }
            }
            $ifeo.Close()
        } finally {
            $hklm.Close()
        }
    }
}

Write-Host "Yerel kurtarma tamamlandı." -ForegroundColor Green
