# What Text to Speech is

A Windows tray app (WPF, .NET) that reads text aloud with natural neural voices (Kokoro via sherpa-onnx) or Windows
voices, highlighting the word being spoken. It is built for people who find reading hard (dyslexia, low literacy)
and for the owner, Kevin, who listens to his AI agents' output instead of reading it.

## What it does today **[master]**

- Reads clipboard text or a screen region (Windows OCR) with hotkeys; sentence and word highlighting; click a word to jump.
- Always-on tray process with a small reading popup above the tray (markdown shown laid out, not read aloud).
- Text filters (the PlainRules engine) that clean text before it is spoken.
- A **local HTTP API** so other programs can speak text, control playback and hand unread text back.
- Several Claude Code windows share one voice without overlapping (arbiter, queue, reading rules).
- A Claude Code **plugin** (`plugins/tts`), a CLI and an MCP server wrapping the API.

## In open PRs, not merged yet

- **[PR 43]** voice replies back to the caller (`expectsReply`, `/v1/replies`), quiet-hours inbox (API reads queued
  instead of dropped), prewarm hints, raw text view, auto-scroll, a settings store, a log file and API compatibility rules.
- **[PR 45]** the iPhone companion plan, a small **relay server** (`relay/`, Node, Docker) and an iOS app skeleton.
  The Swift side was written but not compiled yet; the relay is tested (11 tests).

## What it is not

- Not a cloud service. No accounts, no public endpoint, no telemetry. Audio is synthesized locally.
- Not a question detector: callers decide where reading should wait.
- Windows only today. Keeping the protocol platform-neutral so Mac/Linux and a phone can follow is a goal **[planned]**.
- Not a place to send secrets: text is spoken aloud and shown in a popup. Read text is never written to the log.

## Roadmap, short **[planned]**

Gapless audio, pronunciation dictionary, more voices, documents/PDF, per-source profiles, per-client API tokens
with scopes, built-in speech recognizer (Handy is the dictation tool for now), iPhone companion with voice replies.
Full list: `design/master-todo.md` and `master-kanban.md` in the project files (see [coordinating.md](coordinating.md)).
