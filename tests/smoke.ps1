param([switch]$Ambient, [switch]$BundledAmbient, [switch]$ArcadeOnly, [switch]$DiskAudit, [switch]$KeyboardFocus)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& (Join-Path $root 'fetch-presentmon.ps1')
$testOut = Join-Path $env:TEMP ('JellyPanel-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testOut | Out-Null
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wm = Join-Path $env:WINDIR 'System32\WinMetadata'
$gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$refs = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Management.dll',
    (Join-Path $root 'lib\Microsoft.Web.WebView2.Core.dll'), (Join-Path $root 'lib\Microsoft.Web.WebView2.WinForms.dll'),
    (Join-Path $wm 'Windows.Foundation.winmd'), (Join-Path $wm 'Windows.Media.winmd'), (Join-Path $wm 'Windows.Storage.winmd'),
    (Join-Path $wm 'Windows.Graphics.winmd'), (Join-Path $wm 'Windows.Globalization.winmd'),
    (Join-Path $gac 'System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll'),
    (Join-Path $gac 'System.Runtime.InteropServices.WindowsRuntime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.InteropServices.WindowsRuntime.dll'))
$compileArgs = @('/nologo','/platform:x64','/codepage:65001','/main:JellyPanel.SmokeTests',('/win32manifest:' + (Join-Path $root 'src\app.manifest')),('/out:' + (Join-Path $testOut 'SmokeTests.exe'))) +
    @($refs | ForEach-Object { '/r:' + $_ }) +
    @(Get-ChildItem (Join-Path $root 'src\*.cs') | Where-Object Name -ne 'Program.cs' | ForEach-Object FullName) +
    @((Join-Path $PSScriptRoot 'smoke.cs'), (Join-Path $PSScriptRoot 'browser-smoke.cs'), (Join-Path $PSScriptRoot 'ambient-smoke.cs'), (Join-Path $PSScriptRoot 'video-smoke.cs'), (Join-Path $PSScriptRoot 'remote-smoke.cs'), (Join-Path $PSScriptRoot 'browser-storage-smoke.cs'), (Join-Path $PSScriptRoot 'music-smoke.cs'), (Join-Path $PSScriptRoot 'arcade-smoke.cs'), (Join-Path $PSScriptRoot 'mines-smoke.cs'), (Join-Path $PSScriptRoot 'home-smoke.cs'), (Join-Path $PSScriptRoot 'disk-smoke.cs'))
& (Join-Path $fw 'csc.exe') @compileArgs
if ($LASTEXITCODE -ne 0) { throw 'Compiling WebView2 smoke test failed' }
Copy-Item (Join-Path $root 'lib\*.dll') $testOut
New-Item -ItemType Directory (Join-Path $testOut 'presentmon') | Out-Null
Copy-Item (Join-Path $root 'lib\presentmon\PresentMon.exe') (Join-Path $testOut 'presentmon\PresentMon.exe')
Copy-Item (Join-Path $root 'ui') (Join-Path $testOut 'ui') -Recurse
if ($BundledAmbient) {
    & (Join-Path $root 'install-ambient.ps1') -SettingsFile (Join-Path $root 'ambient-light-for-youtube-settings.json') -DestinationRoot (Join-Path $testOut 'extensions\paponcgjfojgemddooebbgniglhkajkj')
}
foreach ($mode in $(if ($DiskAudit) { @('disk-audit') } elseif ($ArcadeOnly) { @('arcade') } elseif ($KeyboardFocus) { @('keyboard-focus') } else { @('normal', 'restore') })) {
$dataRoot = Join-Path $testOut $mode
New-Item -ItemType Directory -Path $dataRoot | Out-Null
if ($Ambient) {
    & (Join-Path $root 'install-ambient.ps1') -SettingsFile (Join-Path $root 'ambient-light-for-youtube-settings.json') -DestinationRoot (Join-Path $dataRoot 'local\Extensions\paponcgjfojgemddooebbgniglhkajkj')
}
$startInfo = New-Object System.Diagnostics.ProcessStartInfo
$startInfo.FileName = Join-Path $testOut 'SmokeTests.exe'
$startInfo.Arguments = '"' + $dataRoot + '" ' + $mode
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
$startInfo.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
$child = [System.Diagnostics.Process]::Start($startInfo)
$stdout = $child.StandardOutput.ReadToEndAsync()
$stderr = $child.StandardError.ReadToEndAsync()
$deadline = if ($env:JELLY_TEST_ONLINE_YOUTUBE -eq '1') { 135000 } elseif ($ArcadeOnly) { 60000 } else { 115000 }
if (-not $child.WaitForExit($deadline)) { $child.Kill(); throw 'WebView2 smoke helper exceeded its deadline' }
$output = $stdout.GetAwaiter().GetResult()
$errors = $stderr.GetAwaiter().GetResult()
Write-Output $output
if ($child.ExitCode -ne 0) { Write-Output $errors; throw 'WebView2 smoke test failed' }
}
