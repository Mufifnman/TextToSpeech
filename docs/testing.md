# Testing guide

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

## Rules
- A bug fix ships with a test that failed first. Behavior ships with tests; risky paths use fakes (engine, clock, file system, UI hook).
- A change to engine, queue, prewarm, chunking or filters pastes before/after numbers from `NeuralBenchmark` (local only; CI cannot show them). No time-to-first-audio budget is set yet: it is set once a baseline is measured.
- Logs must never hold read text, queries or tokens; log exception types and routes.
- CI fails the build if the removed identifiers `QuestionList` or `DetectQuestion` come back.

## Try locally (things no test reaches)
Focus, hotkeys, screen reader and audio are checked by hand. Keep this list current. Core items:
1. Tab through the main window: Back, Play, Skip, Stop, Clear and the option buttons take focus and show a focus ring; Space on a focused button presses it; Space and the arrows still control reading when the text box and buttons are not focused; after a MOUSE click on a button, Space plays or pauses again and the arrows move sentences (click Skip, then press Space).
2. Narrator reads a name (not just "button") for every icon button and slider in the main window, popup, settings and agent settings.
2b. Escape in the main window stops reading (not while typing in the text box or with a drop-down open).
3. Popup appears without taking focus; typing in another app mid-read still lands there. Ctrl+Alt+Space opens the reply box with focus, Enter sends, Escape cancels.
4. Quiet hours: a hotkey read still speaks during quiet hours; an API read gets the quiet-hours reason; the quiet hours checkbox and the hour, minute and AM/PM drop-downs set it (stored as 24-hour HH:mm), and unchecking clears both.
5. With the API on and "bring to front" off, an agent read raises no window.
6. A cold-start read with a neural voice (first run after launch) still works.
