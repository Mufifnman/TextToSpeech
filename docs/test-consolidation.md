# Test consolidation (November 2026)

**Result.** .NET tests went from 1,051 to 860 cases and Node tests from 41 to 33, with no loss of what the goals promise. All green locally (`node scripts/check-goals.mjs`, `dotnet test TextToSpeech.sln --filter "Category!=LocalOnly"`, Node tests); the whole run is about 30 seconds. No goal test was changed: every goal-test change below waits for Kevin.

## How it was decided
Four reviewers read every test from different angles: the two-tier model (is this already said by a goal test?), the 14 principles and the personas (Kev and Ana as readers, Sam as an agent caller, Dev as the maintainer who pays for brittle tests), and an adversary (does it guard a real bug or attack?). Their lists were merged into one plan, an adversary attacked the plan (5 cuts vetoed, 10 amended), the plan was applied, and a second adversary reviewed the result (9 findings, all fixed).

## What the suite is now
- **Goal tests (unchanged, 43 goal ids):** the contract, at the HTTP API and the public Core surface. Most run through `FullStackRig`.
- **Implementation tests, kept only where they add something a goal test does not:** every API error code with its HTTP status; security (token, host, origin, loopback binding); data safety (atomic writes, corrupt and newer settings files, inbox saves); past-bug regressions (stale click, quadratic filters, late finish after stop); one representative set of hostile inputs per attack, as a few rows rather than dozens.
- **Rule from now on:** do not add a test that says what a goal test already says. Trim hostile-input theories to rows that reach different code.

## What was cut and why
- **Copies of goal tests** (about 100 cases): quiet-inbox host and route tests, reply and pause host tests, the reply-router file, and the policy, arbiter and session-store tests. Each had a goal test asserting the same thing at the same edge or a higher one. The error codes they carried were moved into the surviving tests, so none was lost.
- **Theory rows that reached the same code** (about 80 cases): hostile API requests (58 rows to 35), pathological filter text, odd text, random storm seeds, hotkey and voice-name rows.
- **Tests that pinned incidental details or asserted nothing:** a click-trace test with no assert, a "deterministic" check of a pure function, and default-value pins already covered elsewhere.
- **Kept after the adversary vetoed the cut:** the loopback-binding check, the router's own too-large check, the notifier ping, the quadratic-filter timing test, the two filter differential tests, the 12-hour reason rows and the exact prewarm hint count.

## Bugs found in the tests themselves (fixed)
1. A pruning test peeked a made-up session id, so it passed whatever the code did. It now checks the real id before and after pruning.
2. A time-picker test was named for two behaviours but checked only one. The missing half (a user picking PM raises Changed, which is how quiet hours get saved) is now tested.
3. Two test projects shared static state in parallel: custom filter ids in the filter registry, and the rule timeout lowered to 50 ms. Both now run one class at a time.
4. A Node test leaked environment variables into later tests. It now restores them.
5. The opacity tests built a settings window on their own STA thread, so results depended on test order. They now use the shared one.
6. An OCR test that needs Windows OCR was not tagged LocalOnly. It is now.

## Needs your decision (goal tests: proposals only, nothing changed)
1. **Remove `QuietInboxGoalTests.cs`.** Its QI tests duplicate `QuietInboxEndToEndGoalTests`; move the QI-6 skip/resume, QI-8 dismiss and QI-11 ping tests into the end-to-end file first.
2. **Remove the PRJ-4 `ProjectPauseGoalTests`.** They duplicate QP-2 and QP-3, and the script already checks PRJ-4.
3. **Remove Core PRJ-1 `Stop_takes_effect_within_250_ms` and `Clear_stops_speech_at_once_too`.** They duplicate the HTTP PRJ-1 test.
4. **Move to the implementation tier (they test internals):**
   - QI-7 expiry and QI-10 save/cap, which build `QuietInbox` directly;
   - QI-10 end-to-end save callback;
   - the PRJ-5 picker ComboBox test;
   - the error-code-only tests tagged QP-5, QI-6, QI-8, VR-1, VR-5 and VR-6 (PRJ-18 covers codes in general).
5. **Rewrite so they don't pin exact text:** QP-3 (two tests), QP-7 "One. Alpha.", and the PRJ-5 exact sentence (also move it into `Goals/`).
6. **Fix tags:** the PRJ-3 HTTP latency test (the doc says PRJ-3 is manual); retag QP-6 turn-taking as QP-3.
7. **Weak goal tests to strengthen:**
   - PRJ-14 uses a test type, not the real settings file;
   - PRJ-24 builds its own log, not `AppLog`;
   - PRJ-15 passes silently on a PC with no LAN address;
   - PRJ-11 does not compare the reason with the policy;
   - PRJ-1 timing uses a fake whose cancel is instant;
   - VR-6 has no "still there at 3h59" check.
8. **Gaps, not added (say which you want):**
   - PRJ-14 for the real settings and hotkeys files;
   - QI-11 for what the user is told ("N reads waiting");
   - PRJ-24 for the real `AppLog`;
   - PRJ-9 "never leaves the machine";
   - the `.unread.bak` path in `JsonFileStore`.

If a proposed goal (PRJ, QP, VR) is rejected, its tests move to the implementation tier. They are not deleted, because some implementation copies were cut on the strength of them.
