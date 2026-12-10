# Provisioned, disposable Windows runner/VM only. The test changes local AppLocker policy.
[CmdletBinding()]
param([switch]$IsolatedVm)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'This live AppLocker test requires Windows.' }
if (-not $IsolatedVm -and ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted')) {
    throw 'Run only on a disposable Windows VM (-IsolatedVm) or GitHub-hosted Windows runner.'
}
Import-Module AppLocker -ErrorAction Stop
$applicationControl = Join-Path $PSScriptRoot '..\src\Senkron.Agent\ApplicationControl'
. (Join-Path $applicationControl 'AppLockerPolicy.ps1')
$manage = Join-Path $applicationControl 'Manage-AppLocker.ps1'
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$root = Join-Path $env:ProgramData ('SenkronCi-' + [guid]::NewGuid().ToString('N'))
$data = Join-Path $root 'data'
$results = Join-Path $root 'results'
$worker = Join-Path $root 'probe.ps1'
$log = 'Microsoft-Windows-AppLocker/EXE and DLL'
$browserNames = @('chrome.exe', 'msedge.exe')
$name = 'skci' + [guid]::NewGuid().ToString('N').Substring(0,10)
$created = $false
$serviceWasRunning = (Get-Service AppIDSvc).Status -eq 'Running'
$restoreConverterDisabled = $false
$converterPath = '\Microsoft\Windows\AppID\'

function Initialize-TestAppLocker {
    if (-not $serviceWasRunning) { Start-Service AppIDSvc }

    # Hosted images may ship the registered converter disabled and the filter unloaded.
    $converter = Get-ScheduledTask -TaskPath $converterPath -TaskName 'PolicyConverter' -ErrorAction SilentlyContinue
    if ($converter -and $converter.State -eq 'Disabled') {
        try {
            Enable-ScheduledTask -InputObject $converter -ErrorAction Stop | Out-Null
            $script:restoreConverterDisabled = $true
            Write-Host 'Enabled the Windows AppLocker PolicyConverter task on the disposable test machine.'
        } catch { Write-Warning $_.Exception.Message }
    }

    $identityTool = Join-Path $env:SystemRoot 'System32\appidtel.exe'
    if (Test-Path -LiteralPath $identityTool) {
        & $identityTool start | Out-Host
        if ($LASTEXITCODE -ne 0) { Write-Warning "Application Identity initialization returned $LASTEXITCODE." }
    }
}

function Invoke-Manage([string]$action) {
    & $ps -NoProfile -NonInteractive -File $manage -Action $action -DataDirectory $data -StudentSid $sid -Browsers ($browserNames -join ',')
    if ($LASTEXITCODE -ne 0) { throw "Manage-AppLocker $action failed." }
}

function Invoke-LaunchTest([string]$target, [string]$expected) {
    $resultPath = Join-Path $results ([guid]::NewGuid().ToString('N') + '.json')
    $start = Get-Date
    $arguments = "-NoProfile -NonInteractive -File `"$worker`" -Target `"$target`" -ResultPath `"$resultPath`" -ExpectedSid `"$sid`""
    Start-Process -FilePath $ps -ArgumentList $arguments -WorkingDirectory $root -Credential $cred -LoadUserProfile

    # Inspect the result written by the student process. Its exit code is not read through the
    # elevated caller's process object, which is unreliable across user accounts on some runners.
    $deadline = $start.AddSeconds(30)
    while (-not (Test-Path -LiteralPath $resultPath)) {
        if ((Get-Date) -ge $deadline) { throw "Student probe did not report a result: $target" }
        Start-Sleep -Milliseconds 250
    }
    $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
    if ($result.Sid -ne $sid -or $result.Outcome -ne $expected) {
        throw "Expected $expected for $target under the student SID, got $($result.Outcome). $($result.Detail)"
    }
    if ($expected -eq 'Blocked') {
        $name = [IO.Path]::GetFileName($target)
        $seen = $false
        for ($attempt = 0; $attempt -lt 10 -and -not $seen; $attempt++) {
            foreach ($event in (Get-WinEvent -FilterHashtable @{ LogName = $log; Id = 8004; StartTime = $start } -ErrorAction SilentlyContinue)) {
                $eventXml = [xml]$event.ToXml()
                $fields = $eventXml.SelectNodes("//*[local-name()='TargetUser' or local-name()='FilePath' or local-name()='FullFilePath']")
                if ($sid -in $fields.InnerText -and @($fields | Where-Object { $_.InnerText -like "*\$name" }).Count) {
                    $seen = $true
                    break
                }
            }
            if (-not $seen) { Start-Sleep -Milliseconds 500 }
        }
        if (-not $seen) { throw "No AppLocker event 8004 for $name under the student SID." }
    }
    Write-Host "Actual student launch $expected : $target"
}

try {
    if ((Get-CimInstance Win32_ComputerSystem).PartOfDomain) { throw 'Use a non-domain test VM.' }
    foreach ($xml in @([xml](Get-AppLockerPolicy -Local -Xml), [xml](Get-AppLockerPolicy -Effective -Xml))) {
        if ($xml.SelectNodes('/AppLockerPolicy/RuleCollection[* or @EnforcementMode="Enabled" or @EnforcementMode="AuditOnly"]').Count -ne 0) {
            throw 'Existing policy detected. The test requires an empty policy.'
        }
    }
    $targets = @(Get-SenkronBrowserTargets $browserNames)
    $terminal = Join-Path $env:SystemRoot 'System32\cmd.exe'

    $password = ConvertTo-SecureString ('Aa!9' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
    $user = New-LocalUser -Name $name -Password $password -Description 'Temporary Senkron standard test account'
    $created = $true
    $sid = $user.SID.Value
    if ($sid -notin (Get-LocalGroupMember -SID 'S-1-5-32-545').SID.Value) {
        Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $user
    }
    $cred = New-Object Management.Automation.PSCredential("$env:COMPUTERNAME\$name", $password)
    New-Item -ItemType Directory -Path $data, $results -Force | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'test-kisi4-applocker-worker.ps1') $worker
    & icacls $root /grant:r "*${sid}:(OI)(CI)RX" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot grant access to the test program.' }
    & icacls $data /setowner '*S-1-5-32-544' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set journal directory owner.' }
    & icacls $data /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' /grant:r '*S-1-5-32-544:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot protect the journal directory.' }
    & icacls $results /grant:r "*${sid}:(OI)(CI)M" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot grant test results access.' }

    Invoke-LaunchTest $terminal 'Allowed'
    foreach ($target in $targets) { Invoke-LaunchTest $target.Path 'Allowed' }
    Initialize-TestAppLocker
    Invoke-Manage 'Check'
    Invoke-Manage 'Apply'
    Invoke-Manage 'Apply' # Reapplying the current rules must be idempotent.
    foreach ($target in $targets) { Invoke-LaunchTest $target.Path 'Blocked' }
    Invoke-LaunchTest $terminal 'Allowed'

    Invoke-Manage 'Clear'
    foreach ($target in $targets) { Invoke-LaunchTest $target.Path 'Allowed' }
    if (Test-Path (Join-Path $data 'applocker-journal.json')) { throw 'Recovery journal remains after verified rollback.' }
    Write-Host 'LIVE APPLOCKER: browsers blocked; terminal allowed; browser launch restored.'
} catch {
    Write-Host 'Application Identity services and AppLocker policy converter diagnostics:'
    foreach ($serviceName in @('AppIDSvc', 'AppID', 'AppLockerFltr')) { & sc.exe query $serviceName | Out-Host }
    Get-ScheduledTask -TaskPath '\Microsoft\Windows\AppID\' -ErrorAction SilentlyContinue |
        Select-Object TaskName, State | Format-Table | Out-Host
    Get-WinEvent -ListLog $log -ErrorAction SilentlyContinue |
        Select-Object LogName, IsEnabled, RecordCount | Format-List | Out-Host
    Write-Host 'AppLocker EXE/DLL event diagnostics:'
    Get-WinEvent -LogName $log -MaxEvents 15 -ErrorAction SilentlyContinue |
        Select-Object TimeCreated, Id, Message | Format-List | Out-Host
    throw
} finally {
    if (Test-Path (Join-Path $data 'applocker-journal.json')) { Invoke-Manage 'Clear' }
    if ($restoreConverterDisabled) {
        Disable-ScheduledTask -TaskPath $converterPath -TaskName 'PolicyConverter' | Out-Null
    }
    if ($created) { Remove-LocalUser -Name $name }
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
