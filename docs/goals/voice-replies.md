# Goals: voice replies (id VR)

PROPOSED by the testing thread on 2026-11-29, taken from the goal record Kevin set on 2026-11-28 in [../design/voice-replies.md](../design/voice-replies.md). The record was agreed; this id list is new, so Kevin should confirm the wording. Goals only here; how it is built may change.

**Goal.** A program that marks a pause where it wants the user's answer gets the answer back through the API. The user answers by voice, and the app never types into another window. Nothing is Claude Code specific.

- **VR-1** [auto] Any caller that marks a pause and says it expects a reply gets the user's answer back through the API, whatever its source name.
- **VR-2** [auto] An answer goes only to the caller it belongs to: two windows never get each other's answers, and taking replies must say whose.
- **VR-3** [auto] An answer is handed over once: taking removes it, listing does not.
- **VR-4** [auto] Answering marks the pause answered and reading carries on; an answer can be given ahead of time for a later pause.
- **VR-5** [auto] An answer when nobody asked for one is refused plainly with a stable code, never silently dropped or sent to a guess.
- **VR-6** [auto] Replies are bounded: memory only, at most 50, and gone after 4 hours.
- **VR-7** [manual] The app never injects keystrokes into another window; the reply key opens the box, starts and stops Handy, and sends once.
- **Non-goals.** A built-in recognizer; capturing a reply without showing the app; a phone companion. (The record lists "replying at a pause before it is read" as later; the API already accepts an answer ahead of time when the pause id is named, which VR-4 keeps. Kevin to confirm.)
