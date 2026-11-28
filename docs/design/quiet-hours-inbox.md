# Quiet-hours inbox: reads are kept, not dropped (design)

## Goal record (approved by Kevin, 2026-11-28)

**Goal.** Reads that arrive during quiet hours are never lost. They are queued in an inbox Kevin can open later. Quiet hours only stop auto-play; they never stop him from playing an item himself. Ties to roadmap item 8 (read-later inbox, dismissable).

**What is queued.** Every read that arrives through the API during quiet hours, from a Claude window or any other caller. Reads Kevin triggers himself (hotkeys, buttons) ignore quiet hours and play as before.

**Parameters.**
- The inbox is a list in the main window, opened from an Inbox button there, the tray icon, or Ctrl+Alt+I. The tray tooltip and menu show the count.
- Nothing auto-plays when quiet hours end. When Kevin is back at the keyboard after being away, one ping sounds and a notice says "N reads waiting".
- The inbox is always usable, including during quiet hours.
- "Skip quiet hours for now": from the tray menu or the inbox list. Reads play normally until the current quiet window would end, or until "Resume quiet hours".
- Items stay until played or dismissed. Expiry in days is an optional setting, off by default. Clear all and per-item Dismiss. A sender may remove its own item (`DELETE /v1/inbox/{id}`) once it has been answered.
- The API answers `decision: "queued"` with an `inboxId` instead of a denied error, so the caller knows exactly what happened.
- Saved as plain JSON in `%LocalAppData%\TextToSpeech\inbox.json` so it survives restarts (setting to keep it in memory only). Capped at 200 items, oldest dropped first.

**Non-goals (first version).** No auto-play of the queue, no change to hotkey reads or normal turn taking, no new window, no encryption.

**Later phases (wanted, not now).** Grouping and searching, grouped by app and by the individual Claude window within the app (each item already stores `app`, `window` and `agentId` so this needs no data change). iPhone sync (there is no phone app yet). Encryption of the stored queue, last of all.

**Open questions.** How "back at the keyboard" should be judged beyond input idle time (built as: 2 minutes idle, then input within 5 seconds). Whether `app` can be filled in by the plugin (it is null until a caller says).

## How it works

- `QuietInbox` (Api/Arbitration) holds `InboxItem`s: id, source, text, time, agent id, app, window, and the pause points of the original request. Pure logic with a save callback; the app wires it to `inbox.json`.
- `ArbitratedHost.SpeakAsync`: when the policy says no and quiet hours are one of the reasons (and agent reading is not switched off), the request is queued instead of denied. A request without an agent is queued too when quiet hours apply. Every other denial (switched off) is unchanged. Muted or headphone rules alone still deny.
- Playing an item reads it through the normal reading host and removes it. Pause points and expects-reply travel with it.
- `PolicyContext.QuietSkipped` turns quiet hours off for the evaluation; `PolicyEvaluator.NextQuietEnd` ends the skip by itself when the window is over.
- `InboxNotifier` decides when to ping: not during quiet hours, once per batch, after the user was away (idle 2 minutes) and is back (input within 5 seconds).

## API

| Call | What it does |
|---|---|
| `POST /v1/speak` | During quiet hours answers 202 `{decision:"queued", inboxId, reason}`. |
| `GET /v1/inbox` | `{items:[{id,source,text,added,agentId,app,window}], count}`. |
| `DELETE /v1/inbox/{id}` | Dismiss one (404 if gone). |
| `POST /v1/inbox/clear` | Dismiss all. |
| `POST /v1/inbox/{id}/play`, `POST /v1/inbox/play` | Read one, or all oldest first. Played items leave the inbox. |
| `POST /v1/quiet/skip`, `POST /v1/quiet/resume` | Skip quiet hours for now (400 if none are set), or resume. `GET /v1/policy` shows `quietSkippedUntil`. |

## Settings

Agent reading rules window: keep the inbox on disk (default on), drop inbox reads older than N days (default off). Hotkey "Open the inbox" (default Ctrl+Alt+I) in Settings.

## Hand-test list (needs the Windows build)

1. Set quiet hours around now, `POST /v1/speak` with and without an agent: both answer queued and nothing is heard; the Inbox button and tray show the count.
2. Open the inbox (button, tray, Ctrl+Alt+I): Play, Dismiss, Play all, Clear all work; the list does not jump while clicking.
3. Restart the app: the queue is still there. Turn "keep on disk" off: it is not.
4. Skip quiet hours for now: speak plays; Resume: speak queues again.
5. Leave the PC idle for 2 minutes after quiet hours end with items waiting, then touch the mouse: one ping and "N reads waiting".
