# JALib → HarmonyX Handoff Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** On a game method JALib and a HarmonyX patcher share, both sides' patches run, whichever arrives first; a clash that cannot compose is shown to the player as a Conflict problem naming both mods.

**Architecture:** HarmonyX owns a shared method's entry. One HarmonyX transpiler (owner `celestine.jalib-body`) replaces the body with a `calli` through a per-method slot holding JALib's (0Harmony_UMM's) whole replacement; JALib's later re-detours only rewrite the slot. A MonoMod hook on HarmonyX's `PatchFunctions.UpdateWrapper` hands off natively owned methods, re-adds a removed body transpiler, rolls back a failed handoff and reports clashes.

**Tech Stack:** C# (netstandard2.0 / Mono), HarmonyX 2.10.2, MonoMod.RuntimeDetour, 0Harmony_UMM (Harmony 2.4.3 renamed), NUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-jalib-harmonyx-handoff-design.md`

## Global Constraints

- Body transpiler owner id: `celestine.jalib-body`, priority `Priority.Last`.
- Methods only one side touches behave exactly as today (today's 51 claimed methods stay native, no handoff logged).
- No silent loss: every refused or failed handoff logs a `[umm-bridge]` warning; every clash is a `ProblemKind.Conflict`.
- Conflict: Problems section of both mods only, no notice card. Advice copy (EN): "These two mods change the same game code; turn one of them off." KO and ZH in MenuText.
- Commits: explicit paths, no Co-Authored-By/Claude trailers, never push.
- Build and test: `/Users/preluminance/Coding/PrismMods/.claude/skills/quiet-build/quiet.sh ./build.sh`; results via `grep "Test Count"` in the newest `$TMPDIR/quiet.*`, failures via `grep -E "^[0-9]+\) " -A3`. Suite is 476/476 at f378f4d.
- Never read whole .cs files over ~100 lines with cat/sed; use Read with offset/limit.

## Review Focus

1. A JALib replacement that throws: the caller sees the same exception; HarmonyX finalizers on the method see it (Task 2 test `Slot_ReplacementThrows_PropagatesUnchanged`).
2. Generic or by-ref-returning target: handoff refused, method stays as today, one warning (Task 2 test `Apply_GenericMethod_Refused`).
3. Reload teardown (`UnpatchDeclaredIn`) / all UMM patches removed on a handed-off method: slot gets 0Harmony_UMM's rebuilt copy, HarmonyX patches still run (Task 3 test `HandedOff_UmmRemoved_HxStillRuns`).
4. Instance method: `this` is the first argument through the slot; `ref` args written back (Task 2 test `Slot_InstanceRefAndReturn`).
5. Re-entrancy: the hook's own HarmonyX patch (adding the body transpiler) must not recurse into a second handoff (Task 4 test `NativeFirst_HxPrefix_BothRun` checks the transpiler count is exactly 1).

---

### Task 1: Conflict problem kind

**Files:**
- Modify: `src/Celestine.Core/Diagnosis/Triage.cs:7` (enum), `src/Celestine.Core/Diagnosis/Diagnosis.cs`, `src/Celestine.Core/Api/ModErrors.cs`, `src/Celestine.Core/Menu/NoticeText.cs`, `src/Celestine.Core/Menu/MenuText.cs` (string table near line 101), `src/Celestine.Core/Menu/MenuBehaviour.cs:845,928-936`
- Test: `tests/Celestine.Tests/DiagnosisTests.cs`, `NoticeTextTests.cs`, `MenuTextTests.cs`

**Interfaces:**
- Produces: `ProblemKind.Conflict`; `Diagnosis.Conflict(string modA, string modB, string method)`; `Diagnosis.ModOf(Type t): string?` (the ctor's modOfType on `t.FullName`); `ModErrors.Conflict(Type jalibSide, Type otherSide, MethodBase method)` (static, never throws, no-op without diagnosis; mod = `ModOf(type) ?? type.Assembly.GetName().Name`; method = `Type.Method`); `NoticeText.Line(ModProblem p, Func<string,string> nameOf): string`; `NoticeText.Lines(ps, nameOf)`.

- [ ] **Step 1: Failing tests**

```csharp
// DiagnosisTests
[Test] public void Conflict_ShowsOnBothMods_NoNotice()
{
    var d = NewDiagnosis();               // existing helper/pattern: new Diagnosis(paths, log, _ => null, (_, _) => Array.Empty<string>(), () => null)
    d.Conflict("BetterCalibration", "OtherMod", "scrController.Hit");
    d.Pump();
    Assert.That(d.ProblemsOf("BetterCalibration").Single().Kind, Is.EqualTo(ProblemKind.Conflict));
    Assert.That(d.ProblemsOf("OtherMod").Single().Candidates, Is.EqualTo(new[] { "BetterCalibration", "OtherMod" }));
    Assert.That(d.Pending, Is.Null);
}
[Test] public void Conflict_Repeated_CountsOnce() // same pair+method twice before Pump: one problem, Count 2
// NoticeTextTests
[Test] public void Conflict_LineNamesBothMods()
{
    var p = new ModProblem(ProblemKind.Conflict, "scrController.Hit", "", "", 1, new[] { "a", "b" });
    Assert.That(NoticeText.Line(p, id => id.ToUpper()), Is.EqualTo("A and B change the same game code (scrController.Hit)"));
    Assert.That(NoticeText.Advice(ProblemKind.Conflict), Is.EqualTo("These two mods change the same game code; turn one of them off."));
}
```
MenuTextTests: add `"{0} and {1} change the same game code ({2})"` and `"These two mods change the same game code; turn one of them off."` to the must-be-translated list (line 30).

- [ ] **Step 2: Run, expect compile failure (`Conflict` not defined).**

- [ ] **Step 3: Implement.**
  - `Diagnosis.Entry` gets `Problem? Fixed; string[]? Culprits`; `Handle` uses them when set instead of Triage/Culprits. Notice firing condition excludes `ProblemKind.Conflict` (it never fires).
  - `NoticeText.Line`: Conflict → `T("{0} and {1} change the same game code ({2})", nameOf(c[0]), nameOf(c[1]), detail)`; other kinds → `KindLine`. `Lines` groups by `Line`. MenuBehaviour 928/933 pass `NameOf`.
  - MenuText: KO `"{0}, {1}: 같은 게임 코드를 바꿉니다 ({2})"`, `"두 모드가 같은 게임 코드를 바꿉니다. 하나를 꺼 주세요"`; ZH `"{0} 与 {1} 修改了同一段游戏代码（{2}）"`, `"这两个模组修改了同一段游戏代码，请关闭其中一个"`.

- [ ] **Step 4: Build+test; expect all green (476 + new).**

- [ ] **Step 5: Commit** the files above: `Diagnosis: Conflict problem kind for two mods changing one method`.

---

### Task 2: Body slot and transpiler

**Files:**
- Create: `src/Celestine.Core/Umm/JALibBody.cs`
- Modify: `tests/Fixtures.Target/Target.cs` (new targets)
- Test: `tests/Celestine.Tests/JALibBodyTests.cs`

**Interfaces:**
- Produces (all `internal static` on `JALibBody`):
  - `const string Owner = "celestine.jalib-body"`
  - `bool CanHandOff(MethodBase original)` — false for generic methods/definitions and by-ref returns (warn once).
  - `void SetSlot(MethodBase original, MethodInfo replacement)` — allocates the slot on first call; keeps `replacement` referenced; writes the pointer with `Volatile.Write`. Pointer: MonoMod.Utils `replacement.GetLdftnPointer()` (fallback `GetNativeStart()` if that isn't in the shipped MonoMod).
  - `bool IsApplied(MethodBase original)` — the body transpiler is in HarmonyX's PatchInfo of `original`.
  - `HarmonyMethod Transpiler` — `static IEnumerable<CodeInstruction> Body(IEnumerable<CodeInstruction> _, MethodBase original)`: `ldarg` 0..n (`this` first), `ldsfld slots`, `ldc.i4 index`, `ldelem.i`, `calli` (managed, return type and parameter types of the replacement), `ret`. Priority `Priority.Last`.
  - `void Apply(MethodBase original)` — `new Harmony(Owner).CreateProcessor(original).AddTranspiler(Transpiler).Patch()`.
- Fixture: `UmmTargets` gains `[NoInlining] static string HandoffA() / HandoffB() / HandoffNative() / HandoffClaimed() / HandoffRollback() / HandoffUnpatchAll() / HandoffTranspiled()`, `static void HandoffVoid(List<string> log)`, `static T HandoffGeneric<T>(T x)`; new `public class UmmInstanceTarget { public int Bias = 10; [NoInlining] public int Add(int a, ref int b) { b = a; return a + Bias; } }`.

- [ ] **Step 1: Failing tests** (replacements are plain static test methods with the replacement signature: `this` first for instance)

```csharp
[Test] public void Slot_StaticReturn_RunsReplacement()       // SetSlot(HandoffA, R1 => "ja"); Apply; HandoffA() == "ja"
[Test] public void Slot_Swap_NoRepatch()                      // then SetSlot(HandoffA, R2 => "ja2"); == "ja2"; GetPatchInfo(...).Transpilers.Count == 1
[Test] public void Slot_InstanceRefAndReturn()                // R(UmmInstanceTarget self, int a, ref int b){ b = a*2; return self.Bias + 100; }: Add(3, ref b) == 110, b == 6
[Test] public void Slot_StaticVoid()                          // HandoffVoid(log) appends "ja"
[Test] public void Slot_ReplacementThrows_PropagatesUnchanged() // R throws InvalidOperationException("x"); caller gets it, message "x"; an HxFinalizer sees it
[Test] public void Apply_GenericMethod_Refused()              // CanHandOff(HandoffGeneric<int>) is false
```

- [ ] **Step 2: Run; expect compile failure.**
- [ ] **Step 3: Implement `JALibBody.cs` per Interfaces.** State guarded by one lock; slot array grows by doubling (copy, then publish the new array).
- [ ] **Step 4: Build+test, all green.**
- [ ] **Step 5: Commit** `JALibBody.cs`, `Target.cs`, `JALibBodyTests.cs`: `UmmBridge: per-method slot that runs JALib's replacement as a HarmonyX body`.

---

### Task 3: Gap 1 — native detour onto a HarmonyX-owned method

**Files:**
- Modify: `src/Celestine.Core/Umm/UmmBridge.cs` (`DetourNative`, `AllowNativeDetour`, `RouteConflictUpdateWrapper`, `OnPatchInfoUpdated`; add `HandedOff` set)
- Test: `tests/Celestine.Tests/UmmHarmonyTests.cs`

**Interfaces:**
- Consumes: `JALibBody.CanHandOff/SetSlot/Apply`.
- Produces: `internal static bool IsHandedOff(MethodBase m)`; `static void HandOff(MethodBase original, MethodInfo replacement)` (under the `Routed` lock: unpatch every `Routed[original]` mirror by method, remove the entry and `RoutedReplacement[original]`, `SetSlot`, `Apply`, add to `HandedOff`, set `PatchedMethods[original] = true`, log `[umm-bridge] handed "<method>" to HarmonyX: JALib's replacement runs as its body`).
- Behaviour: `DetourNative` on a handed-off method → `SetSlot` only. On a HarmonyX-owned method where `AllowNativeDetour` would refuse → `HandOff` if `CanHandOff`, else today's refusal warning. `RouteConflictUpdateWrapper` and `OnPatchInfoUpdated` treat handed-off as native (0Harmony_UMM builds and calls `DetourNative`; no mirroring).
- Test helper: `static MethodInfo Ja(string name)` → `typeof(UmmHarmonyTests).GetMethod(name, NonPublic|Static)`; `static string JaA() => "ja"`, `JaB() => "jb"`.

- [ ] **Step 1: Failing tests**

```csharp
[Test] public void HxFirst_ThenNativeDetour_BothRun()
{ PatchHx("HandoffA"); UmmBridge.DetourNative(M("HandoffA"), Ja("JaA")); Assert.That(UmmTargets.HandoffA(), Is.EqualTo("ja+hx")); }
[Test] public void HandedOff_SecondDetour_SwapsSlotOnly()
{ /* as above, then DetourNative(M, Ja("JaB")) */ Assert.That(UmmTargets.HandoffA(), Is.EqualTo("jb+hx"));
  Assert.That(Harmony.GetPatchInfo(M("HandoffA"))!.Transpilers.Count(p => p.owner == JALibBody.Owner), Is.EqualTo(1)); }
[Test] public void HandedOff_RoutedUmmPrefix_NotMirrored()
{ Call("Prefix", Umm, M("HandoffB")); PatchHx("HandoffB"); UmmBridge.DetourNative(M("HandoffB"), Ja("JaA"));
  Assert.That(Harmony.GetPatchInfo(M("HandoffB"))!.Prefixes.Where(p => p.owner == Umm), Is.Empty);
  Call("Remove", Umm); Call("Prefix", Umm, M("HandoffB"));            // 0Harmony_UMM rebuilds into the slot
  Assert.That(UmmTargets.HandoffB(), Is.EqualTo("umm+hx")); }
[Test] public void HandedOff_UmmRemoved_HxStillRuns()
{ /* HandoffB handed off with a UMM prefix as above */ Call("Remove", Umm); Assert.That(UmmTargets.HandoffB(), Is.EqualTo("base+hx")); }
```
TearDown also unpatches `JALibBody.Owner`; handed-off state is per method, so each test uses its own target.

- [ ] **Step 2: Run; expect the four to fail (today: refusal, "base+hx").**
- [ ] **Step 3: Implement per Interfaces.**
- [ ] **Step 4: Build+test, all green; existing `UmmHarmonyTests` unchanged.**
- [ ] **Step 5: Commit** `UmmBridge.cs`, `UmmHarmonyTests.cs`: `UmmBridge: hand a HarmonyX-owned method to JALib's body instead of refusing its detour`.

---

### Task 4: Gap 2, claimed-not-detoured, rollback, re-apply, clash report

**Files:**
- Modify: `src/Celestine.Core/Umm/UmmBridge.cs` (keep the replacement in the `NativeDetours` entry; `ClaimJALibPatchTargets` records method → [JAPatch] declaring `Type`), `src/Celestine.Core/Umm/JALibBody.cs` (hook)
- Test: `tests/Celestine.Tests/UmmHarmonyTests.cs`

**Interfaces:**
- Consumes: Task 1 `ModErrors.Conflict`; Task 2 `JALibBody`; Task 3 `HandOff`, `IsHandedOff`.
- Produces: `JALibBody.Install()` — idempotent; a MonoMod `Hook` on `AccessTools.Method("HarmonyLib.PatchFunctions:UpdateWrapper")` (HarmonyX, `(MethodBase original, PatchInfo patchInfo) → MethodInfo`). Called lazily from `UmmBridge.ClaimNative` and `DetourNative`. Hook body, for `original`:
  1. Natively claimed, no native detour yet → release: `PatchedMethods[original] = false`; call orig.
  2. Native detour present → dispose it, add the body transpiler to `patchInfo` (HarmonyX `PatchInfo.AddTranspilers(Owner, hm)`, by reflection if internal), `SetSlot(original, kept replacement)`, mark handed off; call orig. If orig throws: remove the body transpiler from `patchInfo`, re-create the native detour with the same replacement, unmark, `ModErrors.Conflict(claimType, <first non-body patch's declaring type>, original)`, rethrow.
  3. Handed off and `patchInfo` lacks the body transpiler (`UnpatchAll()`, `Unpatch(original, All, "*")`) → add it back; call orig.
  4. Handed off and `patchInfo` has a transpiler or ILManipulator whose owner is not `Owner` → once per (method, patch method): warn `"<patch type> rewrites <method>, which <claim type> also replaces; its rewrite is not active"` and `ModErrors.Conflict(claimType ?? typeof(JALib-replacement's declaring type), patchType, original)`.
  The body transpiler applied by `HandOff` (Task 3) goes through this hook too: case 3/4 must see it as already present (no recursion, no report).

- [ ] **Step 1: Failing tests**

```csharp
[Test] public void NativeFirst_HxPrefix_BothRun()
{ UmmBridge.ClaimNative(M("HandoffNative")); UmmBridge.DetourNative(M("HandoffNative"), Ja("JaA"));
  PatchHx("HandoffNative");
  Assert.That(UmmTargets.HandoffNative(), Is.EqualTo("ja+hx"));
  Assert.That(Harmony.GetPatchInfo(M("HandoffNative"))!.Transpilers.Count(p => p.owner == JALibBody.Owner), Is.EqualTo(1)); }
[Test] public void ClaimedNotDetoured_HxThenNative_NoRecursion()
{ UmmBridge.ClaimNative(M("HandoffClaimed")); PatchHx("HandoffClaimed"); UmmBridge.DetourNative(M("HandoffClaimed"), Ja("JaA"));
  Assert.That(UmmTargets.HandoffClaimed(), Is.EqualTo("ja+hx")); }
[Test] public void FailingHxPatch_DuringHandoff_RollsBack()
{ /* native detour JaA on HandoffRollback; HarmonyX prefix whose patch throws on apply (a transpiler that throws) */
  Assert.That(() => /* patch */, Throws.Exception);
  Assert.That(UmmTargets.HandoffRollback(), Is.EqualTo("ja"));
  /* diagnosis stub (ModErrors.Target = new Diagnosis(...)); after Pump, a Conflict problem exists */ }
[Test] public void UnpatchAll_OnHandedOff_BodyComesBack()
{ /* HandoffUnpatchAll handed off with hx postfix */ new Harmony("x").UnpatchAll();
  Assert.That(UmmTargets.HandoffUnpatchAll(), Is.EqualTo("ja")); }
[Test] public void HxTranspiler_OnHandedOff_ReportedOnce()
{ /* HandoffTranspiled handed off; add a no-op HarmonyX transpiler twice (unpatch, patch) */
  Assert.That(UmmTargets.HandoffTranspiled(), Is.EqualTo("ja"));
  /* exactly one Conflict problem after Pump; log has one "is not active" line */ }
```
`UnpatchAll` with no id in a shared test process: run it on a fresh `Harmony` and re-apply anything other fixtures need in that test only; the TearDown already clears `Hx` and `Owner`.

- [ ] **Step 2: Run; expect the five to fail.**
- [ ] **Step 3: Implement per Interfaces.**
- [ ] **Step 4: Build+test, all green.**
- [ ] **Step 5: Commit** `UmmBridge.cs`, `JALibBody.cs`, `UmmHarmonyTests.cs`: `UmmBridge: hand natively owned JALib methods to HarmonyX when HarmonyX patches them`.

---

### Task 5: In-game check (owner)

- [ ] **Step 1:** `tools/ingame.sh quit; tools/ingame.sh deploy; tools/ingame.sh launch arm64`; expect "deployed Celestine <sha>".
- [ ] **Step 2:** In `celestine/Logs/latest.log`: "claimed 51 method(s)" line present, no "handed" line, no new warnings.
- [ ] **Step 3:** Ask the owner to check JRP and BetterCalibration pages and features in game. Do not drive the game.
