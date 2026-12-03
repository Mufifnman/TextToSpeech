# Talking to Text to Speech

Three ways in, from simplest: the **Claude Code plugin**, the **CLI / MCP server**, the raw **HTTP API**. All three
use the same local API.

## 1. Switch it on

In the app: **Settings, Tray and background, "Enable local API"** (off by default). While on, the app writes
`%LocalAppData%\TextToSpeech\api.json`: `{ "port": ..., "token": "...", "pid": ... }`. Default port 47821, falls back
to a free port if taken. **The token changes every time the app starts**: read the file on every call, never cache it.

## 2. Claude Code plugin **[master]**

```
/plugin marketplace add Mufifnman/TextToSpeech
/plugin install tts@text-to-speech
```

Gives `/tts:read`, `/tts:pause`, `/tts:resume`, `/tts:skip`, `/tts:stop`, `/tts:status`, a "read that to me" skill,
an MCP server and an optional auto-read Stop hook. Details: `plugins/tts/README.md`. Each Claude window becomes an
"agent" (identified by its project folder) and takes turns with the others.

## 3. CLI and MCP **[master]** (Node 18+, nothing to install)

```
node integrations/cli/tts.mjs say "Build finished"
node integrations/cli/tts.mjs say --mode if-idle --quiet "Tests passed"
node integrations/cli/tts.mjs say --question "Which branch?" --question "Add tests?" "Done with the parser."
node integrations/cli/tts.mjs status
claude mcp add text-to-speech -- node <repo>/integrations/mcp/tts-mcp.mjs
```

MCP tools: `speak`, `pause`, `resume`, `skip`, `back`, `stop`, `clear`, `status`, `list_voices`, `set_voice`,
`set_rate`, `set_volume`, `take_remainder`, `replace_remainder`, `release_remainder`, `peek_session`,
`reading_policy`, `mute_reading`, `next_question`, `mark_answered`.

## 4. HTTP API **[master]** unless marked

Base `http://127.0.0.1:<port>/v1/...`, header `Authorization: Bearer <token>`, JSON in and out (camelCase).
Errors: `{ "error": { "code": "...", "message": "..." } }`.

| Route | Purpose |
|---|---|
| `GET /status` | state (idle, speaking, paused, paused_at_pause, handed_off), voice, rate, volume, active session, queue, pauses, `apiVersion` |
| `POST /speak` | speak text. Fields: `text`, `source`, `mode` (`queue` default, `interrupt`, `if-idle`), `applyFilters` (default false), `popup` (false = no popup), `agent {id,label,pid?,titleHint?}`, `pauses [{id,label,at}]`, `playAll`; **[PR 43]** `expectsReply` |
| `POST /pause`, `/resume`, `/toggle`, `/skip`, `/back`, `/stop`, `/clear`, `/next` | transport |
| `POST /jump` | `{sessionId, sentence, word}` |
| `GET /voices`, `PUT /voice`, `PUT /rate` (-10..10), `PUT /volume` (0..120) | voice settings |
| `GET /sessions/{id}` | peek: read text and remainder, changes nothing |
| `POST /sessions/{id}/take`, `/replace`, `/release`; `PATCH /sessions/{id}` | hand the unread remainder back, edit it, return it |
| `POST /pauses/{id}/answered` | skip a pause point you already answered |
| `GET /policy`, `POST /policy/mute`, `GET/POST /agents`, `/agents/focus`, `/agents/prompt`, `DELETE /agents/{id}` | reading rules and turn taking (rules cannot be changed over the API) |
| `GET /events` | Server-Sent Events stream of state |
| `POST /replies`, `POST /replies/take` **[PR 43]** | voice replies; take is a long poll (`waitSeconds` 0..120), needs `source` or `sessionId` |
| `GET /inbox`, `POST /inbox/play` (all), `POST /inbox/{id}/play`, `DELETE /inbox/{id}`, `POST /inbox/clear`, `POST /quiet/skip`, `POST /quiet/resume` **[PR 43]** | quiet-hours inbox |
| `POST /prewarm`, `/prewarm/cancel` **[PR 43]** | optional hint of what you will send next (never required for speed) |

Minimal example:

```
curl -s -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"text":"Build finished.","source":"my-project","mode":"if-idle"}' http://127.0.0.1:$PORT/v1/speak
```

### Asking a question and getting the spoken answer back

1. `POST /v1/speak` with `pauses: [{ "id": "q1", "label": "Which branch?" }]` and `expectsReply: true` **[PR 43]**.
   (Or put `<!-- tts-pause -->` on its own line in plugin text.) Reading stops at the pause and waits.
2. Kevin presses **Ctrl+Alt+Space**, talks (dictation is Handy, a local Whisper tool), presses it again; his words
   are posted as a reply.
3. `POST /v1/replies/take` with `{ "source": "my-project", "waitSeconds": 60 }` returns each reply once.
   Replies are matched by `source` (the agent label) or `sessionId`.

Rules: the app never guesses what is a question; pause ids come from you; `expectsReply` without pauses is rejected
(`reply_needs_pause`). Design: `docs/design/voice-replies.md` **[PR 43]**,
`docs/design/markdown-and-question-pauses.md` **[master]**.

## Hotkeys (owner side, useful to know what the human can do)

Alt+R quiet read, Ctrl+Alt+R read and show, Alt+O / Ctrl+Alt+O region read, Alt+Space play/pause,
Alt+Delete clear, Ctrl+Alt+Space voice reply **[PR 43]**, Ctrl+Alt+I inbox **[PR 43]**. Hotkeys and manual reads
bypass quiet hours.
