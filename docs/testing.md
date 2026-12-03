# Testing guide

## Two kinds of tests
- **Goal tests (permanent):** check what a feature or the project is FOR, through stable edges (HTTP API, public Core surface). Tagged `[Trait("Tier", "Goal")]` plus `[Trait("Goal", "QI-4")]`. They change only after discussing the goal (see [goals/README.md](goals/README.md)).
- **Implementation tests (replaceable):** everything untagged. They check the current design and can be rewritten freely as long as the goal tests pass.

**Run locally, before a PR (this project does not rely on CI):**
1. `node scripts/check-goals.mjs` (every goal has a test, a hand check below or a reason).
2. `dotnet test TextToSpeech.sln --filter "Category!=LocalOnly"` (everything), or `--filter "Tier=Goal"` for just the goals.
3. The hand checks below that your change could affect.

The cloud build environment has no .NET SDK, so only Windows CI (GitHub Actions, `.github/workflows/dotnet-desktop.yml`) compiles and tests the app. Run these locally before pushing when you can.

| Project | Target | Covers | CI step |
| --- | --- | --- | --- |
| `TextToSpeech.Core.Tests` | net8.0 (any OS) | Reading controller, document, splitter, markdown, synthesis queue, file stores, log | Test Core |
| `TextToSpeech.Tests` | net8.0-windows | Filters (links `Filters.cs` from the app) | Test filters and app logic |
| `TextToSpeech.Api.Tests` | net8.0 (any OS) | Router, security, sessions, arbitration, reading host, real loopback HTTP | Test local API |
| `TextToSpeech.Windows.Tests` | net8.0-windows | WPF pieces (themes, popup, display), audio, OCR | Test Windows pieces |
| `PlainRules/PlainRules.sln` | net8.0 | The rule engine | Test PlainRules |
| Node tests | node | Client, CLI, MCP, plugin (copies must stay equal) | Node step |

`LocalOnly` tests (OCR, `GapProbe`, `NeuralBenchmark`) speak aloud or need downloaded voices; CI skips them with `--filter "Category!=LocalOnly"`. Run them on a dev PC: `dotnet test TextToSpeech.Windows.Tests --filter "Category=LocalOnly" --logger "console;verbosity=detailed"`.

## Where the tests live
The November 2026 consolidation (what was cut, why, and goal-test changes awaiting a decision) is in [test-consolidation.md](test-consolidation.md). Before adding a test, check that no goal test already says the same thing.

- `TextToSpeech.Api.Tests/Goals/`: goal tests. `FullStackRig` wires router, arbitration, reading host, controller and a scripted engine as the app does, so goal tests talk HTTP-shaped requests only.
- `*/Adversarial/`: hostile input, command storms, hung engines, races, boundaries and bounds (implementation tier: they pin invariants, not exact sequences).
- `TextToSpeech.Windows.Tests/SettingsFixtureTests.cs`: settings, hotkeys and filters files as older versions wrote them.

## Rules
- A bug fix ships with a test that failed first. Behavior ships with tests; risky paths use fakes (engine, clock, file system, UI hook).
- A change to engine, queue, prewarm, chunking or filters pastes before/after numbers from `NeuralBenchmark` (local only; CI cannot show them). No time-to-first-audio budget is set yet: it is set once a baseline is measured.
- Logs must never hold read text, queries or tokens; log exception types and routes.
- CI fails the build if the removed identifiers `QuestionList` or `DetectQuestion` come back.

## Try locally (things no test reaches)
Items name the goal ids they cover (`PRJ-n` project goals, `QI-n` quiet-hours inbox, `QP-n` question pauses, `VR-n` voice replies); `scripts/check-goals.mjs` requires every `[manual]` goal to appear here. Add a "last checked" date when you run one.

Goal checks by hand:
- **QI-3** With quiet hours on, a hotkey read (Alt+R) and a button read still speak.
- **QI-12** The inbox opens from the main window button, from the tray (tooltip shows the count) and with Ctrl+Alt+I.
- **QI-11** (sound and notice) After quiet hours, with items waiting and the PC idle 2 minutes, touching the mouse gives one ping and "N reads waiting".
- **PRJ-1** (the window) Start a long neural read and press Stop (button, hotkey and tray): silence comes at once, within about a quarter second.
- **PRJ-21** (controls built in code) Narrator names each inbox row button and the follow-text button, not just "button".
- **PRJ-2** Tab reaches Stop, Skip and the options; after a mouse click on Skip, Space still plays or pauses.
- **PRJ-3** Click a word, start a read, switch voices: the window never freezes for more than about half a second.
- **PRJ-7** Typing in another app during an API read is not interrupted (no focus steal).
- **PRJ-9** Read something private, then look in the log folder: the text is not there.
- **QP-8** Send a markdown list with a pause through the API: click a word in a list item and it reads from there with the word highlighted; no gap or late start between list items.
- **VR-7** At a reply pause press Ctrl+Alt+Space, speak, press it again: the reply box sends once, Handy stops, and nothing is typed into any other window.

Other checks:
Focus, hotkeys, screen reader and audio are checked by hand. Keep this list current. Core items:
1. Tab through the main window: Back, Play, Skip, Stop, Clear and the option buttons take focus and show a focus ring; Space on a focused button presses it; Space and the arrows still control reading when the text box and buttons are not focused; after a MOUSE click on a button, Space plays or pauses again and the arrows move sentences (click Skip, then press Space).
2. Narrator reads a name (not just "button") for every icon button and slider in the main window, popup, settings and agent settings.
3. Popup appears without taking focus; typing in another app mid-read still lands there. Ctrl+Alt+Space opens the reply box with focus, Enter sends, Escape cancels.
4. Quiet hours: a hotkey read still speaks during quiet hours; an API read gets the quiet-hours reason; the quiet hours checkbox and the hour, minute and AM/PM drop-downs set it (stored as 24-hour HH:mm), and unchecking clears both.
5. With the API on and "bring to front" off, an agent read raises no window.
6. A cold-start read with a neural voice (first run after launch) still works.
