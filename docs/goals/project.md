# Goals: the project (id PRJ)

PROPOSED by the testing thread on 2026-11-29 from the purpose in the README, `design/project-principles.md` and `design/design-decisions.md`. Kevin has not approved this list yet: edit it freely until he does. Once approved these change only after discussion.

**Purpose.** A reading aid first (clipboard and screen text to speech, for people who read with difficulty) that Claude and other tools can also speak through; modern voices; Windows now, other platforms later.

- **PRJ-1** [deferred: needs a Windows UI test; first PR after this one] Stop works at any time and takes effect within 250 ms, however busy synthesis is.
- **PRJ-2** [auto] Every control the user needs (Stop, Skip, options) can be reached by keyboard (the test checks the transport buttons stay focusable; Tab order and Space after a click are also hand-checked), and clicking a button does not change what Space does.
- **PRJ-3** [manual] A read, a click on a word or any other action never freezes the window (target: UI never blocked over 500 ms).
- **PRJ-4** [auto] The app never detects questions; a pause exists only where the caller marked it. (Checked by the script: the old identifiers must not return.)
- **PRJ-5** [auto] Times shown to people are 12-hour with AM or PM, never 24-hour.
- **PRJ-6** [deferred: needs a local audio run] Speed is a feature: the first word is heard quickly and what we promise is measured (baseline first, then a budget).
- **PRJ-7** [manual] Nothing steals focus from what the user is typing unless they clicked or pressed a hotkey.
- **PRJ-8** [deferred: old-settings-file fixtures not written yet] The user's settings, filters, hotkeys and typed text outlast any version.
- **PRJ-9** [manual] Read text is never written to logs and never leaves the machine unless the user chose it.
- **PRJ-10** [auto] Every control has a name a screen reader can say. Known unnamed controls are counted per window and the counts may only go down (a ratchet in the test).
