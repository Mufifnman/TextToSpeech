# iOS companion and relay server

## Goal record (grill-me, 2026-12-03)

**Goal.** Kevin can hear, list and answer his agents' notifications from his iPhone, anywhere, without the PC being the only way to reach them. Phase 1: an always-available connection, a notification list, read aloud, and voice-recognised replies that go back to the calling agent. Priority 2: Apple Announce Notifications on earbuds with spoken replies. Phase 2 (later, research only): reading text from other iPhone apps within Apple's limits.

**Voice download link: do not retry.** None of 8 undocumented `App-Prefs:` / `prefs:` links to Spoken Content > Voices worked on iOS 27.2.1 (they only opened the Settings root; one was refused). The app uses only the public `openSettingsURLString` (its own Settings page) plus the written path: Settings > Accessibility > Spoken Content > Voices > English.

**Read list and retention (Kevin, 2026-12-03).** Handled messages (read to the end, answered or dismissed, on any device) move to a **Read** list instead of vanishing. They are deleted only after a retention time: default 1 day, configurable in the phone's Settings (1 hour, 6 hours, 1 day, 3 days, 7 days). Deletion happens on the relay too, using the same setting, which is a **replicated setting** (a last-writer-wins `setting` op in the op log; `PUT /v1/settings {retentionHours}`, readable in `GET /v1/status`; `TTS_RELAY_RETENTION_HOURS` is only the initial default). The phone has Unread and Read lists and a search across both (text, sender, shown time). Read items can be replayed and replied to. Times are 12-hour AM/PM only. Rules the relay keeps: unread items are never pruned; an item with an uncollected reply is not pruned until the agent has taken the reply; pruning is deterministic (the prune op id is derived from the item id) and a pruned item's ops are rejected afterwards, so a late sync from the other relay cannot bring it back. Non-goal: no sync with the PC app's quiet-hours inbox yet.

**Parameters (stated by Kevin)**
- The phone talks to a small **relay server**, not to the Windows app directly. The PC app, agents and phone are all clients of it.
- Relay is a very small Linux Docker container, portable. The Windows tray app can also be the default server unless another instance runs elsewhere.
- Redundancy: instances can run on both of Kevin's machines at once and negotiate using standard practice and well-used libraries.
- Local network first. Tailscale gives remote use. Public access is a possible future feature.
- Transport security: the iOS app sets `NSAllowsArbitraryLoads` (and deliberately not `NSAllowsLocalNetworking`: with both keys present iOS still applied ATS to non-local hosts, found by a real-network unit test) in its Info.plist so it can reach the relay by plain http at any address, including Tailscale's 100.64.0.0/10 range, which `NSAllowsLocalNetworking` does not cover and ATS cannot express as an exception. This is acceptable for a personal, self-hosted tool that only talks to the user's own relay over a private network (LAN or Tailscale/WireGuard), with the relay token as access control. Revisit before any App Store or public use (move to HTTPS or per-domain exceptions).
- Keep protocol, data model and client boundaries platform-neutral (Mac and Linux full apps later; iOS now, Android maybe later).

**Assumed, confirm with Kevin** (Kevin was unreachable; recommended option taken)
1. Either machine alone is enough; both sync when up (answer to Q3, option A).
2. Answering a notification marks it done everywhere and the agent gets the reply once; a read-only item is done when read to the end on the phone; dismiss removes it everywhere (Q4, option A).
3. Replication is a grow-only operation log merged by set union, not leader election. Two nodes cannot form a Raft majority, so a leader scheme would stop working when one machine is off. Union merge converges whichever order ops arrive in. If Kevin wants stronger guarantees later, swap the store for rqlite or Postgres behind the same API.
4. Auth is one shared bearer token, relay bound to a private interface (LAN or Tailscale). No public exposure.
5. Reads use the iOS system voice (AVSpeechSynthesizer) first. Replies use on-device speech recognition when the iPhone supports it. No audio leaves the phone.
6. Times in the iOS UI are 12-hour with AM/PM.
7. The four choices under "Options for you" are taken as their recommended option (a) until Kevin says otherwise.
8. "build a bot or Winnipeg" in the dictation is read as his Macs named build-a-bot and Winnipeg (both are connected devices in this project). They are the likely hosts for the two relay instances and the iOS build machine. Confirm.

**Boundaries and non-goals (proposed)**
- No Windows or Node code change to the existing app in this PR; the PC side posts to the relay through the `tts-send` CLI for now.
- No public internet exposure, no accounts, no push via Apple's servers (the phone polls; background delivery is Priority 2).
- No reading text from other apps yet.

**Later phase (Kevin, 2026-12-03): optional audio from the PC.** Optional mode/fallback: play the PC app's own synthesized audio via the relay (stream or saved clips). It is a second option, not the primary: the primary stays on-device iOS voices with the voice picker in Settings. Not built yet. Open questions:
- **Relay audio storage and size:** where clips live on the relay (disk, memory), a size cap per clip and in total, retention and cleanup, and what happens with the two-instance replication (audio blobs are far larger than the operation log).
- **Which item states carry audio:** every item, only items the PC app already spoke, or only on request from the phone.
- **Cache:** whether the phone keeps clips for replay and for how long.
- **Data use:** audio over cellular or Tailscale costs data; maybe Wi-Fi only, or a setting.
- **Latency:** stream while the PC is still synthesizing, or wait for a finished clip; behaviour when the PC is off (fall back to the on-device voice).

**Open questions for Kevin**: see "Options for you" below.

## Features chart

| Feature | Phase | Status in this PR |
|---|---|---|
| Relay server (Node, no dependencies, Docker) | 1 | Built and tested (11 tests) |
| Two-instance redundancy with convergence | 1 | Built and tested |
| Post notification from any agent (CLI) | 1 | Built |
| iPhone inbox list, refresh, dismiss | 1 | Built, simulator-tested, installed on Kevin's iPhone |
| Read aloud on phone (best installed voice, voice picker, speed, preview) | 1 | Built, simulator-tested, installed on Kevin's iPhone |
| Voice reply (on-device recognition); Reply is available on every item, marked when the sender asked for one | 1 | Built, simulator-tested, installed on Kevin's iPhone |
| Reply delivered to the calling agent once | 1 | Built and tested (`replies/take` long poll) |
| iOS build and test pipeline script (checked-in Xcode project, no XcodeGen needed) | 1 | Run on Kevin's Mac: simulator tests and device install |
| Windows tray app forwards its inbox/reads to the relay | 1 next | Not started (cloud cannot compile the app) |
| Tray app as embedded relay | 1 next | Not started |
| Optional mode/fallback: play the PC app's own synthesized audio via the relay (stream or saved clips) | later | Not started; see Later phase above |
| Announce Notifications on earbuds with spoken reply | 2 | Research below |
| Background delivery (push or long-lived connection) | 2 | Not started |
| Read text from other apps (share sheet, Shortcuts, Safari) | 3 | Research below |
| Quiet-hours rules, grouping and search on the phone | later | Not started |

## Architecture

```
agent / Windows app --POST /v1/items--> relay A <--sync--> relay B <--POST /v1/items-- agent
                                           ^                  ^
                         iPhone (tries A, then B) ------------+
```
- `POST /v1/items` creates a notification (idempotent on `id`). `GET /v1/items` lists open ones. `POST /v1/items/{id}/reply|done|dismiss`. `POST /v1/replies/take` is how the agent collects replies (long poll, once only). `GET /v1/events` streams changes (SSE). `GET/POST /v1/sync` is peer replication.
- Every change is an immutable op; state is derived by replaying ops. Merging two relays is set union.
- Security: bearer token on every call, no browser origins accepted, 1 MB body cap, constant-time token compare. Must be bound to LAN or Tailscale only.

## Research

**Announce Notifications (Priority 2).** Apple's feature reads notifications through AirPods or Beats and lets the wearer reply by voice. Apple's docs ([support.apple.com/102536](https://support.apple.com/102536)) cover the user side. For a third-party app the usual route is SiriKit messaging: a time-sensitive or communication notification that carries an `INSendMessageIntent` donation, and a Communication Notifications capability. A developer forum thread asks whether reply-by-voice works for ordinary push notifications ([forum](https://developer.apple.com/forums/thread/771464)); I could not confirm the answer from search results alone, so treat it as **unverified: test on the device**. Telegram was the first third-party app to adopt it ([MacRumors](https://www.macrumors.com/2020/12/02/telegram-first-to-use-announce-messages-with-siri/)), which shows it works for chat-style apps. Best plan: model each agent as a "contact" and each notification as an incoming message, so Siri announces and offers a reply. This requires a paid developer account and the capability, and it needs real notifications delivered while the app is in the background (so Priority 2 needs push or a background mechanism first).

**Reading text from other iPhone apps (phase 3), options**
1. Share sheet extension: select text or a page in any app, Share, "Read with TTS". Reliable, Apple-supported, one extra tap. Recommended first.
2. App Intents and Shortcuts: "Read clipboard" or "Read selection" from Siri, the Action Button or Back Tap. Good for hands-free, still needs the text on the clipboard.
3. Safari web extension: read the current page or selection. Safari only.
4. iOS Speak Selection and Speak Screen already exist system-wide; they cannot be controlled from an app.
5. Not possible: an app reading arbitrary other apps' screens in the background.

## Pipeline for tonight

`ios/scripts/build-and-test.sh` (simulator build plus unit tests) and `ios/scripts/build-and-test.sh device` (build, install, launch on a connected iPhone). It needs XcodeGen (`brew install xcodegen`) and your Apple team id in `ios/local.xcconfig`. I looked for the "house map" project's iOS setup to copy, but your computer was not connected to this session, so the script follows standard XcodeGen plus devicectl practice. **Update (later that night):** the Mac session checked in an Xcode project (no XcodeGen needed), fixed the script's simulator picker, and the 2 unit tests pass on an iPhone 16 (iOS 18.3) simulator via `ios/scripts/build-and-test.sh`. The iPhone itself showed as unavailable, so no device install was tried; to install, connect and unlock it, trust the Mac, and run `ios/scripts/build-and-test.sh device` (the team id is already in the ignored `ios/local.xcconfig`). The status paragraph below is the earlier state.

**Status (2026-12-02 evening):** on the Mac "build-a-bot" the 7 app Swift files type-check against the iOS Simulator SDK with no errors (one Sendable warning in `Speaker.swift`), and the relay's 11 tests pass on Node 25. XcodeGen would not install there (Homebrew source build blocked by a cache permission error), so project generation, signing and the unit tests have **not** run. A checkout is at `/Users/kevin/git/TextToSpeech-ios` on that Mac. The only iOS project found in `~/git` was AR-Visualizer (Unity + fastlane with `match` signing and env-var team id); no project called "house map" exists there, so tell me where it lives if it differs.

Run the relay: `cd relay && TTS_RELAY_TOKEN=<16+ chars> node src/main.js`, or `docker build -t tts-relay relay && docker run -d -p 47900:47900 -v tts-relay:/data -e TTS_RELAY_TOKEN=... -e TTS_RELAY_PEERS=http://other-machine:47900 tts-relay`. Send a test: `TTS_RELAY_URL=http://localhost:47900 TTS_RELAY_TOKEN=... relay/bin/tts-send.js --source test --expects-reply "Does this work?"`.

## Verified on Spring (2026-12-03)

PR 45 compiles and passes all 199 Api tests, including the 5 `RelayForwarder` tests; relay Node tests pass 11 of 11. Tailscale runs on Spring (100.122.141.60) and its firewall rule allows inbound, so run the relay with `TTS_RELAY_HOST=100.122.141.60`, port 47900, and give the phone `http://100.122.141.60:47900`. The plain LAN is blocked by the default Windows firewall. Wiring the forwarder into the app waits until PR 43 merges, then goes on master.

## iOS build pipeline comparison

Kevin's constraints: no CI (personal tool), local builds only, existing Apple team and signing from AR-Visualizer, and he wants to test on his own iPhone soon.

| Option | Simplicity | Reproducible | Device install | TestFlight | Fit |
|---|---|---|---|---|---|
| Checked-in `.xcodeproj` + `xcodebuild` + `devicectl` script | High: no extra tools | Good (project file is the source) | Yes, automatic signing with team id in gitignored `local.xcconfig` | Later, via Xcode Organizer or fastlane | **Best now** |
| XcodeGen (`project.yml`) | Medium: one more tool to install | Excellent, no merge conflicts in the project file | Same as above | Same | Good, but blocked on this Mac by install permissions |
| fastlane + match (as AR-Visualizer) | Low: Ruby, a certificate repo, secrets | Excellent | Yes, signed .ipa | Yes, best | Overkill for one personal device; adopt when TestFlight is wanted |
| Swift Package only | High | Good | No: cannot produce an iOS app bundle | No | Only for logic tests (could add for `Model`/`RelayClient` on macOS) |
| Self-hosted GitHub Actions runner on build-a-bot (Mac) and Windows | Medium: workflow file plus runner upkeep | Good | Simulator tests yes; device install only if the phone is plugged into that Mac | Possible | Good fit with Kevin's new build machines; keep **manual-trigger only** to respect no-CI, ask before enabling on-PR |
| Xcode Cloud | Medium | Good | No (cloud) | Yes | Conflicts with the no-CI rule |

**Self-hosted runners.** Kevin is setting up build-a-bot and the Windows PC as GitHub build machines. `.github/workflows/ios-companion.yml` and `relay.yml` are added as `workflow_dispatch` (manual) only, so nothing runs unless he presses Run. Enabling on-PR runs is a decision for him; runners are not registered or changed by this PR.

**Recommendation:** use a checked-in Xcode project with a local script (`xcodebuild test` for the simulator, `xcodebuild` + `devicectl` for the phone) now, keep `project.yml` and the fastlane lane files as the later path to TestFlight. This needs no installs, uses the existing team through `local.xcconfig`, and respects the no-CI policy.

## Options for you (pick when back)

0. **How to get XcodeGen on the Mac.** (a) Run `brew install xcodegen` yourself in a terminal, or download the prebuilt release binary (recommended; one minute, then `ios/scripts/build-and-test.sh` runs). (b) Switch the iOS project to a checked-in `.xcodeproj` and drop XcodeGen. (c) Reuse the AR-Visualizer fastlane approach for signing and TestFlight later.


1. **Redundancy store.** (a) Keep the op-log union merge (recommended: works with one machine off, no extra service). (b) rqlite or Postgres for stronger guarantees, adds a service. (c) Single relay with cold standby.
2. **Where the server lives by default.** (a) Embedded in the Windows tray app plus the Docker build for the second machine (recommended, matches your note). (b) Docker only, tray app is just a client.
3. **Phone background delivery.** (a) Local notifications from a long-lived poll while the app is open, then APNs later (recommended to start). (b) APNs from day one, needs a small cloud push service and a paid developer account. (c) Foreground only for now.
4. **Phase 3 first step.** (a) Share sheet extension (recommended). (b) Shortcuts and App Intents. (c) Safari extension.
