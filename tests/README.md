# Regression checks

Run from the repository root:

```powershell
.\tests\run.ps1
```

Requires Node.js and Windows' existing .NET Framework compiler. No extra packages are installed.

The UI checks execute production JavaScript with small DOM/canvas substitutes. They cover overlapping navigation, cancellation/retry, preserved drawing dimensions and pointer mapping, near-color fill, calculator clearing, and clipboard identity/events. Native checks compile the production GameMode, ClipboardHistory, Remote and Json classes with in-memory registry, clipboard, power and audio substitutes. They cover restoration/recovery, failed restoration, manual overrides, canceled timers, stable clipboard IDs, and remote command routing. They do not listen on a socket or change real Windows settings.

These checks do not replace hardware/UI smoke tests for touch input, mixed-DPI monitors, WebView2 rendering, real media applications, or sleep/resume.
