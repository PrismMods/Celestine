# Phase 2: UMM layer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** UMM mods in `Mods/` (folder with `Info.json`) load and run under Celestine. AdofaiTweaks and JipperResourcePack (with JALib) come first, then every UMM catalog mod.

**Architecture:**
- A `UnityModManager.dll` facade (namespace `UnityModManagerNet`) gives mods the UMM API they use.
- UMM mods' `0Harmony` 2.x reference is rewritten with Cecil to a renamed Harmony 2.4.3, `0Harmony_UMM`. Its detours go to Celestine's one MonoMod engine, and its patch record is mirrored onto HarmonyX. This is UMMBridge's design without ML underneath.
- Celestine.Core loads the facade only when a UMM mod is present.

**Tech Stack:** C# (LangVersion 12), Mono.Cecil 0.11.4, HarmonyX 2.10.2, MonoMod.RuntimeDetour 22.7.31.1, Lib.Harmony 2.4.3 (renamed), tests on Mono (net472).

**Spec:** `/Users/preluminance/Coding/UMMInstall/.claude/worktrees/main/docs/superpowers/specs/2026-12-10-custom-loader-design.md`. Sections 2, 6 and 7, Phases item 2, and Testing.

**Prior art:** `/Users/preluminance/Coding/UMMBridge` (MIT, © 2026 HitMargin). Port from it; don't re-derive.
- `README.md`: the design, read first.
- `UMMBridge/Bridge.cs`: routing, registry mirror and native detours.
- `UMMBridge/AssemblyInterceptor*.cs`: Cecil rewriting, 0Harmony_UMM preparation and JALib claims.
- `UMMBridge/TranspilerBridge.cs`: converting transpilers across the two runtimes.

## Global Constraints

**Harmony version**
- Ship Harmony **2.4.3**, renamed `0Harmony_UMM`. That is what current UMM ships (the game's `UnityModManager/0Harmony.dll` is 2.4.3.0). JALib master supports 2.3 and 2.4 (JALib commit b741e85).
- Ruling: the spec says "renamed 0Harmony 2.3". 2.4.3 follows the spec's own reason, "keeps the internals JALib relies on", since UMM moved on. If this is wrong, the cost is swapping the NuGet version in Task 3.

**Two known gaps stay** (spec Phases 2): JALib's Replace, Override and Remove are skipped on methods HarmonyX owns. When an ML or native mod patches a method JALib claimed, "one wins".

**Startup cost**
- With no UMM mod in `Mods/`, nothing UMM-related loads: neither `UnityModManager.dll` nor `0Harmony_UMM.dll`.
- Rewriting is cached in `celestine/Cache/`, keyed by a SHA-256 of the input bytes plus `LoaderInfo.Version`. A cache hit costs one hash and one load.

**Settings**
- UMM `ModSettings` keep saving where UMM saves them: `<mod folder>/Settings.xml`, in the same XML format, so existing settings carry over (spec §6).

**Licences and code sources**
- Never use NeoUMM (AGPL) code.
- Don't copy UMM's source. Reimplement it, matching the public names and signatures in the game's `UnityModManager/UnityModManager.dll` (read them with `monodis --typedef/--fielddef/--method`).
- UMMBridge and Harmony get entries in `THIRD_PARTY_NOTICES.md`.

**Downloads**
- Catalog DLLs fetched for the inventory or the sweep are untrusted.
- Each goes in its own folder under `.dev/catalog/` and is read only by Cecil. It's loaded only inside the game, during an owner-approved run.

**Owner approval**
- Every in-game run needs the owner's approval, and so does any change to the game folder or to Steam's launch option. Use `tools/ingame.sh`.

**Build and commits**
- Build with `/Users/preluminance/Coding/PrismMods/.claude/skills/quiet-build/quiet.sh ./build.sh`. Tests run on Mono; all must pass with 0 warnings.
- No Co-Authored-By or Claude trailers in commits.

## Review Focus

1. **Assembly identity.** A mod's sibling DLL, asked for twice (once by probing, once by the resolver), must be one `Assembly` object. Two copies give two type identities and `InvalidCastException`. Test in Task 2.
2. **`Assembly.Location`.** For a mod loaded from `Cache/`, `Assembly.Location` (and `GetExecutingAssembly().Location`) must return the mod's own folder path, or mods can't find their assets (AdofaiTweaks loads `adofai_tweaks.assets` next to its DLL). Test in Task 2.
3. **A mod throwing in `OnUpdate` every frame.** Log the first exception per mod and callback, count the rest, and keep calling the other mods. No log flood, no frame drop. Test in Task 6.
4. **Settings written by real UMM.** A `Settings.xml` written by real UMM loads into the facade's `ModSettings.Load<T>` unchanged, and `Save` writes the same shape back. Test in Task 5 with a fixture copied from AdofaiTweaks' `KeyLimiterSettings.xml`.
5. **A load that fails.** If `EntryMethod` returns `false` or throws, that mod is `Failed` with the error in `load-report.json`, mods needing it are `Skipped`, and every other mod still loads. Test in Task 6.

---

## File structure

| Path | Responsibility |
|---|---|
| `tools/Inventory/` (console, net472) | IL inventory: UMM, ML and Harmony member refs, plus reflection strings aimed at UMM types |
| `tools/HarmonyUmm/` (console, net472) | Build step: Lib.Harmony 2.4.3 `0Harmony.dll` → `0Harmony_UMM.dll` with the hook sites redirected |
| `src/Celestine.Core/Umm/UmmAssemblies.cs` | Rewrite and cache mod assemblies; resolver for mod folders; Location map |
| `src/Celestine.Core/Umm/RewriteCache.cs` | Cache key and cache files |
| `src/Celestine.Core/Umm/UmmBridge.cs` | Port of Bridge.cs routing, mirror and detours (targets of the 0Harmony_UMM hooks) |
| `src/Celestine.Core/Umm/TranspilerBridge.cs` | Port of TranspilerBridge.cs |
| `src/Celestine.Core/Api/IForeignMod.cs` | What the menu and loader need from a non-native mod |
| `src/UnityModManager/` (netstandard2.1, AssemblyName `UnityModManager`) | The facade plus `CelestineHost` |
| `tests/Fixtures.UmmMod/` | A UMM mod built against Lib.Harmony 2.4.3: Info.json, entry, a prefix, a transpiler, ModSettings |
| `docs/umm-inventory.md` | Generated inventory, checked in |

---

### Task 1: IL inventory

**Files:**
- Create: `tools/Inventory/Inventory.csproj`, `tools/Inventory/Program.cs`, `tools/fetch-catalog.sh`, `docs/umm-inventory.md`
- Test: `tests/Celestine.Tests/InventoryTests.cs`

**Interfaces:**
- Produces: `Inventory.Scan(IEnumerable<string> dllPaths) -> InventoryResult` with:
  - `SortedSet<string> Members`: lines like `UnityModManagerNet.UnityModManager/ModEntry::OnToggle`;
  - `SortedSet<string> ReflectedNames`: lines like `UnityModManagerNet.UnityModManager/ModEntry::mActive (reflection)`;
  - `Dictionary<string, SortedSet<string>> ByMod`.
- CLI: `mono Inventory.exe <dir>...` prints the markdown to stdout.

- [ ] **Step 1: Write the failing test.** `Scan_FindsMemberRefsAndReflectionStrings`: scan the `Fixtures.UmmMod` DLL (Task 5 builds the fixture; for now use a small fixture class in `tests/Fixtures.Mods` that calls `typeof(UnityModManager.ModEntry).GetField("mActive")`). Assert `ReflectedNames` contains `UnityModManagerNet.UnityModManager/ModEntry::mActive (reflection)`. Assert `Members` contains every `UnityModManagerNet` and `HarmonyLib` member the fixture references.
- [ ] **Step 2: Run it** (`quiet.sh ./build.sh`). Expected: FAIL, `Inventory` not found.
- [ ] **Step 3: Implement `Inventory.Scan`.**
  - Walk every method body with Cecil.
  - Collect `MemberReference`s whose declaring type's scope is `UnityModManager`, `MelonLoader`, `0Harmony` or `Harmony12`.
  - Record a reflection string when an `ldstr` is followed, within 6 instructions, by a call whose name is in this set and whose `ldtoken` or receiver type is a UMM type: `GetField`, `GetMethod`, `GetProperty`, `Field`, `Method`, `Property`, `GetValue`, `SetValue`, `Invoke`, `InvokeUnsafe`. Fall back to "unknown type" when the type can't be traced.
- [ ] **Step 4: Run it.** Expected: PASS.
- [ ] **Step 5: Produce `docs/umm-inventory.md`** from the local builds, then commit:
  - `~/Library/Mobile Documents/com~apple~CloudDocs/Documents/ADOFAI/Backup/Mods/AdofaiTweaks/` (2.8.0)
  - `~/Coding/JipperResourcePack/JipperResourcePack/bin/Release/net481/JipperResourcePack.dll`
  - `~/Coding/JALib/JALib/bin/Release/net481/JALib.dll`, plus `JALib.Bootstrap` and `JAMod.Bootstrap` builds
  - It must list at least what the controller found on 2026-12-11 (copied under "Seed" at the end of this plan).
- [ ] **Step 6: Run the catalog inventory (owner-gated).**
  - `tools/fetch-catalog.sh <catalog.json> .dev/catalog` downloads each entry's `url` into its own folder and unzips it there.
  - `catalog.json` is Celestine Client's `mods.json` shape (`id`, `url`). For the full 178-entry catalog, the owner exports it from Celestine Client.
  - Ask the owner before downloading (list count and total size). Then rerun the inventory over `.dev/catalog` and commit the updated report.
  - The report's "Harmony 1" section decides whether `Harmony12` support is needed (spec §2). If any catalog mod needs it, add a task after Task 7 and record the ruling.

### Task 2: Mod assembly rewriting and cache

**Files:**
- Create: `src/Celestine.Core/Umm/RewriteCache.cs`, `src/Celestine.Core/Umm/UmmAssemblies.cs`
- Modify: `src/Celestine.Core/Discovery/UmmInfo.cs` (add `ReadEntry`)
- Test: `tests/Celestine.Tests/UmmAssembliesTests.cs`, extend `DiscoveryTests.cs`

**Interfaces:**
- Produces:
  - `RewriteCache.Key(byte[] input, Version loader) -> string`: lowercase hex SHA-256 of the input bytes followed by the loader version string.
  - `UmmInfo.ReadEntry(string dir) -> UmmEntry?`, with `record UmmEntry(string AssemblyName, string EntryMethod, string? GameVersion, string? ManagerVersion)`. `AssemblyName` defaults to `Id + ".dll"`, as in UMM.
  - `UmmAssemblies.Init(string cacheDir, ILog log)`.
  - `UmmAssemblies.Register(string modDir)`.
  - `UmmAssemblies.Load(string path) -> Assembly`.
  - `public static string UmmAssemblies.Location(Assembly a)`: the target of rewritten `Assembly::get_Location` calls.
- The rewrite, for every assembly loaded from a registered mod folder:
  - its `0Harmony` reference with major version 2 is renamed to `0Harmony_UMM`;
  - calls to `HarmonyLib.Harmony::Patch(MethodBase, HarmonyMethod, HarmonyMethod, HarmonyMethod, HarmonyMethod)` become `Celestine.UmmBridge::ProxyPatch(object, MethodBase, object, object, object, object)`;
  - `callvirt Assembly::get_Location` becomes `call UmmAssemblies::Location`;
  - assemblies that need none of this load from their original path, uncached.

- [ ] **Step 1: Write the failing tests.**
  - `Key_ChangesWithBytesAndVersion`.
  - `Rewrite_RenamesHarmonyReference`.
  - `Rewrite_RedirectsPatchCalls`.
  - `Rewrite_UntouchedAssemblyLoadsFromOriginalPath`.
  - `Location_ReturnsModFolderForCachedAssembly` (Review Focus 2).
  - `Resolve_SiblingTwice_ReturnsSameAssembly` (Review Focus 1).
  - `CacheHit_DoesNotRewriteAgain`: the cache file's mtime is unchanged on the second load.
  - `ReadEntry_DefaultsAssemblyNameToId`.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement**, porting `PatchAssemblyFile`, `RewriteAssemblyGetLocation`, `ModCecilResolver` and the resolve logic from `AssemblyInterceptor*.cs`.
  - Drop the `Mods`→`UMMMods` path rewrite (spec §7: the folder is `Mods/`) and every ML-specific branch.
  - Resolution: core names (`0Harmony`, `0Harmony_UMM`, `UnityModManager`, `System.*`, `UnityEngine.*`, `Assembly-CSharp*`) return the already-loaded instance only. Other names search the registered mod folders and their subfolders.
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 3: 0Harmony_UMM build step

**Files:**
- Create: `tools/HarmonyUmm/HarmonyUmm.csproj` (PackageReference `Lib.Harmony` 2.4.3, `GeneratePathProperty`), `tools/HarmonyUmm/Program.cs`
- Modify: `build.sh` (run it; output `dist/0Harmony_UMM.dll`), `pack.sh` (ship it), `THIRD_PARTY_NOTICES.md`
- Test: `tests/Celestine.Tests/HarmonyUmmTests.cs`

**Interfaces:**
- Consumes: the `Celestine.UmmBridge` static method names and signatures from Task 4. The step injects calls to them. Task 3 adds stubs that throw `NotImplementedException`, and Task 4 fills them in.
- Produces: `dist/0Harmony_UMM.dll`. Its assembly name is `0Harmony_UMM`, it references `Celestine.Core`, and:
  - `PatchTools.DetourMethod(MethodBase, MethodBase)`'s body becomes `UmmBridge.DetourNative(original, replacement)`;
  - `AccessTools.Identifiable(MethodInfo)`'s body becomes `return UmmBridge.Identifiable(method)`;
  - every `PatchFunctions.UpdateWrapper(MethodBase, PatchInfo)` overload starts with the conflict router (`UmmBridge.RouteConflictUpdateWrapper`);
  - `HarmonySharedState.UpdatePatchInfo` ends with `UmmBridge.OnPatchInfoUpdated(original, patchInfo)`.
  - Port `LoadUmmHarmonyAs_UMM`, `InjectPatchInfoSync` and `RedirectNativeDetours`, run at build time instead of at runtime.

- [ ] **Step 1: Check the four sites exist in Lib.Harmony 2.4.3** (`lib/net48/0Harmony.dll`, compared with the game's `UnityModManager/0Harmony.dll`). Write down the exact signatures found. If one is missing or renamed in 2.4 (2.4 replaced `MethodPatcher` with `MethodCreator`), find its 2.4 counterpart, record a ruling, and adjust the remaining steps.
- [ ] **Step 2: Write the failing tests.** `Output_IsNamed0HarmonyUmm`, and `Output_FourSitesCallUmmBridge`: read the output with Cecil and assert each site's body contains a `call` to the matching `Celestine.UmmBridge` method.
- [ ] **Step 3: Run them.** Expected: FAIL.
- [ ] **Step 4: Implement** `Program.Main(string[] args)` as `HarmonyUmm.exe <in 0Harmony.dll> <Celestine.Core.dll> <out>`, and wire it into `build.sh`.
- [ ] **Step 5: Run them.** Expected: PASS.
- [ ] **Step 6: Commit.**

### Task 4: One runtime: routing, registry mirror and transpiler bridge

**Files:**
- Create: `src/Celestine.Core/Umm/UmmBridge.cs`, `src/Celestine.Core/Umm/TranspilerBridge.cs`, `tests/Fixtures.UmmMod/` (csproj referencing Lib.Harmony 2.4.3; `Info.json`; `Main.Load(ModEntry)`; patches against `Fixtures.Target`)
- Test: `tests/Celestine.Tests/UmmHarmonyTests.cs`

**Interfaces:**
- Consumes: `UmmAssemblies.Load` (Task 2) and `dist/0Harmony_UMM.dll` (Task 3).
- Produces, all `public static` on `Celestine.UmmBridge`:
  - `DetourNative(MethodBase, MethodBase)`
  - `MethodInfo Identifiable(MethodInfo)`
  - `MethodInfo RouteConflictUpdateWrapper(MethodBase, object)`
  - `void OnPatchInfoUpdated(MethodBase, object)`
  - `MethodInfo ProxyPatch(object harmony, MethodBase original, object prefix, object postfix, object transpiler, object finalizer)`
  - `internal static void ClaimJALibPatchTargets()`
- Port from `Bridge.cs`: lines 25–560 and 690–803 (ownership, native detours, routing, `SyncRouted`, `DesiredPatches`, `PatchToHx`, `ProxyPatch`, `NeedsMethodRedirect`), plus `ClaimJALibPatchTargets` and `ResolveClaimType`. Drop the `MelonPlugin` base, UMM UI patches, creplay and the `MessageDisplay`.
- Native detours use Celestine's MonoMod.RuntimeDetour 22.7.31.1, the engine `Patching.Init` already set up (with `Arm64JitPlatform` on arm64).
- `TranspilerBridge.cs` is ported whole. Its settings come from env vars only (`CELESTINE_UMM_TRANSPILER_BRIDGE=0`); there's no cfg file.

- [ ] **Step 1: Write the failing tests** (spec Testing: "Harmony behaviour tests"):
  - `UmmPrefixAndHarmonyXPostfix_Stack`;
  - `UnpatchUmm_LeavesHarmonyXPatch`;
  - `UnpatchHarmonyX_LeavesUmmPatch`;
  - `UmmTranspiler_RunsThroughBridge`: the target returns the transpiled constant;
  - `HarmonyBeforeAcrossRuntimes_Respected`;
  - `GetPatchInfo_OnUmmSide_ListsUmmOwners`.
  - Each loads `Fixtures.UmmMod` through `UmmAssemblies.Load` and calls its entry with a stub `ModEntry`.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Port and implement** as above.
- [ ] **Step 4: Run them.** Expected: PASS on this Mac (arm64 Mono runs the tests; the x64 run happens in Task 8's in-game check).
- [ ] **Step 5: Commit.**

### Task 5: The UnityModManager.dll facade

**Files:**
- Create: `src/UnityModManager/UnityModManager.csproj` (references Celestine.Core, UnityEngine modules from `$(GameManaged)`, and `dist/0Harmony_UMM.dll` as `0Harmony`, so the facade's own Harmony-typed members bind like real UMM's), `UnityModManager.cs`, `ModEntry.cs`, `ModInfo.cs`, `ModSettings.cs`, `Logger.cs`, `Param.cs`, `CelestineHost.cs`
- Create: `src/Celestine.Core/Api/IForeignMod.cs`
- Test: `tests/Celestine.Tests/UmmFacadeTests.cs`, fixture `tests/Celestine.Tests/data/KeyLimiterSettings.xml`

**Interfaces:**
- Produces in Core:
  - `public interface IForeignMod { string Id { get; } bool Enabled { get; } bool CanToggle { get; } bool HasGUI { get; } void SetEnabled(bool on); void OnGUI(); void OnMenuShown(); void OnMenuHidden(); void Unload(); }`
  - `public interface IUmmHost { (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion); }`
  - `public interface IFrameRelay { void Add(IForeignMod m); }`. Not needed: the host owns its runner (Task 6). Delete this line if nothing uses it.
- Produces in the facade:
  - Everything in the "Seed" list, plus Task 1's report, with UMM's names, nesting and signatures.
  - The private members JALib reaches by reflection, with UMM's exact names and kinds:
    - `ModEntry`: `mActive`, `mErrorOnLoading`, `mAssembly`, `Info` (field), `Version` (field), `OnSessionStart`, `OnSessionStop`;
    - `UnityModManager`: the static `get_Params`;
    - `Logger`: `buffer`, `history`, `historyCapacity`;
    - `ModEntry.Load()`: public, instance, `[MethodImpl(NoInlining)]`, since JALib postfixes it.
  - `UnityModManager.modsPath` = `<root>/Mods`.
  - `UnityModManager.version` = 0.33.4.
  - `gameVersion` comes from `Application.version`.
  - `ModSettings.GetPath(ModEntry)` = `Path.Combine(entry.Path, "Settings.xml")`. `Save<T>`/`Load<T>` use `XmlSerializer`, the same as UMM.
  - `Logger` and `ModEntry.ModLogger` write to Celestine's `FileLog` with UMM's `[Id] ` prefix and keep UMM's in-memory history.
  - `CelestineHost : IUmmHost` covers:
    - building the `ModEntry`;
    - checking `GameVersion` and `ManagerVersion` (log only, never refuse, on `ManagerVersion`);
    - loading the assembly through `UmmAssemblies`;
    - invoking `EntryMethod` (`Namespace.Type.Method`, static, `ModEntry` argument, returning `bool` or `void`);
    - calling `OnToggle(true)` when active;
    - adding the entry to `modEntries`.

- [ ] **Step 1: Write the failing tests.**
  - `ModSettings_LoadsUmmWrittenXml` and `ModSettings_SaveRoundTrips` (Review Focus 4).
  - `JALibReflectionNames_Exist`: reflect each name above with the binding flags JALib uses.
  - `EntryMethod_BoolFalse_IsFailed`, `EntryMethod_Void_IsLoaded`, `EntryMethod_Throws_IsFailedWithMessage`.
  - `FindMod_ReturnsEntryById`.
  - `ModEntryLoad_IsPatchable`: a HarmonyX postfix on `ModEntry.Load` runs.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 6: Loader, frame relay and menu integration

**Files:**
- Modify: `src/Celestine.Core/Loading/NativeLoader.cs` (the Umm branch of `Decide`; `LoadAll` returns `LoadResult`), `src/Celestine.Core/Bootstrap/Startup.cs`, `src/Celestine.Core/Menu/MenuModel.cs` (`MenuRow.Foreign`), `src/Celestine.Core/Menu/MenuBehaviour.cs` (the foreign row path: circle → `SetEnabled`; custom section → `OnGUI`; menu open/close → `OnMenuShown`/`OnMenuHidden`)
- Create: `src/UnityModManager/Runner.cs` (MonoBehaviour: `OnUpdate`, `OnFixedUpdate`, `OnLateUpdate` for active entries)
- Test: extend `NativeLoaderTests.cs`, `MenuModelTests.cs`; add `UmmRunnerTests.cs`

**Interfaces:**
- Consumes: `IUmmHost`, `IForeignMod` (Task 5).
- Produces:
  - `public sealed record LoadResult(IReadOnlyList<LoadedMod> Native, IReadOnlyList<IForeignMod> Foreign)`.
  - `NativeLoader.LoadAll(..., Func<IUmmHost>? umm = null) -> LoadResult`. The factory is called once, at the first UMM mod; `Startup` passes one that loads `celestine/UnityModManager.dll` and creates `UnityModManagerNet.CelestineHost`.
  - `MenuModel.Build(LoadResult, LoadReport)`.
- Menu behaviour for UMM rows:
  - the circle shows only when `CanToggle` (UMM `OnToggle` != null; spec §6);
  - the custom section shows when `HasGUI`;
  - `OnMenuHidden` calls `OnHideGUI`, then `OnSaveGUI`.
- `Runner` catches per mod and per callback. It logs the first exception as `"<id>: OnUpdate threw (further errors counted)"`, counts the rest, and logs the counts on quit.
- Quit calls `Unload()` (UMM `OnUnload`) on each foreign mod.

- [ ] **Step 1: Write the failing tests.**
  - `Umm_NoUmmMods_FactoryNeverCalled` (startup constraint).
  - `Umm_EntryFails_OthersStillLoad_DependentsSkipped` (Review Focus 5).
  - `Runner_ThrowingMod_LoggedOnce_OthersStillCalled` (Review Focus 3).
  - `MenuRow_UmmWithoutOnToggle_HasNoSwitch`.
  - `MenuHidden_CallsHideThenSave`.
- [ ] **Step 2: Run them.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: PASS; the existing tests stay green.
- [ ] **Step 5: Commit.**

### Task 7: The rest of the inventory (UI helpers and stragglers)

**Files:**
- Modify: facade files from Task 5; create `src/UnityModManager/UI.cs` only if the inventory lists `UnityModManager/UI` members
- Test: `tests/Celestine.Tests/UmmFacadeCoverageTests.cs`

- [ ] **Step 1: Write the failing test.** `Facade_CoversInventory` reads `docs/umm-inventory.md` and asserts that every `UnityModManagerNet` member and every reflected name resolves on the built facade (by name, parameter types and static-ness).
- [ ] **Step 2: Run it.** Expected: FAIL, listing the missing members.
- [ ] **Step 3: Implement each missing member.**
  - Match UMM's behaviour as observed in the game's `UnityModManager.dll`.
  - Draw UI helpers with plain `GUILayout`, so they inherit the Celestine menu's styles.
- [ ] **Step 4: Run it.** Expected: PASS.
- [ ] **Step 5: Commit.**

### Task 8: Pack and in-game exit check

**Files:**
- Modify: `pack.sh` (ship `UnityModManager.dll` and `0Harmony_UMM.dll`), `tests/pack_test.sh` (assert both are present), `tools/ingame.sh` (`deploy` accepts `--mods <dir>...` to copy UMM mod folders in, and `restore` removes them), `docs/in-game-check.md` (UMM rows)

- [ ] **Step 1: Update pack and its test.** Run `./pack.sh macos && tests/pack_test.sh`. Expected: PASS.
- [ ] **Step 2: Exit target 1 (owner approval first).**
  - Deploy with AdofaiTweaks (backup 2.8.0, or 2.9.3 from the catalog) and launch native arm64.
  - `ingame.sh check` passes, and `load-report.json` shows `AdofaiTweaks` as `loaded`.
  - Its settings open in the menu, and toggling a tweak works in a level.
- [ ] **Step 3: Exit target 2 (owner approval first).**
  - Deploy with JALib and JipperResourcePack from the catalog.
  - Both are `loaded`, and JRP's overlay draws in a level.
  - The log has no `JAPatch` errors other than the known-gap skips.
- [ ] **Step 4: Rerun 2 and 3 on the x64 game** (`ingame.sh launch x64`).
- [ ] **Step 5: Catalog sweep (owner approval first).**
  - Every UMM catalog mod is fetched (Task 1 Step 6) and deployed in batches.
  - Record each mod's state in `docs/in-game-check.md`. Phase 2 exits when every UMM catalog mod is `loaded`.
  - For each mod that isn't, record the cause and the fix commit, or the owner's ruling.
- [ ] **Step 6: Commit.**

---

## Seed: inventory found on 2026-12-11 (local builds)

**UMM members**
- AdofaiTweaks 2.8.0: `ModEntry.{Logger, OnGUI, OnHideGUI, OnSaveGUI, OnToggle, OnUpdate, Path}`, `ModLogger.{Error, Log, LogException}`, `ModSettings.{.ctor, GetPath, Save}`.
- JipperResourcePack: `UnityModManager.modEntries`, `ModEntry.{Enabled, Info}`, `ModInfo.Id`.
- JALib:
  - `UnityModManager.{get_modsPath, modEntries}`;
  - `Logger.{Log, LogException}`;
  - `ModEntry.{.ctor, Enabled, Info, Logger, NewestVersion, OnFixedUpdate, OnGUI, OnHideGUI, OnLateUpdate, OnShowGUI, OnToggle, OnUnload, OnUpdate, Path, Version, get_Active, set_Active, get_Assembly}`;
  - `ModLogger.{Log, LogException}`;
  - `ModInfo.{AssemblyName, DisplayName, HomePage, Id, Version}`;
  - `Param.ModParams`, `Param/Mod.{Enabled, Id}`.
- JALib by reflection:
  - `ModEntry`: `mActive`, `mErrorOnLoading`, `mAssembly`, `Info`, `Version`, `OnSessionStart`, `OnSessionStop`, `Load`;
  - `UnityModManager`: `get_Params`;
  - `Logger`: `buffer`, `history`, `historyCapacity`;
  - JAMod.Bootstrap postfixes `ModEntry.Load`.

**Harmony**
- AdofaiTweaks: `AccessTools.{Field, GetUnderlyingType, Method, Property, all}`, `Harmony.{.ctor, CreateClassProcessor, Patch, Unpatch, UnpatchAll, get_Id}`, `HarmonyBefore`, `HarmonyMethod`, `HarmonyPatch`, `HarmonyPriority`, `PatchClassProcessor.Patch`.
- JipperResourcePack: `CodeInstruction.{.ctor, operand}`, `GeneralExtensions.Join`.
- JALib uses 51 Harmony members, including the internals `PatchInfo.Add*`/`Remove*`, `Patch.{owner, debug, PatchMethod}`, `CreateReversePatcher`, `GetPatchInfo` and `FileLog`. This is why the UMM side keeps real Harmony 2.4.3 rather than HarmonyX.
