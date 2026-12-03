# Goals: markdown view and question pauses (id QP)

PROPOSED by the testing thread on 2026-11-29, taken from the goal record Kevin set in [../design/markdown-and-question-pauses.md](../design/markdown-and-question-pauses.md). The record itself was agreed; this id list is new, so Kevin should confirm the wording. Goals only here; how it is built may change.

**Goal.** Text is laid out with the markup never shown or spoken, and a caller can mark places where reading stops and waits, so a hands-free loop works: listen, answer, continue.

- **QP-1** [auto] Everything is read: a pause point only makes reading wait; no words are skipped, added or reordered because of it.
- **QP-2** [auto] The app never decides what is a question: with no pause points marked, reading never stops on its own, whatever the text holds.
- **QP-3** [auto] Reading waits only where the caller marked a pause, after the paragraph or list item that holds the marked offset.
- **QP-4** [auto] Waiting at marked pauses is the default; play all reads through without stopping, and resets for the next set of pause points.
- **QP-5** [auto] A wait ends when a person presses play or a caller says next or answered; time passing alone never continues reading.
- **QP-6** [auto] The API says where reading is waiting (state, which pause, its number of how many).
- **QP-7** [auto] Markup is never spoken: heading marks, emphasis, link targets, bullets and code fences are not read as symbols; numbered items say their number.
- **QP-8** [manual] Click-to-jump and the word highlight work on the laid-out text, and lists do not add gaps or late starts.
- **Non-goals.** Question detection or guessing; images or HTML; editing in the popup; speech recognition in the app.
