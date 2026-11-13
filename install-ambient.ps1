# Copy only the existing Ambient light extension and an explicitly supplied settings export.
param(
    [Parameter(Mandatory=$true)][string]$SettingsFile,
    [string]$BraveProfile = 'Default',
    [string]$DestinationRoot
)
$ErrorActionPreference = 'Stop'
$ambientId = 'paponcgjfojgemddooebbgniglhkajkj'
if ($BraveProfile -notmatch '^(Default|Profile \d+)$') { throw 'Invalid Brave profile name' }
$ambientSourceRoot = Join-Path $env:LOCALAPPDATA "BraveSoftware\Brave-Browser\User Data\$BraveProfile\Extensions\$ambientId"
$ambientSource = Get-ChildItem -LiteralPath $ambientSourceRoot -Directory | ForEach-Object {
    $manifestFile = Join-Path $_.FullName 'manifest.json'
    if (Test-Path -LiteralPath $manifestFile) {
        $manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
        [pscustomobject]@{ Path=$_.FullName; Version=[version]$manifest.version; Manifest=$manifest }
    }
} | Sort-Object Version -Descending | Select-Object -First 1
if (-not $ambientSource) { throw 'Ambient light for YouTube was not found in the selected Brave profile' }
$ambientSha = [Security.Cryptography.SHA256]::Create()
try { $ambientDigest = $ambientSha.ComputeHash([Convert]::FromBase64String($ambientSource.Manifest.key)) } finally { $ambientSha.Dispose() }
$ambientActualId = -join ($ambientDigest | Select-Object -First 16 | ForEach-Object { [string][char](97 + ($_ -shr 4)) + [string][char](97 + ($_ -band 15)) })
if ($ambientActualId -ne $ambientId) { throw 'Unexpected Ambient extension identity' }
$ambientSettingsPath = (Resolve-Path -LiteralPath $SettingsFile).Path
if ((Get-Item -LiteralPath $ambientSettingsPath).Length -gt 131072) { throw 'Ambient settings export is too large' }
$ambientSettingsText = [IO.File]::ReadAllText($ambientSettingsPath)
$ambientSettings = $ambientSettingsText | ConvertFrom-Json
if ($ambientSettings -isnot [pscustomobject] -or @($ambientSettings.PSObject.Properties).Count -eq 0) { throw 'Ambient settings export must be a JSON object' }
if (-not $DestinationRoot) { $DestinationRoot = Join-Path $env:LOCALAPPDATA "JellyPanel\Extensions\$ambientId" }
$ambientDestination = [IO.Path]::GetFullPath($DestinationRoot)
$ambientPackage = Join-Path $ambientDestination $ambientSource.Version.ToString()
New-Item -ItemType Directory -Path $ambientDestination -Force | Out-Null
if (-not (Test-Path -LiteralPath $ambientPackage)) {
    $ambientStaging = Join-Path $ambientDestination ('installing-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $ambientStaging | Out-Null
    Get-ChildItem -LiteralPath $ambientSource.Path -Force | Where-Object { -not $_.Name.StartsWith('_') } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $ambientStaging -Recurse
    }
    $ambientPrefix = $ambientDestination.TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
    if (-not [IO.Path]::GetFullPath($ambientStaging).StartsWith($ambientPrefix, [StringComparison]::OrdinalIgnoreCase) -or
        -not [IO.Path]::GetFullPath($ambientPackage).StartsWith($ambientPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Ambient package paths escaped their destination' }
    Move-Item -LiteralPath $ambientStaging -Destination $ambientPackage
} else {
    # WebView2 keeps a reference to this package. Never modify an installed version in place.
    Get-ChildItem -LiteralPath $ambientSource.Path -File -Recurse | Where-Object { $_.FullName -notlike '*\_metadata\*' } | ForEach-Object {
        $relative = $_.FullName.Substring($ambientSource.Path.Length + 1)
        $existing = Join-Path $ambientPackage $relative
        if (-not (Test-Path -LiteralPath $existing) -or (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath $existing).Hash) {
            throw "Existing Ambient package differs from Brave: $relative"
        }
    }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets\Ambient-light-LICENSE.txt') -Destination (Join-Path $ambientDestination 'LICENSE.txt') -Force
$ambientSettingsDestination = Join-Path $ambientDestination 'brave-settings.json'
$ambientTemporary = Join-Path $ambientDestination ('settings-' + [guid]::NewGuid().ToString('N') + '.tmp')
[IO.File]::WriteAllText($ambientTemporary, $ambientSettingsText, (New-Object Text.UTF8Encoding $false))
if (Test-Path -LiteralPath $ambientSettingsDestination) {
    $ambientBackup = Join-Path $ambientDestination ('settings-before-' + [guid]::NewGuid().ToString('N') + '.json')
    [IO.File]::Replace($ambientTemporary, $ambientSettingsDestination, $ambientBackup)
} else { [IO.File]::Move($ambientTemporary, $ambientSettingsDestination) }
Write-Output ("Prepared Ambient light " + $ambientSource.Version + "; " + @($ambientSettings.PSObject.Properties).Count + " settings. Brave is unchanged.")
Write-Output $ambientDestination
