function Get-SenkronBrowserTargets([string[]]$apps) {
    $relativePaths = @{
        'chrome.exe' = 'Google\Chrome\Application\chrome.exe'
        'msedge.exe' = 'Microsoft\Edge\Application\msedge.exe'
    }
    $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)} | Where-Object { $_ } | Sort-Object -Unique)
    foreach ($app in ($apps | Sort-Object -Unique)) {
        if (-not $relativePaths.ContainsKey($app)) { throw "Unsupported browser: $app" }
        $paths = @($roots | ForEach-Object { Join-Path $_ $relativePaths[$app] } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
        if ($paths.Count -eq 0) { throw "Machine-wide signed browser installation not found: $app" }
        foreach ($path in $paths) {
            [pscustomobject]@{ App = $app; Path = $path }
        }
    }
}

function Get-SenkronPublisherIdentities([string]$sid, [object[]]$targets) {
    $signers = @{
        'chrome.exe' = @('Google LLC', 'Google Inc')
        'msedge.exe' = @('Microsoft Corporation')
    }
    foreach ($target in $targets) {
        $signature = Get-AuthenticodeSignature -LiteralPath $target.Path
        if ($signature.Status -ne 'Valid' -or -not $signature.SignerCertificate) {
            throw "Browser signature is not trusted: $($target.Path)"
        }
        $signer = $signature.SignerCertificate.GetNameInfo(
            [Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
        if ($signer -notin $signers[$target.App]) { throw "Unexpected browser signer: $signer" }

        $file = Get-AppLockerFileInformation -Path $target.Path
        $generated = [xml](New-AppLockerPolicy -FileInformation $file -RuleType Publisher -User $sid -Xml)
        $condition = $generated.SelectSingleNode(
            '/AppLockerPolicy/RuleCollection[@Type="Exe"]/FilePublisherRule/Conditions/FilePublisherCondition')
        if (-not $condition -or $condition.BinaryName -ine $target.App) {
            throw "AppLocker did not identify the expected browser binary: $($target.Path)"
        }

        [pscustomobject]@{
            PublisherName = $condition.PublisherName
            ProductName = $condition.ProductName
            BinaryName = $condition.BinaryName
        }
    }
}

function New-SenkronAppLockerPolicy([string]$sid, [object[]]$identities, [string]$enforcement = 'Enabled') {
    if ($sid -notmatch '^S-1-5-21-\d+-\d+-\d+-\d+$') { throw 'A specific local student account SID is required.' }
    if ($identities.Count -eq 0 -or $enforcement -notin @('Enabled', 'AuditOnly')) { throw 'Invalid browser policy.' }

    $xml = [xml]'<AppLockerPolicy Version="1">
      <RuleCollection Type="Exe">
        <FilePathRule Id="78d1680a-5c95-45d7-bc53-b1ed1f001000" Name="Senkron allow existing executable use" Description="Senkron dedicated VM rule" UserOrGroupSid="S-1-1-0" Action="Allow">
          <Conditions><FilePathCondition Path="*"/></Conditions>
        </FilePathRule>
      </RuleCollection>
      <RuleCollection Type="Appx">
        <FilePublisherRule Id="78d1680a-5c95-45d7-bc53-b1ed1f001003" Name="Senkron preserve signed packaged apps" Description="Senkron dedicated VM rule" UserOrGroupSid="S-1-1-0" Action="Allow">
          <Conditions><FilePublisherCondition PublisherName="*" ProductName="*" BinaryName="*"><BinaryVersionRange LowSection="0.0.0.0" HighSection="*"/></FilePublisherCondition></Conditions>
        </FilePublisherRule>
      </RuleCollection>
    </AppLockerPolicy>'
    $exe = $xml.SelectSingleNode('/AppLockerPolicy/RuleCollection[@Type="Exe"]')
    foreach ($collection in $xml.SelectNodes('/AppLockerPolicy/RuleCollection')) {
        $collection.SetAttribute('EnforcementMode', $enforcement)
    }

    $seen = @{}
    foreach ($identity in $identities) {
        if ($identity.BinaryName -notin @('chrome.exe', 'msedge.exe') -or
            [string]::IsNullOrWhiteSpace($identity.PublisherName) -or $identity.PublisherName -match '[*?]' -or
            [string]::IsNullOrWhiteSpace($identity.ProductName) -or $identity.ProductName -match '[*?]') {
            throw 'A specific signed browser publisher, product and binary are required.'
        }
        $key = ConvertTo-Json -InputObject @($identity.PublisherName, $identity.ProductName, $identity.BinaryName) -Compress
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true

        $sha256 = [Security.Cryptography.SHA256]::Create()
        try { $hash = $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($key.ToUpperInvariant())) }
        finally { $sha256.Dispose() }
        $rule = $xml.CreateElement('FilePublisherRule')
        $id = [guid]::new([byte[]]($hash[0..15]))
        $rule.SetAttribute('Id', $id.ToString())
        $rule.SetAttribute('Name', "Senkron deny $($identity.BinaryName)")
        $rule.SetAttribute('Description', 'Senkron dedicated VM rule')
        $rule.SetAttribute('UserOrGroupSid', $sid)
        $rule.SetAttribute('Action', 'Deny')
        $conditions = $xml.CreateElement('Conditions')
        $condition = $xml.CreateElement('FilePublisherCondition')
        $condition.SetAttribute('PublisherName', $identity.PublisherName)
        $condition.SetAttribute('ProductName', $identity.ProductName)
        $condition.SetAttribute('BinaryName', $identity.BinaryName)
        $range = $xml.CreateElement('BinaryVersionRange')
        $range.SetAttribute('LowSection', '0.0.0.0')
        $range.SetAttribute('HighSection', '*')
        [void]$condition.AppendChild($range)
        [void]$conditions.AppendChild($condition)
        [void]$rule.AppendChild($conditions)
        [void]$exe.AppendChild($rule)
    }
    # Apply these SID-scoped rules to the student's noninteractive launches as well.
    $extensions = [xml]'<RuleCollectionExtensions><ThresholdExtensions><Services EnforcementMode="Enabled"/></ThresholdExtensions><RedstoneExtensions><SystemApps Allow="Enabled"/></RedstoneExtensions></RuleCollectionExtensions>'
    [void]$exe.AppendChild($xml.ImportNode($extensions.DocumentElement, $true))
    return $xml
}
