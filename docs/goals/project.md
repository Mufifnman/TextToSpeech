# Goals: the project (id PRJ)

PROPOSED by the testing thread on 2026-11-29 from the purpose in the README, `design/project-principles.md` and `design/design-decisions.md`. Kevin has not approved this list yet: edit it freely until he does. Once approved these change only after discussion.

**Purpose.** A reading aid first (clipboard and screen text to speech, for people who read with difficulty) that Claude and other tools can also speak through; modern voices; Windows now, other platforms later.

- **PRJ-1** [auto] Stop works at any time and takes effect within 250 ms, however busy synthesis is. (Tests cover the reading controller and the API; the window itself is also on the hand checklist.)
- **PRJ-2** [manual] Every control the user needs (Stop, Skip, options) can be reached by keyboard, and clicking a button does not change what Space does.
- **PRJ-3** [manual] A read, a click on a word or any other action never freezes the window (target: UI never blocked over 500 ms).
- **PRJ-4** [auto] The app never detects questions; a pause exists only where the caller marked it. (Checked by the script: the old identifiers must not return.)
- **PRJ-5** [auto] Times shown to people are 12-hour with AM or PM, never 24-hour.
- **PRJ-6** [deferred: needs a local audio run] Speed is a feature: the first word is heard quickly and what we promise is measured (baseline first, then a budget).
- **PRJ-7** [manual] Nothing steals focus from what the user is typing unless they clicked or pressed a hotkey.
- **PRJ-8** [deferred: old-settings-file fixtures not written yet] The user's settings, filters, hotkeys and typed text outlast any version.
- **PRJ-9** [manual] Read text is never written to logs and never leaves the machine unless the user chose it.

## Added from the 14 principles (PROPOSED, 2026-11-29)
Proposed by the principles goal-test thread from `design/project-principles.md` (the principle number is in brackets). Not approved by Kevin yet: edit or drop freely until he does.

- **PRJ-10** [auto] Pause, then Play, carries on from the word that was being spoken, not from the start of the sentence or the text. (1)
- **PRJ-11** [auto] When an API read is held back or refused (switched off, muted, headphones, quiet hours), the caller is told why in a plain sentence, and the policy says the same; nothing is dropped silently. (2, 4)
- **PRJ-12** [auto] Stop, pause, skip, back, clear, rate and volume always work, including while agent reading is switched off, muted or in quiet hours: those restrain callers, never the user's controls. (2)
- **PRJ-13** [auto] When a voice fails, reading carries on with a voice that works and the user is told once; when no voice works, the user is told and reading stops instead of hanging. (4)
- **PRJ-14** [auto] A settings file the app cannot read, or one written by a newer version, is kept and never lost; the app starts with defaults, and with no settings at all it works with zero setup. (5, 3)
- **PRJ-15** [auto] The local API answers only this machine, only callers holding the token, and never a web page or a rebound host name. (6)
- **PRJ-16** [auto] Input is bounded: oversized or malformed requests get a plain error, are not read, and the app keeps working. (7)
- **PRJ-17** [auto] Callers never chunk: a caller sends a whole message as one plain text and the app reads all of it, in order, in its own sentence-sized pieces. (9)
- **PRJ-18** [auto] Every API error has a stable code and a plain sentence, and never leaks internals such as exception names or stack traces. (9)
- **PRJ-19** [auto] The API only grows: requests with fields the app does not know still work, and status always says which API version it speaks. (9)
- **PRJ-20** [auto] The core (reading, speech queue, storage) and the API know nothing about Windows or the app, so another front end or platform can reuse them as they are. (10, 13)
- **PRJ-21** [auto] Every button, check box, slider, drop-down and text box in every window has a name a screen reader can say. (3) (Checked from the window files; controls built in code are on the hand checklist.)
- **PRJ-22** [deferred: the Experimental flag is not built yet] Experiments are off by default, behind one flag, and a failing experiment falls back to the stable app. (14)
- **PRJ-23** [auto] The repo explains itself: the README gives the build, test and run commands and links the architecture map and the testing guide. (12)
- **PRJ-24** [auto] The app's own files stay bounded however long it runs: the log rolls over and keeps a fixed number of files. (7)
