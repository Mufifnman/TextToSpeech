# For other projects: how to work with Text to Speech

Start here if you are another project, app or Claude/agent session that wants to talk to the Text to Speech app
(TTS), or to coordinate with the work on it. Everything is short on purpose. Pick the doc you need.

Written 2026-12-03. Each doc marks what exists today as **[master]**, what is in an open PR and not merged as
**[PR 43]** or **[PR 45]**, and what is only an idea as **[planned]**. Check the PR state before relying on a
non-master item (`gh api repos/Mufifnman/TextToSpeech/pulls`).

| Doc | Read it when |
|---|---|
| [what-it-is.md](what-it-is.md) | You need a one-minute picture: what TTS is, what it is for, what it is not. |
| [talking-to-it.md](talking-to-it.md) | You want to send text, ask a question and get a spoken answer back, or control playback. |
| [reaching-it-on-a-network.md](reaching-it-on-a-network.md) | The caller is not on the same PC (another machine, the iPhone, a container). |
| [what-a-caller-needs.md](what-a-caller-needs.md) | Token, quiet hours, who gets the turn, voice replies, limits, error codes. |
| [quickstart-for-claude.md](quickstart-for-claude.md) | You are a Claude session in another project: copy this into your CLAUDE.md or prompt. |
| [coordinating.md](coordinating.md) | You want to propose a change, ask what is planned, or avoid clashing with work in flight. |

## Ground rules in one paragraph

The app only listens on the owner's own machine (loopback, token protected, off until switched on in Settings). It
never decides what is a question: the caller marks pauses. Speed work lives inside the app: callers never chunk text.
Times shown to the owner are 12-hour with AM/PM. There is no CI by design; tests run locally. Never publish the
token or `api.json`.

## Keeping these docs true

These docs describe behavior; the code and `docs/api/compatibility.md` **[PR 43]** are the source of truth. When a
PR changes the API, plugin, relay or hotkeys, update the matching doc in the same PR.
