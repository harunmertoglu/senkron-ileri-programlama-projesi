# Run elevated, only on an authorized lab VM after publishing the Tray.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$StudentAccount,
    [Parameter(Mandatory)][string]$PublishedTrayDirectory
)
$ErrorActionPreference = 'Stop'
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Administrator required.' }
$user = Get-LocalUser -Name $StudentAccount
if (-not $user.Enabled) { throw 'Student account must be enabled.' }
if (@(Get-LocalGroupMember -SID 'S-1-5-32-544' | Where-Object { $_.SID -eq $user.SID }).Count -gt 0) { throw 'Use a standard local student account.' }
$src = (Resolve-Path -LiteralPath $PublishedTrayDirectory).Path
if (-not (Test-Path (Join-Path $src 'Senkron.Tray.exe'))) { throw 'Publish Senkron.Tray first.' }
$dest = Join-Path $env:ProgramFiles 'Senkron\Tray'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Copy-Item -Path "$src\*" -Destination $dest -Recurse -Force
$account = "$env:COMPUTERNAME\$($user.Name)"
$action = New-ScheduledTaskAction -Execute (Join-Path $dest 'Senkron.Tray.exe')
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $account
$taskPrincipal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
# Default task settings never start on battery; laptops would silently get no tray.
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
Register-ScheduledTask -TaskName 'SenkronStudentTray' -Action $action -Trigger $trigger -Principal $taskPrincipal -Settings $settings -Force | Out-Null
Write-Host "Tray registered for $account. Sign out/in to start. Student SID: $($user.SID.Value)"
