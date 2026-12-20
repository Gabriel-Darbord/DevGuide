# DevGuide

Read README.md first. An in-game checklist so the user can test mods with
Claude without leaving the game. Started 2026-12-20 (Claude) at the user's
request.

- Independent repository: no code, launcher or configuration may depend on a
  sibling mod or on the personal profile tool (ModProfiles). It only reads
  and writes files in its guide folder (a setting).
- Profiles: develop, build and stage here only. Installing, switching
  profiles and editing ModProfiles' registry need the user's explicit OK for
  that action.
- Reads the game, never writes it. Never write the game executable, its
  archives or files in the game folder while the game runs. Every game
  structure read is checked by type name first; a mismatch turns that part off.
- Local only. Do not add network packets.
- UI: same look, close X, F9 "Window" section, opacity and remembered
  position as the other mods' windows (own copies of `Slider.cs` and
  `FreeCursor.cs`).
- Guides: write short, exact steps in the user's language for game terms
  (they play in French and know only the French names).
- Build: `Build.cmd` (scripts\Build.ps1) with the local SDK in `.tools\dotnet`.
  Commit work in this repository (no remote; never push). Commits end with
  the Co-Authored-By line the session gives.
