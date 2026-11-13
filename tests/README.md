# Regression checks

Run from the repository root:

```powershell
.\tests\run.ps1
```

Requires Node.js and Windows' existing .NET Framework compiler. No extra packages are installed.

The UI checks execute production JavaScript with DOM/canvas substitutes. They cover navigation, drawing, calculator, clipboard, close-time saves/retries, and the remote page's POST credentials and volume batching. Native checks use in-memory registry, clipboard, power and audio substitutes, plus temporary files. They cover recovery, timers, atomic/ordered writes, daily usage, token expiry/revocation/rate limits, HTTP parsing and bounded artwork caches. HTTP integration binds an ephemeral **loopback-only** port; it never binds a LAN interface or changes real Windows settings.

To exercise the actual WebView2 host and canvas, run:

```powershell
.\tests\smoke.ps1
```

This compiles the real host with a temporary logging/data root and opens an invisible test window. Automatic game mode and FPS capture are disabled, and cached weather prevents a geolocation request. The test draws through pointer events, switches pages, resizes the drawing view, checks browser retention/URL restoration with an offline page, closes through the real save handshake, verifies the files, and checks that the media worker and artwork cache stop. It reads local hardware/media status through the host, but does not issue media, power or clipboard commands. Logs, settings, pictures and WebView2 caches stay in its temporary folder.

These checks do not replace device tests for physical touch, mixed-DPI monitors, mobile LAN access, media-app interoperability or actual sleep/resume.
