# tts: Claude Code plugin for Text to Speech

Lets Claude Code read text aloud through the Text to Speech app's local API.

## Before you start

1. Run the Text to Speech app and switch on **Settings, Tray and background, "Enable local API"**.
2. Node 18 or newer must be on your PATH (nothing to install).

## Install

In Claude Code:

```
/plugin marketplace add Mufifnman/TextToSpeech
/plugin install tts@text-to-speech
```

Or from a local checkout: `/plugin marketplace add C:/Git/TextToSpeech`. To try without installing:
`claude --plugin-dir C:/Git/TextToSpeech/plugins/tts`.

## What you get

| | |
|---|---|
| `/tts:read [text]` | Read the text aloud; with no text, reads Claude's last reply as plain prose |
| `/tts:pause`, `/tts:resume`, `/tts:skip`, `/tts:stop`, `/tts:status` | Control reading |
| `read-aloud` skill | Lets you just say "read that to me" or "read this file aloud" |
| `text-to-speech` MCP server | Tools `speak`, `pause`, `set_voice`, `set_rate`, `take_remainder` and more (see `integrations/README.md`) |
| Stop hook (off by default) | Reads each reply aloud when it finishes, if the app's rules allow |
| UserPromptSubmit hook | Tells the app you typed in this window (focus; drops its stale waiting text) |

## Several windows, one voice

Every Claude Code window (identified by its project folder) is an "agent" of the app. Agents take turns: while one is
reading, text from another waits in the app and is read when the first is done, or sooner when you switch to that
window (the plugin tells the app when you submit a prompt there, and the app also notices window focus). Text still waiting for a window is dropped when you type in that window, and optionally after a set time (default 4 hours). The app
decides whether reading is allowed at all, with rules you set in **Settings, Agent reading rules...** (its own window):
allow agents, headphones only, quiet hours, what switching windows does, and whether the reading window is brought to
the front (off by default). Claude can ask with the `reading_policy` tool, and can mute itself with `mute_reading`,
but cannot loosen your rules.

## Pause points (optional)

A caller can mark spots where reading stops and waits, for example after a question it wants answered (by dictating into
the window, say) before the rest is read. This is only something the caller may use: the app never detects questions or
adds pauses itself, and nothing in reading depends on them. A question is simply part of the text.

- MCP `speak` takes `pauses` (a list of `{ id, label?, at }`, `at` being a character offset into the text).
- With the auto-read hook, a reply can contain a line of its own, `<!-- tts-pause -->` (or `<!-- tts-pause: what you wait for -->`),
  where reading should stop. The hook removes the line and passes the spot as a pause, and shows the popup. A reply
  without markers has no pauses.
- Reading stops after the paragraph or list item holding the spot. Continue with Play in the popup or window, or from
  Claude: `next_question` (continue) or `mark_answered` with the pause id (skip one you already answered). The Play all
  button reads straight through for the current text; Settings can make that the default.

To use it every time, put this in your CLAUDE.md:

````
When you ask me a question I should answer before you go on, put a line containing only <!-- tts-pause --> right after it.
Use headings and lists in the reply freely; they are laid out in the reading popup and never spoken.
````

## Voice replies

Pass `expectsReply` with your pause points (MCP `speak`; the hook does it for every `<!-- tts-pause -->` marker; CLI `tts say --expects-reply`; put the question in the pause label if you want it shown) and the user can answer
by voice: the hotkey (Ctrl+Alt+Space) opens a reply box in the app popup and starts Handy, and pressing it again stops the dictation and sends the reply (Enter works too); the words go to the app, not into
another window. Receive them with the MCP tool `wait_for_reply`, or `tts replies --wait 60`. Answers that arrive after the
turn ended are added to the user's next prompt by the plugin. See `docs/design/voice-replies.md`.

## Auto-read replies (off by default)

Choose **Auto-read replies** in that window: off, "Say that it finished", or "Read the reply" (code,
tables and links removed, trimmed to about 1500 characters; headings and lists kept, since the app shows them laid out). For one window only, the environment variable
`TTS_AUTO_READ=off|announce|reply` (before starting Claude Code, or in `env` in your Claude Code settings) overrides it.
If the app is not running, or the rules say no, the hook stays silent.

## Notes

- `tts-client.mjs`, `cli/` and `mcp/` here are copies of `integrations/`, because an installed plugin only gets its own folder. A test fails if they drift; copy them again after changing `integrations/`.
- Tests: `node --test "plugins/tts/test/*.test.mjs"`.

## Prewarm (experimental proof of concept)

Tools `prewarm_reading`, `cancel_prewarm` and `prewarm_stats` (and `tts prewarm`, `prewarm-cancel`, `prewarm-stats` on the CLI) tell the app text that will probably be read soon so it makes the audio in advance. One hint per window: a newer hint replaces it; `speak` with the final text confirms it (same sentences) or replaces it (different text, shared sentences are reused); `cancel_prewarm` withdraws it; an unread hint is dropped after 2 minutes. `prewarm_stats` shows how each hint ended and how often audio was ready in time, so we can tell whether it helps. A reply is only known once it is written, so this is mainly useful when text is ready a little before it is spoken.
