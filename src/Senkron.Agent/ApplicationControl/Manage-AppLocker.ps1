# Windows PowerShell 5.1. Only for an authorized, isolated lab VM.
[CmdletBinding()]
param(
    [ValidateSet('Apply','Clear','Check','Preview')][string]$Action = 'Check',
    [string]$DataDirectory,
    [string]$StudentSid,
    [string]$Browsers = 'none'
)
$ErrorActionPreference = 'Stop'

function New-Policy([string]$sid, [string[]]$apps, [string]$enforcement = 'Enabled') {
    if ($sid -notmatch '^S-1-5-21-\d+-\d+-\d+-\d+$') { throw 'A specific local student account SID is required.' }
    if ($apps.Count -eq 0 -or @($apps | Where-Object { $_ -notin @('chrome.exe','msedge.exe') }).Count -ne 0) { throw 'Unsupported browser list.' }
    $xml = [xml]'<AppLockerPolicy Version="1"><RuleCollection Type="Exe" EnforcementMode="Enabled"/></AppLockerPolicy>'
    $collection = $xml.AppLockerPolicy.RuleCollection
    $collection.SetAttribute('EnforcementMode',$enforcement)
    function Add-PathRule($id, $name, $user, $action, $path) {
        $rule = $xml.CreateElement('FilePathRule')
        $rule.SetAttribute('Id',$id)
        $rule.SetAttribute('Name',$name)
        $rule.SetAttribute('Description','Senkron dedicated VM rule')
        $rule.SetAttribute('UserOrGroupSid',$user)
        $rule.SetAttribute('Action',$action)
        $conditions = $xml.CreateElement('Conditions')
        $condition = $xml.CreateElement('FilePathCondition')
        $condition.SetAttribute('Path',$path)
        [void]$conditions.AppendChild($condition)
        [void]$rule.AppendChild($conditions)
        [void]$collection.AppendChild($rule)
    }
    Add-PathRule '78d1680a-5c95-45d7-bc53-b1ed1f001000' 'Senkron allow existing executable use' 'S-1-1-0' 'Allow' '*'
    foreach ($app in ($apps | Sort-Object -Unique)) {
        $id = if ($app -eq 'chrome.exe') {'78d1680a-5c95-45d7-bc53-b1ed1f001001'} else {'78d1680a-5c95-45d7-bc53-b1ed1f001002'}
        Add-PathRule $id ("Senkron deny " + $app) $sid 'Deny' ('*\' + $app)
    }
    # Include noninteractive launches from the same student account. Preserve Windows system code.
    # Both extension sections are required by Microsoft's AppLocker XML format.
    $extensions = [xml]'<RuleCollectionExtensions><ThresholdExtensions><Services EnforcementMode="Enabled"/></ThresholdExtensions><RedstoneExtensions><SystemApps Allow="Enabled"/></RedstoneExtensions></RuleCollectionExtensions>'
    [void]$collection.AppendChild($xml.ImportNode($extensions.DocumentElement,$true))
    # EXE enforcement also requires an Appx collection. Preserve existing signed packaged-app use.
    $appx = [xml]'<RuleCollection Type="Appx" EnforcementMode="Enabled"><FilePublisherRule Id="78d1680a-5c95-45d7-bc53-b1ed1f001003" Name="Senkron preserve signed packaged apps" Description="Senkron dedicated VM rule" UserOrGroupSid="S-1-1-0" Action="Allow"><Conditions><FilePublisherCondition PublisherName="*" ProductName="*" BinaryName="*"><BinaryVersionRange LowSection="0.0.0.0" HighSection="*"/></FilePublisherCondition></Conditions></FilePublisherRule></RuleCollection>'
    $appx.DocumentElement.SetAttribute('EnforcementMode',$enforcement)
    [void]$xml.AppLockerPolicy.AppendChild($xml.ImportNode($appx.DocumentElement,$true))
    return $xml
}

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
    } finally { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
}
function Current-Local { return [xml](Get-AppLockerPolicy -Local -Xml) }
function Current-Effective { return [xml](Get-AppLockerPolicy -Effective -Xml) }
# Effective policy may lag the local write. Retry reads, never change additional rules.
function Wait-Verified([xml]$expected) {
    $target = Get-Fingerprint $expected
    for ($attempt = 0; $attempt -lt 15; $attempt++) {
        $local = Current-Local
        $effective = Current-Effective
        if ((Get-Fingerprint $local) -ceq $target -and (Get-Fingerprint $effective) -ceq $target) { return }
        Start-Sleep -Seconds 1
    }
    # Diagnostics for the disposable test runner; no credentials are included in these policies.
    if ($env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted') {
        Write-Host ("Expected XML: " + $expected.OuterXml)
        Write-Host ("Local XML: " + $local.OuterXml)
        Write-Host ("Effective XML: " + $effective.OuterXml)
    }
    throw 'Effective policy differs from desired policy after verification retries.'
}
function Assert-LocalAccount {
    $account = Get-CimInstance Win32_UserAccount -Filter "LocalAccount = TRUE AND SID = '$StudentSid'"
    if (-not $account -or $account.Disabled) { throw 'Enabled local student account required.' }
    $adminGroup = Get-LocalGroup -SID 'S-1-5-32-544'
    if (@(Get-LocalGroupMember -Group $adminGroup | Where-Object { $_.SID.Value -eq $StudentSid }).Count -ne 0) { throw 'Student account must not be an administrator.' }
    if ((Get-CimInstance Win32_ComputerSystem).PartOfDomain) { throw 'Domain-joined device not supported by isolated prototype.' }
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
        if ((Get-Fingerprint (Current-Local)) -cne (Get-Fingerprint $baseline)) { throw 'Rollback verification failed; journal retained.' }
    } elseif ((Get-Fingerprint $current) -cne (Get-Fingerprint $baseline)) {
        throw 'Local policy changed externally; no overwrite. Administrator must review journal.'
    }
    Remove-Item -LiteralPath $journalPath -Force
}
try {
    $apps = @($Browsers.ToLowerInvariant().Split(',') | Where-Object { $_ -ne 'none' })
    if ($Action -eq 'Preview') { (New-Policy $StudentSid $apps 'AuditOnly').OuterXml; exit 0 }
    if (-not $DataDirectory -or -not (Test-Path -LiteralPath $DataDirectory -PathType Container)) { throw 'Protected agent data directory required.' }
    $journalPath = Join-Path $DataDirectory 'applocker-journal.json'
    if ($Action -eq 'Clear' -and -not (Test-Path -LiteralPath $journalPath)) { 'No Senkron AppLocker journal.'; exit 0 }
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Administrator required.' }
    Assert-ProtectedDirectory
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
                if ((Get-Fingerprint (Current-Local)) -cne (Get-Fingerprint $owned) -or (Get-Fingerprint (Current-Effective)) -cne (Get-Fingerprint $owned)) { throw 'Active policy verification failed.' }
            } else { Assert-Clean (Current-Local); Assert-Clean (Current-Effective) }
            'AppLocker prerequisites verified.'; exit 0
        }
        $policy = New-Policy $StudentSid $apps
        if (Test-Path -LiteralPath $journalPath) {
            $journal = Get-Content -LiteralPath $journalPath -Raw | ConvertFrom-Json
            if ((Get-Fingerprint ([xml]$journal.Applied)) -ceq (Get-Fingerprint $policy) -and
                (Get-Fingerprint (Current-Local)) -ceq (Get-Fingerprint $policy) -and
                (Get-Fingerprint (Current-Effective)) -ceq (Get-Fingerprint $policy)) {
                'AppLocker policy already active.'; exit 0
            }
            Restore-Owned
        }
        $baseline = Current-Local
        Assert-Clean $baseline
        Assert-Clean (Current-Effective)
        # Durable journal BEFORE mutation. Never overwrite unrelated policy on rollback.
        $json = @{ Baseline = $baseline.OuterXml; Applied = $policy.OuterXml } | ConvertTo-Json -Compress
        $journalTmp = $journalPath + '.tmp'
        [IO.File]::WriteAllText($journalTmp,$json)
        Move-Item -LiteralPath $journalTmp -Destination $journalPath -Force
        try {
            Set-Local $policy
            Wait-Verified $policy
        } catch {
            try { Restore-Owned } catch { Write-Warning 'Rollback could not be verified; journal retained.' }
            throw
        }
        'AppLocker policy read-back verified for the specified lab account.'
    } finally {
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
} catch {
    Write-Error -ErrorAction Continue $_
    exit 1
}
