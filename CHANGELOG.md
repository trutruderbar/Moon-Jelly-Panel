# Jelly Panel changes

## 1.8.2.0 — 2026-11-22

- Focus the dock with Ctrl+Alt+J. Use the arrow keys and Enter to open pages, Tab to move between controls, and Escape to dismiss sheets or return to the dock.
- Give the visible website keyboard focus when opening the browser or selecting a tab. Ctrl+L edits the address and F6 moves between the address bar and the website. Delayed background tabs and layout updates leave focus alone.
- Reorder tabs by dragging with the mouse or using the touch grip, or press Ctrl+Shift+Left/Right on a focused tab. Save website tab order while keeping the selected tab and its loaded page.

## 1.8.1.0 — 2026-11-19

- The Apps view now reports Windows-attributed disk reads and writes separately for an app and its recognized helpers. Its disk sort uses their sum. Details also expose the broader process I/O rates, which include pipes and devices. A new process, a reset counter or an unavailable source displays a dash until a comparable sample arrives.
- Read the disk counters from the existing x64 process snapshot when the Apps view requests an update. Use a monotonic sampling interval. The Overview labels per-device throughput as system-wide, clears disconnected devices and shows missing rates explicitly. Volume capacity and label queries run every 30 seconds or when the disk instance list changes.
- Preserve IndexedDB, service-worker registrations and offline site storage during startup cache housekeeping. Only the existing list of regenerable caches is eligible for automatic pruning.

The measurement report includes the pipe/file controls, a short browser workload and the limits of per-process attribution. [I/O verification](reports/io-2026-11-19.md)

## 1.8.0.0 — 2026-11-18

- Start hardware and process graphs at the first measured sample. Keep real zero values, draw isolated readings as points and leave gaps when an interval or a sensor reading is missing. Sorting the process table preserves its observations.
- Show the frontmost window's display number and current Hz beside the independent PresentMon FPS reading. A window moving to a different display picks up that display's rate on the next sample.
- Pause home clock, playback interpolation, meter subscriptions and card updates when navigating away, hiding the document or opening a panel overlay. Returning shows the current state immediately. A single tap on a home CPU, GPU or memory card opens its detail in Monitor.
- Give short windows three configurable page buttons and an All Pages picker with access to every section, settings and display mode. Save the pin order in portable backups. Very short windows move the dock to the bottom. Narrow layouts give the clock a full row and let Monitor scroll to the selected hardware.

Validation used 77 JavaScript tests, 250 native checks and normal-close and restore runs in WebView2. The six-second hidden-home test counted zero clock, playback and CPU card updates, and resuming showed the expected playback time. A test window crossed three physical outputs reporting 60, 60 and 180 Hz. Navigation checks covered 100%, 125% and 150% emulated scale, portrait, touch input, key activation, focus return and single-tap hardware navigation. The display test used a test window. Physical touchscreen behavior and Minecraft frame capture still require a device session.

## 1.7.3.0 — 2026-11-18

- Give Minesweeper a separate square board frame and a separate control card instead of one wide outer card. Derive both display dimensions from one square aspect ratio; remove independent height caps that made the zoomed viewport rectangular. Zoom changes only its content size, while the display frame keeps the same dimensions.
- Adapt the square to landscape, portrait and short windows, keep the controls scrollable independently, and size the heading to avoid an isolated trailing word.

Validation: the new WebView2 check reproduced the old 520.8×530.8 zoomed display at 1280×800. The focused arcade run verifies square display/board/cells (within one CSS pixel) before zoom, after zoom and after restoring, for all three difficulties and all three viewport sizes. It also verifies stable frame dimensions during zoom, enlargement, far-corner access, preserved flags and existing gameplay/input/timing behavior; screenshots were reviewed.

## 1.7.2.0 — 2026-11-18

- Fix Minesweeper zoom doing nothing when the automatic board was already wider than the old fixed minimum, most visibly on the beginner board. Enlarge the board relative to its viewport, keep a larger minimum cell size and scale numbers/flag icons as well. Label the return action "縮回棋盤" and describe scrolling while zoomed.
- Preserve cells and flags when toggling zoom, and cancel any pending long press before the layout changes.

Validation: the new real-WebView2 regression reproduced the old failure at 1280×800 (both board and cells stayed exactly the same size). With the fix, all three difficulties at 1280×800, 1080×1920 and 480×360 enlarge board/cells by more than 35%, reach the far corner through scrolling, and restore their original width and cell/flag state. The focused arcade integration run also passes the existing gameplay, touch, keyboard, timer, navigation and other game checks; zoomed screenshots were reviewed.

## 1.7.1.0 — 2026-11-18

- Add offline Minesweeper to the featured Playground collection: 9×9/10, 12×12/24 and 16×16/40 difficulties; defer mine generation until the first reveal and protect its square and neighbors on these boards. Expand empty areas, support flags and number chording, end on mine hits or all-safe-square completion, and show incorrect flags after a loss. First-click protection does not guarantee a board solvable without guessing.
- Support click/right-click, touch tap/long-press, a flagging mode, arrow-key navigation and F to flag. Cancelled touches and compatibility clicks cannot turn a long press into an unintended reveal. Offer board zoom with contained scrolling, per-difficulty fastest times in portable records, and a clock that stops on navigation/hidden documents and requires explicit resume.
- Give the new game its own illustrated card and fit four featured games in the landscape catalog.

Validation: 74 JavaScript tests, 247 native checks and real-WebView2 normal/restore smoke modes. Mines coverage includes generated counts, first-click protection at board edges/centers, immutable actions, flags, expansion, correct/incorrect chording, wins/losses, real touch long-press/cancel, keyboard flagging, paused timing, zoomed scrolling, all difficulties and 480×360 / 1080×1920 / 1280×800 plus night-theme screenshots.

## 1.7.0.0 — 2026-11-18

- Replace the Playground's default selection with three original offline games: Block Platter (8×8 placement, three-piece trays, simultaneous row/column clears and consecutive-clear bonuses), Tower (timed drops, overlap cuts, increasing speed and perfect-streak width recovery), and Color Conquest (three difficulties, solver-verified move budgets, undo, hints and scored wins). Keep previous games in Classic and Relax collections, along with the pet room, soundboard and Steam library.
- Redesign the catalog with distinct static illustrations, short rule descriptions and records. Stop generating animated card-preview canvases. Save new action-game records during play through the existing buffered settings path. Stop the tower animation on pause, hidden documents and page changes, with explicit resume; reject stale lazy imports and keep collection/tab visibility consistent.
- Fix the app grid's intrinsic dock height pushing content below short windows. Use a compact dock and side-by-side block tray in short layouts so the board and controls stay visible together; support landscape and portrait layouts.

Validation: 65 JavaScript tests, 247 native checks and real-WebView2 normal/restore smoke runs. New integration coverage exercises real touch placement/cancellation, invalid moves, Flood undo/full win, tower drop and pause/resume, lazy-load cancellation, retained collections, and 480×360 / 1080×1920 / 1280×800 screenshots. Inspiration and design choices are documented in `reports/arcade-2026-11-18.md`.

## 1.6.1.0 — 2026-11-16

- Move the sound visualizer from Monitor to Music. Monitor now contains Overview and Apps; migrate the old audio-tab preference and preserve the visual style. Include the music view preference in portable backups.
- Redesign Music with Player and Sound views, a shared media-source selector, cover art, readable track information, progress, playback/shuffle/repeat controls and the selected app's volume. Use stacked cover and controls in portrait, and compact controls in short windows. Clear old artwork and playback state when the session ends.
- Give Sound a larger plot, four labelled styles, stereo level meters, per-app signal levels and a persistent mini player. It works without a media session and describes levels as signal strength, not volume settings. Stop inactive visualizers/meters immediately on tab changes and release page polling/feeds on navigation; ignore audio-session replies from an older visit.

Validation: 55 JavaScript tests and 247 native checks; both real-WebView2 smoke modes, including isolated music command routing, signal meters, saved styles, ended-session cleanup, feed release, 480×360 / 1280×800 / 1080×1920 layouts and night-theme screenshots. Existing browser-tab, Ambient preference, keyboard, storage, dock, remote, backup and persistence checks remain passing. Physical touch and individual music-app compatibility still depend on the device/app.

## 1.6.0.0 — 2026-11-16

- Add browser tabs (up to 12). Each loaded tab has its own WebView2; switching only hides and disables the previous view, so its page, form state and playback continue. Links and pop-ups that open a new window become a tab next to their opener (with `window.opener` preserved); `window.close()` closes that tab. Closing remembers the last ten tabs for reopening, and the open tabs (address and title only) are restored lazily after a restart. They are kept in settings, never in backups.
- Redesign the browser page into two clear rows. The tab strip shows favicon, title, loading and sound state, with a close button and a sticky "+" that stays visible when the strip scrolls. Long-press a tab to duplicate, mute or close other tabs. Closing shows an undo toast. The address bar shows a lock and the host with a dimmed path (Google searches show the query), turns into a field when tapped, and has a bookmark star plus a loading bar; reload becomes stop while loading. Rarely used actions (reopen, duplicate, bookmarks, Ambient settings, close others) moved into a "⋯" menu, and Ambient settings now open in their own tab.
- A new tab shows a start page instead of an empty view: a large search field, bookmark tiles (long-press to edit) and recently closed tabs. Bookmark chips no longer crowd the toolbar.
- Idle release (when "keep browser" is off) now covers all tabs: it waits until no tab plays audio or video, then releases every view while keeping the tab list. Only the visible tab receives keyboard focus requests; background pages cannot pull focus. Cache-policy scripts and service-worker bypass are tracked per tab.

Validation: both real-WebView2 smoke modes pass, including new tab checks (start page without a view, typed address in its own view, favicon, title, mute and sound indicator on an offline fixture, background page kept when switching, close/reopen, overflowing strip, saved tab list) and screenshots of the start page, toolbar, menu and overflow. The JavaScript unit suite was not run because Node.js is not installed on this machine; it does not cover the browser page itself. Real pop-up sign-ins and favicons of live sites still need a check on the device.

## 1.5.3.0 — 2026-11-15

- Batch changed settings in memory after three quiet seconds, with a fifteen-second checkpoint during continuous changes. Skip identical values and snapshots reverted to the last commit. Preserve pending changes after failure, back off automatic retries, and re-arm paused writes after restore cancellation. Explicit close/backup flushes retain durable completion.
- Buffer routine log entries for five seconds with a bounded 65,536-character tail. Flush healthy full buffers before losing entries; flush errors and normal shutdown immediately. Usage statistics now checkpoint every five minutes, reducing the previous thirty-second write frequency; normal exit still flushes them.
- Fix opt-out browser retention so a paused media session cannot hold the hidden page indefinitely. Check active audio/media and HTML media in all frames before release, perform the media-worker query without blocking the UI, and recheck view identity/visibility after asynchronous work. Preserve active muted and cross-origin video playback.
- Add an enabled-by-default, reversible YouTube reduced-offline-cache setting. Prevent its `/sw.js` app-shell worker from creating a large redundant offline copy, bypass its worker for YouTube page requests, and unregister only that worker without deleting existing caches, downloads, cookies or login storage. Other origins, extension workers and ordinary HTTP cache retain their behavior; switching applies to the next page load. Include the boolean preference in portable backups.
- Record an ETW investigation distinguishing process I/O from physical disk traffic in `reports/io-2026-11-15.md`. The measured 1.5.2.0 home-page idle sample averaged approximately 2.4 kB/s physical reads and 20 kB/s physical writes; the user's earlier 17 MB/s video/site conditions are not established by that sample. Keep WebView2 and persistent profile storage rather than forcing a memory-trim or cache-reset workaround.

Validation: 53 JavaScript tests, 245 native checks, production compilation and both real-WebView2 smoke modes. Coverage includes storage buffering, browser idle playback, offline-worker guards and opt-out, ordinary-origin compatibility, and cookie/local-storage preservation. An online YouTube probe verified captions, native keyboard controls, Ambient rendering and all 50 extension preferences with reduced caching enabled. In fresh logged-out profiles playing the same public clip, the prior cache policy retained 46,593,933 bytes of `yt-appshell-assets`; reduced mode created no such cache. The old-policy video trace averaged 1.73 MB/s attributed physical writes during its first-load sample. The final Windows elevation prompt was cancelled, so no post-policy physical-I/O percentage improvement is claimed.

## 1.5.2.0 — 2026-11-14

- Show a locally generated pairing QR Code under Settings → Phone remote while a valid pairing is enabled. Include the complete fragment credential, refresh on rotation/interface changes, clear it on shutdown/expiry, ignore stale replies, and stop timers when settings close. Vendor Project Nayuki's MIT encoder with its license and source hash; no pairing data goes to an external QR service.
- Replace the mobile page with a responsive remote layout: a directional pad and central OK, Back/Tab/browser-back, media and volume controls, desktop/window/fullscreen actions, screenshot tool, sleep timers and a confirmed lock action. Support held directions without queued repeat bursts, preserve a quick following OK, and stop holds on cancellation/hiding/disconnection. Use fixed command-to-key mappings for the foreground window.
- Add authenticated, read-only connection/expiry probes. Display connection loss and revoked pairing, disable controls when disconnected, and keep credentials in the fragment/session plus authenticated POST headers. Serve only the three explicit frontend files with appropriate MIME types and a same-origin content policy.
- Defer mouse-requested browser activation until the click has completed, and avoid refocusing an already-focused browser, so native activation does not interrupt mouse-down/up when selecting a video. Keep touch and keyboard-shortcut behavior.
- Match Ambient settings-page completion to its navigation ID so a cancelled preceding navigation cannot report a false extension-load failure.

Validation: 50 JavaScript tests, 223 native checks and both real-WebView2 smoke modes. A loopback-only recorder verified actual mobile requests for directions, OK and volume, read-only status, revoked tokens and lock cancellation without sending Windows input. Real Chromium renders were checked at 320/390/430 CSS pixels for overflowing text. An independent jsQR 1.4.0 decoder recovered the complete URL/fragment from the captured QR image. A single trusted mouse press/release opened a link with browser keyboard handling enabled; physical mouse/touch and a real phone on the LAN remain device checks.

## 1.5.1.0 — 2026-11-14

- Let an explicit mouse click in the embedded browser, or its new keyboard toolbar button, activate keyboard input. Keep panel text fields, browser text fields and browser keyboard mode separate; release temporary keyboard focus on page hiding or deactivation. Touch-only browsing retains the foreground game's keyboard focus. Escape releases keyboard mode outside fullscreen.
- Preserve YouTube's native shortcuts. Add a fallback for visible HTML5 videos on other sites: seeking, play/pause, volume, mute, speed, fullscreen and captions. Respect text editing, modifiers, composition, native buttons and already-handled site events. Support messages from nested browser frames.
- Build portable ZIPs in an isolated temporary directory without interrupting the running panel. With `package.ps1 -IncludeAmbient`, include only the extension code, license and an explicitly validated visual-settings export. Audit the archive for profile and personal data before publishing it.
- Seed bundled Ambient files into a fresh user's local storage on first browser use, without requiring Brave or overwriting existing package contents/preferences. The supplied local distribution includes Ambient light 2.38.17 and the 50 provided visual preferences; those private preferences remain outside Git.

Validation: 45 JavaScript tests and 212 native checks. Both real-WebView2 smoke modes passed with the bundled extension seeded into fresh data folders and all 50 preferences verified. Trusted Chromium key events exercised seek/play/pause/speed on a recorded canvas video and preserved text input. An online YouTube probe verified native five-second arrow-key seeking without double handling, rendered captions and the enabled Ambient canvases. Physical keyboard focus across the user's elevated panel and other windows remains a device check.

## 1.5.0.0 — 2026-11-14

- Support an optional local Ambient light for YouTube extension in the embedded browser. Enable WebView2's extension API, validate the extension identity, and load a stable per-user copy of the version already installed in Brave. Keep Brave and the source export unchanged.
- Add `install-ambient.ps1 -SettingsFile <export.json>` to prepare the package and preferences. Exclude store metadata reserved by WebView2, keep installed package contents immutable, stage new packages before moving them into place, and preserve the MIT license.
- Import through the extension's own settings page, then verify every exported value against `chrome.storage.local`, including its `blur` to `blur2` mapping. Roll back imports that warn, fail or change values. Remember the source hash inside the extension so later local adjustments survive reopening the browser.
- Add an Ambient settings button to the browser toolbar. Keep the package and personal preferences outside Git and the portable distribution; the regular panel backup does not include extension data.

Validation: 37 JavaScript tests, 202 native checks, and both WebView2 smoke modes with Ambient installed. All 50 supplied Brave preferences matched after import. Integration checks cover warned-import rollback and preference preservation across browser recreation. An optional online YouTube probe confirmed the Ambient element, enabled state, rendering canvases and player settings button; its ambient glow and captions were visually checked in the captured frame.

## 1.4.5.0 — 2026-11-14

- Keep display-related ETW events enabled in PresentMon. The `--no_track_display` optimization prevented this machine's Minecraft `javaw.exe` / `Other` runtime path from emitting any frame records. GPU-duration and input tracking remain disabled; FPS still uses `msBetweenPresents`, independent of display cadence.
- Add a short captured Minecraft CSV fixture (only its PID is normalized), including the driver's zero swap-chain address. Make the collector integration fixture reproduce the observed missing-event behavior when display tracking is disabled.

Validation: two concurrent elevated five-second traces of the same running Minecraft process produced no stdout with display tracking disabled, and 892 frame rows with it enabled. The new integration regression failed with the old flags and passes with the fix; 37 JavaScript tests, 185 native checks and both WebView2 smoke modes pass. After updating and restarting the elevated production application, its live tracker reported Minecraft at 177.7 FPS in the observed sample.

## 1.4.4.0 — 2026-11-14

- Fix parsing the bundled PresentMon 2.6.0 `--v1_metrics` output: its actual frame-time column is `msBetweenPresents`, while the reader incorrectly required `MsBetweenPresents`. Match headers without case sensitivity and tolerate a BOM and surrounding whitespace.
- Test the exact collector header and Minecraft-style `javaw.exe` / `Other` runtime rows. The integration helper now emits the real schema instead of matching the parser's incorrect capitalization.
- Distinguish missing frame events from unsupported data in the FPS label. Log target/state transitions once, including the selected executable and PID, to make actual game capture failures diagnosable.

Validation: the new real-schema regression failed before the fix and passed afterward; 37 JavaScript tests, 184 native checks, and both WebView2 smoke modes pass. Live Minecraft capture still requires validation in the elevated running application.

## 1.4.3.0 — 2026-11-14

- Use the real Windows browser identity instead of spoofing Android. Route legacy mobile YouTube URLs to the desktop site while preserving video IDs, playlists, queries and fragments. Disable accidental pinch magnification and swipe history navigation.
- Make YouTube vertical touch scrolling follow finger movement without a release fling. Scroll the nearest overflow container, including comments, clamp at its boundaries, and clear interrupted/multi-touch gestures. Preserve taps, horizontal carousels, text input and video-player controls. Other sites keep their scrolling behavior.
- Bound YouTube community-post images to 48% of the viewport height (up to 420 px). Keep enabled caption overlays above the player without forcing disabled subtitles to appear.
- Wait for shared embedded-browser initialization on concurrent layout requests; allow retry after initialization failure.

Validation: 37 JavaScript tests and 182 native checks. Both WebView2 smoke modes exercise real Chromium touch gestures against offline YouTube-origin fixtures, nested scrolling, a loaded 2000-pixel image, CC toggling and fullscreen-sized native bounds. Chromium denied the fullscreen API in the invisible helper, so its actual user-triggered transition remains a device check. An optional online probe loaded a public YouTube video, received subtitle data and verified visible caption text; the captured frame was visually checked. Physical touch and all videos/sites are not exhaustively covered.

## 1.4.2.0 — 2026-11-14

- Replace Windows.Graphics.Capture frame-arrival counting with PresentMon 2.6.0 process Present timing. The old counter measured capture delivery and could track monitor cadence instead of game performance.
- Track the foreground process in windowed, borderless and fullscreen modes. Keep automatic fullscreen game mode independent. Compute the recent dominant swap chain's presentation rate; do not sum multiple chains or use pipe-delivery frequency. Clear stale readings.
- Show process FPS and screen Hz separately. Missing samples, unsupported data and ETW access denial display an explicit state with no numeric FPS. Keep FPS visible independently of GPU encoder telemetry.
- Bundle the official standalone collector and MIT license, pin its SHA-256 in the build, and stop only the panel's unique tracing session. Do not install a service, capture images or request elevation automatically. ETW requires administrator or Performance Log Users rights.

Validation: 32 JavaScript tests, 177 isolated native checks, production-source compilation, and both WebView2 smoke modes. Tests cover timing/locale/CSV parsing, dominant swap chains, stale data, collector cleanup/backoff, and separate FPS/Hz UI states. The real collector correctly reported access denied on this account; actual gameplay readings require ETW permission and remain unverified here.

## 1.4.1.0 — 2026-11-14

- Fix dock slide selection being cancelled by Chromium's default touch panning. Let the dock own its gestures with `touch-action: none`.
- Select the nearest page across button gaps and rail padding. Track the initiating pointer so another finger cannot overwrite or commit the gesture; release outside the page rows cancels selection.
- Restore the actual page indicator after pointer cancellation or lost capture. Support keyboard/assistive clicks and suppress duplicate compatibility clicks after a pointer selection.

Validation: 31 JavaScript tests and 161 isolated native checks. A real WebView2 test reproduced the failed home-to-draw touch slide before the fix and passed afterward. Both normal-close and restore smoke tests cover Chromium touch dragging, gap/padding taps, repeated alternating taps with a hidden secondary browser, and existing persistence/restore checks. Chromium input is injected through DevTools; physical Windows touch routing still needs device verification.

## 1.4.0.0 — 2026-11-13

- Add **Settings → Data and maintenance → Backup and restore**. Export portable preferences, shortcut configuration, notes/checklists and the current drawing to a versioned `.jellybackup.json` file. Export first waits for pending edits to be saved.
- Preview the source version, section counts, drawing size and shortcut targets before applying a backup. Restore each section independently; machine-specific window/display settings, cached data and remote pairing credentials stay local. Existing program/file paths may need editing on another PC.
- Validate the format, settings, shortcut action types, note identities and PNG dimensions before any restore. Limit backup files to 64 MB and drawing rasters to 16 million pixels. Do not execute imported shortcuts during restore.
- Keep the selected original files under the configuration folder's `restore-history` directory. Journal multi-file restores, roll back failures, and recover interrupted restores before loading settings on startup. Pause old-page writes and restart after success so stale UI buffers cannot overwrite restored data.
- Add a diagnostic view for WebView2, storage permissions, OCR languages, monitor brightness, audio devices, media control, monitoring, optional sensors, estimated FPS and remote pairing. Provide specific remedies and a copyable summary without notes, shortcut contents or pairing credentials. No device-control or screen-capture action is triggered by a diagnostic check.
- Filter absent optional content from sheets so conditional sections do not display a literal `null`.

Validation: 25 JavaScript tests, 161 native checks, production compilation, and real WebView2 smoke tests for both normal closing and restore/restart preparation. The smoke tests exercise the diagnostic and restore-preview UI, confirm that preview/cancel do not apply data, and verify that old page buffers cannot overwrite restored notes or drawings. Screenshots were visually checked. Physical touch, multi-monitor DPI, mobile LAN use and actual sleep/resume remain device tests.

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
