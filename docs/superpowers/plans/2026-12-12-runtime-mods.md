# Runtime Mod On/Off Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A lasting on/off switch per mod that applies live when the mod can load and unload, and otherwise queues for a one-button restart that relaunches the game with Celestine.

**Architecture:** A new `ModState.Off` and an off list (`celestine/mods-off.json`) make launch skip off mods in place. `ModSession` gains `Preview`/`Switch`/`NeedsRestart`, built from Reload's own teardown and start (the start half is extracted and shared). A pure `Relaunch.Plan` builds the detached wait-then-launch command; the menu draws the switch, the "also turns off/on" line and the restart bar.

**Tech Stack:** C# (netstandard2.1, Mono in Unity 6000.3), HarmonyX, Mono.Cecil, NUnit, IMGUI.

**Spec:** `docs/superpowers/specs/2026-12-12-runtime-mods-design.md`

## Global Constraints

- Off list file: `celestine/mods-off.json`, a JSON array of mod ids, written with `AtomicFile.WriteAllText`; unreadable or malformed = empty, with an error in the log.
- Off mods stay in the load order at their place; they are skipped only when their turn to start comes. Load report state string: `"off"`.
- A change applies to a group: the mod plus its dependents (off) or its required mods (on). The group applies live only if every mod in it can; otherwise every mod in it waits for the restart.
- Per mod, off: own toggle first (UMM `OnToggle`, native `CanToggle`), else unload when the reload rule allows. On: own toggle when loaded and disabled, else load when the kind allows (native, Melon always; UMM only with `[EnableReloading]` in its DLL and not JALib or a JALib mod).
- Relaunch: Steam when the game's environment has `SteamAppId` or `SteamGameId` (`open`/`xdg-open`/`Start-Process` on `steam://rungameid/977950`), else the game's launcher directly (`<game>/run.sh <exe> <args>` on macOS/Linux, the exe on Windows). Wait for the game's pid to exit, launch anyway after 60 s. The child's environment drops every `DOORSTOP_*` key and `LD_PRELOAD`, `DYLD_INSERT_LIBRARIES`, `DYLD_LIBRARY_PATH`.
- Restart is pressed by the owner, never automatic. In the level editor it asks for confirmation first. If the relaunch can't start, the game does not quit.
- Every new menu string goes through `MenuText.T` with Korean and Chinese entries (MenuTextTests enforce completeness).
- Commits: stage by explicit path; no Co-Authored-By or other Claude trailer.

## Review Focus

- A mod switched off then on several times in one session: each live load must bind a fresh copy (Reload's `.r<N>` rename) and dependents must bind the newest one.
- The off list naming an id no mod has (mod deleted): ignored, kept in the file, no error.
- Switching off a mod whose dependent already failed or was skipped: the dependent has no copy, so it never blocks the live unload.
- Restart pressed twice quickly: one relaunch command, not two.
- A UMM mod whose DLL can't be read by Cecil when checked for live start: "can't start live" (queues), never an exception out of the menu.

---

### Task 1: Off at launch

**Files:**
- Modify: `src/Celestine.Core/Loading/LoadReport.cs:9` (enum)
- Create: `src/Celestine.Core/Loading/OffList.cs`
- Modify: `src/Celestine.Core/GamePaths.cs` (path)
- Modify: `src/Celestine.Core/Loading/NativeLoader.cs` (`LoadAll`, `LoadEach`, `Decide`)
- Modify: `src/Celestine.Core/Menu/MenuModel.cs:38-39` (`MenuRow.Off`)
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs` (`Begin`, `Each`, `Finish`)
- Test: `tests/Celestine.Tests/NativeLoaderTests.cs`, `tests/Celestine.Tests/MenuModelTests.cs`, new `tests/Celestine.Tests/OffListTests.cs`

**Interfaces:**
- Produces: `ModState.Off` (appended last: `{ Loaded, Failed, Skipped, Unsupported, Off }`); `GamePaths.OffListPath` (= `Path.Combine(LoaderDir, "mods-off.json")`); `internal static class OffList { static HashSet<string> Read(string path, ILog log); static void Write(string path, IEnumerable<string> ids); }` (set uses `StringComparer.OrdinalIgnoreCase`; Write sorts ids ordinally); `LoadAll(..., ISet<string>? off = null)` and `LoadEach(..., ISet<string>? off)` as the last parameter; `Decide(..., ISet<string>? off)` as the last parameter; `MenuRow.Off` true for `State == ModState.Off`.

- [ ] **Step 1: Write the failing tests**

`OffListTests`: `Read_Missing_Empty`, `Read_Malformed_EmptyAndLogsError` (file `{"a":1}` → empty, one error in `ListLog`), `Write_ThenRead_RoundTrips_CaseInsensitive` (write `["b","A"]`, read contains `"a"` and `"B"`, file text is `["A","b"]` formatted as JSON).

`NativeLoaderTests`:
```csharp
[Test] public void Off_SkippedInPlace_StateOff_NoError()
// mods a (Good) and b (GoodB); off = {"a"}: report a = (Off, null), b = Loaded; plan order unchanged; a's Good.OnLoad never ran.
[Test] public void Off_Dependent_SkippedWithReason()
// b requires a, off = {"a"}: b = (Skipped, "needs a, which is off").
[Test] public void Off_ReportFile_SaysOff()
// written load-report.json has "state": "off" for a.
```

`MenuModelTests`: `OffState_RowIsOff_GreyDot_CountedOff` — a row built with `ModState.Off` has `Off == true`, `DotOf(...) == MenuDot.Off`, and `Counts` gives `"1 off"`.

- [ ] **Step 2: Run them to verify they fail**

Run: `/Users/preluminance/Coding/PrismMods/.claude/skills/quiet-build/quiet.sh ./build.sh`
Expected: build errors (`ModState.Off`, `OffList`, `OffListPath` missing).

- [ ] **Step 3: Implement**

`Decide` returns `(ModState.Off, null, null)` when `off` contains the id, checked after `SkipReason` and before requirements. A requirement whose `notLoaded` state is `Off` gives `"needs {id}, which is off"`. `Startup.Begin` reads `OffList.Read(_paths.OffListPath, Log)` into a new `LoadRun.Off` field (inside its own try/`Fail`), and `Each` passes it on.

- [ ] **Step 4: Run tests to verify they pass**

Run: the build command above, then `grep "Test Count"` in the newest `/var/folders/kd/n4t3sp1j60zd1dydl59vw6yw0000gn/T/quiet.*`.
Expected: all pass (count = previous 338 + new).

- [ ] **Step 5: Commit**

```bash
git add src/Celestine.Core/Loading/LoadReport.cs src/Celestine.Core/Loading/OffList.cs src/Celestine.Core/GamePaths.cs src/Celestine.Core/Loading/NativeLoader.cs src/Celestine.Core/Menu/MenuModel.cs src/Celestine.Core/Bootstrap/Startup.cs tests/Celestine.Tests/OffListTests.cs tests/Celestine.Tests/NativeLoaderTests.cs tests/Celestine.Tests/MenuModelTests.cs
git commit -m "Off list: mods switched off are skipped in place at launch"
```

### Task 2: Can a UMM mod start live (read from its DLL)

**Files:**
- Modify: `src/Celestine.Core/Api/IForeignMod.cs` (`IForeignHost`)
- Modify: `src/UnityModManager/CelestineHost.cs`, `src/MelonLoader/MelonHost.cs`
- Modify: `tests/Fixtures.UmmMod/Main.cs` (a no-toggle entry)
- Test: `tests/Celestine.Tests/UmmRunnerTests.cs`

**Interfaces:**
- Produces: `IForeignHost.WhyNotStartable(ModCandidate mod) -> string?` — null when the mod, not loaded now, may be loaded live. MelonHost: always null. CelestineHost: reads the mod's DLL (its `Info.json` `AssemblyName`) with Mono.Cecil, no load: null when a type in it carries an attribute named `UnityModManagerNet.UnityModManager+EnableReloadingAttribute` (Cecil full name `UnityModManagerNet.UnityModManager/EnableReloadingAttribute`) and neither its own name nor any reference is in the `JALib` name set; otherwise the same reasons `WhyNotReloadable` gives; an unreadable DLL gives `"Can't start: " + message`. If the UMM project doesn't see Core's Cecil package, add `<PackageReference Include="Mono.Cecil" … ExcludeAssets="runtime" />` with Core's version.
- Produces (fixture): `Fixtures.UmmMod.NoToggle.Load(UnityModManager.ModEntry) => true` (sets no `OnToggle`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void WhyNotStartable_Marked_Null()        // a UMM fixture copy with [EnableReloading] added via Cecil on one type
[Test] public void WhyNotStartable_Unmarked_NotMarked() // plain fixture: "Can't reload: UMM reloads only mods marked [EnableReloading]"
[Test] public void WhyNotStartable_ReferencesJALib_No() // marked, plus an AssemblyReference named "JALib": "Can't reload: JALib and its mods reload through JALib"
[Test] public void WhyNotStartable_Unreadable_SaysWhy() // DLL bytes "not a dll": starts with "Can't start: "
```

- [ ] **Step 2: Run to verify they fail** — build fails: `WhyNotStartable` not defined.
- [ ] **Step 3: Implement** as in Interfaces.
- [ ] **Step 4: Run to verify they pass** — full suite green.
- [ ] **Step 5: Commit**

```bash
git add src/Celestine.Core/Api/IForeignMod.cs src/UnityModManager/CelestineHost.cs src/MelonLoader/MelonHost.cs tests/Fixtures.UmmMod/Main.cs tests/Celestine.Tests/UmmRunnerTests.cs
git commit -m "Hosts say whether a mod that isn't loaded can start live"
```

### Task 3: Switching in ModSession

**Files:**
- Modify: `src/Celestine.Core/Loading/LoadOrder.cs` (add `Requirements`)
- Modify: `src/Celestine.Core/Loading/ModSession.cs`
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs:169` (pass the off set)
- Test: `tests/Celestine.Tests/LoadOrderTests.cs`, `tests/Celestine.Tests/ReloadTests.cs` (new section `// ── Switching ──`, reusing its helpers; `Start()` gains an optional `ISet<string>? off`, passed to `LoadAll` and `ModSession`)

**Interfaces:**
- Consumes: Task 1 `OffList`, `ModState.Off`, `GamePaths.OffListPath`, `Decide(..., off)`; Task 2 `IForeignHost.WhyNotStartable`.
- Produces:
  - `LoadOrder.Requirements(string id, IReadOnlyList<ModCandidate> mods) -> IReadOnlyList<string>`: transitive required ids, in load order, excluding `id` (mirror of `Dependents`).
  - `ModSession(..., ISet<string>? off = null)` as the last constructor parameter.
  - `internal sealed record SwitchPreview(IReadOnlyList<string> Also, bool Live)` — `Also` = names of the other mods the switch changes (in load order); `Live` = whether the whole group applies now.
  - `ModSession.IsOn(string id) -> bool` (not in the off list).
  - `ModSession.Preview(string id, bool on) -> SwitchPreview`.
  - `ModSession.Switch(string id, bool on) -> SwitchPreview`: updates the off list for the group and writes it (log on failure, never throw); applies live when `Live`; rebuilds the changed rows in place as `Reload` does; logs one line.
  - `ModSession.NeedsRestart -> IReadOnlyList<string>` (names, load order): a mod needs a restart when its report state is `Loaded` and its running state (Enabled) differs from `IsOn`, or its report state is `Off` and `IsOn`. Computed, so flipping back clears it.
  - Group: off = the mod plus `LoadOrder.Dependents` currently on; on = the mod plus `Requirements` currently off.
  - Per-mod live rule as in Global Constraints; a mod with nothing to do (failed, skipped, unsupported, or already in the wanted state) never blocks.
  - Live unload: per mod in reverse load order: own toggle → `SetEnabled(false)`; else `Teardown` then report state `Off`. Live load: own toggle → `SetEnabled(true)`; else start through the shared start below, report updated.
  - Extract Reload's lines 94-122 into `ReloadOutcome StartSet(IReadOnlyList<Planned> set)`, used by `Reload` and by live load (same `.r<N>` renames, `notLoaded`, report write, row rebuild). `Decide` gets the session's off set minus the mods being started.

- [ ] **Step 1: Write the failing tests**

`LoadOrderTests`: `Requirements_Transitive_InLoadOrder` (c requires b requires a → `Requirements("c") == ["a","b"]`).

`ReloadTests`:
```csharp
[Test] public void Switch_OffToggleable_DisablesLive_WritesList()
// NativeMod("a","Good"): Switch("a", false) → Native("a").Enabled false, Loaded still has a, OffList.Read == {"a"}, NeedsRestart empty.
[Test] public void Switch_OffNoToggle_UnloadsLive()
// NativeMod("q","Plain"): Preview("q", false).Live true; Switch → Loaded has no q, report q = Off, rows[q].Off true.
[Test] public void Switch_OffThenOn_FreshCopyRuns()
// Plain q: off, change a constant on disk (ChangeConstant), on → the new code runs (as Reload_ChangedDll_NewCodeRuns_OldDoesNot_Native checks).
[Test] public void Switch_OffAtLaunch_OnLoadsLive()
// Start(off: {"q"}): report q = Off; Switch("q", true) → Loaded has q, OffList empty.
[Test] public void Switch_OffLib_TurnsDependentOff()
// NativeMod("a","Good"), DependentMod("d","a"): Preview("a", false).Also == ["d"]; Switch → OffList == {"a","d"}.
[Test] public void Switch_OnDependent_TurnsLibOn_BindsIt()
// Start(off: {"a","d"}): Switch("d", true) → a and d loaded, DepCall("d") == the lib's version string.
[Test] public void Switch_UmmNoToggleUnmarked_NeedsRestart_FlipBackClears()
// UMM mod "u" with entry Fixtures.UmmMod.NoToggle.Load, no [EnableReloading]: Preview("u", false).Live false;
// Switch → still loaded, OffList == {"u"}, NeedsRestart == ["u"]; Switch("u", true) → NeedsRestart empty.
[Test] public void Switch_OffListNamesMissingMod_Ignored()
// mods-off.json ["gone"] before Start: loads normally, no error logged; a later Switch keeps "gone" in the file.
[Test] public void Switch_DependentAlreadyFailed_DoesNotBlock()
// lib a (Plain) live-unloadable, dependent d failed at launch: Preview("a", false).Live true.
```

- [ ] **Step 2: Run to verify they fail** — build fails (`Requirements`, `Switch`, `Preview` missing).
- [ ] **Step 3: Implement** as in Interfaces. Startup passes `r.Off` to `ModSession`.
- [ ] **Step 4: Run to verify they pass** — full suite green, including every existing Reload test (the extraction must not change them).
- [ ] **Step 5: Commit**

```bash
git add src/Celestine.Core/Loading/LoadOrder.cs src/Celestine.Core/Loading/ModSession.cs src/Celestine.Core/Bootstrap/Startup.cs tests/Celestine.Tests/LoadOrderTests.cs tests/Celestine.Tests/ReloadTests.cs
git commit -m "ModSession: switch mods on and off, live when the group can, else needs a restart"
```

### Task 4: Relaunch

**Files:**
- Create: `src/Celestine.Core/Bootstrap/Relaunch.cs`
- Test: new `tests/Celestine.Tests/RelaunchTests.cs`

**Interfaces:**
- Produces:
  - `internal enum RelaunchOs { Mac, Linux, Windows }`
  - `internal sealed record RelaunchCommand(string File, IReadOnlyList<string> Args)`
  - `internal static class Relaunch`:
    - `bool BySteam(Func<string, string?> env)` — `SteamAppId` or `SteamGameId` non-empty.
    - `RelaunchCommand Plan(RelaunchOs os, int pid, bool steam, string gameRoot, string exe, IReadOnlyList<string> args)`.
    - `bool DropFromEnv(string key)` — true for `DOORSTOP_*`, `LD_PRELOAD`, `DYLD_INSERT_LIBRARIES`, `DYLD_LIBRARY_PATH`.
    - `string? Start(RelaunchCommand c)` — `Process.Start` (no shell, no window), environment minus `DropFromEnv` keys; null on success, the error message otherwise. Never throws.
    - `string? Restart()` — builds the command from the running game (`Process.GetCurrentProcess().Id`, `Environment.GetCommandLineArgs()` [0] = exe, rest = args, game root from `GamePaths`, OS from `Application.platform`), starts it, and calls `Application.Quit()` only when `Start` returned null. A second call while one is under way returns null and does nothing.
  - macOS/Linux command (arguments passed positionally, never spliced into the script):
    `File = "/bin/sh"`, `Args = ["-c", Script, "sh", pid, <launch words…>]` with
    ```sh
    p=$1; shift; i=0; while kill -0 "$p" 2>/dev/null && [ $i -lt 300 ]; do sleep 0.2; i=$((i+1)); done; exec "$@"
    ```
    launch words: Steam → `open steam://rungameid/977950` (Mac) / `xdg-open steam://rungameid/977950` (Linux); else `<gameRoot>/run.sh <exe> <args…>`.
  - Windows: `File = "powershell"`, `Args = ["-NoProfile", "-WindowStyle", "Hidden", "-Command", "Wait-Process -Id <pid> -Timeout 60 -ErrorAction SilentlyContinue; Start-Process <target>"]`, target `'steam://rungameid/977950'` or `-FilePath '<exe>'` with `-ArgumentList` of the args, each single-quoted with `'` doubled.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void BySteam_EitherVariable()                 // SteamAppId set → true; SteamGameId set → true; neither or "" → false
[Test] public void Plan_Mac_Steam()                         // Args == ["-c", Script, "sh", "42", "open", "steam://rungameid/977950"]
[Test] public void Plan_Linux_NoSteam_RunsLauncher()        // tail == ["/g/run.sh", "/g/ADOFAI.x86_64", "-x", "a b"]
[Test] public void Plan_Windows_QuotesArgs()                // an arg "it's" appears as 'it''s'
[Test] public void DropFromEnv_DoorstopAndPreloads()        // DOORSTOP_ENABLED, LD_PRELOAD, DYLD_INSERT_LIBRARIES, DYLD_LIBRARY_PATH true; PATH, HOME false
[Test, Platform(Exclude = "Win")] public void Script_WaitsForPid_ThenRuns()
// start `sleep 0.5`; Start(Plan(Mac|Linux by OS, its pid, steam: false, gameRoot: dir, exe: "/usr/bin/touch", args: [marker])) with run.sh in dir = `#!/bin/sh\nexec "$@"` (chmod +x):
// marker absent right after Start, present within 3 s, and created after the sleep exited.
```

- [ ] **Step 2: Run to verify they fail** — build fails (`Relaunch` missing).
- [ ] **Step 3: Implement** as in Interfaces.
- [ ] **Step 4: Run to verify they pass** — full suite green.
- [ ] **Step 5: Commit**

```bash
git add src/Celestine.Core/Bootstrap/Relaunch.cs tests/Celestine.Tests/RelaunchTests.cs
git commit -m "Relaunch: wait for the game to exit, then start it through Steam or its launcher"
```

### Task 5: Menu

**Files:**
- Modify: `src/Celestine.Core/Menu/MenuBehaviour.cs` (the switch at ~765-774, the mod list at ~311, a restart bar, the "Off this session" tooltip at ~580)
- Modify: `src/Celestine.Core/Menu/MenuText.cs` (table)
- Test: `tests/Celestine.Tests/MenuTextTests.cs` (existing completeness test covers new keys)

**Interfaces:**
- Consumes: Task 3 `IsOn`, `Preview`, `Switch`, `NeedsRestart`; Task 4 `Relaunch.Restart`.
- Decides:
  - Every row's top page draws the switch (not only `CanToggleNow`) when `_session != null`; its value is `_session.IsOn(id)`. Without a session (tests, session failed), today's `CanToggleNow` switch stays.
  - A flip runs at the next Layout event (as `_reloadPending` does), then refreshes the list.
  - Under the header, when `Preview(id, !IsOn(id)).Also` is non-empty: `"Also turns off: {0}"` / `"Also turns on: {0}"` (names joined with ", "), styled `s.Note`.
  - Restart bar, above the mod list, while `NeedsRestart.Count > 0`: `"{0} change needs a restart"` (1) or `"{0} changes need a restart"`, and a `"Restart"` button. In the level editor (`SceneManager.GetActiveScene().name == "scnEditor"`) the first press turns the bar into `"Restart the game? Unsaved level changes are lost."` with `"Restart"` and `"Cancel"`. A non-null `Relaunch.Restart()` result shows `"Couldn't restart: {0}. Restart the game yourself."` in `s.Error` in the bar.
  - Tooltip for an off row: `"Off"` (replaces `"Off this session"`, whose table entry is removed).
  - Korean / Chinese for each new key, in the existing style of the table.

- [ ] **Step 1: Add the new keys to `MenuText.Table` first and run the suite** — Expected: MenuTextTests pass (the test is the completeness gate; it fails if a Korean or Chinese entry is missing or a placeholder differs).
- [ ] **Step 2: Implement the drawing** as in Decides.
- [ ] **Step 3: Build** — Expected: suite green.
- [ ] **Step 4: Deploy and launch**

Run: `cd /Users/preluminance/Coding/PrismMods/Celestine && tools/ingame.sh quit; tools/ingame.sh deploy; tools/ingame.sh launch arm64`
Expected: the 3 PASS lines.

- [ ] **Step 5: Commit**

```bash
git add src/Celestine.Core/Menu/MenuBehaviour.cs src/Celestine.Core/Menu/MenuText.cs
git commit -m "Menu: lasting mod switch, what it also changes, and a restart bar"
```

### Task 6: Owner check in game

Ask the owner to check, in game (don't drive the game):
1. Switch a toggleable mod off and on: applies at once, no bar.
2. Switch off a mod with no toggle that can't unload (a UMM mod without `[EnableReloading]`): bar appears; flip back: bar goes.
3. Switch it off again, press Restart: the game quits and comes back with Celestine; the mod shows Off, grey dot.
4. Switch it on: bar; Restart; it's loaded again.
