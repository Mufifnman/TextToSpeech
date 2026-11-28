# Experiments

Principle 14: try new ideas cheaply, then firm up what works. Nothing lives here yet.

An experiment gets its own subfolder, `TextToSpeech/Experiments/<name>/`, with a header comment at the top of its main file:

```
// Experiment: <name>
// Owner: <who>
// Goal: <one line>
// Judged by: <how we decide: does it work, and do Kev, Ana, Sam and Dev find it better>
// Review by: <date>; removed if not promoted by then
```

Rules (full text in `docs/design/project-principles.md`, principle 14):

- Off by default, behind one Experimental setting under Advanced (not built yet; add it with the first experiment, read through one class).
- Its own files and keys; nothing added to stored data or to the API shape; safe to delete.
- Still bound by principles 1 to 7: never removes or moves Stop, skip or mute, never steals focus, is bounded and logged, and is no worse by keyboard or screen reader.
- Tidiness (principles 10 to 12) is relaxed inside the folder and restored when it is promoted in a themed PR.
