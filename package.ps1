# Build in isolation so packaging does not interrupt a running/elevated panel.
param([switch]$IncludeAmbient, [string]$AmbientSettingsFile)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$stage = Join-Path $env:TEMP ('JellyPanel-package-' + [guid]::NewGuid().ToString('N'))
$out = Join-Path $stage 'JellyPanel'
New-Item -ItemType Directory -Path $out | Out-Null
& (Join-Path $root 'build.ps1') -OutputDirectory $out
New-Item -ItemType Directory -Path (Join-Path $out 'album') | Out-Null

if ($IncludeAmbient) {
    $ambientId = 'paponcgjfojgemddooebbgniglhkajkj'
    $ambientLocal = Join-Path $env:LOCALAPPDATA "JellyPanel\Extensions\$ambientId"
    $ambientPackage = Get-ChildItem -LiteralPath $ambientLocal -Directory | Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (-not $ambientPackage) { throw 'Ambient package is missing; prepare it with install-ambient.ps1 first' }
    $manifest = Get-Content -LiteralPath (Join-Path $ambientPackage.FullName 'manifest.json') -Raw | ConvertFrom-Json
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = $sha.ComputeHash([Convert]::FromBase64String($manifest.key)) } finally { $sha.Dispose() }
    $actualId = -join ($digest | Select-Object -First 16 | ForEach-Object { [string][char](97 + ($_ -shr 4)) + [string][char](97 + ($_ -band 15)) })
    if ($actualId -ne $ambientId) { throw 'Unexpected Ambient package identity' }
    if (-not $AmbientSettingsFile) { $AmbientSettingsFile = Join-Path $ambientLocal 'brave-settings.json' }
    if ((Get-Item -LiteralPath $AmbientSettingsFile).Length -gt 131072) { throw 'Ambient export is too large' }
    $export = Get-Content -LiteralPath $AmbientSettingsFile -Raw | ConvertFrom-Json
    if ($export -isnot [pscustomobject] -or @($export.PSObject.Properties).Count -eq 0 -or @($export.PSObject.Properties).Count -gt 512) { throw 'Ambient export must be a JSON object of at most 512 settings' }
    foreach ($item in $export.PSObject.Properties) {
        if ($item.Name -notmatch '^[a-zA-Z][a-zA-Z0-9.]{0,99}$' -or ($item.Value -isnot [bool] -and $item.Value -isnot [int] -and $item.Value -isnot [long] -and $item.Value -isnot [double] -and $item.Value -isnot [decimal])) { throw 'Only numeric/boolean Ambient preferences may be bundled' }
    }
    $ambientOut = Join-Path $out "extensions\$ambientId"
    $ambientVersionOut = Join-Path $ambientOut $ambientPackage.Name
    New-Item -ItemType Directory -Path $ambientVersionOut | Out-Null
    # Copy only the extension's code/assets and this explicit visual-settings export.
    foreach ($part in @('manifest.json','options.html','images','scripts','styles')) {
        $source = Join-Path $ambientPackage.FullName $part
        if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $ambientVersionOut -Recurse }
    }
    Copy-Item -LiteralPath (Join-Path $root 'assets\Ambient-light-LICENSE.txt') -Destination (Join-Path $ambientOut 'LICENSE.txt')
    [IO.File]::WriteAllText((Join-Path $ambientOut 'brave-settings.json'), ($export | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding $false))
}

# User guide with a BOM so Notepad on any Windows version shows the Chinese correctly.
$guide = Join-Path $root 'assets\使用說明.txt'
[IO.File]::WriteAllText((Join-Path $out '使用說明.txt'), [IO.File]::ReadAllText($guide), (New-Object Text.UTF8Encoding $true))

$version = (Get-Item (Join-Path $out 'JellyPanel.exe')).VersionInfo.ProductVersion
$zip = Join-Path $dist "JellyPanel-$version.zip"
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$zipTemporary = Join-Path $dist ('package-' + [guid]::NewGuid().ToString('N') + '.zip')
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($out, $zipTemporary, [IO.Compression.CompressionLevel]::Optimal, $true, [Text.Encoding]::UTF8)
$archive = [IO.Compression.ZipFile]::OpenRead($zipTemporary)
try {
    foreach ($entry in $archive.Entries) {
        if ($entry.FullName -notlike 'JellyPanel/*' -or $entry.FullName -match '(^|/)(Cookies|Cookies-journal|Login Data|Login Data-journal|History|History-journal|Preferences|Secure Preferences|Local State|WebView2|EBWebView|Local Storage|Session Storage|Local Extension Settings|Network|notes.json|doodle.png|settings.json)(/|$)' -or $entry.FullName -match '\.log$' -or ($entry.FullName -like 'JellyPanel/album/*' -and $entry.Length -gt 0)) {
            throw "Unexpected user/profile data in archive: $($entry.FullName)"
        }
    }
    foreach ($required in @('JellyPanel/JellyPanel.exe','JellyPanel/presentmon/PresentMon.exe','JellyPanel/ui/js/browser-video.js','JellyPanel/ui/js/browser-storage.js','JellyPanel/ui/js/ui/remote.js','JellyPanel/ui/js/ui/music-visuals.js','JellyPanel/ui/css/music.css','JellyPanel/ui/css/arcade.css','JellyPanel/ui/js/games/arcade-model.js','JellyPanel/ui/js/games/blocks.js','JellyPanel/ui/js/games/tower.js','JellyPanel/ui/js/games/flood.js','JellyPanel/ui/js/games/mines.js','JellyPanel/ui/js/games/mines-model.js','JellyPanel/ui/css/mines.css','JellyPanel/ui/js/vendor/qrcodegen.js','JellyPanel/ui/remote/index.html','JellyPanel/ui/remote/remote.css','JellyPanel/ui/remote/remote.js')) {
        if (-not $archive.GetEntry($required)) { throw "Archive is missing $required" }
    }
    if ($IncludeAmbient -and -not $archive.GetEntry("JellyPanel/extensions/$ambientId/brave-settings.json")) { throw 'Archive is missing Ambient preferences' }
    Write-Output ('Verified archive entries: ' + $archive.Entries.Count)
} finally { $archive.Dispose() }
if (Test-Path -LiteralPath $zip) { [IO.File]::Replace($zipTemporary, $zip, [System.Management.Automation.Language.NullString]::Value) }
else { [IO.File]::Move($zipTemporary, $zip) }

Write-Host "Package: $out"
Write-Host "Zip:     $zip"
