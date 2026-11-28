# Design decisions (product choices Kevin made; not general standards)

Date: 2026-11-28. These are specific decisions, kept apart from `project-standards.md`. Changing one is Kevin's call. Each follows from a principle in `project-principles.md`: 1 from principle 2, 2 from principle 2, 3 from principle 3.

1. **No question detection.** The app never detects questions or other special spots; a pause exists only where the caller marked it.
2. **Callers never chunk.** Speed work (chunking, look-ahead, prewarm) lives inside the app. Callers send whole text; the send method never changes rendering.
3. **Prewarming.** Prewarming is a hard requirement: bounded (count, bytes, age), cancelable, owned in Core (hotkey reads get it too), and switchable only in Advanced (default on, labeled with the speed cost). A PR touching engine, queue, prewarm, chunking or filters pastes before/after numbers from a one-command benchmark (the benchmark command is a prerequisite deliverable); a time-to-first-audio budget is written once measured.

Related checks: a PR touching engine, queue, prewarm, chunking or filters pastes before/after numbers from a one-command benchmark (the command must exist first); CI may grep for the old identifiers `QuestionList` and `DetectQuestion` until they are gone.
