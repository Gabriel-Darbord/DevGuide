# DevGuide

An in-game checklist for testing mods with Claude: Claude writes the steps,
the window shows them over the game, and your answers go back to Claude
without switching apps.

## In game

- The window (top right) shows the current step in large text, its details,
  and an optional frame over the part of the screen it is about.
- Answer: **Ctrl+Right** done, **Ctrl+1..9** pick an answer, **Ctrl+0**
  problem (Claude will look), **Ctrl+Left** back one step. Or hold **<** for
  the mouse and click the buttons.
- Some steps tick themselves when a menu opens or a quest starts or ends.
- A guide can be a prioritized list instead of fixed steps: items wait until
  they are ready (after some quests, after a game restart) and the window
  shows the most important ready one. **Ctrl+Up/Down** step through every
  unfinished item in priority order (ready ones first, then waiting ones,
  which can be answered early); "Not now" brings an item back after the next quest; a banner says
  when a quest makes items ready.
- **Ctrl+Insert** hides or shows the window; it comes back by itself when
  Claude sends new steps (the border lights up, "New from Claude").
- F9 menu, section "Guide": write a message to Claude, window opacity and
  position, the guide folder.

## Files (the guide folder)

Default `%USERPROFILE%\AgentWorkspace\MonsterHunterWorld-Mods\tools\guide`
(F9 > Guide > Window to change it).

- `guide.json`, written by Claude:

  ```json
  {
    "id": "chores-1", "title": "Argosy", "message": "A note from Claude",
    "status": "Shown when every step is done, e.g. Claude is working",
    "steps": [
      { "id": "open", "text": "Open the Argosy", "menu": "Argosy" },
      { "id": "buy", "text": "Buy one item", "detail": "Any item.",
        "highlight": [0.6, 0.3, 0.3, 0.1], "highlightLabel": "here" },
      { "id": "ok", "text": "Did the count go up?", "choices": ["Yes", "No"] },
      { "id": "go", "text": "Start any quest", "inQuest": true }
    ]
  }
  ```

  `menu` ticks the step when a menu whose class contains that text is on
  screen; `inQuest` when a quest starts (true) or ends (false);
  `highlight` is x, y, width, height as fractions of the screen.

  List items (0.3.0; any of these makes the guide a list):
  `priority` (lower first; unset items after, in file order),
  `afterQuests` (ready once that many quests have ended since the guide was
  loaded), `every` (ready again that many quests after each answer),
  `afterRestart` (ready once the game was started after guide.json was
  written), `focusMenu` (comes first while that menu is on screen). In a
  list, an answer starting with "Not now", or one listed in the item's
  `later` (e.g. `["Not back yet"]`), puts the item back after the next quest. DevGuide counts quests in `progress.json` and writes a `quest-end`
  event (with the items it made ready) to `events.log`.
  A new `id` starts a new checklist; the same id keeps the answers.
- `progress.json`, kept by the mod: the answers for the current guide.
- `events.log`, appended by the mod: one JSON line per answer, note, back,
  load and finish, with the menus on screen and whether a quest runs.

The workspace watcher (`tools\watch`) logs each new line of `events.log` and
dumps its rules' recent history with it, so each answer is tied to what the
game was doing.

## Build

`Build.cmd` builds with the local .NET 8 SDK in `.tools\dotnet` (git-ignored),
runs the offline checks and stages
`artifacts\package\nativePC\plugins\CSharp\DevGuide\DevGuide.dll` with
`artifacts\package\manifest.json`. Compile references: `vendor\spl-2.0.0`
(hashes in `references.lock.json`; not shipped).

## Status

- 0.3.0 (2026-12-20, not tried in game): prioritized lists (the user's ask:
  chores come back on their own schedules, Argosy in 6 days, Safari in 1,
  botany daily), see above. Ordered guides work as before.

- 0.2.0 (2026-12-20, installed 2026-12-20: banner and timestamp work): "From Claude at HH:MM (N min ago)" in the window, earlier messages kept; a banner at the top of the screen and a sound when Claude sends something, even with the window hidden (F9 > Guide > Window to turn them off). Not tried in game.

- 0.1.0 (2026-12-20): window, keys, answers, auto-ticks (menu, quest), screen
  frame, F9 message box. Installed and working in game (2026-12-20).
