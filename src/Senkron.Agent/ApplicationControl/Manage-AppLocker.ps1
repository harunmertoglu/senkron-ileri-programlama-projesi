# Windows PowerShell 5.1. Only for an authorized, isolated lab VM.
[CmdletBinding()]
param(
    [ValidateSet('Apply','Clear','Check','Preview')][string]$Action = 'Check',
    [string]$DataDirectory,
    [string]$StudentSid,
    [string]$Browsers = 'none'
)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'AppLockerPolicy.ps1')
$policyEventLog = 'Microsoft-Windows-AppLocker/EXE and DLL'

# Strict comparison: unknown extensions/rules or enforcement changes cause refusal.
function Get-Fingerprint([xml]$xml) {
    $items = @()
    foreach ($col in $xml.SelectNodes('/AppLockerPolicy/RuleCollection')) {
        $children = @($col.SelectNodes('./*'))
        if ($children.Count -eq 0 -and $col.EnforcementMode -in @('','NotConfigured')) { continue }
        $items += ('collection:' + $col.Type + ':' + $col.EnforcementMode)
        foreach ($child in $children) {
            if ($child.LocalName -eq 'FilePathRule' -and $child.SelectNodes('./*').Count -eq 1 -and $child.SelectNodes('./Conditions/*').Count -eq 1 -and $child.SelectSingleNode('./Conditions/FilePathCondition')) {
                $items += ('path:' + $child.Id + ':' + $child.GetAttribute('Name') + ':' + $child.GetAttribute('Description') + ':' + $child.UserOrGroupSid + ':' + $child.Action + ':' + $child.Conditions.FilePathCondition.Path)
            } elseif ($child.LocalName -eq 'FilePublisherRule' -and $child.SelectNodes('./*').Count -eq 1 -and $child.SelectNodes('./Conditions/*').Count -eq 1 -and $child.SelectSingleNode('./Conditions/FilePublisherCondition/BinaryVersionRange')) {
                $condition = $child.SelectSingleNode('./Conditions/FilePublisherCondition')
                $version = $condition.SelectSingleNode('./BinaryVersionRange')
                $items += ('publisher:' + $child.Id + ':' + $child.GetAttribute('Name') + ':' + $child.GetAttribute('Description') + ':' + $child.UserOrGroupSid + ':' + $child.Action + ':' + $condition.PublisherName + ':' + $condition.ProductName + ':' + $condition.BinaryName + ':' + $version.LowSection + ':' + $version.HighSection)
            } else { $items += $child.OuterXml }
        }
    }
    foreach ($extra in $xml.SelectNodes('/AppLockerPolicy/*[not(self::RuleCollection)]')) { $items += $extra.OuterXml }
    return (($items | Sort-Object) -join ';')
}
function Assert-Clean([xml]$xml) {
    if ((Get-Fingerprint $xml) -ne '') { throw 'Existing AppLocker policy detected; no changes allowed.' }
}
function Set-Local([xml]$xml) {
    $tmp = Join-Path $DataDirectory ('applocker-write-' + [guid]::NewGuid() + '.xml')
    try {
        $xml.Save($tmp)
        Set-AppLockerPolicy -XMLPolicy $tmp
        # Scope the documented Group Policy refresh to this standalone computer.
        & (Join-Path $env:SystemRoot 'System32\gpupdate.exe') /target:computer /force /wait:20 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Local computer policy refresh failed ($LASTEXITCODE)." }

        # Windows uses this registered task to convert GP rules into driver policy.
        $converter = Get-ScheduledTask -TaskPath '\Microsoft\Windows\AppID\' -TaskName 'PolicyConverter' -ErrorAction SilentlyContinue
        if ($converter -and $converter.State -eq 'Ready') {
            Start-ScheduledTask -InputObject $converter
        }
    } finally { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
}
function Current-Local { return [xml](Get-AppLockerPolicy -Local -Xml) }
function Current-Effective { return [xml](Get-AppLockerPolicy -Effective -Xml) }
function Get-LastPolicyEventId {
    try { return (Get-WinEvent -LogName $policyEventLog -MaxEvents 1 -ErrorAction Stop).RecordId }
    catch {
        if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw }
        return 0
    }
}

function Wait-Verified([xml]$expected, [long]$afterEvent = -1) {
    $target = Get-Fingerprint $expected
    for ($attempt = 0; $attempt -lt 15; $attempt++) {
        $local = Get-Fingerprint (Current-Local)
        $effective = Get-Fingerprint (Current-Effective)
        if ($local -ceq $target -and $effective -ceq $target) {
            if ($afterEvent -lt 0) { return }

            $event = Get-WinEvent -LogName $policyEventLog -FilterXPath (
                "*[System[(EventID=8000 or EventID=8001) and EventRecordID>$afterEvent]]") -MaxEvents 1 -ErrorAction SilentlyContinue
            if ($event.Id -eq 8000) { throw 'Windows could not convert the AppLocker policy (event 8000).' }
            if ($event.Id -eq 8001) { return }
        }
        Start-Sleep -Seconds 1
    }
    if ($local -cne $target -or $effective -cne $target) {
        throw 'Local and effective AppLocker XML do not match the expected policy.'
    }
    throw 'AppLocker XML matches, but Windows did not confirm application (event 8001).'
}

function Assert-TargetDecisions([object[]]$targets) {
    $paths = @($targets | ForEach-Object { $_.Path })
    $decisions = @(Get-AppLockerPolicy -Effective | Test-AppLockerPolicy -Path $paths -User $StudentSid)
    if ($decisions.Count -ne $paths.Count -or @($decisions | Where-Object { $_.PolicyDecision -ne 'Denied' }).Count) {
        throw 'Effective AppLocker rules do not deny all selected browser installations.'
    }
}

function Save-Journal([object]$journal) {
    $temp = $journalPath + '.tmp'
    [IO.File]::WriteAllText($temp, ($journal | ConvertTo-Json -Compress))
    Move-Item -LiteralPath $temp -Destination $journalPath -Force
}

function Assert-LocalAccount {
    $account = Get-CimInstance Win32_UserAccount -Filter "LocalAccount = TRUE AND SID = '$StudentSid'"
    if (-not $account -or $account.Disabled) { throw 'Enabled local student account required.' }
    $adminGroup = Get-LocalGroup -SID 'S-1-5-32-544'
    if (@(Get-LocalGroupMember -Group $adminGroup | Where-Object { $_.SID.Value -eq $StudentSid }).Count -ne 0) { throw 'Student account must not be an administrator.' }
}
function Assert-ProtectedDirectory {
    $acl = Get-Acl -LiteralPath $DataDirectory
    $trusted = @('S-1-5-18','S-1-5-32-544')
    $owner = $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value
    if ($owner -notin $trusted) { throw 'Agent data directory must be owned by SYSTEM or Administrators.' }
    if (-not $acl.AreAccessRulesProtected) { throw 'Agent data ACL inheritance must be disabled.' }
    foreach ($ace in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if ($ace.AccessControlType -eq 'Allow' -and $ace.IdentityReference.Value -notin $trusted) {
            throw 'Agent data directory grants access to an unexpected principal.'
        }
    }
}
function Restore-Owned {
    if (-not (Test-Path -LiteralPath $journalPath)) { return }
    $journal = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
    $baseline = [xml]$journal.Baseline
    $owned = [xml]$journal.Applied
    Assert-Clean $baseline
    $current = Current-Local
    if ((Get-Fingerprint $current) -ceq (Get-Fingerprint $owned)) {
        Set-Local $baseline
    } elseif ((Get-Fingerprint $current) -cne (Get-Fingerprint $baseline)) {
        throw 'Local policy changed externally; no overwrite. Administrator must review journal.'
    }
    Wait-Verified $baseline
    Remove-Item -LiteralPath $journalPath -Force
}
try {
    $apps = @($Browsers.ToLowerInvariant().Split(',') | Where-Object { $_ -ne 'none' })
    if ($Action -eq 'Preview') {
        Import-Module AppLocker -ErrorAction Stop
        $targets = @(Get-SenkronBrowserTargets $apps)
        $identities = @(Get-SenkronPublisherIdentities $StudentSid $targets)
        (New-SenkronAppLockerPolicy $StudentSid $identities 'AuditOnly').OuterXml
        exit 0
    }
    if (-not $DataDirectory -or -not (Test-Path -LiteralPath $DataDirectory -PathType Container)) { throw 'Protected agent data directory required.' }
    $journalPath = Join-Path $DataDirectory 'applocker-journal.json'
    if ($Action -eq 'Clear' -and -not (Test-Path -LiteralPath $journalPath)) { 'No Senkron AppLocker journal.'; exit 0 }
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Administrator required.' }
    Assert-ProtectedDirectory
    if ((Get-CimInstance Win32_ComputerSystem).PartOfDomain) {
        throw 'Domain-joined device not supported by isolated prototype.'
    }
    Import-Module AppLocker -ErrorAction Stop
    $mutex = New-Object Threading.Mutex($false, 'Global\Senkron.AppLocker.v1')
    $locked = $false
    try {
        try { $locked = $mutex.WaitOne(10000) } catch [Threading.AbandonedMutexException] { $locked = $true }
        if (-not $locked) { throw 'AppLocker operation already in progress.' }
        if ($Action -eq 'Clear') { Restore-Owned; 'Senkron AppLocker rules removed.'; exit 0 }
        if ($StudentSid -notmatch '^S-1-5-21-\d+-\d+-\d+-\d+$') { throw 'Specific local student SID required.' }
        Assert-LocalAccount
        if ((Get-Service AppIDSvc).Status -ne 'Running') { throw 'Application Identity service is not running.' }
        if ($Action -eq 'Check') {
            if (Test-Path -LiteralPath $journalPath) {
                $journal = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
                $owned = [xml]$journal.Applied
                if (-not $journal.Verified) { throw 'AppLocker journal requires policy recovery or reapplication.' }
                if ((Get-Fingerprint (Current-Local)) -cne (Get-Fingerprint $owned) -or (Get-Fingerprint (Current-Effective)) -cne (Get-Fingerprint $owned)) { throw 'Active policy verification failed.' }
            } else { Assert-Clean (Current-Local); Assert-Clean (Current-Effective) }
            'AppLocker prerequisites verified.'; exit 0
        }
        $targets = @(Get-SenkronBrowserTargets $apps)
        $identities = @(Get-SenkronPublisherIdentities $StudentSid $targets)
        $policy = New-SenkronAppLockerPolicy $StudentSid $identities
        if (Test-Path -LiteralPath $journalPath) {
            $journal = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
            if ($journal.Verified -and (Get-Fingerprint ([xml]$journal.Applied)) -ceq (Get-Fingerprint $policy) -and
                (Get-Fingerprint (Current-Local)) -ceq (Get-Fingerprint $policy) -and
                (Get-Fingerprint (Current-Effective)) -ceq (Get-Fingerprint $policy)) {
                Assert-TargetDecisions $targets
                'AppLocker policy already active and browser decisions verified.'
                exit 0
            }
            Restore-Owned
        }
        $baseline = Current-Local
        Assert-Clean $baseline
        Assert-Clean (Current-Effective)
        # Durable journal BEFORE mutation. Never overwrite unrelated policy on rollback.
        $journal = @{ Baseline = $baseline.OuterXml; Applied = $policy.OuterXml; Verified = $false }
        $checkpoint = Get-LastPolicyEventId
        Save-Journal $journal
        try {
            Set-Local $policy
            Wait-Verified $policy $checkpoint
            Assert-TargetDecisions $targets
            $journal.Verified = $true
            Save-Journal $journal
        } catch {
            try { Restore-Owned } catch { Write-Warning 'Rollback could not be verified; journal retained.' }
            throw
        }
        'Windows reported AppLocker policy application (8001); selected browser decisions are Denied.'
    } finally {
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
} catch {
    Write-Error -ErrorAction Continue $_
    exit 1
}
