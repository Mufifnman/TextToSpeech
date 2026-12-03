# Maintainability review and project standards

Date: 2026-11-28. Scope: the whole app at the combined test branch (`claude/project-thread-06wsbt`: master plus 15 PRs), plus PR 38 (voice reply box). Read only; nothing compiled (the cloud cannot build the Windows app). Part 1 is the review, ranked. Part 2 points to the agreed standards doc.

What I assumed: "standards" means a short written rule set the project and every thread follow (architecture, naming, tests, PRs, compatibility, logging, performance), not a coding-style tool. If you meant tooling too, `.editorconfig` plus analyzers is a small follow-up.

## Verdict

The architecture is in good shape where it matters. `TextToSpeech.Core` has no WPF or Windows references, `TextToSpeech.Api` references only Core, and `ReadingController` takes its engine, clock and UI-thread hook as parameters so it is testable with fakes. Settings files are versioned and written atomically. There is an API compatibility doc, and Core and Api have about 330 tests. The weak spots are: the window class, a duplicated Node client, almost no logging, one design-rule leftover (`questions`), and a few places where the same fact is written down twice.

## Part 1: Findings

### Fix now (before or while consolidating the PRs)

1. **The `questions` field still exists on the combined branch, against the "app never detects questions" rule.**
   `TextToSpeech.Core/Reading/QuestionList.cs` and the `request.Questions` branch in `TextToSpeech.Api/ReadingHost.cs` (`SpeakAsync`, around line 358) are still there. `QuestionList.cs:93` even looks for a trailing "?". PR 38 deletes the file, so whichever bigger PR carries PR 38 must carry that removal. Also: the error text in `ReadingHost.cs` (pauses with filters) still says "Use questions", and `docs/design/markdown-and-question-pauses.md` is named for questions. `docs/api/compatibility.md` says removing a field needs a new `apiVersion`; decide explicitly whether this removal is allowed without a bump (nothing outside this repo uses it yet, so probably yes) and write that decision in the doc.

2. **The Node client is stored twice.** `integrations/tts-client.mjs`, `integrations/cli/tts.mjs` and `integrations/mcp/tts-mcp.mjs` are byte-identical to the copies under `plugins/tts/` (checked with diff), with two READMEs and two test suites. A test keeps them equal, but every change (PR 38 touches all six files) is done twice and conflicts double. Pick one source (`plugins/tts/`, since that is what ships) and delete or generate the other.

3. **Logging is nearly absent.** `AppLog` (a rolling log in Core) is used in only two files: `App.xaml.cs` and `Shell/TrayIcon.cs`. Of 49 `catch (Exception)` blocks, about one logs. `LocalApiServer.cs` has several catches (lines 93, 123, 125, 237, 244, 259) that swallow errors silently; `HotkeySettings.cs:62,89` swallow a corrupt file. When something goes wrong on Kevin's PC the log will be empty. Minimum: log API request failures, engine failures and voice fallback, prewarm decisions, arbitration decisions (why a read was skipped: quiet hours, headphones, muted), and every settings fallback.

4. **PR 38 is based on a master that still has the stray files** (`XMLFile1.xml`, `TextToSpeech/pingme.txt`, a OneNote `.nupkg`) that PR 21 deletes. When PR 38 is folded in, make sure they do not come back.

### Fix soon (next one or two PRs)

5. **`MainWindow.xaml.cs` is 1122 lines with 81 members and no tests.** It holds voice menu, filter menu and custom-filter commands, hotkey wiring, the popup, OCR region reading, speed and volume, the auto-clear timer, input box expand/collapse, the API adapter (`BuildAppControl`, line 201) and window appearance. PR 38 adds about 120 more lines. The good pattern already exists (`ReadingController`, `PopupPolicy` in Core): keep moving decisions into Core and leave the window as wiring. Suggested cuts: filter and voice menus, hotkey set-up and handlers, popup coordination, the `IAppControl` adapter. `ReadingDisplay.cs` (628 lines) and `FilterEditorWindow.xaml.cs` (536) are next; no UI tests exist for any of them.

6. **`ReadingHost.cs` (708 lines) does too much.** `SpeakAsync` validates, applies filters, builds pauses, picks the mode, resolves the prewarm hint, inserts text, starts playback and shows the popup in one method. Prewarm hint bookkeeping (`HintKey`, `ResolveHint`, `PrewarmAsync`, `CancelPrewarmAsync`, lines 111-211) is cache logic sitting in the API layer; it belongs next to `SynthesisQueue` in Core so a hotkey read gets the same benefit, with the API only translating requests. Status and DTO building (`Snapshot`, `PauseList`, `QueuedSessions`) can be its own class.

7. **Modes and choices are strings.** `"queue" / "interrupt" / "if-idle"` appear in `ApiRouter.cs`, `ReadArbiter.cs` and `ReadingHost.cs`; `AppSettings` stores `AgentAutoRead` ("off/announce/reply") and `AgentFocusMode` ("off/next/now") as strings and re-validates them in `ToReadPolicy()`. A typo compiles. Use enums inside the app and strings only at the JSON edge.

8. **Several ways to save settings.** `AppSettings` and filter settings use `JsonFileStore` (versioned, atomic, backs up a newer file). `HotkeySettings.cs:57,87` has its own load and save with no version and a silent catch. `ConnectionInfo.cs` (api.json) has another. Move hotkeys onto `JsonFileStore`.

9. **Namespace clash forces `global::` prefixes.** `TextToSpeech.Shell` (app) and `TextToSpeech.Core.Shell` (Core) both exist, and code has to write `global::TextToSpeech.Core.IO.AtomicFile` (`HotkeySettings.cs`, `TrayIcon.cs`). Rename Core's to something that does not collide.

10. **Legacy filters live in the app assembly and are shared with tests by file link.** `Filters.cs` (205 lines, static, one open TODO) is compiled into `TextToSpeech.Tests` through a `<Compile Include=... Link=...>`. Meanwhile PlainRules and `CustomFilterLibrary` (Core) are the newer system, and `CustomFilterManager` is a static in the app. Two filter systems with different homes is the largest "old vs new" leftover. Move `Filters` to Core (or retire it behind PlainRules) and delete the link.

### Can wait

11. **Test setup drift.** `TextToSpeech.Api.Tests` uses xunit 2.6.2 and Test.Sdk 17.8.0; the other three use 2.9.2 and 17.11.1. Use one `Directory.Packages.props`.
12. **Test coverage shape.** Core 164 tests, Api 164, Windows 60 (some local-only), app logic 30, PlainRules its own. Untested: the window, popup, `ReadingDisplay`, `NeuralSpeechEngine` (local-only tests only). Acceptable for now; the answer is item 5 (smaller pieces), not a UI test framework.
13. **Settings shape.** `AppSettings` is about 45 flat properties. Fine today; when per-source profiles or popup placement arrive, group into sections (Popup, Agents, Reading) before adding more, with a version bump and migration.
14. **Plugin text trimming is duplicated.** `plugins/tts/lib/speakable.mjs` lines 19-21 and 55-57 repeat the same cut-at-sentence-end code. It truncates to a length cap, it does not chunk for speed, so it does not break the "callers never chunk" rule, but it wants one helper.
15. **`ChunkLongSentences` is a user setting** (`AppSettings.cs:22`). It is inside the engine as the rule requires, but a toggle that only tunes speed invites turning off a hard requirement. Move it under "Advanced" or remove it once benchmarks are stable.
16. **Small things:** `Utilities/Utilities.cs` and `Singleton.cs` are catch-all names; two `async void` handlers (fine if both are event handlers); the `TextToSpeech.Speech` namespace is split across Core and the app, which works but is easy to misread.

### Design rules check

- **App never detects questions:** met by the new pause code (callers mark pauses, ids come from the caller). Not met by the leftover `QuestionList` (item 1) until PR 38 is in.
- **Speed lives inside the app, callers never chunk:** met. Chunking is in `NeuralSpeechEngine`; the Node client only sends text (and optional prewarm hints, one per agent, which only prepare audio).
- **Send method must not change rendering:** nothing in the review contradicts it. `applyFilters` together with `pauses` is rejected, which is correct, but the message needs fixing (item 1).
- **Prewarming is a hard requirement:** implemented and benchmarked, but its hint logic is in the API layer (item 6). Keep the benchmark runnable so a refactor cannot silently slow it.

## Part 2: Project standards

Superseded by the agreed set in `project-standards.md` (four perspectives drafted, challenged each other and reconciled; includes personas).
