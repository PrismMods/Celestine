# Turning mods on and off while the game runs

Approved direction: owner, 2026-12-12. Project 1 of 3 (then: mod manager in the game menu, then profiles; Celestine Client becomes the installer and launcher in project 3).

## Why

The owner wants Celestine to be the place mods are managed, without the round trip of quitting the game, changing mods in another app, and launching again. NeoUMM changes mods only outside the game. Celestine already reloads mods live; this makes switching a mod on or off just as direct, and falls back to a restart only when it must.

## Goals

- A mod's switch is a lasting on/off: a mod switched off is not loaded at the next launch, and stays off until switched on.
- A switch applies at once when the mod can be loaded and unloaded live.
- When it can't, the change waits in a bar ("2 changes need a restart", Restart button). Several changes cost one restart.
- Restart quits the game and starts it again, Celestine injected, with no action from the owner.
- Works for every mod kind Celestine runs: its own, UMM and MelonLoader.

## Non-goals

- Mods added to or removed from `Mods/` while the game runs (project 2 installs mods and will call this project's "turn on").
- Profiles (project 3).
- Celestine Client as the launcher (project 3): when Celestine Client started the game it will do the relaunch; this project's restart works however the game was started.

## Anti-goals

- A restart that loses the Celestine injection (the game comes back without mods).
- Restarting without the owner pressing Restart.
- A mod switched off live that keeps acting (patches still in place, update loop still running).
- Losing a mod's settings across an off/on or a restart.

## Constraints (from the code)

- Live unload is the first half of Reload (`ModSession.Teardown`: save settings, the mod's own disable and unload hooks, Harmony unpatch). Live load is the second half (`ModSession.Start`). The old assembly stays in memory until the game quits (Mono cannot unload it); `ModAssemblies.LoadFresh` renames each fresh copy so a later load binds to it.
- Which mods may load and unload live is the existing reload rule, `ModSession.Answer`: Celestine and MelonLoader mods always; UMM mods only when they opt in to reload, never JALib or its mods; a mod with dependents takes them along, and is blocked if one of them can't.
- `CelestineSettings` holds only attributed scalar settings (no lists), so the off list is its own file.
- Celestine is injected by Doorstop: on macOS and Linux by the game's `run.sh` set as Steam's launch option (`"<game>/run.sh" %command%`), on Windows by `winhttp.dll` beside the exe. `open steam://rungameid/977950` applies the Steam launch option.
- Nothing in Celestine quits or launches the game today.

## Approaches

Switch behavior:

1. **Live when it can, restart when it can't** (chosen). Lasting switch; applies at once when the reload rule allows, otherwise queues in a restart bar. Few restarts, and mods that can switch live never need one.
2. Always restart: every change queues. Simplest and predictable, but ~15 s per change even for mods that could switch instantly.
3. Restart on every flip, no bar: least UI, one restart per change.

Restart:

- **A. Through Steam** (chosen): a detached command waits for the game process to exit, then opens `steam://rungameid/977950`. Same on all three platforms, keeps the injection through Steam's launch option.
- **B. The game's launcher directly** (chosen as the fallback when Steam is not available): `run.sh` on macOS/Linux (with the arguments the game was started with), the game exe on Windows (Doorstop's `winhttp.dll` injects any launch).

## Decided design

### The switch

- One lasting on/off per mod, replacing today's "Off this session" switch, shown for every mod (MelonLoader mods get one too, though they have no toggle of their own).
- Every row gets the switch, whatever its state (loaded, failed, unsupported). Two folders with the same id share one switch.
- Off list: `celestine/mods-off.json`, a JSON array of mod ids, written atomically when a switch changes. Read at startup. Off mods stay in the load order at their place (so one switched on live has its position, and load-after rules on it still hold); they are skipped only when their turn to start comes. Their row shows the grey dot and "Off", and the overview counts them as off, not skipped. "Off this session" goes away.
- Off-list file unreadable or malformed: treated as empty, with an error in the log (every mod loads).
- Switching off a mod others require also switches those off; the row says so before the flip ("Also turns off: X, Y"), the way Reload says "Also reloads". Switching on a mod whose required mods are off also switches those on ("Also turns on: X").

### Applying a change

A change covers a group: the mod plus the mods it takes along (its dependents when switching off, its required mods when switching on). The group applies live only if every mod in it can; otherwise the whole group waits for the restart (as Reload blocks on a dependent today). No mod is unloaded live while one still running calls into it.

- **Off**, per mod in the group:
  - has its own toggle (UMM `OnToggle`, Celestine `CanToggle`): disable through it. Preferred over unloading: no fresh copy left in memory per flip, and the mod keeps its state;
  - otherwise loaded and the reload rule allows it: unload (Teardown, reverse load order);
  - otherwise: can't apply live.
- **On**, per mod in the group:
  - loaded and disabled through its own toggle: enable through it;
  - not loaded (off at launch, or unloaded earlier this session): load (Start, in load order, required mods first) if the mod's kind allows live loading: Celestine and MelonLoader mods always; a UMM mod that is not JALib or a JALib mod: its first load this session always (no older copy exists), a load after an unload only when its DLL carries UMM's reload opt-in attribute, read from the DLL with Cecil since no loaded copy exists to ask (the UMM layer is started if it isn't yet);
  - otherwise: can't apply live.
- The required-mods set (what switching on takes along) is new: today only the dependents set exists.
- Mods skipped for another reason (a requirement that was skipped, a game-version mismatch) don't start when that reason goes away live; they start at the next launch.
- Flipping a queued change back removes it from the queue.
- The off list is written at every flip, so a change queued and never restarted still applies at the next normal launch.

### Restart bar

- Shown above the mod list while the queue is not empty: "{n} change(s) need a restart" and a Restart button.
- Restart: saves settings (the existing quit path does, for the mods still loaded), starts the relaunch command, then `Application.Quit()`.
- In the level editor, Restart first asks for confirmation (one line, Restart / Cancel): quitting skips the editor's own unsaved-level prompt.

### Relaunch

- Steam available = the game was started by Steam (Steam sets `SteamAppId` / `SteamGameId` in the game's environment). Then use A, else B.
- The relaunch command is a detached process the game starts just before quitting. It waits for the game's process id to exit (polling; after 60 s it launches anyway and logs it, since Steam refuses a second instance). Its environment drops Doorstop's (`DOORSTOP_*`, and the `LD_PRELOAD` / `DYLD_INSERT_LIBRARIES` entries naming libdoorstop), or Doorstop would load into the shell and B would inject twice.
  - macOS/Linux: `/bin/sh -c '…'`; launch with `open steam://…` (macOS) or `xdg-open steam://…` (Linux); B runs `run.sh` with the original arguments.
  - Windows: PowerShell `Wait-Process`, then `Start-Process steam://…` or the exe.
- If the relaunch command can't be started, the game does not quit: the bar shows "Couldn't restart: <reason>. Restart the game yourself."

## Calls made without the owner (from the builder check)

- Own toggle before unload; groups apply all or nothing; UMM mods off at launch checked from the DLL with Cecil; skipped mods start next launch; every row gets a switch; Restart confirms in the level editor; relaunch goes ahead after 60 s.
- Mods turned off in other managers (UMM's own settings, NeoUMM) are not imported into the off list: project 3 decides that with Celestine Client.

## Left to the builder

- Names, file layout, how ModSession exposes unload/load.
- Exact menu copy (through `MenuText`, with Korean and Chinese entries).
- How B finds the original arguments and `run.sh` (Doorstop's environment variables, `Environment.GetCommandLineArgs`).
