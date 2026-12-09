# Run elevated. Removes only the dedicated Senkron tray task and its own files.
$ErrorActionPreference = 'Stop'
$task = Get-ScheduledTask -TaskName 'SenkronStudentTray' -ErrorAction SilentlyContinue
if ($task) {
    Stop-ScheduledTask -TaskName 'SenkronStudentTray' -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName 'SenkronStudentTray' -Confirm:$false
}
$dest = Join-Path $env:ProgramFiles 'Senkron\Tray'
if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
