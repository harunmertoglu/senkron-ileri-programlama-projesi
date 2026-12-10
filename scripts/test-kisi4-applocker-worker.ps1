[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Target,
    [Parameter(Mandatory)][string]$ResultPath,
    [Parameter(Mandatory)][string]$ExpectedSid
)
$ErrorActionPreference = 'Stop'
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$result = @{ Sid = $sid; Outcome = 'Error'; Detail = '' }
try {
    if ($sid -ne $ExpectedSid) { throw 'The probe did not start under the student account.' }

    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $Target
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    if ([IO.Path]::GetFileName($Target) -ieq 'cmd.exe') {
        $start.Arguments = '/d /c exit 0'
    } else {
        $profile = Join-Path (Split-Path -Parent $ResultPath) ([guid]::NewGuid().ToString('N'))
        $start.Arguments = "--headless --dump-dom --no-first-run --disable-background-networking --user-data-dir=`"$profile`" about:blank"
    }

    $process = [Diagnostics.Process]::Start($start)
    try {
        if (-not $process.WaitForExit(15000)) {
            $process.Kill()
            throw 'The probe executable did not finish.'
        }
        if ($process.ExitCode -ne 0) { throw "Probe executable exit code: $($process.ExitCode)" }
        $result.Outcome = 'Allowed'
    } finally { $process.Dispose() }
} catch {
    $errorDetail = $_.Exception
    $result.Detail = $errorDetail.Message
    while ($errorDetail) {
        if ($errorDetail -is [ComponentModel.Win32Exception] -and $errorDetail.NativeErrorCode -eq 1260) {
            $result.Outcome = 'Blocked'
            break
        }
        $errorDetail = $errorDetail.InnerException
    }
} finally {
    $temp = $ResultPath + '.tmp'
    [IO.File]::WriteAllText($temp, ($result | ConvertTo-Json -Compress))
    Move-Item -LiteralPath $temp -Destination $ResultPath
}
