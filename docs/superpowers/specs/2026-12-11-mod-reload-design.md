# In-game mod reload — design

Part of phase 3 (the ML layer) of the loader spec, `UMMInstall/docs/superpowers/specs/2026-12-10-custom-loader-design.md`. Nothing here is built before phase 3 (owner, 2026-12-11). Approved by the owner on 2026-12-11; its plan is written as part of phase 3's plan, after the ML inventory.

## Why

UMM can reload a mod in-game: replace its DLL, press Reload, and the new code runs without restarting ADOFAI. ML can't, and that is one reason people still choose UMM mods over ML ones (owner). Celestine closes that gap: every ML mod gets a Reload button. Celestine has no reload for any mod today, so a UMM mod moved onto Celestine also loses UMM's button. Reload therefore covers all three kinds: native, UMM and ML.

## Goals

- **ML mods:** a Reload button for every ML mod that loaded, not only mods written to be unloaded (owner).
- **UMM mods:** keep what UMM gives today, so moving a UMM mod onto Celestine loses nothing.
- **Native mods:** reloadable too, through the same path.
- **Settings:** a reloaded mod keeps its settings.
- **Dependencies:** no mod is left calling the old copy of a library that was reloaded.

## Non-goals

- Reloading automatically when a file changes. The button is the trigger, as in UMM.
- Celestine Client triggering a reload after it installs an update. Celestine Client keeps telling the player to restart.
- Freeing the old code. The game's Mono can't unload an assembly, so each reload leaves the old copy in memory until the game quits, as UMM's Reload does.
- Reloading Celestine itself, 0Harmony_UMM, or the UMM/ML facades.

## Anti-goals (a failure even if it works)

- A reload that leaves the mod's old Harmony patches running beside the new ones.
- A reload that loses the player's settings.
- Reload costing anything when nobody presses it: no file watching, no per-frame work.
- A reload problem with one mod that takes down other mods or the game. It fails that mod and says so.

## Approaches considered

1. **Load a fresh copy beside the old one (picked).** Tear down everything Celestine routed for the mod, read the DLL from disk again, load it as a new assembly with `Assembly.Load(byte[])`, and start the mod again. This is what UMM does, and Celestine already loads every UMM mod from bytes. The old code stays in memory.
2. **Separate AppDomain per mod (rejected).** Unloading the domain would free the old code, but Unity's Mono doesn't unload domains reliably, and Unity objects can't cross domains, so mods couldn't touch the game the way they do today.
3. **Restart the game quickly (rejected).** Not a reload. It's what players already do.

## How it works

### The button
- Each mod's settings pane gets a **Reload** button beside its name, shown when the mod loaded and can be reloaded (below).
- After a reload the pane shows the same mod: the new version, its state (Loaded, or Failed with the error) and its settings.
- A short line under the button says the old copy stays in memory until the game quits.

### Which mods can be reloaded
- **ML:** every ML mod that loaded (owner).
- **UMM:** the mods UMM itself would reload. Matching UMM's rule exactly is part of phase 3's inventory work: read what UMM's UI checks before it shows Reload, and use the same check.
- **Native:** every native mod. `OnUnload` is already part of the native API.
- **Failed mods too** *(my call)*: a mod that failed at launch or on an earlier reload is reloadable, so a typo in a new DLL doesn't end the edit-and-reload loop. This includes dependents marked Failed because what they need failed. Teardown copes with a half-started mod: patches are found by assembly (below), whatever got applied before the failure.
- **Never:** mods Celestine couldn't load at all (Unsupported, missing files); Celestine's own assemblies.
- **Refused when a dependent can't follow** *(my call)*: if any mod that would be reloaded with M is itself not reloadable (a JALib mod, a UMM mod UMM wouldn't reload), M's button is disabled with the reason: "Can't reload: X depends on it". Reloading M anyway would leave X calling the old copy, which the dependency rule exists to prevent.
- **JALib mods:** JALib loads its mods' code itself (`Assembly.LoadFrom`, its own assembly cache) and claims patch targets at startup. Whether a JALib mod can be reloaded, and how, is decided in phase 3 after reading what JALib does on unload. Until then, JALib mods and JALib itself show no Reload button.

### One reload, step by step
For mod M and every loaded mod that depends on M (see Dependencies), dependents first, then M:
1. **Save** its settings the way it saves them today (`Settings/<id>.json`, UMM's `ModSettings`, ML's preferences file).
2. **Shut it down** with its own hook: native `OnDisable` then `OnUnload`; UMM `OnToggle(false)` then `OnUnload`; ML's deinitialise callback.
3. **Undo what Celestine routed for it**, whatever the mod's own hook did or didn't do:
   - every Harmony patch it owns, in HarmonyX and in 0Harmony_UMM (with the HarmonyX mirror updated, so the method's detour is correct after the old patches go). *(My call:)* a patch belongs to the mod whose assembly declares its prefix, postfix, transpiler, finalizer or IL manipulator. Owner strings can't be used: UMM and ML mods pick their own, can make several, and two mods can pick the same one. Found by scanning the patched methods at reload time, so nothing is hooked or recorded before a reload is pressed;
   - the menu row's custom section, and UMM's `OnGUI`/`OnUpdate`-style callbacks the Runner relays;
   - for ML mods, the per-frame and scene callbacks the ML facade relays, coroutines it started through `MelonCoroutines`, and its preference categories;
   - its entry in the assembly maps (UMM's `UmmAssemblies`, the ML layer's equivalent), so name lookups stop finding the old copy.
4. Then, M first and its dependents after, in load order:
   - **load** the DLL fresh from disk: re-read the bytes, rewrite through the cache (the cache key is the file's hash, so a changed DLL gets a new entry), rename it for this reload (see Dependencies), `Assembly.Load(byte[])`;
   - **start** it as at launch, with its saved settings.

### What Celestine can't undo
Game objects and components the mod created, handlers it attached to game or Unity events, threads and timers, and static state in the game's own classes. A mod that doesn't clean these up in its shutdown hook can leave a leftover copy, for example a duplicate UI. Reload is still offered for it (owner: every ML mod); the result is the mod's responsibility, as under UMM.

### Dependencies
- A mod's dependents are the loaded mods whose load-order requirements name it (native `requires`, UMM `Requirements`, ML's dependency attributes), transitively.
- They are reloaded with it, so none keeps calling the old copy. The pane names them under the button, "Also reloads: A, B"; it's information, not a confirmation step: one click reloads, as in UMM *(my call)*.
- **New code binds to the new copy:** native reload switches from `Assembly.LoadFrom` (which returns the same assembly for the same path) to `Assembly.Load(byte[])`, and all three kinds share one assembly map.
- **Spike result (2026-12-11):** on Mono, a reference binds to the first loaded assembly with the same simple name. Version is ignored and `AssemblyResolve` is never asked, so a second copy with the same name is never bound. A copy with a different simple name is bound, with type identity intact.
- **So each reload renames** *(owner, 2026-12-11)*: the copy loaded by the Nth reload of M is renamed `<M's name>.r<N>` by the rewrite, and every reloaded dependent's reference to M (and to any other mod reloaded with it) is rewritten to the current names. The first load keeps the real name, so play without reloads is unchanged. Names are counted per game session.
- **Known cost:** a mod that finds itself or another reloaded mod by assembly name as a string (`Type.GetType("X, M")`, assembly-qualified type names in its settings, a search of loaded assemblies by name) may not find the renamed copy after a reload. Accepted by the owner.

### When something goes wrong
- **Shutdown hook throws:** logged. The reload continues; teardown in step 3 doesn't depend on the mod.
- **The new DLL fails to load or start:** that mod shows as Failed with the error, as at launch. The old copy is not put back: its patches are already gone. Its dependents are not started, and show as Failed with "needs <M>, which failed to reload".
- **The DLL on disk is unchanged:** reload anyway. A mod author may be relying on the restart itself.
- Nothing about a failed reload touches other mods.

### Load report
`load-report.json` is updated after a reload, so Celestine Client's failed-mods alert sees a mod that failed on reload.

## Testing

- **Unit (no game):**
  - teardown removes every patch a mod owned, from HarmonyX and from 0Harmony_UMM with the mirror, and leaves other mods' patches on the same method working;
  - dependents are found transitively and reloaded in the right order;
  - a changed DLL gets a new cache entry, and name lookups find the new copy;
  - a start failure marks the mod and its dependents Failed and leaves the rest alone;
  - settings survive a reload.
- **In game:** reload the sample native mod, one UMM mod and one ML mod after changing a visible behaviour, and check the new behaviour runs and the old doesn't.

## Left to the builder

- Exact wording and placement of the button and its lines in the pane.
- How the ML facade records per-mod callbacks and coroutines so it can drop them.
- Whether "start" reuses the launch code path or a shared helper.
- Logging beyond the reload's own result line.
