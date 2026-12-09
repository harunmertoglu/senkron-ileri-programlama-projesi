<#
.SYNOPSIS
    Guided standalone Windows VM verification for Kişi 3's firewall policy:
    1. Verifies external internet works BEFORE restriction.
    2. Restricts outbound internet while allowing management server + DNS/DHCP.
    3. Verifies external internet (IPv4/HTTPS) is BLOCKED while management server stays REACHABLE.
    4. Reverts cleanly and verifies external internet works again and zero Senkron rules remain.
.EXAMPLE
    .\test-firewall-standalone.ps1 -AgentExe .\publish-win-x64\Senkron.Agent.exe -ManagementIp 192.168.122.1 -ManagementPort 5443
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$AgentExe,

    [Parameter(Mandatory = $true)]
    [string]$ManagementIp,

    [Parameter(Mandatory = $false)]
    [int]$ManagementPort = 5443
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Test betiği Yönetici (Administrator) olarak çalıştırılmalıdır."
}

function Test-ExternalInternet {
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $ar = $tcp.BeginConnect("1.1.1.1", 443, $null, $null)
        $ok = $ar.AsyncWaitHandle.WaitOne(3000, $false) -and $tcp.Connected
        $tcp.Close()
        return $ok
    } catch {
        return $false
    }
}

function Test-ManagementChannel {
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $ar = $tcp.BeginConnect($ManagementIp, $ManagementPort, $null, $null)
        $ok = $ar.AsyncWaitHandle.WaitOne(3000, $false) -and $tcp.Connected
        $tcp.Close()
        return $ok
    } catch {
        return $false
    }
}

Write-Host "1) Kısıtlama ÖNCESİ kontroller..." -ForegroundColor Cyan
Write-Host "   Dış internet (1.1.1.1:443)   : $(Test-ExternalInternet)"
Write-Host "   Yönetim sunucusu ($ManagementIp`:$ManagementPort) : $(Test-ManagementChannel)"

Write-Host "`n2) Senkron.Agent --test-firewall 15 saniyeliğine başlatılıyor..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $AgentExe -ArgumentList "--test-firewall --server-ip $ManagementIp --port $ManagementPort --duration 15" -PassThru -NoNewWindow

Start-Sleep -Seconds 3

Write-Host "`n3) Kısıtlama AKTİFKEN kontroller..." -ForegroundColor Yellow
$extDuring = Test-ExternalInternet
$mgmtDuring = Test-ManagementChannel
Write-Host "   Dış internet (Beklenen: False)     : $extDuring"
Write-Host "   Yönetim sunucusu (Beklenen: True)  : $mgmtDuring"

$proc.WaitForExit()

Write-Host "`n4) Geri alma SONRASI kontroller..." -ForegroundColor Cyan
Start-Sleep -Seconds 2
$extAfter = Test-ExternalInternet
$remainingRules = Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.Group -eq "Senkron" -or $_.DisplayName -like "Senkron_Allow_*" }
Write-Host "   Dış internet (Beklenen: True)      : $extAfter"
Write-Host "   Kalan Senkron kuralları (Bekl: 0)  : $(@($remainingRules).Count)"

if ((-not $extDuring) -and $mgmtDuring -and $extAfter -and (@($remainingRules).Count -eq 0)) {
    Write-Host "`n[BAŞARILI] Tüm internet kısıtlama ve geri alma testleri geçti!" -ForegroundColor Green
} else {
    Write-Host "`n[DİKKAT] Beklenmeyen test sonucu! Gerekirse .\recover-agent.ps1 çalıştırın." -ForegroundColor Red
    exit 1
}
