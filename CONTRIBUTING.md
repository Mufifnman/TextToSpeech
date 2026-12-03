# Contributing

- Read [docs/design/project-principles.md](docs/design/project-principles.md) (14 principles) and [docs/design/design-decisions.md](docs/design/design-decisions.md) first.
- Goals drive the work: read [docs/goals/](docs/goals/README.md). New features start with a goal record (the grill-me stage) with ids; goal tests are permanent and changed only after discussion; implementation tests are free to change. Run `node scripts/check-goals.mjs` and the tests on your own PC before a PR (no CI is relied on).
- Build and test commands: README and [docs/testing.md](docs/testing.md). Core and Api projects build on any OS; the app needs Windows.
- A bug fix ships with a test that failed first. A change to engine, queue, prewarm, chunking or filters pastes before/after benchmark numbers.
- Prefer fewer, bigger, themed pull requests. Fill in the PR template, including the "try locally" list for anything tests cannot reach.
- Never log read text, query strings or tokens.
- The app never detects questions; callers never chunk; do not add a license (the choice is the owner's and is still open).
