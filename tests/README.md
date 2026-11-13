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
