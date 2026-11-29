# For AI agents working in this repo

Agent documentation lives here alongside the developer docs. Human and agent readers share the same rules.

1. **Start from the goals** in [../goals/](../goals/README.md), not from the code. A new feature gets a grill-me stage (ask Kevin one question at a time) and a goal record with ids before any building.
2. **Two tiers of tests.** Goal tests (`Tier=Goal`, `Goal=<id>`) are permanent: never edit, weaken or delete one to make a change pass; stop and ask Kevin, because that is a goal change. Implementation tests may be rewritten when the design changes.
3. **A new goal line needs a status** (`[auto]`, `[manual]`, `[deferred: reason]`) and `node scripts/check-goals.mjs` must pass.
4. **Cloud sessions cannot compile .NET.** Say so in the PR and hand the local run to Kevin; do not claim tests passed that you could not run. There is no CI to lean on.
5. Other rules: [../../CONTRIBUTING.md](../../CONTRIBUTING.md) (themed PRs, never log read text, no question detection, no license until Kevin decides).
