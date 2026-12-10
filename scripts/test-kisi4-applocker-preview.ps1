# Pure XML assertions. Runs without AppLocker and never installs a policy.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../src/Senkron.Agent/ApplicationControl/AppLockerPolicy.ps1')
$sid = 'S-1-5-21-1-2-3-1001'
$chrome = [pscustomobject]@{ PublisherName = 'O=GOOGLE LLC'; ProductName = 'GOOGLE CHROME'; BinaryName = 'CHROME.EXE' }
$edge = [pscustomobject]@{ PublisherName = 'O=MICROSOFT CORPORATION'; ProductName = 'MICROSOFT EDGE'; BinaryName = 'MSEDGE.EXE' }

function Assert-Throws([scriptblock]$operation) {
    try { & $operation | Out-Null }
    catch { return }
    throw 'Expected policy generation to reject the input.'
}

$xml = New-SenkronAppLockerPolicy $sid @($chrome, $edge, $chrome) 'AuditOnly'
$exe = $xml.SelectSingleNode('/AppLockerPolicy/RuleCollection[@Type="Exe"]')
if ($exe.EnforcementMode -ne 'AuditOnly') { throw 'Preview must be audit-only.' }
$extension = $exe.SelectSingleNode('./RuleCollectionExtensions')
if ($extension.ThresholdExtensions.Services.EnforcementMode -ne 'Enabled' -or
    $extension.RedstoneExtensions.SystemApps.Allow -ne 'Enabled') {
    throw 'Expected noninteractive enforcement with Windows system files allowed.'
}
$allow = $exe.SelectSingleNode('./FilePathRule')
if ($allow.UserOrGroupSid -ne 'S-1-1-0' -or $allow.Action -ne 'Allow' -or $allow.Conditions.FilePathCondition.Path -ne '*') {
    throw 'Unrelated executables must remain runnable.'
}

$denies = @($exe.SelectNodes('./FilePublisherRule'))
if ($denies.Count -ne 2 -or $exe.SelectNodes('./FilePathRule[@Action="Deny"]').Count -ne 0) {
    throw 'Expected exactly two publisher deny rules and no path denies.'
}
foreach ($identity in @($chrome, $edge)) {
    $rule = $denies | Where-Object { $_.Conditions.FilePublisherCondition.BinaryName -eq $identity.BinaryName }
    $condition = $rule.Conditions.FilePublisherCondition
    if (-not $rule -or $rule.UserOrGroupSid -ne $sid -or $rule.Action -ne 'Deny' -or
        $condition.PublisherName -ne $identity.PublisherName -or $condition.ProductName -ne $identity.ProductName -or
        $condition.BinaryVersionRange.LowSection -ne '0.0.0.0' -or $condition.BinaryVersionRange.HighSection -ne '*') {
        throw "Incorrect rule for $($identity.BinaryName)."
    }
}

$reordered = New-SenkronAppLockerPolicy $sid @($edge, $chrome)
if ($reordered.SelectSingleNode('/AppLockerPolicy/RuleCollection[@Type="Exe"]').EnforcementMode -ne 'Enabled') {
    throw 'Application policy must enforce the executable rules.'
}
$reorderedIds = @($reordered.SelectNodes('/AppLockerPolicy/RuleCollection[@Type="Exe"]/FilePublisherRule') |
    ForEach-Object { $_.Id } | Sort-Object)
if (Compare-Object @($denies | ForEach-Object { $_.Id } | Sort-Object) $reorderedIds) {
    throw 'Rule identifiers must be stable across policy regeneration.'
}

$appx = $xml.SelectSingleNode('/AppLockerPolicy/RuleCollection[@Type="Appx"]')
$appxAllow = $appx.SelectSingleNode('./FilePublisherRule')
if ($appx.EnforcementMode -ne 'AuditOnly' -or $appxAllow.Action -ne 'Allow' -or
    $appxAllow.UserOrGroupSid -ne 'S-1-1-0' -or $appxAllow.Conditions.FilePublisherCondition.PublisherName -ne '*') {
    throw 'Signed Windows packaged apps must remain usable.'
}

Assert-Throws { New-SenkronAppLockerPolicy 'S-1-1-0' @($chrome) }
Assert-Throws { New-SenkronAppLockerPolicy $sid @() }
Assert-Throws { New-SenkronAppLockerPolicy $sid @($chrome) 'Unknown' }
Assert-Throws { New-SenkronAppLockerPolicy $sid @([pscustomobject]@{ PublisherName = '*'; ProductName = 'GOOGLE CHROME'; BinaryName = 'CHROME.EXE' }) }
Assert-Throws { New-SenkronAppLockerPolicy $sid @([pscustomobject]@{ PublisherName = 'O=MICROSOFT CORPORATION'; ProductName = 'WINDOWS'; BinaryName = 'CMD.EXE' }) }

Write-Host 'AppLocker publisher policy XML assertions passed.'
exit 0
