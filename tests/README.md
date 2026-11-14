# Regression checks

Run from the repository root:

```powershell
.\tests\run.ps1
```

Requires Node.js and Windows' existing .NET Framework compiler. No extra packages are installed.

The UI checks execute production JavaScript with DOM/canvas substitutes. They cover navigation, drawing, calculator, clipboard, close-time saves/retries, remote POST credentials and volume batching, backup preview/selection/cancel/retry and diagnostic summaries. Native checks use in-memory registry, clipboard, power and audio substitutes, plus temporary files. They cover recovery, timers, atomic/ordered writes, daily usage, pairing, HTTP parsing, bounded artwork caches, backup validation, selective restore, rollback/startup recovery, paused old-page writes and diagnostic statuses. HTTP integration binds an ephemeral **loopback-only** port; it never binds a LAN interface or changes real Windows settings.

To exercise the actual WebView2 host and canvas, run:

```powershell
.\tests\smoke.ps1
```

This compiles the real host with a temporary logging/data root and opens an invisible test window in two separate runs: normal close and restore. Automatic game mode and FPS capture are disabled, and cached weather prevents a geolocation request. It draws through pointer events, resizes/switches pages, checks offline browser retention/URL restoration, opens the real diagnostic and backup-preview views, and verifies saved or restored files after closing. The restore run confirms that restart is requested, without launching another process, and that the old UI cannot overwrite restored data. Native file dialogs are bypassed with a temporary prepared backup. It reads local hardware/media status and runs storage/brightness discovery probes but does not issue media, power or clipboard commands. Data, caches and screenshots stay in the temporary folder.

These checks do not replace device tests for physical touch, mixed-DPI monitors, mobile LAN access, media-app interoperability or actual sleep/resume.

Browser keyboard checks cover mouse/touch activation messages, editing and modifier guards, YouTube passthrough, visible video selection and live/discontinuous seek ranges. The WebView2 helper records only its own generated canvas into a temporary video, then dispatches trusted Chromium keyboard events to verify seeking, playback, speed and text-field protection. No microphone or screen capture is used.

To test first-use installation from a bundled Ambient package, with the locally supplied settings export and the extension installed in Brave:

```powershell
.\tests\smoke.ps1 -BundledAmbient
```

The helper prepares the extension beside its executable, seeds fresh per-run user directories through the production loader, verifies the imported preferences, and checks rollback and preservation after reopening. The export and browser profile stay outside Git. `-Ambient` instead prepares the extension directly in each test user's local folder.

Set `JELLY_TEST_ONLINE_YOUTUBE=1` for the optional public-video probe, which checks rendered captions, Ambient rendering when installed, and native arrow-key seeking exactly once. It uses an isolated logged-out profile and pauses the video before measuring each seek.

The mobile-remote checks exercise pairing QR lifecycle (rotation, expiry, shutdown and stale replies), credential handling, ordered direction/OK presses, held-key cancellation, coalesced volume and lock confirmation. The normal WebView2 run starts the production remote server on an ephemeral loopback port, replaces its Windows-action handler with a recorder, and loads its actual HTML/CSS/JS in Chromium. It checks real requests, token revocation, 320/390/430px layouts and captures screenshots. No LAN listener or Windows key presses are created by these remote checks.

`pairing-qr.png`, its raw RGBA pixels and dimensions use a fixed fake credential, allowing independent QR-decoder validation without exposing a real pairing. The browser smoke also dispatches one mouse down/up on a link to check that browser activation does not interrupt the click.
