# Contributing

- Read [docs/design/project-principles.md](docs/design/project-principles.md) (14 principles) and [docs/design/design-decisions.md](docs/design/design-decisions.md) first.
- Build and test commands: README and [docs/testing.md](docs/testing.md). Core and Api projects build on any OS; the app needs Windows.
- A bug fix ships with a test that failed first. A change to engine, queue, prewarm, chunking or filters pastes before/after benchmark numbers.
- Prefer fewer, bigger, themed pull requests. Fill in the PR template, including the "try locally" list for anything tests cannot reach.
- Never log read text, query strings or tokens.
- The app never detects questions; callers never chunk; do not add a license (the choice is the owner's and is still open).
