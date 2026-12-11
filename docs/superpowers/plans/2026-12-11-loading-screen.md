# Loading Screen Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A full-screen Celestine loading screen (direction C, minimal) that covers ADOFAI's startup, loads mods one per frame with real progress, and lists the game's startup steps and each mod's outcome.

**Architecture:** Pure, host-tested pieces (`GameStartupLog`, `NativeLoader.LoadEach`, `LoadingProgress`, `SplashGate`) hold every decision and every string; a `LoadingScreen` MonoBehaviour drives loading across frames and draws them with IMGUI using `MenuStyles`. Harmony patches catch `ADOStartup.StartupLog`/`StartupError` and hold `scnSplash.GoToMenu` until loading ends.

**Tech Stack:** C# (net472), Unity 6000.3 IMGUI, HarmonyX, NUnitLite host tests (`./build.sh`).

**Spec:** `docs/superpowers/specs/2026-12-11-loading-screen-design.md`

## Global Constraints

- Build and test: `/Users/preluminance/Coding/PrismMods/.claude/skills/quiet-build/quiet.sh ./build.sh`; the test count is the "Test Count" line in the newest `$TMPDIR/quiet.*`.
- Deploy and launch (owner-approved): `tools/ingame.sh quit; tools/ingame.sh deploy; tools/ingame.sh launch arm64`; it must print `PASS  no errors in latest.log`, `PASS  no IMGUI layout errors in Player.log`, `PASS  no loader frames in Player.log exceptions`. Do not drive the game; the owner checks it.
- Commits: stage by explicit path; no `Co-Authored-By` or other Claude attribution; never push.
- Host tests may use only Unity structs/enums and the hooked GUILayout calls; no Unity runtime call may run in a test.
- Same load order, same `LoadReport`, same `Loaded {id} {version}` / warning log lines as today.
- Colours from `MenuStyles`: Bg #1c1c1c, Text #e6e6e6, Dim #9a9a9a, Acc #4a8cf0, Ok #5fb36a, Warn #e0b341, Bad #ef6a50; font SUIT.
- Copy (exact): `Loading {name} · {k} of {n} mods`, `Preparing menu`, `{n} mods loaded · Opening level select`, `· Opening calibration`, `Starting ADOFAI`, `{loaded} of {n} mods loaded · {s} skipped` (`· {f} failed`), `Tab details` / `Tab hide`, `continuing in {s} s · any key to continue now`, corner `ADOFAI {gameVersion} · Celestine {x.y.z}`, branch suffix ` · beta branch "{name}"`, details headings `GAME`, `MODS · {k} OF {n}`, game row `Startup` with `{steps} steps · {seconds} s`.
- Timings: details open/close 0.25 s ease-out; bar fill eases; fade-out 0.4 s; problem wait 3 s.
- Setting: `loadingScreen` in `CelestineSettings` (store key "celestine"), default `true`; `false` keeps today's one-block load.

## Review Focus

- A mod that throws, or a JIT failure mid-sequence: the rest still load and the splash is still released (Task 2 test `LoadEach_GoesOnAfterAFailure`, Task 4 test `Release_CallsGoToMenuOnce`).
- The splash calls `GoToMenu` after loading has ended, twice, or never: exactly one call goes through, none when it never asked (Task 4 tests).
- No mods at all: bar full, `No mods · Opening level select`, no problem wait (Task 3 test `NoMods`).
- Every mod fails: red bar, details forced open, `0 of 3 mods loaded · 3 failed` (Task 3 test `AllFailed`).
- Steam not up, empty branch, or a public branch: no branch suffix (Task 3 test `BranchLabel`).

---

### Task 1: Catch the game's startup steps

**Files:**
- Create: `src/Celestine.Core/Bootstrap/GameStartupLog.cs`
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs` (`StartupPatches.Install`, new postfixes)
- Test: `tests/Celestine.Tests/GameStartupLogTests.cs`

**Interfaces:**
- Produces: `internal sealed class GameStartupLog` with `void Add(string line, double seconds, bool error)`, `IReadOnlyList<(string Line, double Took, bool Error)> Steps` (Took = time to the next line, the last one 0), `int Count`, `double Total` (first to last), `bool HadError`; `static GameStartupLog GameStartupLog.Current` (one per launch). A step is every line up to and including `ADOStartup done!`; later lines (`Setup Audio Settings`) are ignored.

- [ ] **Step 1: Write the failing tests** `GameStartupLogTests`: `Add("GetPlatform",1.0,false); Add("Setting platform to Mac.",1.1,false); Add("ADOStartup done!",1.5,false); Add("Setup Audio Settings",3.0,false)` → `Count == 3`, `Total == 0.5` (within 1e-9), `Steps[0].Took == 0.1`, `Steps[2].Took == 0`, `HadError == false`; a second log with one `error: true` line → `HadError`.
- [ ] **Step 2: Run** the build; expect the new tests to fail (type missing).
- [ ] **Step 3: Implement** `GameStartupLog`; in `StartupPatches.Install` add postfixes on `ADOStartup.StartupLog` and `ADOStartup.StartupError` (find them with `AccessTools.DeclaredMethod`; the first parameter is `object`), each calling `GameStartupLog.Current.Add(arg?.ToString() ?? "", Stopwatch-based seconds, error)`; a missing method logs a `Warn` and leaves the log empty. After loading ends (where `LoadMods` logs its summary) log `game startup: {Count} steps, {Total:0.00} s`.
- [ ] **Step 4: Run** the build; all tests pass.
- [ ] **Step 5: Deploy and launch**; `grep "game startup:" <game>/celestine/Logs/latest.log` shows about 30 steps. If it shows 0, the patch went in after `ADOStartup` ran: stop and report (the spec's StartupLog timing call needs revisiting).
- [ ] **Step 6: Commit** `GameStartupLog.cs`, `Startup.cs`, `GameStartupLogTests.cs`: "Loading screen: record ADOFAI's startup steps".

### Task 2: Load one mod at a time

**Files:**
- Modify: `src/Celestine.Core/Loading/NativeLoader.cs:79-111`
- Test: `tests/Celestine.Tests/NativeLoaderTests.cs`

**Interfaces:**
- Produces: `public sealed record ModOutcome(ModCandidate Mod, ModState State, string? Error, double Seconds)`; `internal static IEnumerable<ModOutcome> NativeLoader.LoadEach(IReadOnlyList<Planned> plan, GamePaths paths, string? gameVersion, LoadReport report, ILog log, SettingsStore? store, Func<IForeignHost>? umm, Func<IForeignHost>? melon, List<LoadedMod> loaded, List<IForeignMod> foreign)`: does the per-mod body of today's loop for one `Planned`, then yields its outcome. Setup (`Patching.Init`, `ModAssemblies.Init`, version check) runs before the first yield. `LoadAll` keeps its signature and drains `LoadEach`.

- [ ] **Step 1: Write the failing tests** in `NativeLoaderTests`: `LoadEach_YieldsOnePerPlannedMod_InPlanOrder` (two good native fixture mods: outcomes' ids equal the plan's ids, both `Loaded`, `Seconds >= 0`, and nothing is loaded before the first `MoveNext`); `LoadEach_GoesOnAfterAFailure` (a mod whose entry type throws in its load, then a good one: outcomes `Failed` then `Loaded`, the good one's `Loaded` line in the log).
- [ ] **Step 2: Run**; expect compile failure.
- [ ] **Step 3: Implement** `LoadEach` and rewrite `LoadAll` as `foreach (var _ in LoadEach(...)) {}` plus the result. Time each mod with a `Stopwatch`.
- [ ] **Step 4: Run**; all tests pass, including every existing `NativeLoaderTests`, `ReloadTests` and `SampleModTests`.
- [ ] **Step 5: Commit** `NativeLoader.cs`, `NativeLoaderTests.cs`: "Loading: LoadEach yields after each mod".

### Task 3: What the screen says

**Files:**
- Create: `src/Celestine.Core/Menu/LoadingProgress.cs`
- Test: `tests/Celestine.Tests/LoadingProgressTests.cs`

**Interfaces:**
- Consumes: `ModOutcome` (Task 2), `GameStartupLog` (Task 1).
- Produces: `internal enum LoadPhase { Loading, Preparing, Waiting, Opening, Done }`; `internal enum Scene { Unknown, LevelSelect, Calibration }`; `internal enum BarTone { Acc, Ok, Warn, Bad }`; `internal sealed class LoadingProgress` with ctor `(IReadOnlyList<(string Name, string Version)> planned, string? gameVersion, string celestineVersion, string? branch, bool branchIsPublic)` and members `void Done(ModOutcome o)`, `LoadPhase Phase { get; set; }`, `Scene Target { get; set; }`, `IReadOnlyList<ModOutcome> Outcomes`, `float Fraction`, `BarTone Tone`, `bool Problem`, `bool ForceDetails` (= Problem or the game startup log `HadError`), `string Line`, `string? Current` (the bold name, or null), `string Corner`, `string? Branch` (the suffix, Warn, or null).
- Rules: `Fraction = (1 + done) / (1 + n)` (game startup is a step that is already done); `Line` while Loading = `Loading {name} · {k} of {n} mods` with k = done + 1; Preparing = `Preparing menu`; after that `{n} mods loaded` (clean) or `{loaded} of {n} mods loaded · {s} skipped · {f} failed` (only non-zero parts; Skipped and Unsupported count as skipped), then ` · Opening level select` / ` · Opening calibration` once `Target` is known, else ` · Starting ADOFAI`; with n = 0 the first part is `No mods`. `Tone` = Acc while loading, then Bad if any failed, Warn if any skipped, else Ok.

- [ ] **Step 1: Write the failing tests** `LoadingProgressTests`: `MidLoad` (8 planned, 4 done with one Skipped: `Line == "Loading BetterCalibration · 5 of 8 mods"`, `Fraction == 5/9f`, `Tone == Acc`, `ForceDetails`); `CleanDone` (3 loaded, `Phase = Opening`, `Target = LevelSelect`: `"3 mods loaded · Opening level select"`, `Tone == Ok`, `!Problem`); `UnknownTarget` (`"3 mods loaded · Starting ADOFAI"`); `AllFailed` (3 Failed: `"0 of 3 mods loaded · 3 failed · Starting ADOFAI"`, `Tone == Bad`, `ForceDetails`); `NoMods` (`Fraction == 1`, `"No mods · Opening level select"`, `!Problem`); `BranchLabel` (`branch "alpha", public false` → `Branch == " · beta branch \"alpha\""`; public true, null or "" → null); `Corner == "ADOFAI r150 · Celestine 0.1.0"`.
- [ ] **Step 2: Run**; expect compile failure.
- [ ] **Step 3: Implement** `LoadingProgress` per the rules above.
- [ ] **Step 4: Run**; pass.
- [ ] **Step 5: Commit** `LoadingProgress.cs`, `LoadingProgressTests.cs`: "Loading screen: progress model".

### Task 4: Hold the splash

**Files:**
- Create: `src/Celestine.Core/Bootstrap/SplashGate.cs`
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs` (`StartupPatches.Install`)
- Test: `tests/Celestine.Tests/SplashGateTests.cs`

**Interfaces:**
- Produces: `internal static class SplashGate` with `bool Holding` (set true when the screen starts), `bool Prefix(object instance)` (Harmony prefix body: while `Holding` remember the instance and return false; otherwise true), `void Release(Action<object> goToMenu)` (sets `Holding = false`, calls `goToMenu` once on the remembered instance, if any, then forgets it), `Scene Target` (set by postfixes on `ADOBase.GoToLevelSelect` → LevelSelect and `ADOBase.GoToCalibration` → Calibration), `void Reset()` for tests. `Startup` patches `scnSplash.GoToMenu` with a prefix calling `SplashGate.Prefix(__instance)` and releases with `m => AccessTools.Method(m.GetType(), "GoToMenu").Invoke(m, null)`.

- [ ] **Step 1: Write the failing tests** `SplashGateTests`: `NotHolding_LetsItThrough` (`Prefix` returns true, `Release` calls nothing); `Release_CallsGoToMenuOnce` (Holding, two `Prefix` calls with the same object, `Release` → callback once with it; a second `Release` → no call); `NeverAsked_CallsNothing` (Holding, no Prefix, `Release` → no call, `Holding == false`); after `Release`, `Prefix` returns true.
- [ ] **Step 2: Run**; fail.
- [ ] **Step 3: Implement** `SplashGate` and the three patches (a missing method logs `Warn`; a missing `GoToMenu` patch means `Holding` is never set: the screen then shows `Starting ADOFAI` until the next scene draws).
- [ ] **Step 4: Run**; pass.
- [ ] **Step 5: Commit** `SplashGate.cs`, `Startup.cs`, `SplashGateTests.cs`: "Loading screen: hold the splash until mods are loaded".

### Task 5: Drive loading from the screen

**Files:**
- Create: `src/Celestine.Core/Menu/LoadingScreen.cs` (MonoBehaviour: sequence only in this task; a plain full-screen Bg box and the Line as a placeholder draw)
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs` (`LoadMods` split), `src/Celestine.Core/Menu/MenuBehaviour.cs` (`CelestineSettings.loadingScreen`, deferred auto-open), `src/Celestine.Core/Menu/InputBlock.cs` (second flag)
- Test: `tests/Celestine.Tests/SettingsTests.cs`

**Interfaces:**
- Consumes: Tasks 1–4.
- Produces: `CelestineSettings.loadingScreen` (`[Toggle("Loading screen")] public bool loadingScreen = true;`); `InputBlock.Screen` (a second bool; blocking applies while `On || Screen`); `static bool LoadingScreen.Up` (true from creation until destroyed); `Startup.LoadMods` split into `Begin()` (store, discovery, plan, hosts; returns a `LoadRun` holding them), the per-mod `LoadEach` enumerator, and `Finish(LoadRun)` (report, summary, session, menu, quit hook); with `loadingScreen` off `LoadMods` runs all three in one go as today.
- Sequence (one `IEnumerator` coroutine on a DontDestroyOnLoad GameObject `Celestine Loading`): set `SplashGate.Holding` and `InputBlock.Screen`; `Begin`; one `LoadEach` step per frame (`yield return null`), feeding `LoadingProgress.Done`; `Phase = Preparing`, `Finish`, wait while the menu's warm-up runs (`MenuBehaviour` exposes `bool WarmingUp`); `Phase = Opening`; `SplashGate.Release(...)`; wait for `SceneManager.sceneLoaded` then one more frame; if `Problem`, `Phase = Waiting` for 3 s or until a key; fade 0.4 s; clear `InputBlock.Screen`, destroy. Every stage in try/catch: any exception logs `startup: loading screen: …` and jumps to release-and-fade.
- `MenuBehaviour`: the `openOnStart` toggle after warm-up waits until `!LoadingScreen.Up`.

- [ ] **Step 1: Write the failing test** in `SettingsTests`: `new CelestineSettings().loadingScreen` is true.
- [ ] **Step 2: Run**; fail.
- [ ] **Step 3: Implement** the setting, `InputBlock.Screen`, the `LoadMods` split, `LoadingScreen`'s sequence, and `SplashPostfix` choosing the screen (setting on; read the settings with `store.LoadOrCreate<CelestineSettings>("celestine")`) or today's call.
- [ ] **Step 4: Run**; all tests pass.
- [ ] **Step 5: Deploy and launch**; the three PASS lines; `latest.log` still has one `Loaded {id}` line per mod and `Loaded 10 of 10 mods`, and a `first scrController.Awake` line after it.
- [ ] **Step 6: Commit** the five files: "Loading screen: load mods across frames behind the screen".

### Task 6: Draw direction C

**Files:**
- Modify: `src/Celestine.Core/Menu/LoadingScreen.cs` (OnGUI)
- Modify: `src/Celestine.Core/Menu/MenuStyles.cs` only if a style is missing (reuse `Logo`'s texture, `Dim`/`Text` text styles, the dot colours)

**Interfaces:**
- Consumes: `LoadingProgress` (Task 3), `GameStartupLog` (Task 1), `MenuStyles(scale)` with the menu's scale rule.

- [ ] **Step 1: Implement OnGUI** per the spec's "What is shown" and the mockup `c-states-v2.html`: full-screen Bg (`GUI.depth` below the menu's so it draws on top); centred Orbit C mark (64 px logical, 40 px with details), bar (Fraction eased, tone colour), the Line with `Current` bold, corner text Dim plus `Branch` in Warn, bottom hint `Tab details` / `Tab hide` / the wait countdown; details: `GAME` with `Startup · {Count} steps · {Total:0.00} s` (click to expand its steps, open on its own when `HadError`), `MODS · {k} OF {n}` with one row per planned mod (dot colour Ok/Warn/Bad/Acc/hollow, name, Dim version, time `0.00 s` or `skipped`/`failed`/`…`, reason under in its colour). Tab toggles details unless `ForceDetails`; the open/close is one value t animated over 0.25 s with ease-out (`1 - (1 - t)^3`) driving the mark size, its rise, and the list's alpha and height; whole-screen alpha for the 0.4 s fade.
- [ ] **Step 2: Build**; tests pass.
- [ ] **Step 3: Deploy and launch**; the three PASS lines.
- [ ] **Step 4: Commit** `LoadingScreen.cs` (and `MenuStyles.cs` if touched): "Loading screen: direction C".

### Task 7: Owner check in game

- [ ] **Step 1:** Ask the owner to check, after a fresh launch: the screen from the splash to level select with no frozen frame; progress moving mod by mod; Tab opens and closes the details smoothly; the corner text; every mod working in level select and in play as before; the menu still opening on its own after the screen if "Open on startup" is on.
- [ ] **Step 2:** With the owner's OK, force a problem (rename one mod's `Info.json` version requirement or move a mod's dll) and ask them to check the yellow bar, the open details, the reason, and the 3 s wait or key; restore the mod after.
- [ ] **Step 3:** Fix what they report (each fix: test where the logic is pure, build, deploy, commit by path).
