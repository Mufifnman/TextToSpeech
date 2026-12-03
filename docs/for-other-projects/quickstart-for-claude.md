# Quickstart for another project's Claude

Copy the block below into that project's CLAUDE.md (or give it to the session). Replace `MY-PROJECT` with a short
stable label for your project. Assumes the TTS app is running with "Enable local API" ticked, on the same PC.

````markdown
## Speaking to Kevin through Text to Speech (optional, never required)

Kevin's Windows app "Text to Speech" can read my messages aloud. It is local and may be off; if anything below
fails, carry on silently.

- Easiest: install the plugin: `/plugin marketplace add Mufifnman/TextToSpeech` then `/plugin install tts@text-to-speech`,
  then use `/tts:read` or the `speak` MCP tool.
- Without the plugin (Node 18+, a checkout of the repo): `node <repo>/integrations/cli/tts.mjs say --mode if-idle "Short message"`.
- Raw HTTP: read `%LocalAppData%\TextToSpeech\api.json` for `port` and `token` on every call (the token changes when
  the app restarts), then `POST http://127.0.0.1:<port>/v1/speak` with header `Authorization: Bearer <token>` and body
  `{"text":"...","source":"MY-PROJECT","agent":{"id":"MY-PROJECT","label":"MY-PROJECT"},"mode":"queue"}`.
- Keep spoken text short, plain prose. Never include secrets. Do not split text into sentences or chunks; the app does.
- To ask Kevin something he answers by voice: send the question with `pauses: [{"id":"q1","label":"<the question>"}]` and
  `expectsReply: true`, then `POST /v1/replies/take` with `{"source":"MY-PROJECT","waitSeconds":60}`. (Voice replies are
  in Mufifnman/TextToSpeech PR 43; check it is merged first.) Mark pauses yourself; the app never detects questions.
- If a response says `decision: "queued"` it is in his quiet-hours inbox; do not resend. `denied` means his rules say
  no: do not retry in a loop. Check `GET /v1/policy` first if unsure.
- Never publish or log the token or api.json.
````

## Check it works

```
node <repo>/integrations/cli/tts.mjs status          # prints state; fails if the API is off
node <repo>/integrations/cli/tts.mjs say "Hello from MY-PROJECT"
```

Other machine or phone? See [reaching-it-on-a-network.md](reaching-it-on-a-network.md).
