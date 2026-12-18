# Phase 3: ML layer and mod reload Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** ML mods (`Mods/*.dll` with `MelonInfo`) load and run under Celestine with their preferences in the menu, and every native, UMM and ML mod that can be gets a Reload button.

**Architecture:**
- A `MelonLoader.dll` facade (namespace `MelonLoader`) gives ML mods the ML 0.7.3 API they use. ML mods get Celestine's HarmonyX directly; no Harmony rewrite.
- `UmmAssemblies` becomes `ModAssemblies`: one byte-loading, rewriting, resolving map for all three kinds, which can also load a fresh copy of a mod for reload.
- UMM's and ML's hosts share one Core interface, `IForeignHost`, which also tears a mod down for reload. Core's `ModSession` owns the loaded mods after startup and runs reloads.

**Tech Stack:** C# (LangVersion 12), Mono.Cecil 0.11.4, HarmonyX 2.10.2, MonoMod.RuntimeDetour 22.7.31.1, Tomlet (MIT, the version ML 0.7.3 ships), tests on Mono (net472).

**Spec:**
- `/Users/preluminance/Coding/UMMInstall/.claude/worktrees/main/docs/superpowers/specs/2026-12-10-custom-loader-design.md`: sections 3, 4, 6 and 8, Phases item 3, and Testing.
- `docs/superpowers/specs/2026-12-11-mod-reload-design.md` (approved 2026-12-11): all of it.

**Reference:** the game's real ML 0.7.3 at `<game>/MelonLoader/net35/MelonLoader.dll` (with `MelonLoader.xml` docs). Read names and signatures with `monodis --typedef/--fielddef/--method`. ML is Apache-2.0, so porting its code is allowed with a `THIRD_PARTY_NOTICES.md` entry.

## Global Constraints

**ML facade**
- Assembly name `MelonLoader`, namespace `MelonLoader`, shipped as `celestine/MelonLoader.dll`. Names, nesting and signatures match ML 0.7.3 for every member the inventory lists.
- With no ML mod in `Mods/`, `MelonLoader.dll` and Tomlet never load (startup cost, as for UMM).
- The resolver answers `MelonLoader` with the facade only. The game folder's real `MelonLoader/` is never loaded.
- `MelonEnvironment` paths: `GameRootDirectory` = root, `ModsDirectory` = `<root>/Mods`, `UserDataDirectory` = `<root>/UserData`, `UserLibsDirectory` = `<root>/UserLibs`. These are where ML keeps them, so existing data carries over.
- Preferences live in `<root>/UserData/MelonPreferences.cfg` in ML's TOML format, written with Tomlet as ML does (spec §6: existing settings carry over).
- ML mods have no in-game on/off switch (spec §6).

**Reload** (reload spec)
- A mod's Harmony patches are the ones whose patch method (prefix, postfix, transpiler, finalizer, IL manipulator) is declared in the mod's assembly, found by scanning patched methods at reload time. Nothing is recorded or hooked before Reload is pressed.
- No file watching, no per-frame work for reload.
- The old copy stays loaded; nothing tries to free it.
- Never reloadable: Unsupported mods, Celestine's own assemblies, 0Harmony_UMM, the facades. JALib and JALib mods show no button unless Task 8's ruling says otherwise.
- Copy, verbatim: "Can't reload: {name} depends on it", "Also reloads: {names}", "needs {name}, which failed to reload", and the note "The old copy stays in memory until the game quits."

**Downloads**
- Catalog DLLs are untrusted: each goes in its own folder under `.dev/catalog/` and is read only by Cecil. They run only in the game, in an owner-approved run.

**Owner approval**
- Every in-game run, every change to the game folder or Steam's launch option, and every catalog download needs the owner's approval. Use `tools/ingame.sh`.
- Stop and ask the owner: if the reload spike (Task 2) fails, or if ML mods need HarmonyX members 2.10.2 doesn't have (that means changing the patching runtime phase 0 chose).

**Licences and code sources**
- Never use NeoUMM (AGPL) code. Don't copy UMM's source.
- Tomlet and ML get entries in `THIRD_PARTY_NOTICES.md`.

**Build and commits**
- Build with `/Users/preluminance/Coding/PrismMods/.claude/skills/quiet-build/quiet.sh ./build.sh`. All tests pass with 0 warnings.
- No Co-Authored-By or Claude trailers in commits.

## Review Focus

1. **One shared preferences file.** `MelonPreferences.cfg` holds every ML mod's categories, including mods not installed now. One mod saving must keep every other category and value byte-for-byte in meaning. Test in Task 5.
2. **An ML callback that throws every frame** (`OnUpdate`, `OnGUI`): logged once per mod and callback, then counted; other mods keep running. Test in Task 6.
3. **Fix-and-reload loop.** A reload whose new DLL fails leaves the mod Failed; replacing the DLL with a good one and pressing Reload again loads it. Test in Task 7.
4. **`Assembly.Location` after a byte load.** For a native or ML mod loaded with `Assembly.Load(byte[])`, `Location` returns the mod's real file path, at launch and after a reload. Test in Task 3.
5. **No per-frame cost for unused callbacks.** The ML runner calls `OnUpdate`/`OnGUI`/etc. only on mods whose type overrides them; with no overriding mod, the runner does nothing per frame (no `OnGUI` MonoBehaviour at all). Test in Task 6.

---

## File structure

| Path | Responsibility |
|---|---|
| `tools/Inventory/Program.cs` | Also lists ML overrides and ML attribute usages |
| `tools/fetch-catalog.sh` | Downloads catalog entries into `.dev/catalog/<id>/` |
| `docs/ml-inventory.md` | Generated ML inventory, checked in |
| `src/Celestine.Core/Loading/ModAssemblies.cs` | Renamed from `Umm/UmmAssemblies.cs`: byte loads, rewrite and cache for all kinds; newest-copy map |
| `src/Celestine.Core/Api/IForeignMod.cs` | `IForeignMod` (gains `Assembly`, `Fields`), `IForeignHost` (replaces `IUmmHost`) |
| `src/Celestine.Core/Loading/ModSession.cs` | Owns loaded mods after startup; dependents, reloadability, reload |
| `src/Celestine.Core/Patching/PatchOwners.cs` | Unpatch every patch declared by one assembly, in HarmonyX and 0Harmony_UMM |
| `src/MelonLoader/` (netstandard2.1, AssemblyName `MelonLoader`) | The facade plus `MelonHost` and `MelonRunner` |
| `tests/Fixtures.MelonMod/` | An ML mod compiled against the game's real `MelonLoader.dll`: a prefix, preferences, `OnUpdate`, `OnGUI`, a coroutine |

---

### Task 1: ML inventory

**Files:**
- Modify: `tools/Inventory/Program.cs`
- Create: `tools/fetch-catalog.sh`, `docs/ml-inventory.md`
- Test: `tests/Celestine.Tests/InventoryTests.cs`

**Interfaces:**
- Produces: `InventoryResult` gains `SortedSet<string> Overrides` (lines like `MelonLoader.MelonMod::OnUpdate (override)`) and `SortedSet<string> Attributes` (lines like `MelonLoader.MelonInfoAttribute::.ctor (attribute)`), both also folded into `ByMod`. The markdown gets "MelonLoader overrides" and "MelonLoader attributes" sections.

- [ ] **Step 1: Write the failing test.** `Scan_FindsMelonOverridesAndAttributes`: scan `Fixtures.Melon.dll`; assert `Attributes` contains `MelonLoader.MelonInfoAttribute::.ctor (attribute)` and `MelonLoader.MelonPriorityAttribute::.ctor (attribute)`. Add one class to `tests/Fixtures.Melon/Melon.cs`: a `MelonLoader.MelonMod` stub base with `public virtual void OnUpdate() {}` and a subclass overriding it; assert `Overrides` contains `MelonLoader.MelonMod::OnUpdate (override)`.
- [ ] **Step 2: Run it.** Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Overrides: for each type whose base chain reaches a type in scope `MelonLoader`, each method that is `virtual` and not `newslot` and whose name matches a virtual on that base.
  - Attributes: custom attributes on the assembly, types, methods, fields and properties whose attribute type's scope is `MelonLoader`.
- [ ] **Step 4: Run it.** Expected: PASS.
- [ ] **Step 5: Write `tools/fetch-catalog.sh <list.tsv> <outdir>`.** Each line is `<id>\t<url>`. It downloads into `<outdir>/<id>/` (fresh folder each) and unzips zips there; it never runs anything.
  - The ML list is: Celestine Client's `mods.json` entries with `urlMelon`, plus modlist.org mods with a `melonloader` file (`https://modlist.org/api/mods?game=adofai`; how Celestine Client builds a file's download URL is in `/Users/preluminance/Coding/UMMInstall/.claude/worktrees/final-app/core/lib/src/modlist.dart`).
  - Entries with no loader on modlist.org are listed too; the inventory shows whether they are Melons.
- [ ] **Step 6: Owner gate.** Tell the owner the count and total size, and ask before downloading. Then run the inventory over `.dev/catalog` plus the local Quartz ML builds (`~/Coding/PrismMods/dev-builds-2026-11-17/Quartz-ML-04a46b7.zip`, `QuartzKeyViewer-ML-04a46b7.zip`), and commit `docs/ml-inventory.md`.
- [ ] **Step 7: Record rulings in the ledger from the report:**
  - Harmony members not in HarmonyX 2.10.2 → stop and ask the owner (Global Constraints).
  - Any catalog Melon that is a `MelonPlugin` → load `Plugins/*.dll` too, before mods.
  - `ummcompat` and `ummcompatrevival` host UMM inside ML; Celestine runs UMM mods itself. Ruling: they are reported Unsupported with "Celestine runs UMM mods itself", and are outside the exit check.
- [ ] **Step 8: Commit.**

### Task 2: Reload spike (throwaway)

**Files:**
- Create: `tests/Celestine.Tests/ReloadSpikeTests.cs` (kept as a regression test if it passes)

- [ ] **Step 1: Write the test** `SecondByteLoadedCopy_IsBoundByFreshDependent`:
  - byte-load `Fixtures.Target` copy A1 (a method returns 1);
  - byte-load a dependent D1 through an `AppDomain.AssemblyResolve` handler that returns A1; D1 calls the method → 1;
  - byte-load A2, the same assembly name with the constant changed to 2 by Cecil;
  - byte-load D2 (same bytes as D1) with the handler now returning A2; D2 calls the method → 2, and D1 still → 1.
- [ ] **Step 2: Run it.** If it passes, continue. If Mono keeps binding A1: **stop and bring it to the owner** (reload spec, Spike first). The game's Mono is checked again in Task 9.
- [ ] **Step 3: Commit.**

### Task 3: ModAssemblies for every kind

**Files:**
- Rename: `src/Celestine.Core/Umm/UmmAssemblies.cs` → `src/Celestine.Core/Loading/ModAssemblies.cs`; update every caller (UmmBridge, CelestineHost, rewritten-call targets in the rewrite and in `tools/HarmonyUmm`)
- Modify: `src/Celestine.Core/Loading/NativeLoader.cs` (native mods load through `ModAssemblies.Load`, not `Assembly.LoadFrom`), `src/Celestine.Core/Umm/RewriteCache.cs` (bump the rewrite-schema number)
- Test: rename `UmmAssembliesTests.cs` → `ModAssembliesTests.cs` and extend

**Interfaces:**
- Produces, on `public static class Celestine.ModAssemblies`:
  - `internal static void Register(string path, ModKind kind)`: a mod folder (native, UMM) or a Melon `.dll`.
  - `internal static Assembly Load(string path)`: byte-loads (rewritten if needed, through the cache), records the original path for `Location`, and makes the assembly the answer for its name.
  - `internal static Assembly LoadFresh(string path, IReadOnlyDictionary<string, string> renames)`: the same, always a new `Assembly` object, re-reading the file. Task 2 showed Mono binds by simple name only, so (reload spec, Dependencies) the copy is renamed: `renames` maps original simple names to this reload's names (`<Name>.r<N>`); the loaded assembly takes its own entry and every reference named in the map is rewritten to it. Afterwards name lookups for the original name return this copy. The rewrite cache key includes the map.
  - `public static string Location(Assembly a)` (unchanged contract).
- The rewrite by kind:
  - UMM: as today (0Harmony 2.x → `0Harmony_UMM`, `ProxyPatch`, `Location`).
  - Native and Melon: only `Assembly::get_Location` → `ModAssemblies::Location`. Their `0Harmony` reference is never renamed.

- [ ] **Step 1: Write the failing tests.**
  - `Native_ByteLoaded_LocationIsModFile` and `Melon_ByteLoaded_LocationIsDll` (Review Focus 4).
  - `Melon_HarmonyReference_NotRenamed`.
  - `LoadFresh_ReturnsNewCopy_ResolveReturnsNewest`.
  - `LoadFresh_RenamesCopy_AndRewritesReferences`: a dependent loaded fresh with M in the map binds M's renamed copy (new code runs).
  - `LoadFresh_ChangedBytes_NewCacheEntry`.
  - The existing UMM tests stay green under the new name.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.** Keep the `LoadFrom` interception for UMM folders as it is.
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 4: The MelonLoader.dll facade

**Files:**
- Create: `src/MelonLoader/MelonLoader.csproj` (netstandard2.1; references Celestine.Core, Celestine's HarmonyX `0Harmony`, UnityEngine modules from `$(GameManaged)`), one file per public type the inventory needs, `MelonHost.cs`
- Create: `tests/Fixtures.MelonMod/` (references `$(GameRoot)MelonLoader/net35/MelonLoader.dll` and `0Harmony.dll` from there, `Private=false`)
- Modify: `src/Celestine.Core/Api/IForeignMod.cs`, `src/UnityModManager/CelestineHost.cs` (implements `IForeignHost`), `src/Celestine.Core/Loading/NativeLoader.cs` (`Func<IForeignHost>? umm`, `Func<IForeignHost>? melon`), `build.sh`, `pack.sh`, `THIRD_PARTY_NOTICES.md`
- Test: `tests/Celestine.Tests/MelonFacadeTests.cs`, `MelonFacadeCoverageTests.cs`

**Interfaces:**
- Produces in Core:
  - `public interface IForeignHost { (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion); string? WhyNotReloadable(IForeignMod mod); void Teardown(IForeignMod mod); }`. It replaces `IUmmHost`. `WhyNotReloadable` returns null when the mod can be reloaded. `Teardown` saves, calls the mod's shutdown hook and drops everything the host relays for it (reload spec, steps 1–3 minus patches); it never throws.
  - `IForeignMod` gains `Assembly? Assembly { get; }` and `IReadOnlyList<SettingField> Fields { get; }` (UMM: empty).
  - Until Task 7, `WhyNotReloadable` returns `"not yet"` and `Teardown` throws `NotSupportedException` in both hosts.
- Produces in the facade:
  - Everything in `docs/ml-inventory.md` (members, overrides as virtuals, attributes with ML's constructor signatures), plus spec §8's list: `MelonBase`/`MelonMod` lifecycle with scene callbacks, `MelonLogger` (and `MelonLogger.Instance`), `MelonPreferences` (Task 5 fills in storage), `MelonCoroutines`, `MelonInfo`/`MelonGame`, `HarmonyInstance` with auto-`PatchAll` (skipped under `HarmonyDontPatchAll`), `MelonEnvironment`/`MelonUtils` paths.
  - `MelonLogger` writes to Celestine's `FileLog` with ML's `[Name] ` prefix.
  - `MelonHost : IForeignHost` (in namespace `Celestine`, like `CelestineHost`): registers and loads the DLL through `ModAssemblies`, finds the `MelonInfo` type, constructs it, sets `Info`, `HarmonyInstance`, `LoggerInstance`, runs `OnEarlyInitializeMelon`, `PatchAll`, `OnInitializeMelon`, then `OnLateInitializeMelon` at the first scene load. Order and naming as ML 0.7.3 does them (read `MelonLoader.dll`).
  - A throw from construction, `PatchAll` or `OnInitializeMelon` makes the mod Failed with the message; other mods still load (spec §4).

- [ ] **Step 1: Write the failing tests.**
  - `FixtureMelon_LoadsAndInitializes`: through `MelonHost.Load`; its `OnInitializeMelon` ran, its prefix on `Fixtures.Target` runs.
  - `DontPatchAll_SkipsAutoPatch`.
  - `InitializeThrows_IsFailedWithMessage`.
  - `Environment_PathsMatchMl`.
  - `Logger_PrefixesName`.
  - `Facade_CoversInventory`: like `UmmFacadeCoverageTests`, over `docs/ml-inventory.md`.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: PASS; UMM tests stay green.
- [ ] **Step 5: Commit.**

### Task 5: MelonPreferences

**Files:**
- Modify: `src/MelonLoader/MelonPreferences*.cs`, `src/Celestine.Core/Settings/SettingsModel.cs`, `src/MelonLoader/MelonLoader.csproj` (PackageReference `Samboy063.Tomlet`, the version ML 0.7.3 ships; read it from `<game>/MelonLoader/net35/Tomlet.dll`)
- Test: `tests/Celestine.Tests/MelonPreferencesTests.cs`, fixture `tests/Celestine.Tests/data/MelonPreferences.cfg` (copy two categories from the game's `UserData/MelonPreferences.cfg`)

**Interfaces:**
- Produces in Core: `SettingField` gains a constructor from accessors: `SettingField(string name, string label, SettingKind kind, Type type, Func<object?> get, Action<object?> set, float min = 0, float max = 0, float step = 0)`. `Get(target)` and `Set(target, v)` ignore `target` for these.
- The ML mod's `IForeignMod.Fields`: one per non-hidden entry of the categories the mod created, labelled with the entry's display name. Type mapping:
  - `bool` → Toggle;
  - `int`, `float`, `double` with a `ValueRange` validator → Slider (step 1 for `int`, 0 otherwise);
  - the same without a range, and `string` → Text (numbers parsed with `InvariantCulture`; a bad parse leaves the value unchanged);
  - enums → Dropdown; `KeyCode` → Keybind; `Color` → Color;
  - anything else is not shown.
- The menu saves changed preferences when it is hidden (`OnMenuHidden` → `MelonPreferences.Save()`), like UMM's `OnSaveGUI`.

- [ ] **Step 1: Write the failing tests.**
  - `LoadsMlWrittenFile`: entries read from the fixture have the fixture's values.
  - `Save_KeepsOtherCategories` (Review Focus 1): load, change one entry, save; every other category and value is unchanged when read back with Tomlet.
  - `NewEntry_GetsDefault_AndIsWritten`.
  - `Fields_MapTypes`: one entry per mapping row above.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 6: ML loader, runner and menu rows

**Files:**
- Create: `src/MelonLoader/MelonRunner.cs`
- Modify: `src/Celestine.Core/Loading/NativeLoader.cs` (the Melon branch of `Decide` replaces "needs the ML layer (phase 3)"), `src/Celestine.Core/Bootstrap/Startup.cs` (a factory that loads `celestine/MelonLoader.dll` and creates `Celestine.MelonHost`, called at the first Melon only), `src/Celestine.Core/Menu/MenuBehaviour.cs` (draw `row.Foreign.Fields` with the existing field widgets)
- Test: extend `NativeLoaderTests.cs`, `MenuModelTests.cs`; add `MelonRunnerTests.cs`

**Interfaces:**
- `MelonRunner` relays `OnUpdate`, `OnFixedUpdate`, `OnLateUpdate`, `OnGUI`, `OnSceneWasLoaded`, `OnSceneWasInitialized`, `OnSceneWasUnloaded` and `OnApplicationQuit` (and `OnDeinitializeMelon` on quit), each only to mods whose type overrides it. It owns two components: one for the update callbacks, and a separate one with `OnGUI`, added only when some mod overrides `OnGUI`.
- Error handling as UMM's `Runner`: the first exception per mod and callback is logged as `"<name>: OnUpdate threw (further errors counted)"`, the rest are counted, and counts are logged on quit.
- `MelonCoroutines.Start` runs on the runner and records the owning mod.

- [ ] **Step 1: Write the failing tests.**
  - `Melon_NoMelons_FactoryNeverCalled`.
  - `Melon_InitFails_OthersLoad_DependentsSkipped`.
  - `Runner_ThrowingOnUpdate_LoggedOnce_OthersCalled` (Review Focus 2).
  - `Runner_OnlyOverridersCalled` and `Runner_NoOnGuiOverride_NoGuiComponent` (Review Focus 5).
  - `MenuRow_Melon_HasNoSwitch_ShowsPreferenceFields`.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 7: Reload core

**Files:**
- Create: `src/Celestine.Core/Loading/ModSession.cs`, `src/Celestine.Core/Patching/PatchOwners.cs`
- Modify: `src/Celestine.Core/Loading/LoadOrder.cs`, `src/Celestine.Core/Loading/LoadReport.cs`, `src/Celestine.Core/Umm/UmmBridge.cs`, `src/UnityModManager/CelestineHost.cs`, `src/MelonLoader/MelonHost.cs`, `src/Celestine.Core/Bootstrap/Startup.cs` (create the session after `LoadAll`)
- Create: `tests/Fixtures.Reload/` only if the existing fixtures can't serve; tests change a constant with Cecil to make "v2" of a fixture in a temp folder
- Test: `tests/Celestine.Tests/ReloadTests.cs`

**Interfaces:**
- `LoadOrder.Dependents(string id, IReadOnlyList<ModCandidate> mods) -> IReadOnlyList<string>`: every mod whose `Requires` names `id`, transitively, in load order.
- `PatchOwners.Unpatch(Assembly a) -> int`: removes every patch whose patch method is declared in `a`, from HarmonyX (`Harmony.GetAllPatchedMethods`, `Harmony.GetPatchInfo`) and from 0Harmony_UMM through a new `UmmBridge.UnpatchDeclaredIn(Assembly)` that keeps the HarmonyX mirror correct. Returns the count.
- `LoadReport.Set(ModCandidate m, ModState s, string? error)`: replaces that mod's entry.
- `internal sealed class ModSession`:
  - `IReadOnlyList<MenuRow> Rows`;
  - `string? WhyNotReloadable(string id)`: the mod's own reason (kind rules below), else "Can't reload: {name} depends on it" for the first non-reloadable dependent;
  - `IReadOnlyList<string> AlsoReloads(string id)`: dependents' names;
  - `ReloadOutcome Reload(string id)`, `record ReloadOutcome(IReadOnlyList<(string Id, ModState State, string? Error)> Mods)`.
- `Reload` follows the reload spec's steps: dependents first then M: save, shut down (native `OnDisable` then `OnUnload`; foreign: `host.Teardown`), `PatchOwners.Unpatch`; then M first, dependents after: `ModAssemblies.LoadFresh` with one rename map for the whole reload (M and every dependent get `.r<N>` names, N counted per session), start. Writes `load-report.json`. Replaces the mods' rows.
- Kind rules for `WhyNotReloadable` in this task: native always; Melon: `MelonHost.WhyNotReloadable` returns null; UMM: Task 8. Failed mods are reloadable; Unsupported are not.
- `MelonHost.Teardown`: `MelonPreferences` save, `OnDeinitializeMelon`, drop the mod's runner callbacks, stop its coroutines, unregister its preference categories (values stay in the file), drop it from the assembly map.

- [ ] **Step 1: Write the failing tests** (reload spec, Testing):
  - `Teardown_RemovesOwnPatches_KeepsOthers`: two mods prefix one method (one HarmonyX, one UMM through 0Harmony_UMM); unpatching one leaves the other running.
  - `Dependents_Transitive_InLoadOrder`.
  - `Reload_ChangedDll_NewCodeRuns_OldDoesNot` for a native mod and for the fixture Melon.
  - `Reload_StartFails_ModAndDependentsFailed_OthersUntouched`, with the dependent's error "needs {name}, which failed to reload".
  - `Reload_FailedThenFixed_Loads` (Review Focus 3).
  - `Reload_SettingsSurvive` for a native mod and a Melon.
  - `Reload_UpdatesLoadReport`.
  - `NotReloadable_DependentBlocks_WithReason`.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 8: Reload in the menu, UMM's rule and JALib

**Files:**
- Modify: `src/Celestine.Core/Menu/MenuBehaviour.cs`, `src/UnityModManager/CelestineHost.cs`, `src/UnityModManager/ModEntry.cs`
- Test: extend `MenuModelTests.cs`, `UmmFacadeTests.cs`

- [ ] **Step 1: Read UMM's rule.** In the game's `UnityModManager/UnityModManager.dll` (monodis), find what UMM's UI checks before it draws Reload (and what `ModEntry` exposes for it). Write it in the ledger as a ruling. If it can't be read, the ruling is "`OnUnload` is set".
- [ ] **Step 2: Read JALib's unload** (`~/Coding/JALib`: what `JAMod` and JALib do on `OnUnload`, and whether its assembly cache and startup claims can be dropped). Ruling in the ledger. Unless reading shows teardown is just `OnUnload` plus Celestine's patch scan, JALib and JALib mods stay without a button, with no reason shown.
- [ ] **Step 3: Write the failing tests.**
  - `UmmReloadable_FollowsUmmRule` (both outcomes).
  - `UmmTeardown_SavesHidesAndUnloads`: `OnSaveGUI`, `OnToggle(false)`, `OnUnload` in that order, and the entry leaves `modEntries`.
  - `Pane_ReloadState`: a pure helper `MenuReload.State(...)` returns the button's enabled flag, the reason line and the "Also reloads" line from a session's answers.
- [ ] **Step 4: Run them.** Expected: FAIL.
- [ ] **Step 5: Implement.**
  - The pane shows a Reload button beside the mod name; the reason or "Also reloads: …" under it; then the note.
  - After a reload the pane keeps the same mod selected and shows the new row.
- [ ] **Step 6: Run them.** Expected: PASS.
- [ ] **Step 7: Commit.**

### Task 9: Pack and in-game exit check

**Files:**
- Modify: `pack.sh` (ship `MelonLoader.dll` and `Tomlet.dll` in `celestine/`), `tests/pack_test.sh`, `tools/ingame.sh` (`deploy --mods` takes `.dll` files for `Mods/` too), `docs/in-game-check.md` (ML and reload rows)

- [ ] **Step 1: Update pack and its test.** Run `./pack.sh macos && tests/pack_test.sh`. Expected: PASS.
- [ ] **Step 2: Exit target 1 (owner approval first).** Deploy with the Quartz ML build and launch native arm64: `ingame.sh check` passes, Quartz is `loaded`, its overlay draws, and its preferences show in the menu.
- [ ] **Step 3: Reload check (owner approval first).** Change a visible behaviour in the sample native mod, a UMM mod and Quartz ML (or the fixture Melon), press Reload for each: the new behaviour runs and the old one doesn't. This also confirms Task 2's result on the game's Mono.
- [ ] **Step 4: Rerun 2 on the x64 game** (`ingame.sh launch x64`).
- [ ] **Step 5: Catalog sweep (owner approval first).** Deploy the ML catalog mods from Task 1 in batches. Record each mod's state in `docs/in-game-check.md`. Phase 3 exits when every ML catalog mod (minus Task 1's ruled exclusions) is `loaded`; for each that isn't, record the cause and the fix commit, or the owner's ruling.
- [ ] **Step 6: Commit.**

---

## Seed: ML inventory found on 2026-12-11 (local Quartz ML builds)

- Members: `MelonLogger.{Msg, Warning, Error}`, `MelonMod::.ctor`, `Utils.MelonEnvironment.{get_ModsDirectory, get_UserDataDirectory, get_UserLibsDirectory}`.
- The current inventory tool misses overrides and attributes (Task 1 adds them).
- The game has ML 0.7.3 installed (`MelonLoader/net35/`, with Tomlet, HarmonyX `0Harmony`, MonoMod) and a live `UserData/MelonPreferences.cfg`.
- modlist.org lists these ADOFAI mods with a `melonloader` file: overlayer, quartz, adofai-renderer, ummcompat, ummcompatrevival, antichatter, mcp. Celestine Client's `mods.json` adds `urlMelon` for Quartz and EnhancedEffectRemover. Fourteen modlist.org mods have no loader listed.
