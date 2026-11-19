$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    & node --test (Join-Path $PSScriptRoot 'ui.cjs') (Join-Path $PSScriptRoot 'remote-ui.cjs') (Join-Path $PSScriptRoot 'arcade.cjs') (Join-Path $PSScriptRoot 'mines.cjs')
    if ($LASTEXITCODE -ne 0) { throw 'UI regressions failed' }

    # Compile the production classes against in-memory Windows substitutes.
    # Windows mutations are isolated; HTTP integration uses an ephemeral loopback-only port.
    $testOut = Join-Path $env:TEMP ('JellyPanel-tests-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $testOut | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'fixtures\presentmon-minecraft-other.csv') $testOut
    Copy-Item (Join-Path $PSScriptRoot 'fixtures\ambient-manifest.json') $testOut
    New-Item -ItemType Directory -Path (Join-Path $testOut 'ui') | Out-Null
    Copy-Item -LiteralPath (Join-Path $root 'ui\remote') -Destination (Join-Path $testOut 'ui') -Recurse
    $game = [IO.File]::ReadAllText((Join-Path $root 'src\GameMode.cs'))
    $game = $game.Replace('using Microsoft.Win32;', 'using Registry = TestPlatform.Registry; using RegistryValueKind = TestPlatform.RegistryValueKind;')
    [IO.File]::WriteAllText((Join-Path $testOut 'GameMode.cs'), $game)
    $clip = [IO.File]::ReadAllText((Join-Path $root 'src\ClipboardHistory.cs'))
    $clip = $clip.Replace('using System.Windows.Forms;', 'using Clipboard = TestPlatform.Clipboard;')
    [IO.File]::WriteAllText((Join-Path $testOut 'ClipboardHistory.cs'), $clip)
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $csc /nologo ('/out:' + (Join-Path $testOut 'pm-live.exe')) (Join-Path $PSScriptRoot 'fps-helper.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compiling FPS test helper failed' }
    Copy-Item (Join-Path $testOut 'pm-live.exe') (Join-Path $testOut 'pm-denied.exe')
    & $csc /nologo /noconfig /platform:x64 /codepage:65001 /nowarn:0649 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll `
        ('/out:' + (Join-Path $testOut 'NativeTests.exe')) `
        (Join-Path $testOut 'GameMode.cs') (Join-Path $testOut 'ClipboardHistory.cs') `
        (Join-Path $root 'src\Json.cs') (Join-Path $root 'src\Remote.cs') (Join-Path $root 'src\RemoteAccess.cs') (Join-Path $root 'src\RemoteCommands.cs') `
        (Join-Path $root 'src\DataFiles.cs') (Join-Path $root 'src\Store.cs') (Join-Path $root 'src\Notes.cs') (Join-Path $root 'src\Doodle.cs') `
        (Join-Path $root 'src\UsageStore.cs') (Join-Path $root 'src\ArtworkCache.cs') (Join-Path $root 'src\Backup.cs') (Join-Path $root 'src\Diagnostics.cs') `
        (Join-Path $root 'src\FpsMonitor.cs') (Join-Path $root 'src\PresentFrameReader.cs') (Join-Path $root 'src\BrowserPolicy.cs') `
        (Join-Path $root 'src\AmbientSettings.cs') (Join-Path $root 'src\InputFocusState.cs') (Join-Path $root 'src\BufferedLog.cs') (Join-Path $root 'src\BrowserStoragePolicy.cs') (Join-Path $root 'src\TransferBytes.cs') `
        (Join-Path $PSScriptRoot 'native.cs') (Join-Path $PSScriptRoot 'backup.cs') (Join-Path $PSScriptRoot 'fps.cs') (Join-Path $PSScriptRoot 'ambient.cs') (Join-Path $PSScriptRoot 'input.cs') (Join-Path $PSScriptRoot 'storage.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compiling native regressions failed' }
    & (Join-Path $testOut 'NativeTests.exe') $testOut
    if ($LASTEXITCODE -ne 0) { throw 'Native regressions failed' }
    & $csc /nologo /platform:x64 /codepage:65001 /r:System.Core.dll /r:System.Web.Extensions.dll `
        ('/win32manifest:' + (Join-Path $root 'src\app.manifest')) ('/out:' + (Join-Path $testOut 'DiskProbe.exe')) `
        (Join-Path $root 'src\Native.cs') (Join-Path $root 'src\CoreAudio.cs') (Join-Path $root 'src\Json.cs') (Join-Path $root 'src\ProcMonitor.cs') `
        (Join-Path $root 'src\TransferBytes.cs') (Join-Path $PSScriptRoot 'disk-probe.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compiling disk accounting check failed' }
    & (Join-Path $testOut 'DiskProbe.exe') $testOut
    if ($LASTEXITCODE -ne 0) { throw 'Disk accounting check failed' }
} finally { Pop-Location }
