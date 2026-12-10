# Non-mutating policy-generation check: does NOT change the runner's AppLocker policy.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '..\src\Senkron.Agent\ApplicationControl\Manage-AppLocker.ps1'
$exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$sid = 'S-1-5-21-111-222-333-1001'
$result = & $exe -NoProfile -NonInteractive -File $script -Action Preview -StudentSid $sid -Browsers 'chrome.exe,msedge.exe'
if ($LASTEXITCODE -ne 0) { throw 'Preview failed.' }
$xml = [xml]($result -join [Environment]::NewLine)
$col = $xml.SelectSingleNode('/AppLockerPolicy/RuleCollection[@Type="Exe"]')
if ($col.GetAttribute('EnforcementMode') -ne 'AuditOnly') { throw 'Preview must be AuditOnly.' }
$denied = @($col.SelectNodes('./FilePathRule[@Action="Deny"]'))
if ($denied.Count -ne 2) { throw 'Expected two browser deny rules.' }
foreach ($rule in $denied) {
    if ($rule.GetAttribute('UserOrGroupSid') -ne $sid) { throw 'Deny SID is not scoped.' }
}
$paths = @($denied | ForEach-Object { $_.SelectSingleNode('./Conditions/FilePathCondition').GetAttribute('Path') })
if ('*\chrome.exe' -notin $paths -or '*\msedge.exe' -notin $paths) { throw 'Wrong deny paths.' }
$allows = @($col.SelectNodes('./FilePathRule[@Action="Allow"]'))
if ($allows.Count -ne 1 -or $allows[0].SelectSingleNode('./Conditions/FilePathCondition').GetAttribute('Path') -ne '*') { throw 'Other executable access is not preserved.' }
if ($col.SelectSingleNode('./RuleCollectionExtensions/ThresholdExtensions/Services').GetAttribute('EnforcementMode') -ne 'Enabled' -or
    $col.SelectSingleNode('./RuleCollectionExtensions/RedstoneExtensions/SystemApps').GetAttribute('Allow') -ne 'Enabled') { throw 'Noninteractive enforcement and Windows system app preservation must be configured together.' }
$appx = $xml.SelectSingleNode('/AppLockerPolicy/RuleCollection[@Type="Appx"]')
if (-not $appx -or $appx.GetAttribute('EnforcementMode') -ne 'AuditOnly' -or
    $appx.SelectNodes('./FilePublisherRule[@Action="Allow" and @UserOrGroupSid="S-1-1-0"]').Count -ne 1) { throw 'Packaged apps must remain allowed.' }
# Windows PowerShell 5.1 treats native stderr as a PowerShell error with Stop.
# This negative test expects stderr and a non-zero exit, not a test failure.
$oldPreference = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    $null = & $exe -NoProfile -NonInteractive -File $script -Action Preview -StudentSid $sid -Browsers 'notepad.exe' 2>$null
    $invalidExit = $LASTEXITCODE
    $null = & $exe -NoProfile -NonInteractive -File $script -Action Preview -StudentSid 'S-1-1-0' -Browsers 'chrome.exe' 2>$null
    $invalidSidExit = $LASTEXITCODE
} finally { $ErrorActionPreference = $oldPreference }
if ($invalidExit -eq 0) { throw 'Unexpected app was accepted.' }
if ($invalidSidExit -eq 0) { throw 'Broad SID was accepted.' }
Write-Host 'AppLocker preview assertions passed. No policy was installed.'
# Expected negative subprocesses set LASTEXITCODE; explicitly return successful assertions.
exit 0
