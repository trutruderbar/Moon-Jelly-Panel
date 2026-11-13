# Builds Jelly Panel into .\app  (usage: .\build.ps1 [-Run])
param([switch]$Run, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = if ($OutputDirectory) {
    if ([IO.Path]::IsPathRooted($OutputDirectory)) { [IO.Path]::GetFullPath($OutputDirectory) }
    else { [IO.Path]::GetFullPath((Join-Path $root $OutputDirectory)) }
} else { Join-Path $root 'app' }
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$wm = Join-Path $env:WINDIR 'System32\WinMetadata'
$gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$lib = Join-Path $root 'lib'
$wv2 = '1.0.4314.35'
& (Join-Path $root 'fetch-presentmon.ps1')

if (-not (Test-Path (Join-Path $lib 'Microsoft.Web.WebView2.Core.dll'))) {
    Write-Host "Downloading WebView2 SDK $wv2 from nuget.org..."
    New-Item -ItemType Directory -Force $lib | Out-Null
    $pkg = Join-Path $env:TEMP "webview2.$wv2.nupkg"
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$wv2/microsoft.web.webview2.$wv2.nupkg" -OutFile $pkg
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($pkg)
    try {
        foreach ($e in $zip.Entries) {
            if ($e.FullName -in 'lib/net462/Microsoft.Web.WebView2.Core.dll', 'lib/net462/Microsoft.Web.WebView2.WinForms.dll', 'runtimes/win-x64/native/WebView2Loader.dll') {
                [System.IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $lib $e.Name), $true)
            }
        }
    } finally { $zip.Dispose() }
}

New-Item -ItemType Directory -Force $out | Out-Null
$refs = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.Management.dll',
    (Join-Path $lib 'Microsoft.Web.WebView2.Core.dll'),
    (Join-Path $lib 'Microsoft.Web.WebView2.WinForms.dll'),
    (Join-Path $wm 'Windows.Foundation.winmd'),
    (Join-Path $wm 'Windows.Media.winmd'),
    (Join-Path $wm 'Windows.Storage.winmd'),
    (Join-Path $wm 'Windows.Graphics.winmd'),
    (Join-Path $wm 'Windows.Globalization.winmd'),
    (Join-Path $gac 'System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll'),
    (Join-Path $gac 'System.Runtime.InteropServices.WindowsRuntime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.InteropServices.WindowsRuntime.dll')
)
$cargs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/nowarn:1591',
    "/out:$out\JellyPanel.exe", "/win32manifest:$root\src\app.manifest", "/win32icon:$root\assets\app.ico") +
    ($refs | ForEach-Object { "/r:$_" }) +
    (Get-ChildItem (Join-Path $root 'src\*.cs') | ForEach-Object { $_.FullName })

$running = Get-Process JellyPanel -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$out\JellyPanel.exe" }
foreach ($process in $running) {
    if (-not $process.CloseMainWindow() -or -not $process.WaitForExit(15000)) {
        throw 'Jelly Panel 尚未完成儲存與結束。請先處理程式上的訊息，再重新編譯。'
    }
}

& $csc @cargs
if ($LASTEXITCODE -ne 0) { throw 'Compile failed' }

Copy-Item (Join-Path $lib '*.dll') $out -Force
$pmOut = Join-Path $out 'presentmon'
New-Item -ItemType Directory -Force $pmOut | Out-Null
Copy-Item (Join-Path $lib 'presentmon\PresentMon.exe') (Join-Path $pmOut 'PresentMon.exe') -Force
Copy-Item (Join-Path $root 'assets\PresentMon-LICENSE.txt') (Join-Path $pmOut 'LICENSE.txt') -Force
$uiOut = [IO.Path]::GetFullPath((Join-Path $out 'ui'))
if (-not $uiOut.StartsWith($out.TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'UI output path escaped the build directory' }
robocopy (Join-Path $root 'ui') $uiOut /MIR /NJH /NJS /NFL /NDL /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Copying ui failed' }
$global:LASTEXITCODE = 0
Write-Host "Built $out\JellyPanel.exe"

if ($Run) { Start-Process (Join-Path $out 'JellyPanel.exe') }
