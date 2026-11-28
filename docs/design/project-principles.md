# Text to Speech: guiding principles (14 principles, reviewed; for Kevin to approve)

Date: 2026-11-28. A principle says what we value and why. The practices under it are how it shows up today and can change. When a situation isn't covered, ask which user-visible promise would change. Product choices Kevin made are in `design-decisions.md`; the findings are in `maintainability-review-and-standards.md`.

Reviewed twice by five reviewer lenses (lead engineer, new engineer, hiring manager, UX, reliability and performance) who also read the code, with Kev, Ana, Sam and Dev as the user personas. Where the project doesn't yet follow a principle, that is listed under Known debt at the end, not hidden inside the principle. Overlap between principles is fine. A merge into 10 was tried and reverted: Kevin prefers these 14.

## The user
1. **The listener's flow is never interrupted.** Nothing steals focus unless the user clicked or pressed a hotkey; no modal dialog during a read; Stop is instant; pause resumes at the same word. A fallback notice may interrupt once. Code: `Core/Shell/PopupPolicy.cs`, `Api/Arbitration/ReadArbiter.cs`.
2. **The user is in control and behavior is predictable.** Stop, skip, mute, rate and volume always work and are reachable by keyboard, hotkey and tray; the same input sounds the same however it was sent; nothing reads aloud without an opt-in the user can see; a deliberate action by the user (a manual read, hotkey or button) is never blocked by quiet hours, headphones or mute, which are restrictions on API callers only; when a caller is held back, the reason is shown, and an optional popup can offer to override quiet hours for that caller. Code: `Api/Arbitration/ReadPolicy.cs`.
3. **Inclusive by default.** Accessibility is a floor: every screen keyboard-reachable, controls named for screen readers, no color-only state; first run works with zero setup; a new setting needs a reason and a recommended default (this is the brake on settings clutter). Code: `SettingsWindow.xaml(.cs)`, popup windows.

## Trust
4. **Fail audibly or visibly, never silently.** A failing voice falls back and says so once, plainly, naming the source; "shown" means announced to a screen reader or spoken, not only a toast or the log; a timeout that only logs is a silent failure; every "why" decision is logged. Code: `AppLog` (`Core/Diagnostics/RollingLog.cs`).
5. **Never lose what the user made or chose.** Settings, filters, hotkeys and typed text outlast any version: atomic versioned writes, corrupt files set aside, additive changes, old-file tests; a bad setting is recoverable. Code: `Core/IO/JsonFileStore.cs`, `AtomicFile.cs`.
6. **Text stays private and the door is closed by default.** Read text stays on this machine unless the user chose otherwise and is never logged; clipboard and screen are read only on explicit action; the local API listens on loopback only, checks token, host and origin, and limits input. Code: `Api/ApiSecurity.cs`, `LocalApiServer.cs`.
7. **It runs for days without growing or wedging.** Memory, disk, queues, caches, logs and concurrent requests are bounded; every outward wait has a timeout and cancel; a dead engine or hung call never blocks the app; it recovers from a crash without the user doing anything. Code: `Core/Speech/SynthesisQueue.cs`, `Core/Diagnostics/RollingLog.cs`.

## Craft
8. **Speed is a feature, and we measure what we promise.** First word fast; prewarming is built in; a change to engine, queue or prewarm shows before/after numbers from the local benchmark; a time-to-first-audio budget is set once a baseline is measured, not invented. Code: `TextToSpeech.Windows.Tests/NeuralBenchmark.cs` (local only).
9. **The edge is a small, stable promise.** Callers send plain text and get good results; speed work stays inside the app; the API changes additively, errors have a stable code plus a sentence, clients ignore unknown fields, removals are written down. Code: `docs/api/compatibility.md`, `Api/ApiRouter.cs`.
10. **One home for each fact, and dependencies point one way.** One source for the Node client, filters, settings storage, package versions; choices are enums inside, strings at the edge; Core knows nothing about Windows, Api depends on Core only, windows only wire; engine, clock, file system and UI hook are passed in so failures can be injected; big files shrink as they are touched. Code: `Core/Reading/ReadingController.cs`.
11. **Changes are proven.** Behavior and bug fixes ship with tests (a bug fix with a test that failed first); risky paths use fakes; checks a test can't reach (focus, screen reader, hotkeys) go in a try-locally checklist.
12. **The repo explains itself and is honest about its limits.** README with pitch, build/test/run commands, license and CI status; a one-page architecture map and a testing guide; known debt and what the cloud build can't test are written down.

## Agility
13. **We build with agility in mind: modular and reusable across platforms and features.** Parts can be swapped, added or dropped without disturbing the rest, so the UI, a feature or a whole platform can change quickly and shared parts are reused, not rewritten. Practices:
    - *Seams:* UI sits behind clear seams (windows call Core through small interfaces, no logic in code-behind); a feature is a module with a narrow interface, not threads of code through the windows.
    - *Platform-neutral core:* Core and Api know nothing about Windows or WPF, so a new front end (another OS, a phone companion) reuses them as they are; Windows-only code stays in the app project.
    - *Reuse over copy:* a new UI or feature starts as a view over Core and shared parts, never a copy of window logic.
    - *Swappable parts:* engines, voices, filters and plugins are chosen through interfaces, so adding one does not mean editing the others.
    Code today: `Core/Reading/ReadingController.cs` (engine, clock and UI hook passed in), `Core/Shell/PopupPolicy.cs`. Not yet present: most seam interfaces (Core has one interface; `MainWindow.xaml.cs` is 1,122 lines of logic).
14. **We try new ideas cheaply, then firm up what works.** UI concepts, features and platforms are tested before they are built in, so trying one is cheap and so is dropping it. Practices:
    - *Marked and apart:* an experiment lives in its own folder (for example `TextToSpeech/Experiments/<name>/`) with a header giving owner, goal and review date, behind one Experimental flag or plugin seam (a single setting under Advanced, off by default, read through one class).
    - *Easy to drop:* it keeps its own files and keys, safe to delete, and adds nothing to the stored data or API shape; if it is not promoted by its review date it is removed. A crash during startup turns experiments off, and a failing experiment falls back to the stable app.
    - *Still bound by the floor:* it obeys principles 1 to 7 (it never removes or moves Stop, skip or mute, never steals focus, is bounded and logged) and meets the accessibility floor before users are asked to judge it; "better" includes "no worse by keyboard or screen reader".
    - *Judged, then promoted:* it starts with a one-line goal and how it will be judged (does it work, and do Kev, Ana, Sam and Dev find it better). Once proven it is promoted in a themed PR with a proper refactor (tests, docs, architecture map, one home); until then tidiness (10 to 12) is relaxed for it.
    Not yet present: the experiment folder and the flag.

## When principles collide
Never losing user data and the user's deliberate control come first, then privacy and not interrupting the listener, then speed, then tidiness. Tidiness (principles 10 to 12) is relaxed inside a marked experiment and restored when it is promoted; principles 1 to 7 never are. Decided by Kevin: a deliberate manual read always beats quiet hours and mute; those apply only to API callers, not to the user.

## Known debt (principle, gap, where). Updated 2026-11-28 after the refactor pass; counts drift, so check with grep and `wc -l`.
- **12:** README now has build, test, docs links and the license status; CI has a badge. No LICENSE file: Kevin has not decided (none is not MIT, so none is added). `PlainRules/LICENSE` is an MIT placeholder that says so; it needs the same decision. Changelog or Releases still open.
- **4:** Core and Api now log failures (exception type and route only, never text, query or token): API request failures, neural fallback, speech failure, settings and hotkey save failures, clipboard restore. Still silent: some best-effort catches (`PcmPlayer`, startup registration, `SingleInstance`, `ConnectionInfo`, `CustomFilterLibrary` folder listing); prewarm timing only goes to `Debug.WriteLine`.
- **7:** body-read deadline on the API (10 s) and a cap on remembered closed handoffs now exist; a pump failure no longer wedges the synthesis queue. Still open: no timeout or watchdog on synthesis (`NeuralSpeechEngine.cs`, `SapiSpeechEngine.cs`; a native call cannot be cancelled and a naive deadline would fire on a cold model load and switch the user's voice), no cap on concurrent API handlers (must not count long polls or event streams), no per-read stall timeout in `VoiceDownloader` (it has a 30-minute total timeout and a hash and size check).
- **3:** controls in the main window, popup, settings, agent settings, voice download and region selection now have names; Stop, Skip, Back, Play and Clear and the option buttons are reachable by Tab; quiet hours is validated HH:mm. Still open: region selection is mouse only (it carries a hint to use the selection hotkey), contrast of the grey glyphs, no full accessibility audit with Narrator, text size of chrome.
- **1 and 2:** verified in code: manual and hotkey reads do not go through `PolicyEvaluator`, so quiet hours, mute and headphones restrain API callers only; the API raise does not use `MainWindow.BringToFront()`. There is no automated test for the hotkey path (it is WPF code); it is on the try-locally list.
- **13:** few seam interfaces in Core; `MainWindow.xaml.cs` and `ReadingDisplay.cs` are logic-heavy, so a new UI concept or platform would copy window logic today. Not met; deferred because it cannot be verified without a compiler.
- **14:** `TextToSpeech/Experiments/README.md` holds the header template. The Experimental flag class is not built yet; add it with the first experiment.
- **10:** `Filters.cs` still sits outside Core (its types are internal; moving them is its own change); prewarm hint bookkeeping sits in `Api/ReadingHost.cs` (to move only with benchmark numbers); the Node client is stored twice on purpose (a plugin must be self-contained) with `scripts/sync-plugin.mjs` and a test keeping them equal; three settings persistence paths remain (`HotkeySettings.cs` now keeps a copy of a corrupt file but is not yet on `JsonFileStore`); test packages differ between projects. Speak mode is now an enum inside the app (`SpeakMode`); settings modes are still strings.
- **8:** the benchmark exists but is local only; no stored baseline and no prewarm budget.
- **6:** `api.json` (holds the token) is in the user's local app data without tightened permissions; fine for one user, should be stated.

## Reviewer sign-off
Approved without conditions: 1, 5, 6, 9. Approved on the condition that the debt above stays visible and gets fixed: 2 (confirm quiet hours bypass), 3 (needs one accessibility audit), 4, 7, 10, 11 (confirm CI runs the tests), 12 (needs README, license decision), 13, 14. 8 is conditional on keeping "set once measured".

## Open items
- License: TODO, undecided. Do not add MIT or any license until Kevin decides.
- Changelog or GitHub Releases: still open.
- Optional popup to override quiet hours for API callers, if wanted.
