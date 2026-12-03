# Architecture map

One page. Principles are in [design/project-principles.md](design/project-principles.md); this page says where things are.

## Layers (dependencies point down only)

| Project | Target | May reference | Holds |
| --- | --- | --- | --- |
| `PlainRules/` | net8.0 | nothing | Standalone plain-language rule engine (own solution and tests). |
| `TextToSpeech.Core/` | net8.0 | PlainRules | Reading list and controller, sentence splitting, markdown reader, synthesis queue, popup policy, file stores, log. No Windows or WPF. |
| `TextToSpeech.Api/` | net8.0 | Core | Loopback HTTP listener, router, security, sessions, read arbitration, the reading host that drives the controller. No WPF. |
| `TextToSpeech/` | net8.0-windows10.0.19041.0 | Core, Api, PlainRules | WPF windows, tray, hotkeys, OCR, speech engines (SAPI, sherpa-onnx Piper and Kokoro), settings. |

Test projects: see [testing.md](testing.md).

## The centre: `ReadingController`
`Core/Reading/ReadingController.cs` speaks a `ReadingDocument` sentence by sentence. The engine, clock and UI hook are passed in, so tests use fakes. Speed work (sentence splitting, clause chunking, prewarming, look-ahead) lives inside the engine and the `SynthesisQueue`; callers send whole text and never chunk, and how text is sent never changes how it is rendered.

## Request flow (local API)
client -> `LocalApiServer` (headers and body read under a deadline) -> `ApiSecurity` (token, host, origin) -> `ApiRouter` -> `ArbitratedHost` / `ReadArbiter` (who may read now: quiet hours, mute, headphones, turn taking; API callers only) -> `ReadingHost` -> `ReadingController`.
Manual reads and hotkey reads do not go through the arbiter: a deliberate action by the user is never blocked by quiet hours, mute or headphones.

## Pauses
The app never detects questions or other special spots. A pause exists only where the caller marked it (`pauses` in the API, or a `<!-- tts-pause -->` line in the plugin).

## Persistence
Settings: `JsonFileStore<T>` (versioned, atomic, corrupt files set aside as `.bad`). Hotkeys have their own file (`hotkeys.json`) and are not yet on `JsonFileStore`; a corrupt file is now copied aside before defaults are used. Filters: `CustomFilterLibrary` (Core) and the filter settings store. See debt below.

## Integrations
`integrations/` and `plugins/tts/` both hold the Node client, CLI and MCP server. `plugins/tts/` must stay a self-contained copy (a Claude plugin cannot reach outside its folder), and a test keeps the two equal. Edit `integrations/` and run `node scripts/sync-plugin.mjs`.

## Known debt (see principles doc, Known debt, for the full list)
- `MainWindow.xaml.cs` and `ReadingDisplay.cs` still hold logic that belongs behind interfaces in Core (principles 10 and 13).
- `Filters.cs` lives in the app project and is linked into its test project.
- Prewarm hint bookkeeping sits in `Api/ReadingHost.cs`; it should move to Core, but only together with before/after benchmark numbers.
- Three settings persistence paths (settings, hotkeys, filters).
- No timeout on synthesis or SAPI speech; needs a watchdog design and a Windows hand test (a native synthesis call cannot be cancelled).
- No cap on concurrent API handlers (only the body-read deadline exists); caps must not count long polls or event streams.
- Line counts change; check with `wc -l` rather than trusting a doc.
