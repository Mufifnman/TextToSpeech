# What a calling app or agent needs to know

## Token and discovery **[master]**
Read `%LocalAppData%\TextToSpeech\api.json` (`port`, `token`, `pid`) on every call; the token changes at each app start.
Overrides for the Node clients: `TTS_API_FILE`, or `TTS_API_URL` + `TTS_API_TOKEN`. One token gives full control
(per-client scopes are **[planned]**). Another process running as the same user can read the file: this protects
against other machines and web pages, not against malware already on the PC. Never commit or paste the token.
If the file is missing the app is off or the API is disabled: stay silent and carry on; never fail your own work.

## Limits **[master]**
1 MB body; at most 50 pauses per request; 5 waiting items per agent; a stalled client is dropped; `/v1/events` has a
stream cap. Send clean prose: `applyFilters` is off for API text by default. Do not chunk text or send it sentence
by sentence for speed: the app does that inside; hints (`/v1/prewarm`) are optional.

## Quiet hours and reading rules **[master]**, inbox **[PR 43]**
The owner sets rules in **Agent reading rules...** (allow agents, headphones only, quiet hours, mute, auto-read).
Ask first with `GET /v1/policy` (`mayRead` plus reasons). You can only make rules stricter (`POST /v1/policy/mute`).
During quiet hours **[PR 43]** your read is kept, not dropped: the response has `decision: "queued"` and an
`inboxId`; Kevin plays it later (nothing auto-plays). Before PR 43 the same call is `denied` with a reason. Hotkey
and manual reads ignore quiet hours. Times in the UI are 12-hour with AM/PM.

## Arbitration (several agents, one voice) **[master]**
Send `agent: { id, label }` so you take turns. Response `decision`: `speaking`, `waiting` (with `queuePosition`,
`heldBy`), `skipped` (`if-idle` while someone else reads) or `denied`. Without `agent` your text is spoken at once as
a plain script. Waiting text is dropped when the owner types a prompt in your window (the plugin's
`UserPromptSubmit` hook calls `/v1/agents/prompt`) and after 4 hours by default. Same project folder = same agent.

## Voice replies **[PR 43]**
`expectsReply: true` plus pauses; collect with `POST /v1/replies/take`. A reply is delivered once.
Status shows `replyWaiting` while a caller is waiting. The microphone only opens when Kevin presses Ctrl+Alt+Space.

## Handing text back **[master]**
`take` the unread remainder, edit it, `replace` it (needs the `handoffId`, 409 otherwise); lease 120 s by default,
then the original returns paused. `release` cancels.

## Errors and stability
Shape `{ "error": { "code", "message" } }`; branch on `code`, never `message`. Clients ignore unknown fields.
`apiVersion` is 1 and new fields and routes do not bump it. Full code table and the compatibility promise:
`docs/api/compatibility.md` **[PR 43]**. Common ones: `unauthorized` 401, `forbidden_host`/`forbidden_origin` 403,
`bad_request` 400, `no_speakable_text` 400, `too_many_pauses` 400, `reply_needs_pause` 400, `ambiguous_pause` 409.

## Privacy
The app never logs read text. Do not send secrets to be spoken: text is spoken aloud and shown in a popup.
