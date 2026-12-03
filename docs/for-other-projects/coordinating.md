# Coordinating with the Text to Speech project

## Who
The owner is Kevin (GitHub `Mufifnman`). Work is done by Claude threads in the Claude "Text to Speech" project, each
in its own workspace and branch, merged to `master` by pull request. Ask through Kevin or open an issue/PR; there is
no other contact channel.

## Where things are
| What | Where |
|---|---|
| Code, issues, PRs | https://github.com/Mufifnman/TextToSpeech (default branch `master`) |
| Status board | `master-kanban.md` (project files; also an Obsidian board on Kevin's PC) |
| Everything done / open / planned | `design/master-todo.md` (project files) |
| API stability promise | `docs/api/compatibility.md` **[PR 43]** |
| Design notes | `docs/design/` in the repo; more in the project files `design/` (local-api-and-always-on, read-arbitration-and-dictation, ios-companion, quiet-hours-inbox-goal-record, testing-strategy, project-principles) |
| iPhone and relay | `docs/design/ios-companion.md`, `relay/` **[PR 45]** |

## How changes are made (so you do not clash)
- **New feature = grill-me first.** Kevin is asked many questions and a goal record (goal, parameters, boundaries,
  non-goals, open questions) is written before building. Propose your need as a goal; expect questions.
- **Fewer, bigger, themed PRs**, at most one or two a day. Small fixes and polish need no grill stage.
- **No CI** by design: tests run locally (`dotnet test`, `node --test`). The cloud cannot compile the Windows app,
  so Windows changes are built and hand-tested on Kevin's PC before merging.
- **Two test tiers**: permanent goal tests (change only after talking to Kevin) and replaceable implementation tests.
- **API changes** follow the compatibility rules: adding routes and optional fields is free; renaming or removing
  needs a new `apiVersion`.
- Never take over Kevin's PC (mouse, keyboard, screen, apps) without asking.

## Already decided (do not re-propose)
The app never detects questions; callers mark pauses. Speed optimizations live in the app; callers never chunk.
Quiet hours apply to agent reads only. 12-hour times in the UI. No CI. Local API stays loopback only; cross-device
goes through the relay.

## Open and in flight (as of 2026-12-03)
- PR 43 (refactor, voice replies, inbox, prewarm): awaiting Kevin's Windows hand-test.
- PR 44 (goal-driven tests) and PR 45 (iPhone relay and app skeleton): open.
- Open questions: prewarm API hints, per-client tokens, redundancy store and relay hosting defaults, phone background
  delivery, license choice. Details in `design/ios-companion.md` "Options for you" and the master to-do.

## Good ways to ask for something
State: who you are (project, label), what you want to send or receive, how often, whether the answer must come back,
and whether it must work when Kevin is away from the PC. That maps straight to the API, quiet-hours inbox or relay.
