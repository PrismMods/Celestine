# JALib methods shared with HarmonyX: handoff design

Approved direction (owner, 2026-12-12): "go with HarmonyX".

## Why

Celestine has two detour runtimes on one method entry. UMM mods' patches go through 0Harmony_UMM's registry; most are
mirrored onto HarmonyX (`UmmBridge.SyncRouted`). JALib's mods (BetterCalibration, JipperResourcePack) are the exception:
JALib builds one whole replacement method with its own patch kinds (Replace, Override, Remove and the usual ones) and
writes it to the entry as a native detour (`UmmBridge.DetourNative(original, replacement)`). Everything else (Celestine
mods, MelonLoader mods, bridged UMM patches) is HarmonyX.

The phase 2 plan left two known gaps:

1. **HarmonyX first.** If a HarmonyX patch is on a method before JALib detours it, `AllowNativeDetour` refuses JALib's
   replacement: JALib's patches on that method are silently gone (a log warning only).
2. **JALib first.** If a HarmonyX patch arrives after JALib claimed the method, nothing stops HarmonyX from writing its
   own detour over JALib's (or JALib's next re-detour over HarmonyX's): the last writer wins, the other mod's patches
   are gone.

Today neither happens with the owner's mods (JALib claims its 51 methods at load, before anything else patches them),
but either does with another mod set or load order. Goal: both sides' patches always run.

## Goals, non-goals

- Goal: on a method JALib and any HarmonyX patcher share, every prefix, postfix and finalizer of both sides runs, and
  JALib's own kinds take effect, in either order of arrival, and across JALib's later re-detours and unpatches.
- Goal: nothing changes for a method only one side touches (the 51 claimed methods today stay native, untouched).
- Non-goal: interleaving priorities across the two sides. On a shared method HarmonyX's patches wrap JALib's whole
  method: HarmonyX prefixes run before every JALib prefix, HarmonyX postfixes after every JALib postfix.
- Non-goal: making two IL rewrites of one method compose (see Residual clash).
- Anti-goal: a silent loss. Whatever can't be made to work is named in the log and in the compatibility diagnosis.

## Approaches considered

1. **Hand JALib's method to HarmonyX (chosen).** HarmonyX owns the entry; JALib's whole replacement runs as the method's
   body, reached through a per-method slot; HarmonyX patches wrap it. JALib's re-detours only rewrite the slot. Keeps
   HarmonyX the one entry owner, which the bridge already prefers.
2. **Pull HarmonyX patches into JALib's registry.** Convert HarmonyX patches to 0Harmony_UMM ones so JALib builds one
   method with everything. Rejected: ILManipulators and HarmonyX-only features have no 0Harmony_UMM form, transpilers
   would need a reverse bridge, and Celestine/ML mods' Unpatch would have to be mirrored back.
3. **Only report the clash.** Rejected as the fix (it closes nothing), kept as the fallback for the residual case.

## Design

### The slot and the body transpiler

- Per handed-off method, an index into a static `IntPtr[]` of function pointers, plus a strong reference to the
  replacement method (a DynamicMethod must stay alive while its pointer is in use).
- One HarmonyX transpiler under the owner id `celestine.jalib-body` replaces the method's IL with: load every argument
  (and `this`), load the slot's pointer, `calli` with the original's signature, `ret`. The replacement's signature is
  the original's with `this` as first parameter (as 0Harmony_UMM builds it).
- Updating the slot (`Volatile.Write`) is the whole cost of a JALib re-detour: no HarmonyX rebuild.

### When a method is handed off

- **Gap 1 (HarmonyX first):** `DetourNative(original, replacement)` on a method HarmonyX owns no longer refuses: it
  hands off. Slot = replacement; the body transpiler is applied once; the method is marked handed off.
- **Claimed, not yet detoured** (the usual order: JALib boots after the other mods). `ClaimJALibPatchTargets` marked
  the method native, but no native detour exists yet. A HarmonyX patch arriving then releases the claim (ownership
  goes to HarmonyX, later UMM patches are mirrored as for any HarmonyX-owned method), and JALib's first `DetourNative`
  becomes gap 1. Builder's call recorded: never point the slot at the original's entry (it would lead back into
  HarmonyX's wrapper and recurse).
- **Gap 2 (JALib first):** before HarmonyX writes a detour for a method that is natively owned, Celestine hands it off:
  the native detour is disposed, slot = the replacement it pointed at (kept since `DetourNative`), the body transpiler
  joins the patch HarmonyX is about to apply. The interception point is HarmonyX's wrapper update (its internal
  `PatchFunctions.UpdateWrapper` in 2.10.2, hooked with a MonoMod hook, not a Harmony patch on HarmonyX itself).
- A handed-off method stays handed off for the session, also if every HarmonyX patch leaves (the body transpiler alone
  is just a call through the slot). If another patcher removes the body transpiler (`UnpatchAll()` with no id,
  `Unpatch(original, All, "*")`), the wrapper-update hook sees a handed-off method without it and puts it back, so
  JALib's patches never vanish silently.
- If HarmonyX's wrapper update throws during a gap 2 handoff, the handoff rolls back: the native detour is restored
  with the same replacement, the method stays native, and the failure is reported as a conflict (below). HarmonyX
  keeps the failing patch in its record, so later updates of the method fail and roll back too; only a patch new since
  the last rollback (the one that update brought) is warned about and blamed. A handoff refused outright (generic,
  by-ref return, no `AddTranspilers`) is one warning once HarmonyX's patch lands; the entry is HarmonyX's from then on.

### After handoff

- Every path that would have written the entry natively writes the slot instead: `DetourNative`, and 0Harmony_UMM's
  own `UpdateWrapper` for that method (`RouteConflictUpdateWrapper` treats a handed-off method as native, so
  0Harmony_UMM builds its replacement and detours through `DetourNative`). The 0Harmony_UMM side behaves exactly as for
  a natively owned method today; only the target of the jump moved.
- UMM patches that `SyncRouted` mirrored onto HarmonyX before the handoff are unpatched from HarmonyX at handoff
  (0Harmony_UMM's replacement already contains them: mirrored copies would run twice), and the method leaves `Routed`.
- `OnPatchInfoUpdated` does not mirror for a handed-off method.
- Reload teardown (`UnpatchDeclaredIn`) keeps working: it unpatches through 0Harmony_UMM, whose rebuild lands in the
  slot.

### Residual clash

A HarmonyX transpiler or ILManipulator on a handed-off method and JALib's replacement both rewrite the same IL; they
cannot compose. The body transpiler runs last among transpilers (Priority.Last; HarmonyX 2.10.2 then writes prefixes,
postfixes and finalizers, and applies ILManipulators to the whole result, so an ILManipulator sees the `calli` stub,
not the real body). Either way the other mod's rewrite does not take effect, or throws. That case is logged once
("<mod> rewrites <method>, which <JALib mod> also replaces; its rewrite is not active") and reported as a conflict.

### Conflict problem kind (owner, 2026-12-12: "conflict type")

- A new `ProblemKind.Conflict` beside GameVersion, Missing and ModError, for two mods whose changes to one game method
  cannot both work. It names both mods and the method.
- It shows in the Problems section of both mods' pages (no notice card: it is rare and nothing crashed). Advice, in
  English, Korean and Chinese (MenuText): "These two mods change the same game code; turn one of them off."
- The JALib side is named as the actual mod, not "JALib": `ClaimJALibPatchTargets` already reads each mod file's
  [JAPatch] targets, so it keeps method → mod id. The HarmonyX side is the owner of the clashing transpiler or
  ILManipulator, mapped to its mod by the patch method's assembly.

## Testing

In `tests/Celestine.Tests/UmmHarmonyTests.cs` style (real 0Harmony_UMM fixture, `DetourNative` standing in for JALib):

- HarmonyX postfix, then a native detour: both the replacement's effect and the postfix run.
- Native detour, then a HarmonyX prefix: both run; the native detour no longer writes the entry.
- After handoff, a second `DetourNative` with another replacement: the new one runs, the HarmonyX patch still runs,
  HarmonyX was not re-patched.
- A routed UMM prefix applied before the handoff runs exactly once after it.
- Instance method with arguments, `ref` argument and a return value through the slot; a static void method.
- A HarmonyX transpiler on a handed-off method: logged and reported once as a Conflict naming both mods, the method
  still runs JALib's body. An ILManipulator likewise.
- Claimed but not yet detoured, then a HarmonyX prefix, then a native detour: both run, no recursion.
- A throwing HarmonyX patch during a gap 2 handoff: the native detour is back, JALib's patch still runs, a Conflict
  is reported.
- `UnpatchAll()` with no id on a handed-off method: the body transpiler is back, JALib's patch still runs.
- Diagnosis: a Conflict shows on both mods' Problems sections with the localized advice (MenuText tests cover the new
  strings).
- In game (owner): JRP and BetterCalibration pages and features behave as before; the log shows no handoff (none of
  today's 51 methods is shared).

## Left to the builder

- Exact IL emission of the stub (generic methods, by-ref returns: refuse handoff for those with a warning if `calli`
  can't express them, and say so in the log).
- Thread safety: the existing locks (`NativeDetours`, `Routed`) cover the new state.
