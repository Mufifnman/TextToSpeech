# Goals

Goals say what the project and each feature are FOR, in terms of what the user gets. They drive development more than technical details do. How something is built can change; a goal changes only after Kevin and the team agree.

## Two kinds of tests
- **Goal tests (permanent).** Check a goal, through the app's stable edges (the HTTP API, the public surface of Core), not its internals. They stay valid after a redesign. Tagged `[Trait("Tier", "Goal")]` and `[Trait("Goal", "QI-4")]`. Changing, weakening or deleting one is a goal change: discuss it first (policy, not tooling).
- **Implementation tests (replaceable).** Everything else (untagged). They check the current design works and can be rewritten freely as long as the goal tests pass.

Rule of thumb: would the test still make sense if the feature were rebuilt another way? Then it is a goal test.

## Goal files
- [project.md](project.md): the purpose of the project and the lasting promises (`PRJ-n`).
- One file per feature, written in the grill-me stage (goal, parameters, boundaries, non-goals): [quiet-hours-inbox.md](quiet-hours-inbox.md) (`QI-n`), [question-pauses.md](question-pauses.md) (`QP-n`, proposed), [voice-replies.md](voice-replies.md) (`VR-n`, proposed).

Each goal line looks like `- **QI-4** [auto] Text.` with one status:
- `[auto]`: at least one test carries `[Trait("Goal", "QI-4")]`, or the check script itself does it.
- `[manual]`: no test can reach it (audio, hotkeys, tray); the id appears in the hand checklist in [../testing.md](../testing.md).
- `[deferred: reason]`: wanted, not built yet, with the reason.
- `[retired: reason]`: dropped after discussion. Ids are never reused or deleted.

## Check (local, no CI)
`node scripts/check-goals.mjs` fails when a goal has no test, hand check or reason, when a test names an unknown goal, or when a retired goal has no reason. It also runs the "no question detection" check. Run it, and the .NET tests, on your own PC before a PR (`docs/testing.md`).
