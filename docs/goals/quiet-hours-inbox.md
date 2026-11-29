# Goals: quiet-hours inbox (id QI)

Approved by Kevin 2026-11-28. Full record and design: [../design/quiet-hours-inbox.md](../design/quiet-hours-inbox.md). Goals only here; how it is built may change.

**Goal.** Reads that arrive during quiet hours are never lost. They are kept in an inbox the user can open later. Quiet hours only stop auto-play; they never stop the user from playing an item.

- **QI-1** [auto] A read sent through the API during quiet hours is kept in the inbox, not played and not lost.
- **QI-2** [auto] This holds for any API caller, with or without a Claude window identity.
- **QI-3** [manual] Reads the user triggers themselves (hotkeys, buttons) ignore quiet hours and play as before.
- **QI-4** [auto] Nothing in the inbox plays by itself, including when quiet hours end.
- **QI-5** [auto] The user can play any item at any time, including during quiet hours; a played item leaves the inbox.
- **QI-6** [auto] "Skip quiet hours for now" lets reads play until the quiet window would end or the user resumes; it ends by itself.
- **QI-7** [auto] Items stay until played or dismissed; expiry is optional and off by default.
- **QI-8** [auto] The user can dismiss one item or all; a sender can remove its own item by its id.
- **QI-9** [auto] The API says plainly that the read was queued and returns an id, instead of an error.
- **QI-10** [auto] The inbox survives a restart, and is capped (200) by dropping the oldest.
- **QI-11** [auto] When the user comes back after quiet hours with items waiting, they are told once (a ping and "N reads waiting"), not repeatedly and not during quiet hours.
- **QI-12** [manual] The inbox is reachable from the main window, the tray (with the count) and a hotkey.
- **QI-13** [auto] Outside quiet hours, and when agent reading is switched off, behavior is unchanged: nothing is queued, switched-off still denies.
- **Non-goals (first version).** No auto-play of the queue, no grouping or search, no sync to other devices, no encryption, no new window.
