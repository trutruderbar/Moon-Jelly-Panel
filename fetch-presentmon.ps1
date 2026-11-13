# Pinned standalone collector; no MSI, service, registry changes or elevation.
$ErrorActionPreference = 'Stop'
$pmDir = Join-Path $PSScriptRoot 'lib\presentmon'
$pmFile = Join-Path $pmDir 'PresentMon.exe'
$pmHash = 'B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF'
New-Item -ItemType Directory -Force $pmDir | Out-Null
if ((Test-Path $pmFile) -and (Get-FileHash $pmFile -Algorithm SHA256).Hash -eq $pmHash) { return }
$pmDownload = Join-Path $pmDir ('download-' + [guid]::NewGuid().ToString('N') + '.tmp')
try {
    Write-Host 'Downloading PresentMon 2.6.0 from the official GitHub release...'
    Invoke-WebRequest -UseBasicParsing 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe' -OutFile $pmDownload
    if ((Get-FileHash $pmDownload -Algorithm SHA256).Hash -ne $pmHash) { throw 'PresentMon checksum mismatch' }
    Move-Item -LiteralPath $pmDownload -Destination $pmFile -Force
} finally { if (Test-Path -LiteralPath $pmDownload) { Remove-Item -LiteralPath $pmDownload } }
