# Only the disposable GitHub-hosted Windows runner. No user device is touched.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'This test is only for disposable GitHub-hosted Windows runners.' }
Import-Module AppLocker -ErrorAction Stop
$manage = Join-Path $PSScriptRoot '..\src\Senkron.Agent\ApplicationControl\Manage-AppLocker.ps1'
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$root = Join-Path $env:ProgramData ('SenkronCi-' + [guid]::NewGuid().ToString('N'))
$data = Join-Path $root 'data'
$fixtures = Join-Path $root 'fixtures'
$name = 'skci' + [guid]::NewGuid().ToString('N').Substring(0,10)
$user = $null
$created = $false
$applied = $false
$serviceWasRunning = (Get-Service AppIDSvc).Status -eq 'Running'
function Invoke-Manage([string]$action) {
    & $ps -NoProfile -NonInteractive -File $manage -Action $action -DataDirectory $data -StudentSid $user.SID.Value -Browsers 'chrome.exe,msedge.exe'
    if ($LASTEXITCODE -ne 0) { throw "Manage-AppLocker $action failed." }
}
# Refresh the local computer policy only inside this disposable runner.
function Sync-TestPolicy {
    & gpupdate.exe /target:computer /force /wait:60
    if ($LASTEXITCODE -ne 0) { throw 'Computer policy refresh failed.' }
    & sc.exe query AppIDSvc
    & sc.exe query AppID
}
# Use the actual .NET process handle; Start-Process -PassThru can lack an exit code
# on Server 2022 when alternate credentials are supplied.
function Invoke-StudentProcess([string]$path, [string]$arguments = '') {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $path
    $info.Arguments = $arguments
    $info.WorkingDirectory = $fixtures
    $info.UseShellExecute = $false
    $info.UserName = $name
    $info.Domain = $env:COMPUTERNAME
    $info.Password = $password
    $info.LoadUserProfile = $true
    $proc = [System.Diagnostics.Process]::Start($info)
    try {
        if (-not $proc.WaitForExit(15000)) { $proc.Kill(); throw 'Test process timed out.' }
        return $proc.ExitCode
    } finally { $proc.Dispose() }
}
function Test-Launch([string]$path, [bool]$shouldAllow, [int]$attempts = 1) {
    for ($attempt = 1; $attempt -le $attempts; $attempt++) {
        $launched = $false
        try {
            $exitCode = Invoke-StudentProcess $path
            $launched = $true
            if ($exitCode -ne 0) { throw "Fixture process returned $exitCode." }
        } catch {
            if ($launched -or $shouldAllow) { throw }
            $e = $_.Exception
            $blocked = $false
            while ($e) {
                if ($e -is [ComponentModel.Win32Exception] -and $e.NativeErrorCode -eq 1260) { $blocked = $true; break }
                $e = $e.InnerException
            }
            if (-not $blocked) { throw }
        }
        if ($launched -eq $shouldAllow) {
            Write-Host "Actual launch allowed=$launched : $(Split-Path $path -Leaf)"
            return
        }
        if ($attempt -lt $attempts) { Start-Sleep -Seconds 2; continue }
        throw "Unexpected execution result: $path (expected allow=$shouldAllow)."
    }
}
try {
    # Never alter a runner with existing rules. Production script repeats this check.
    foreach ($xml in @([xml](Get-AppLockerPolicy -Local -Xml),[xml](Get-AppLockerPolicy -Effective -Xml))) {
        if ($xml.SelectNodes('/AppLockerPolicy/RuleCollection/*').Count -ne 0) { throw 'Existing policy detected; no policy changes made.' }
    }
    $password = ConvertTo-SecureString ('Aa!9' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
    $user = New-LocalUser -Name $name -Password $password -Description 'Temporary Senkron CI standard account'
    $created = $true
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $user
    $cred = New-Object Management.Automation.PSCredential("$env:COMPUTERNAME\$name",$password)
    New-Item -ItemType Directory -Path $data,$fixtures -Force | Out-Null
    & icacls $data /setowner '*S-1-5-32-544' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set owner.' }
    & icacls $data /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' /grant:r '*S-1-5-32-544:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cannot set ACL.' }
    # Compile a harmless independent user program. Do not use Windows system binaries,
    # which may be explicitly exempt from AppLocker policy.
    $chrome = Join-Path $fixtures 'chrome.exe'
    $edge = Join-Path $fixtures 'msedge.exe'
    $allowed = Join-Path $fixtures 'allowed.exe'
    $source = 'using System; using System.Security.Principal; public class SenkronFixture { public static int Main() { return WindowsIdentity.GetCurrent().User.Value == "' + $user.SID.Value + '" ? 0 : 17; } }'
    Add-Type -TypeDefinition $source -OutputAssembly $allowed -OutputType ConsoleApplication -Language CSharp
    Copy-Item $allowed $chrome
    Copy-Item $allowed $edge
    Test-Launch $chrome $true
    Test-Launch $edge $true
    Test-Launch $allowed $true
    if (-not $serviceWasRunning) { Start-Service AppIDSvc }
    Invoke-Manage 'Check'
    $applied = $true
    Invoke-Manage 'Apply'
    Sync-TestPolicy
    Invoke-Manage 'Check'
    # Verify actual installed browser binaries as well, without launching them.
    foreach ($path in @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe")) {
        if (Test-Path -LiteralPath $path) {
            $decision = @(Get-AppLockerPolicy -Effective | Test-AppLockerPolicy -Path $path -User $user.SID.Value)
            if ($decision.Count -ne 1 -or $decision[0].PolicyDecision.ToString() -ne 'Denied') { throw "Real browser not denied by effective policy: $path" }
            Write-Host "Installed browser policy decision: Denied ($path)"
        }
    }
    foreach ($path in @($chrome,$edge,$allowed)) {
        $decision = @(Get-AppLockerPolicy -Effective | Test-AppLockerPolicy -Path $path -User $user.SID.Value)
        $expected = if ($path -eq $allowed) { 'Allowed' } else { 'Denied' }
        Write-Host "Fixture policy decision: $($decision[0].PolicyDecision) ($path)"
        if ($decision.Count -ne 1 -or $decision[0].PolicyDecision.ToString() -ne $expected) { throw "Unexpected fixture policy decision for $path" }
    }
    # Policy conversion/enforcement can lag XML read-back; require actual denial, not just XML.
    Test-Launch $chrome $false 15
    Test-Launch $edge $false 5
    Test-Launch $allowed $true
    # Prove real terminal binaries still run with the student token.
    $terminalExit = Invoke-StudentProcess (Join-Path $env:SystemRoot 'System32\cmd.exe') '/d /c exit 0'
    if ($terminalExit -ne 0) { throw 'Student terminal could not run.' }
    Write-Host 'Actual student terminal launch verified.'
    Invoke-Manage 'Clear'
    $applied = $false
    Sync-TestPolicy
    Start-Sleep -Seconds 5
    Test-Launch $chrome $true
    Test-Launch $edge $true
    Test-Launch $allowed $true
    if (Test-Path (Join-Path $data 'applocker-journal.json')) { throw 'Recovery journal remains.' }
    Write-Host 'LIVE APPLOCKER: launch deny, unrelated executable allowed, rollback and relaunch verified.'
} catch {
    Write-Host 'AppLocker EXE/DLL event diagnostics:'
    Get-WinEvent -LogName 'Microsoft-Windows-AppLocker/EXE and DLL' -MaxEvents 15 -ErrorAction SilentlyContinue | Select-Object TimeCreated, Id, Message | Format-List | Out-Host
    throw
} finally {
    if ($applied) { Invoke-Manage 'Clear'; Sync-TestPolicy }
    if ($created) { Remove-LocalUser -Name $name }
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
