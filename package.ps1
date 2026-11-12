# Builds Jelly Panel and assembles a ready-to-share folder: dist\JellyPanel (plus a zip of it).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& (Join-Path $root 'build.ps1')

$app = Join-Path $root 'app'
$dist = Join-Path $root 'dist'
$out = Join-Path $dist 'JellyPanel'
$album = Join-Path $out 'album'

# Never ship someone's pictures: the album in the package must be empty.
if ((Test-Path $album) -and @(Get-ChildItem $album -Force).Count -gt 0) {
    throw "dist\JellyPanel\album 裡還有東西，請先清空再打包。"
}

New-Item -ItemType Directory -Force $out | Out-Null
robocopy $app $out /MIR /XD album /NJH /NJS /NFL /NDL /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Copying the app failed' }
$global:LASTEXITCODE = 0
New-Item -ItemType Directory -Force $album | Out-Null

# User guide with a BOM so Notepad on any Windows version shows the Chinese correctly.
$guide = Join-Path $root 'assets\使用說明.txt'
[IO.File]::WriteAllText((Join-Path $out '使用說明.txt'), [IO.File]::ReadAllText($guide), (New-Object Text.UTF8Encoding $true))

$version = (Get-Item (Join-Path $out 'JellyPanel.exe')).VersionInfo.ProductVersion
$zip = Join-Path $dist "JellyPanel-$version.zip"
if (Test-Path $zip) { [IO.File]::Delete($zip) }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($out, $zip, [IO.Compression.CompressionLevel]::Optimal, $true, [Text.Encoding]::UTF8)

Write-Host "Package: $out"
Write-Host "Zip:     $zip"
