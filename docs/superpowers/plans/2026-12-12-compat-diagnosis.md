# Compatibility Diagnosis Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Tell players which mod is breaking the game, in plain words, with one action (turn off / update), live and after a crash during a mod's start.

**Architecture:** A pure triage layer (classify an error, read its stack, pick culprit mods) feeds a `Diagnosis` object that the Unity log callback and the mod-logger adapters write into; the main thread drains it each frame, records per-mod problems and raises at most one notice per mod. A static `CrashGuard` file marks the mod being loaded/started so the next launch can switch it off. The menu draws the notice card, a Problems section on the mod page and the yellow dot.

**Tech Stack:** C# (net472 profile on Mono), Unity IMGUI, HarmonyX, NUnit.

**Spec:** docs/superpowers/specs/2026-12-12-compat-diagnosis-design.md

## Global Constraints

- Mono / net472 profile, IMGUI only; no new dependencies.
- No AGPL (NeoUMM) code; no UMM or ML source copied.
- Menu strings in EN, KO, ZH (zh machine-translated, as today), through `MenuText`.
- Nothing may throw into Unity's log callback (a throw there recurses).
- One notice per mod per session; never for a muted mod; "Ignore" = no more notices for that mod until it is reloaded or switched.
- Unsure attribution says less, never wrong: frames in 0Harmony, MonoMod, game assemblies (Assembly-CSharp, UnityEngine.*), mscorlib/System.* and Celestine's own assemblies blame nobody.
- Files: `celestine/starting.json` (crash guard), `celestine/diagnosis.json` (muted ids, `{"muted":["id",…]}`).
- Notice threshold: 10 attributed errors within 10 s during play; 1 while the culprit is the mod being started.
- Build + tests: `/Users/preluminance/Coding/PrismMods/.claude/skills/quiet-build/quiet.sh ./build.sh` from the repo root; the count is `grep "Test Count"` in the newest `/var/folders/kd/n4t3sp1j60zd1dydl59vw6yw0000gn/T/quiet.*`.
- Commits: explicit paths, no Co-Authored-By / Claude trailer, never push. Do not touch the game folder or `tools/ingame.sh` (the controller deploys).

## Review Focus

1. An error flood (thousands of identical exceptions per second, as the `scrHitErrorMeter` patch produced) must not hitch frames: identical (condition, first stack line) pairs are counted, not re-parsed. → Task 3 `Pump_Flood_ParsesOnce`.
2. A lookup or file error inside the diagnosis must never escape into Unity's log callback or loop: one Celestine error line, then quiet. → Task 3 `LookupThrows_NoEscape_LogsOnce`.
3. A stack with only shared-library or Celestine frames blames no mod. → Task 1 `Culprits_OnlySharedFrames_Empty`.
4. A leftover `starting.json` naming a mod that no longer exists (removed, renamed) or holding garbage: launch proceeds, file deleted, nothing switched off. → Task 4 `Recover_UnknownOrGarbage_DeletesAndIgnores`.
5. A corrupt `diagnosis.json`: treated as nothing muted, no throw, rewritten on the next mute. → Task 3 `Muted_CorruptFile_Empty`.

---

### Task 1: Triage — classify an error and pick its culprits (pure)

**Files:**
- Create: `src/Celestine.Core/Diagnosis/Triage.cs`
- Test: `tests/Celestine.Tests/TriageTests.cs`

**Interfaces:**
- Produces:
  - `enum ProblemKind { GameVersion, Missing, ModError }`
  - `sealed record Problem(ProblemKind Kind, string Detail)` — Detail: the missing member (`scrHitErrorMeter.straightMeter`), missing assembly name, or the exception's first line.
  - `static class Triage`:
    - `Problem Classify(string text)` — text is a Unity log condition (`"MissingFieldException: Field not found: …"`) or an `Exception.ToString()` (`"System.MissingMethodException: …"`); unwraps `TargetInvocationException`/`TypeInitializationException` by using the innermost ` ---> ` segment.
    - `Problem Classify(Exception e)` — same rules on the innermost exception.
    - `IReadOnlyList<Frame> Frames(string stack)` with `sealed record Frame(string Type, string Method, string? PatchedType, string? PatchedMethod)`; accepts Mono lines (`  at T.M (args) [0x0] in <h>:0`, `  at (wrapper dynamic-method) T.DMD<T::M>(…)`) and Unity lines (`T:M(args)`, `T:DMD<T::M>(T)`).
    - `IReadOnlyList<string> Culprits(string stack, Func<string, string?> modOfType, Func<string, string, IReadOnlyList<string>> ownersOfPatched)` — rule 1 over all frames (first frame whose type maps to a mod → that one mod), else rule 2 (first DMD frame with owners → those owners, in the order given), else empty. Shared-library types never reach `modOfType` (filter by the constraint's list).

- [ ] **Step 1: Write the failing tests** (strings copied from the 2026-12-12 Player.log)

```csharp
[Test] public void Classify_MissingField_GameVersion()
{
    var p = Triage.Classify("MissingFieldException: Field not found: UnityEngine.GameObject .scrHitErrorMeter.straightMeter Due to: Could not find field in class");
    Assert.That(p.Kind, Is.EqualTo(ProblemKind.GameVersion));
    Assert.That(p.Detail, Is.EqualTo("scrHitErrorMeter.straightMeter"));
}
[Test] public void Classify_MissingMethod_And_TypeLoad_GameVersion() { /* "System.MissingMethodException: Method not found: void scrPlanet.Foo()" → GameVersion, "scrPlanet.Foo"; "System.TypeLoadException: Could not load type 'Bar' …" → GameVersion, "Bar" */ }
[Test] public void Classify_FileNotFound_Missing() { /* "System.IO.FileNotFoundException: Could not load file or assembly 'JALib, Version=…' …" → Missing, "JALib" */ }
[Test] public void Classify_Wrapped_UsesInner() { /* "System.Reflection.TargetInvocationException: … ---> System.MissingFieldException: Field not found: …" → GameVersion */ }
[Test] public void Classify_Other_ModError() { /* "NullReferenceException: Object reference not set …" → ModError, that first line */ }
[Test] public void Frames_ReadsMonoAndUnityAndDmd()
{
    var f = Triage.Frames("  at (wrapper dynamic-method) scrHitErrorMeter.DMD<scrHitErrorMeter::UpdateLayout>(scrHitErrorMeter,ErrorMeterSize,ErrorMeterShape)\n  at scrHitErrorMeter.Awake () [0x00077] in <fd03>:0 \nscrController:DMD<scrController::Awake>(scrController)\nUnityEngine.Object:Instantiate(GameObject)");
    Assert.That(f.Select(x => (x.Type, x.Method, x.PatchedType, x.PatchedMethod)), Is.EqualTo(new (string, string, string?, string?)[] {
        ("scrHitErrorMeter", "DMD<scrHitErrorMeter::UpdateLayout>", "scrHitErrorMeter", "UpdateLayout"),
        ("scrHitErrorMeter", "Awake", null, null),
        ("scrController", "DMD<scrController::Awake>", "scrController", "Awake"),
        ("UnityEngine.Object", "Instantiate", null, null) }));
}
[Test] public void Culprits_ModFrame_Wins() { /* a mod-type frame below a DMD frame with owners {A,B} → ["Mine"] */ }
[Test] public void Culprits_PatchedFrame_Owners() { /* no mod frame; DMD scrHitErrorMeter::UpdateLayout owners ["B","A"] → ["B","A"] */ }
[Test] public void Culprits_OnlySharedFrames_Empty() { /* frames in HarmonyLib.*, MonoMod.*, Celestine.*, UnityEngine.*, System.* with a modOfType that would answer "X" for any name → empty, and modOfType never called for them */ }
```

- [ ] **Step 2: Run the suite; expect a compile failure (no `Triage`)**, then stub it and see the new tests fail.
- [ ] **Step 3: Implement `Triage` in `src/Celestine.Core/Diagnosis/Triage.cs`.** Regex per line; detail extraction per exception type (Mono's `Field not found: <type> .<Class>.<field>` puts a space before the dot).
- [ ] **Step 4: Run the suite.** Expected: all pass, 0 warnings.
- [ ] **Step 5: Commit** `git add src/Celestine.Core/Diagnosis/Triage.cs tests/Celestine.Tests/TriageTests.cs && git commit -m "Diagnosis: classify errors and pick culprit mods from stacks"`

### Task 2: Lookups — type → mod, patched method → owner mods (runtime)

**Files:**
- Create: `src/Celestine.Core/Diagnosis/ModLookup.cs`
- Modify: `src/Celestine.Core/Umm/UmmBridge.cs` (expose the 0Harmony_UMM side's patch owners of an original, if HarmonyX's patch info does not already list them)
- Test: `tests/Celestine.Tests/ModLookupTests.cs`

**Interfaces:**
- Consumes: `ModAssemblies` origin paths (`OriginalPath` table: Assembly → mod file path and kind); the session's planned mods (`ModCandidate.Path`, `Id`).
- Produces: `sealed class ModLookup(Func<IReadOnlyList<ModCandidate>> mods)` with
  - `string? ModOfType(string typeFullName)` — the mod whose assembly (any loaded copy, including reload `.r<N>` copies) declares the type; cached per name.
  - `IReadOnlyList<string> OwnersOf(string type, string method)` — mod ids owning any prefix/postfix/transpiler/finalizer/IL manipulator on the patched original(s) named so (HarmonyX and the 0Harmony_UMM side), transpiler owners first, distinct; patches from non-mod assemblies skipped.

- [ ] **Step 1: Failing tests** in `ModLookupTests` using the existing patch fixtures (`Fixtures.Target` as the game, a fixture mod assembly as the patcher; see `PatchingTests` / `ReloadTests` for how they load and patch):
  - `ModOfType_ModAssembly_ItsId`, `ModOfType_ReloadCopy_SameId`, `ModOfType_GameType_Null`
  - `OwnersOf_PatchedByMod_ItsId`, `OwnersOf_TranspilerOwnerFirst`, `OwnersOf_NotPatched_Empty`
- [ ] **Step 2: Run; expect failures.**
- [ ] **Step 3: Implement `ModLookup`.** Map assembly → mod by comparing its origin path with each candidate's path (a Melon's DLL path, or a file under a native/UMM mod folder).
- [ ] **Step 4: Run the suite; all pass.**
- [ ] **Step 5: Commit** (`ModLookup.cs`, `ModLookupTests.cs`, and `UmmBridge.cs` if touched): "Diagnosis: map stack types and patched methods to mods"

### Task 3: Diagnosis — capture, dedupe, problems, notices, mute

**Files:**
- Create: `src/Celestine.Core/Diagnosis/Diagnosis.cs`
- Create: `src/Celestine.Core/Api/ModErrors.cs` (public hook the UMM/ML/native adapters call; Task 5 wires it)
- Modify: `src/Celestine.Core/GamePaths.cs` (add `DiagnosisPath` = `celestine/diagnosis.json`, `StartingPath` = `celestine/starting.json`)
- Test: `tests/Celestine.Tests/DiagnosisTests.cs`

**Interfaces:**
- Consumes: Task 1 `Triage`, `Problem`, `ProblemKind`; Task 2 `ModLookup` (as two delegates, so tests pass fakes); Task 4 `CrashGuard.Current` (the mod being started now, or null) — until Task 4 lands, a `Func<string?> starting` ctor argument.
- Produces:
  - `sealed record ModProblem(ProblemKind Kind, string Detail, string Text, string Stack, int Count, IReadOnlyList<string> Candidates)`
  - `sealed record Notice(IReadOnlyList<string> Mods, ProblemKind Kind, string Detail, bool Crash)`
  - `sealed class Diagnosis(GamePaths paths, ILog log, Func<string, string?> modOfType, Func<string, string, IReadOnlyList<string>> ownersOf, Func<string?> starting, Func<DateTime>? now = null)`:
    - `void OnLog(string condition, string stack, UnityEngine.LogType type)` — any thread; Exception/Error/Assert only; enqueue + dedupe; never throws.
    - `void ModError(string modId, string text, Exception? e)` — any thread; rule 3, culprit given.
    - `void Pump()` — main thread, once per frame; never throws.
    - `IReadOnlyList<ModProblem> ProblemsOf(string modId)`
    - `Notice? Pending { get; }`, `void Dismiss()` (clears Pending: the card was answered)
    - `void Ignore(Notice n)`, `void Mute(IEnumerable<string> mods)`, `void Unmute(string mod)`, `bool IsMuted(string mod)` — mute persists to `DiagnosisPath`.
    - `void Reset(string modId)` — clears that mod's problems, counts, notified and ignored flags.
    - `void Crashed(string modId)` — sets a crash notice (Task 4 calls it at launch).
  - `public static class ModErrors { public static void Report(string modId, string text, Exception? e); internal static Diagnosis? Target; }` — no-op while `Target` is null; never throws.

- [ ] **Step 1: Failing tests** (fake lookups; fake clock):
  - `Pump_TenInTenSeconds_Notice` (9 → no notice; 10th within 10 s → `Pending.Mods == ["A"]`, Kind from Triage)
  - `Pump_TenSpreadOverMoreThanTenSeconds_NoNotice`
  - `Starting_OneError_Notice` (`starting` returns "A", culprit A → notice after 1)
  - `Notice_OncePerSession` (after Dismiss, 50 more errors → no new Pending for A)
  - `Muted_NoNotice_AndPersists` (Mute(A); new Diagnosis on same paths → IsMuted(A); errors → no notice; Unmute → file updated)
  - `Muted_CorruptFile_Empty` (Review Focus 5)
  - `Ignore_UntilReset` (Ignore; errors → no notice; Reset(A); 10 errors → notice)
  - `Reset_ClearsProblems`
  - `Unattributed_RecordedNoNotice` (culprits empty → no notice; no mod has problems)
  - `SeveralOwners_OneNotice_AllCandidates` (owners [B,A] → Pending.Mods == [B,A]; each mod's ProblemsOf lists it)
  - `ModError_AttributesDirectly` (`ModError("A", "can't save …", ex)` ×10 → notice for A, Kind from the exception)
  - `Pump_Flood_ParsesOnce` (Review Focus 1: 5,000 identical OnLog calls → one ModProblem with Count 5000; modOfType called once per distinct frame type)
  - `LookupThrows_NoEscape_LogsOnce` (Review Focus 2: modOfType throws → OnLog/Pump don't throw; ListLog has exactly one Celestine error line for 100 such messages)
  - `OnLog_InfoAndWarning_Ignored`
- [ ] **Step 2: Run; expect failures.**
- [ ] **Step 3: Implement.** A lock-guarded queue keyed by (condition, first stack line) with counts; `Pump` parses each new key once with `Triage`, applies the counts to the culprits' problems and to a per-mod timestamp window; any exception inside is caught and logged once per kind of failure.
- [ ] **Step 4: Run the suite; all pass.**
- [ ] **Step 5: Commit** "Diagnosis: per-mod problems and player notices"

### Task 4: Crash guard

**Files:**
- Create: `src/Celestine.Core/Diagnosis/CrashGuard.cs`
- Modify: `src/Celestine.Core/Loading/NativeLoader.cs` (`LoadEach`: wrap each `Decide` in `CrashGuard.Enter(paths, m.Id)`)
- Modify: `src/Celestine.Core/Loading/ModSession.cs` (`Start`: wrap the fresh load + `Decide` in `CrashGuard.Enter`)
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs` (`Begin`: after reading the off list, `CrashGuard.Recover`; a known mod id goes into `r.Off`, the off list is written, and `LoadRun.Crashed` holds the id for Task 5 to hand to `Diagnosis.Crashed`)
- Test: `tests/Celestine.Tests/CrashGuardTests.cs`, plus one test in `NativeLoaderTests.cs`

**Interfaces:**
- Produces: `static class CrashGuard { IDisposable Enter(GamePaths paths, string modId); string? Current { get; } string? Recover(GamePaths paths, IEnumerable<string> knownIds); }`
  - `Enter` writes `{"mod":"<id>"}` to `StartingPath` (atomic, as `AtomicFile`), sets `Current`; `Dispose` deletes the file and clears `Current`. A file-write failure logs nothing and still sets `Current` (the guard is best-effort, the load must go on).
  - `Recover` reads and deletes the file; returns the id only if it is in `knownIds`; garbage or unknown → null.
  - `Startup.Begin` (testable seam): `internal static string? ApplyCrashGuard(GamePaths paths, ISet<string> off, IEnumerable<string> knownIds, ILog log)` — adds the id to `off`, writes the off list, logs `"<id>: the game closed while it was starting; switched off"`, returns the id.

- [ ] **Step 1: Failing tests:** `Enter_WritesId_DisposeDeletes`, `Current_SetDuringEnter`, `Recover_KnownId_ReturnsAndDeletes`, `Recover_UnknownOrGarbage_DeletesAndIgnores` (Review Focus 4), `ApplyCrashGuard_SwitchesOff_WritesOffList`, `LoadEach_LeavesNoGuardFile` (NativeLoaderTests: after a full LoadEach, including a mod that fails, no `starting.json`).
- [ ] **Step 2: Run; expect failures.**
- [ ] **Step 3: Implement and wire** (`using (CrashGuard.Enter(...))` around the start step only; a caught failure disposes normally, so the guard never switches off a mod that failed without killing the game).
- [ ] **Step 4: Run the suite; all pass.**
- [ ] **Step 5: Commit** "Diagnosis: crash guard switches off a mod the game died starting"

### Task 5: Wiring — Unity log, mod loggers, session resets

**Files:**
- Modify: `src/Celestine.Core/Bootstrap/Startup.cs` (`Finish`: build `ModLookup` + `Diagnosis` after the session; set `ModErrors.Target`; subscribe `Application.logMessageReceivedThreaded += diagnosis.OnLog`; pass `CrashGuard.Current` as `starting`; call `diagnosis.Crashed(r.Crashed)` when set; hand the diagnosis to `MenuBehaviour`)
- Modify: `src/Celestine.Core/Loading/ModSession.cs` (add `internal event Action<string>? Restarted`, raised for every mod a `Switch` changes or unloads, every mod `StartSet` starts, and every mod `Reload` tears down; Startup connects it to `diagnosis.Reset`)
- Modify: `src/UnityModManager/ModEntry.cs` (`ModLogger.Error`, `Critical`, both `LogException` → also `ModErrors.Report(Id, text, e)`)
- Modify: `src/MelonLoader/MelonLogger.cs` (`Instance.Error` overloads → also `ModErrors.Report(name, txt, ex)`)
- Modify: `src/Celestine.Core/Api/ModContext.cs` (the native mod's `Log.Error` → also `ModErrors.Report(id, m, e)`)
- Modify: `src/Celestine.Core/Menu/MenuBehaviour.cs` (`Update`: `_diagnosis?.Pump()`)
- Test: `tests/Celestine.Tests/ReloadTests.cs` (Restarted), `UmmFacadeTests.cs`, `MelonFacadeTests.cs` (logger reports)

**Interfaces:**
- Consumes: Task 3 `Diagnosis`, `ModErrors`; Task 4 `CrashGuard`, `LoadRun.Crashed`.
- Produces: `ModSession.Restarted`; `MenuBehaviour` holds `Diagnosis? _diagnosis` (set where the session is set).

- [ ] **Step 1: Failing tests:** `Switch_RaisesRestarted_ForGroupAndUnloaded`, `Reload_RaisesRestarted_ForSet`, `UmmModLogger_Error_ReachesModErrors` (with a test `ModErrors.Target` capturing (id, text)), `MelonLogger_Error_ReachesModErrors`, `NativeContextLog_Error_ReachesModErrors`.
- [ ] **Step 2: Run; expect failures.**
- [ ] **Step 3: Implement the wiring.** The Unity subscription is in `Finish` inside the existing try/Fail pattern; `OnLog` must stay allocation-light.
- [ ] **Step 4: Run the suite; all pass.**
- [ ] **Step 5: Commit** "Diagnosis: wire the Unity log, mod loggers and session changes"

### Task 6: Menu — notice card, Problems section, dot, failed rows

**Files:**
- Modify: `src/Celestine.Core/Menu/MenuText.cs` (keys below, EN/KO/ZH)
- Create: `src/Celestine.Core/Menu/NoticeText.cs` (pure: the card's title/body/buttons from a `Notice` and mod names)
- Modify: `src/Celestine.Core/Menu/MenuBehaviour.cs` (card; page Problems section; dot count; failed-row line)
- Modify: `src/Celestine.Core/Menu/MenuStyles.cs` only if a card style is missing
- Test: `tests/Celestine.Tests/NoticeTextTests.cs`, `MenuTextTests.cs`

**Interfaces:**
- Consumes: Task 3 `Diagnosis` (`Pending`, `Dismiss`, `Ignore`, `Mute`, `Unmute`, `IsMuted`, `ProblemsOf`), `Triage.Classify`, the menu's existing switch path (the code the row switch calls, with its "Also turns off: {0}" preview and restart bar), UMM `ModInfo.Repository`/`HomePage`, Melon `MelonInfoAttribute.DownloadLink` (null → no Update button).
- Produces: `static class NoticeText { (string Title, string Body) Of(Notice n, Func<string, string> nameOf); }`

EN keys (exact):
`"{0} is causing errors"`, `"One of these mods is causing errors: {0}"`, `"Made for a different game version"`, `"Missing something it needs: {0}"`, `"Error in the mod"`, `"Turn it off, or update it if a newer version exists"`, `"Turn it off and tell its author"`, `"Turn off"`, `"Ignore"`, `"Don't ask again"`, `"Update"`, `"Check for a newer version"`, `"The game closed while {0} was starting, so it's off now"`, `"Turn back on"`, `"Keep off"`, `"Problems"`, `"Details"`, `"{0} errors"`, `"Notify me about this mod"`.

- [ ] **Step 1: Failing tests:** `NoticeText_OneMod_GameVersion` (title `"Quartz is causing errors"`, body starts `"Made for a different game version"`), `NoticeText_TwoMods_ListsBoth`, `NoticeText_Crash`, and `MenuTextTests` covering every new key in KO and ZH.
- [ ] **Step 2: Run; expect failures.**
- [ ] **Step 3: Implement.**
  - Card: drawn whenever `Pending != null`, menu open or closed, bottom-right; game input blocked only while the pointer is over it (as the menu does). Buttons: per candidate **Turn off** (row switch path), **Ignore**, **Don't ask again**; crash card: **Turn back on** (switch on), **Keep off**. Each button ends with `Dismiss()`.
  - Page: a **Problems** section above settings when `ProblemsOf(id)` is non-empty: kind line, advice line, `"{0} errors"`, Update button when a link exists (`Application.OpenURL`) else `"Check for a newer version"`, **Turn off**, a **Details** fold (Detail, Text, first 8 stack lines), and **Notify me about this mod** when muted.
  - Dot: add `ProblemsOf(row.Id).Count` to the `guiErrors` argument of `MenuModel.DotOf` (yellow).
  - Failed rows: show `Triage.Classify(row.Error)`'s kind line above the raw error.
- [ ] **Step 4: Run the suite; all pass, 0 warnings.**
- [ ] **Step 5: Commit** "Diagnosis: notice card, Problems section and plain-words failures"

### Task 7: Owner check in game (controller deploys; owner drives)

- [ ] Controller: build, `tools/ingame.sh quit; tools/ingame.sh deploy; tools/ingame.sh launch arm64`, 3 PASS lines.
- [ ] Owner checks: (1) the `scrHitErrorMeter` error flood now names its mod(s) in a card within ~10 s of the level start, with plain words "Made for a different game version"; (2) Ignore / Don't ask again behave (restart the game: muted stays muted); (3) the mod page shows Problems with Details; (4) Korean wording of the new keys.
