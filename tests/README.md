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

Disk accounting tests feed the production parser bounded x64 process records and run an independent Windows process that transfers 8 MiB over a local pipe and then reads and writes a 1 MiB uncached temporary file. The normal WebView2 run covers distinct disk and general I/O fields, disk-based sorting, missing and zero samples, removed devices and preservation of IndexedDB and service-worker data under cache pressure. To repeat the optional process-tree measurement, run `.\tests\smoke.ps1 -DiskAudit -BundledAmbient`. It opens the logged-out Google search page between two home-page samples in a fresh temporary profile, warms each scene for six seconds and samples for about twelve. Rates count bytes attributed by Windows to processes. The report explains coverage and units. [Measurement report](../reports/io-2026-11-19.md)

Home and Monitor checks cover measured history slots, missing sensor readings and disconnected canvas segments. The normal WebView2 run observes the hidden clock, playback and CPU readouts for six seconds and checks the playback position immediately after returning. It moves a hidden test window across Windows display outputs to check the reported display and refresh rate. Compact navigation is exercised at 480×360 CSS pixels at 100%, 384×288 at 125% and 320×240 at 150%, followed by a 1080×1920 portrait layout. The checks use Chromium touch and keyboard input to verify editable pins, focus order, the page picker and the single-tap hardware drill-down.

Music checks mount the production page in a separate WebView2 with a recording host. They verify source selection and playback/shuffle/repeat/seek/volume command routing without controlling real applications, channel and per-app signal levels, saved visual styles, cleanup on hide, and ended-session artwork/playing state. Screenshots and layout assertions cover 1280×800, 1080×1920, 480×360 and the night theme, including stacked portrait controls and the compact visualizer. Unit checks also cover migration from the old monitor audio tab, explicit visualizer lifecycle and portable music preferences.

Browser tab checks drag tabs with mouse and touch, reorder with the keyboard, and verify the active view and saved tab order. The optional `./tests/smoke.ps1 -KeyboardFocus` mode temporarily shows the test panel on the Windows desktop and checks its native keyboard focus with an offline page. It uses a temporary Ctrl+Alt+F8 registration and aborts typing if the test panel loses foreground.

Arcade rule tests cover simultaneous row/column clearing, invalid placement, remaining-tray moves, combos, orthogonal flood fill, verified solvable boards at all difficulties and tower overlap/perfect-drop recovery. The WebView2 helper plays the production games in its temporary profile: real touch drag/cancel, tap placement, Flood undo and a full win, tower drop/pause/navigation/resume, late imports and retained game collections. It captures 1280×800, 1080×1920 and 480×360 layouts and checks that compact boards and input controls are visible together. For only these integration checks, use `.\tests\smoke.ps1 -ArcadeOnly`. The full run has a longer bounded deadline to include its additional viewport captures.

Mines rule tests verify deferred generation, first-square/neighborhood protection at every difficulty, neighbor counts, flag limits, empty expansion, correct and incorrect chording, immutable actions and terminal states. Actual WebView2 checks exercise long-press flagging without a compatibility-click reveal, cancelled touch, flag mode, first-click protection, paused timing across navigation, right-click/F flags, a full win, a loss with an incorrect flag, difficulty changes and scrolling to a zoomed board's far corner. Additional screenshots cover Mines in the night theme and its win/loss screens. No deterministic seed or mine-layout test hook is added to production; the helper temporarily substitutes its own random generator in its isolated test profile.

The zoom regression checks actual board and cell dimensions for all nine combinations of difficulty and viewport size, rather than merely checking for a scrollbar. It fails against the previous beginner-board implementation, verifies at least 35% growth, scrolls to the final cell and checks original width/cell/flag state after shrinking. Zoom screenshots are saved for each viewport.

The square-frame regression additionally checks the display viewport, full board and individual cell width/height within one CSS pixel in automatic, zoomed and restored states, and ensures the outer viewport dimensions stay fixed when zooming. It reproduces the previous unequal zoomed viewport dimensions and covers all nine difficulty/viewport combinations.

Browser tab checks open a start-page tab without a WebView, load a typed offline address into its own view, show a fixture favicon, title and sound state (the tab is muted before a quiet tone starts, so nothing is audible), switch back to confirm the first page was kept (hidden and disabled, not reloaded), close and reopen a tab, overflow the strip with nine tabs, and verify the saved tab list. They capture the start page, the toolbar with two tabs, the browser menu and the overflowing strip for visual review.

Browser keyboard checks cover mouse/touch activation messages, editing and modifier guards, YouTube passthrough, visible video selection and live/discontinuous seek ranges. The WebView2 helper records only its own generated canvas into a temporary video, then dispatches trusted Chromium keyboard events to verify seeking, playback, speed and text-field protection. No microphone or screen capture is used.

To test first-use installation from a bundled Ambient package, with the locally supplied settings export and the extension installed in Brave:

```powershell
.\tests\smoke.ps1 -BundledAmbient
```

The helper prepares the extension beside its executable, seeds fresh per-run user directories through the production loader, verifies the imported preferences, and checks rollback and preservation after reopening. The export and browser profile stay outside Git. `-Ambient` instead prepares the extension directly in each test user's local folder.

Set `JELLY_TEST_ONLINE_YOUTUBE=1` for the optional public-video probe, which checks rendered captions, Ambient rendering when installed, and native arrow-key seeking exactly once. It uses an isolated logged-out profile and pauses the video before measuring each seek.

The mobile-remote checks exercise pairing QR lifecycle (rotation, expiry, shutdown and stale replies), credential handling, ordered direction/OK presses, held-key cancellation, coalesced volume and lock confirmation. The normal WebView2 run starts the production remote server on an ephemeral loopback port, replaces its Windows-action handler with a recorder, and loads its actual HTML/CSS/JS in Chromium. It checks real requests, token revocation, 320/390/430px layouts and captures screenshots. No LAN listener or Windows key presses are created by these remote checks.

`pairing-qr.png`, its raw RGBA pixels and dimensions use a fixed fake credential, allowing independent QR-decoder validation without exposing a real pairing. The browser smoke also dispatches one mouse down/up on a link to check that browser activation does not interrupt the click.

Storage checks block the temporary output path to prove that unchanged/reverted settings do not write, then verify failed-checkpoint retry, continuous-edit deadlines and re-arming after paused writes. Log tests count sink appends and exercise bounded storage failures; usage tests check periodic versus explicit flushes. Browser checks use real muted media, including a cross-origin synthetic stream, to distinguish active playback from paused pages before idle release. The production I/O investigation and its limits are documented in `reports/io-2026-11-15.md`; raw traces are not included in the repository or ZIP.

The reduced-cache checks validate exact YouTube worker matching, lookalike-host rejection, sandboxed-document handling and portable preference validation. Real Chromium fixtures verify both document-start and native network guards, restoring normal mode, other-origin service-worker support, and cookie/local-storage preservation. The optional online probe also exercises the reduced-cache policy with real YouTube captions and Ambient enabled.
