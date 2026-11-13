# Jelly Panel changes

## 1.3.2.0 — 2026-11-13

Follow-up hardening from the review (D01–D06):

- Wait for settings, notes, drawing autosaves and picture exports before closing. Serialize writes, atomically replace saved data, surface write failures, and keep the window open so a failed save can be retried. Builds now request a normal exit instead of force-killing the app.
- Replace four-digit remote pairing with random 256-bit tokens that expire after 12 hours. Bind only the selected private IPv4 address, revoke old tokens on re-pairing, move credentials out of request URLs, require authenticated POST actions, reject foreign origins, and limit failed attempts and concurrent clients. The remote page uses HTTP on the selected trusted LAN; TLS is not added.
- Persist foreground usage by local date, split samples at midnight, retain 31 days, and flush periodically and on exit.
- Add an independent estimated-FPS switch, label capture-based readings as estimates, and close capture resources when disabled. Reset counters atomically and resize the frame pool after releasing its old frame.
- Keep media calls on their worker, cancel pending operations during exit, unhook ended sessions, release artwork streams, and bound both image bytes and track metadata.
- Add a browser-page retention option (enabled by default). When releasing idle pages is selected, restore the last HTTP(S) URL on the next visit; the URL also survives restarting the app. Form contents and navigation history survive page switches only while the browser page is retained.
- Fix an additional first-stroke race found by the real WebView2 smoke test: initialize the drawing bitmap before accepting input.

Validation: 20 JavaScript checks, 114 native checks (including an ephemeral loopback HTTP integration test), production compilation, and a hidden real-WebView2 smoke test for canvas preservation, close-time persistence, browser retention/URL restoration and media-worker cleanup. Test data and WebView2 caches use temporary folders. Physical touch, mixed-DPI displays, mobile LAN access and actual sleep/resume still need device testing.

## 1.3.1.0 — 2026-11-13

Fixes from the November 13 review (B01–B10):

- Preserve drawing resolution and content when switching pages or resizing. Fit the bitmap without distortion and map touch coordinates to the displayed picture.
- Prevent near-color flood fills from looping indefinitely.
- Restore the original power plan, including the balanced overlay, and notification setting when leaving game mode or quitting. Save recovery information before changing Windows and retry unfinished restoration on startup.
- Respect a manual game-mode choice until the current fullscreen session ends.
- Restore faded volume when canceling/replacing a sleep timer or quitting; ignore callbacks from canceled timers.
- Give clipboard entries stable IDs, refresh the UI on changes, and avoid selecting a different entry after a new copy or reorder.
- Allow deleted/cleared text to be recorded again.
- Fix the calculator clear key.
- Keep the visible page consistent during overlapping loads, canceled navigation, and load failures; allow retry.
- Fix remote screenshot/lock commands and reject invalid remote commands instead of reporting success.

Validation: `tests/run.ps1` runs production JavaScript in DOM/canvas substitutes and native classes against in-memory Windows substitutes. Run `build.ps1` for the production executable. Touch hardware, mixed-DPI displays, real media apps, and sleep/resume still need hardware smoke testing.

The review's additional features and broader design changes remain separate follow-up work.
