# Jelly Panel changes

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
