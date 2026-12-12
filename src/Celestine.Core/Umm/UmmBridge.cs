using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using Mono.Cecil;
using MonoMod.RuntimeDetour;

namespace Celestine;

/// <summary>
/// Where rewritten UMM mod assemblies and 0Harmony_UMM send their Harmony calls, so every method entry has exactly one
/// detour runtime: Celestine's MonoMod/HarmonyX. 0Harmony_UMM's patch record stays the one registry for UMM-side
/// patches; for a method HarmonyX owns it is mirrored onto HarmonyX per (owner, kind), transpilers through
/// <see cref="TranspilerBridge"/>. A method claimed natively (JALib's [JAPatch] targets) keeps 0Harmony_UMM's own
/// table, detoured through <see cref="DetourNative"/> on the same MonoMod. Public: mods and 0Harmony_UMM bind to it
/// by name. Ported from UMMBridge (MIT, (c) 2026 HitMargin), Bridge and AssemblyInterceptor.ClaimJALibPatchTargets.
/// </summary>
public static class UmmBridge
{
    // ── Ownership ───────────────────────────────────────────────────────

    /// <summary>
    /// Which runtime owns each patched method entry: true = 0Harmony_UMM wrote a native detour, false = HarmonyX.
    /// The only input to the routing decision.
    /// </summary>
    static readonly ConcurrentDictionary<MethodBase, bool> PatchedMethods = new();

    /// <summary>Routing diagnostics, one line per patch job: <c>CELESTINE_UMM_VERBOSE=1</c>.</summary>
    static readonly bool Verbose = TranspilerBridge.ReadSetting("CELESTINE_UMM_VERBOSE", false);

    internal static void Trace(string message)
    {
        if (Verbose) ModAssemblies.Log.Info("[umm-bridge] " + message);
    }

    internal static void Warn(string message) => ModAssemblies.Log.Warn("[umm-bridge] " + message);

    internal static string Describe(MethodBase? method) => method == null ? "<null>" : $"{method.DeclaringType?.Name}.{method.Name}";

    /// <summary>
    /// <see cref="RouteConflictUpdateWrapper"/> and <see cref="RoutesToHarmonyX"/> flip a method to HarmonyX outside
    /// <see cref="NativeDetours"/>: their check reads HarmonyX's table (its lock comes before NativeDetours), so that lock
    /// can't make check and flip one step. Safe all the same: the hook decides by NativeDetours before ownership, and
    /// <see cref="TryDetourNative"/> checks ownership under that lock, so a racing native detour is either written
    /// first (then handed off at HarmonyX's coming update) or refused after the flip (DetourNative decides again).
    /// </summary>
    static void SetOwnership(MethodBase original, bool native)
    {
        PatchedMethods[original] = native;
        Trace($"own {Describe(original)}=(native:{native})");
    }

    internal static bool IsNativeOwned(MethodBase original) => PatchedMethods.TryGetValue(original, out var native) && native;

    /// <summary>
    /// A JALib native detour onto an entry HarmonyX owned, handed to HarmonyX (<see cref="JALibBody"/>): the
    /// replacement runs as the method's body. Also marked native, so 0Harmony_UMM builds and detours as for any
    /// native method, and <see cref="DetourNative"/> writes the slot instead of the entry. Locked on
    /// <see cref="NativeDetours"/>, not <see cref="Routed"/>: <see cref="OnHarmonyXUpdate"/> reads it inside HarmonyX's
    /// lock, which <see cref="HandOff"/> takes while holding Routed.
    /// </summary>
    static readonly HashSet<MethodBase> HandedOff = new();

    internal static bool IsHandedOff(MethodBase m)
    {
        lock (NativeDetours) return HandedOff.Contains(m);
    }

    /// <summary>True when HarmonyX has any patch on the method, so a native detour there would trample it.</summary>
    static bool HasHarmonyXPatches(MethodBase original)
    {
        if (PatchedMethods.TryGetValue(original, out var native) && !native) return true;
        try { return HarmonyXPatched(original); }
        catch
        {
            return true; // cannot read the table: assume a detour exists rather than risk a second one
        }
    }

    /// <summary>Any HarmonyX patch of any kind, ILManipulators included: each one detours the entry. Throws when the table can't be read.</summary>
    static bool HarmonyXPatched(MethodBase original)
    {
        var info = Harmony.GetPatchInfo(original);
        return info != null && info.Prefixes.Count + info.Postfixes.Count + info.Transpilers.Count + info.Finalizers.Count + info.ILManipulators.Count > 0;
    }

    /// <summary>
    /// Marks a method native before anything patched it, so every UMM mod patch that arrives later joins
    /// 0Harmony_UMM's table. Never takes an entry HarmonyX already owns.
    /// </summary>
    internal static bool ClaimNative(MethodBase method)
    {
        JALibBody.Install();
        if (HasHarmonyXPatches(method))
        {
            Warn($"claim: HarmonyX already owns \"{Describe(method)}\", left on HarmonyX");
            return false;
        }
        if (!PatchedMethods.TryAdd(method, true)) Trace($"ownership of {Describe(method)} already set");
        return IsNativeOwned(method);
    }

    // ── Native detours (0Harmony_UMM's PatchTools.DetourMethod / AccessTools.Identifiable) ──

    /// <summary>Each native detour with the replacement it jumps to, kept for a later handoff (<see cref="OnHarmonyXUpdate"/>).</summary>
    static readonly Dictionary<MethodBase, (NativeDetour Detour, MethodBase Replacement)> NativeDetours = new();

    /// <summary>
    /// The whole body of 0Harmony_UMM's <c>PatchTools.DetourMethod(method, replacement)</c>, which every native detour
    /// goes through, including ones that bypass Harmony.Patch and UpdateWrapper (JALib). Drops the previous detour on
    /// the method and points its entry at the replacement, written by Celestine's MonoMod.RuntimeDetour (which
    /// <see cref="Patching.Init"/> set up, arm64 included).
    /// </summary>
    public static void DetourNative(MethodBase original, MethodBase replacement)
    {
        if (original == null) throw new ArgumentNullException(nameof(original));
        JALibBody.Install();
        while (true)
        {
            if (!AllowNativeDetour(original, replacement)) return; // a handed-off method is native-owned: allowed
            if (TryDetourNative(original, replacement)) return;
            // OnHarmonyXUpdate released the claim since AllowNativeDetour: HarmonyX patched it, decide again (gap 1).
        }
    }

    /// <summary>False, changing nothing: the method is no longer native-owned (its claim was released).</summary>
    static bool TryDetourNative(MethodBase original, MethodBase replacement)
    {
        // ponytail: a raw jump like Harmony's own detour, so a HarmonyX ILHook on the same method would be trampled;
        // AllowNativeDetour and OnHarmonyXUpdate hand that case to HarmonyX instead. A RuntimeDetour Detour would join HarmonyX's chain.
        lock (NativeDetours)
        {
            // Handed off: the entry is HarmonyX's, the replacement goes in the body's slot (throws, changing nothing, if it doesn't fit).
            // Checked under the lock: OnHarmonyXUpdate may have handed it off since AllowNativeDetour.
            if (HandedOff.Contains(original))
            {
                JALibBody.SetSlot(original, (MethodInfo)replacement);
                Trace($"slot of {Describe(original)} now {Describe(replacement)}");
                return true;
            }
            // The hook releases claims under this lock, so this answer holds until the detour is written.
            if (!IsNativeOwned(original)) return false;
            if (NativeDetours.TryGetValue(original, out var previous)) previous.Detour.Dispose();
            NativeDetours[original] = (new NativeDetour(original, replacement), replacement);
            Trace($"native detour on {Describe(original)}");
            return true;
        }
    }

    /// <summary>
    /// The whole body of 0Harmony_UMM's <c>AccessTools.Identifiable(method)</c>: the instance the detour engine pinned
    /// for the method (now RuntimeDetour's), without its ReflectedType, so a method looked up through a derived type
    /// keys the same patch state. Also creates a DynamicMethod's runtime handle: UpdatePatchInfo reads
    /// <c>replacement.MethodHandle.GetFunctionPointer()</c> next, and on Mono a never-created DynamicMethod has a zero
    /// handle there and the runtime segfaults (a refused native detour never created it).
    /// </summary>
    public static MethodInfo Identifiable(MethodInfo method)
    {
        var id = method.GetIdentifiable() as MethodInfo ?? method;
        return id.DeclaringType is { } type && id.ReflectedType != type
            ? MethodBase.GetMethodFromHandle(id.MethodHandle, type.TypeHandle) as MethodInfo ?? id
            : id;
    }

    /// <summary>
    /// False to skip a native detour on an entry HarmonyX owns (handed off to HarmonyX when it can be); otherwise
    /// records native ownership.
    /// </summary>
    static bool AllowNativeDetour(MethodBase original, MethodBase replacement)
    {
        if (IsNativeOwned(original)) return true;
        if (HasHarmonyXPatches(original))
        {
            var refusal = replacement is MethodInfo ? JALibBody.RefusalOf(original) : "not a method";
            var whyNot = refusal ?? HandOff(original, (MethodInfo)replacement);
            if (whyNot == null) return false;
            // A routed method's UMM patches are applied from 0Harmony_UMM's registry by SyncRouted, so JALib's
            // Unpatch rebuilding it natively loses nothing. Only JALib's own patch types have no HarmonyX form.
            if (refusal != null && IsRouted(original)) Trace($"native detour skipped: {Describe(original)} is routed to HarmonyX ({refusal}, caller [{GetCaller().Name}])");
            else Warn($"native detour refused: HarmonyX owns \"{Describe(original)}\" and it can't be handed over ({whyNot}) (caller [{GetCaller().Name}]), that patch was NOT applied");
            return false;
        }
        SetOwnership(original, true);
        return true;
    }

    /// <summary>
    /// Gap 1: JALib's native detour onto an entry HarmonyX owns. The replacement goes in <see cref="JALibBody"/>'s
    /// slot and its transpiler becomes the method's body, under every HarmonyX patch; the UMM patches the bridge
    /// mirrored onto HarmonyX leave it (0Harmony_UMM's replacement already contains them). Null: handed off. Otherwise
    /// why not, nothing applied (the slot may be set, unused).
    /// </summary>
    static string? HandOff(MethodBase original, MethodInfo replacement)
    {
        lock (Routed)
        {
            // Two detours racing here: the second only swaps the slot.
            if (IsHandedOff(original))
            {
                JALibBody.SetSlot(original, replacement);
                return null;
            }
            try { JALibBody.SetSlot(original, replacement); }
            catch (Exception ex) { return Why(ex); }
            // Marked before the body goes on, so every HarmonyX update from here (this rebuild, the mirrors' unpatches,
            // another thread's patch) sees a handed-off method: the hook puts a removed body back and reports clashes.
            lock (NativeDetours)
            {
                HandedOff.Add(original);
                SetOwnership(original, true);
            }
            try { JALibBody.Apply(original); }
            catch (Exception ex)
            {
                lock (NativeDetours)
                {
                    HandedOff.Remove(original);
                    SetOwnership(original, false);
                }
                // A failed HarmonyX Patch keeps the transpiler in its record, so the next rebuild would apply it.
                try
                {
                    if (JALibBody.IsApplied(original)) new Harmony(JALibBody.Owner).Unpatch(original, HarmonyPatchType.Transpiler, JALibBody.Owner);
                }
                catch (Exception undo)
                {
                    Warn($"handoff of \"{Describe(original)}\": could not take the body back off HarmonyX ({Why(undo)})");
                }
                return Why(ex);
            }
            ModAssemblies.Log.Info($"[umm-bridge] handed \"{Describe(original)}\" to HarmonyX: JALib's replacement runs as its body");
            if (Routed.TryGetValue(original, out var mirrors))
            {
                // By method, as in SyncRouted: another mod's HarmonyX patch may share the owner id and kind. Until the
                // last one is off, a mirrored UMM patch runs twice.
                foreach (var group in mirrors)
                foreach (var m in group.Value)
                {
                    try { new Harmony(group.Key.Owner).Unpatch(original, m); }
                    catch (Exception ex)
                    {
                        // HarmonyX dropped it from its record before the rebuild threw: gone at the method's next rebuild.
                        Warn($"handoff of \"{Describe(original)}\": HarmonyX could not rebuild without the mirrored UMM patch {m.DeclaringType?.Name}.{m.Name} of [{group.Key.Owner}] " +
                             $"({Why(ex)}); it runs twice until HarmonyX next rebuilds the method");
                    }
                }
                Routed.Remove(original);
            }
            RoutedReplacement.Remove(original);
            return null;
        }
    }

    /// <summary>The innermost exception, as a log line names it: Harmony wraps a patch's own error in its own.</summary>
    static string Why(Exception e)
    {
        var b = e.GetBaseException();
        return $"{b.GetType().Name}: {b.Message}";
    }

    /// <summary>
    /// Hooked onto HarmonyX's <c>PatchFunctions.UpdateWrapper(original, patchInfo)</c> by <see cref="JALibBody.Install"/>:
    /// HarmonyX is about to rebuild <paramref name="original"/> from its record (any Patch or Unpatch, patchInfo already
    /// changed). Gap 2: a method JALib detoured natively is handed off, the body transpiler joining this rebuild; if the
    /// rebuild throws, the native detour comes back and the clash is reported. A handed-off method gets its body back if
    /// another patcher removed it. A method claimed for JALib but not detoured yet goes to HarmonyX (JALib's detour then
    /// hands off, gap 1). Runs inside HarmonyX's lock, so never takes <see cref="Routed"/>. Lock order:
    /// Routed, HarmonyX's PatchProcessor lock, <see cref="NativeDetours"/>, JALibBody's gate.
    /// </summary>
    internal static MethodInfo OnHarmonyXUpdate(Func<MethodBase, PatchInfo, MethodInfo> orig, MethodBase original, PatchInfo patchInfo)
    {
        lock (NativeDetours)
        {
            // Handed off first: such a method is also native-owned, with no native detour.
            var native = default((NativeDetour Detour, MethodBase Replacement));
            var handing = false;
            string? refused = null;
            if (HandedOff.Contains(original))
            {
                if (!JALibBody.IsIn(patchInfo))
                {
                    try
                    {
                        JALibBody.AddTo(patchInfo);
                        ModAssemblies.Log.Info($"[umm-bridge] put JALib's body back on \"{Describe(original)}\" (another patcher removed it)");
                    }
                    catch (Exception ex)
                    {
                        Warn($"could not put JALib's body back on \"{Describe(original)}\" ({ex.GetType().Name}: {ex.Message}): JALib's patch there is not active");
                    }
                }
            }
            else if (NativeDetours.TryGetValue(original, out native)) handing = (refused = HandOffNative(original, patchInfo, native)) == null;
            else if (IsNativeOwned(original))
            {
                // Released, not handed off: there is no replacement yet, and a slot pointing at the original's entry
                // would lead back into HarmonyX's wrapper.
                SetOwnership(original, false);
                Trace($"claim on {Describe(original)} released: HarmonyX patches it before JALib detoured it");
            }

            MethodInfo result;
            try { result = orig(original, patchInfo); }
            catch (Exception ex) when (handing)
            {
                RollBack(original, patchInfo, native.Replacement, ex);
                throw;
            }
            if (refused != null)
            {
                // HarmonyX's detour is now written over the native one, which is dropped, not disposed (Dispose would put
                // the original's code back over HarmonyX's jump). The entry is HarmonyX's: later updates leave it alone.
                NativeDetours.Remove(original);
                SetOwnership(original, false);
                Warn($"HarmonyX patches \"{Describe(original)}\", which JALib detoured natively and can't hand over ({refused}): JALib's patch there is overwritten");
            }
            if (handing) ModAssemblies.Log.Info($"[umm-bridge] handed \"{Describe(original)}\" to HarmonyX: JALib's replacement runs as its body");
            if (HandedOff.Contains(original)) ReportClashes(original, patchInfo.transpilers.Concat(patchInfo.ilmanipulators));
            return result;
        }
    }

    /// <summary>Gap 2, under <see cref="NativeDetours"/>: body transpiler and slot set, native detour gone. Null: handed off; otherwise why not, nothing changed.</summary>
    static string? HandOffNative(MethodBase original, PatchInfo patchInfo, (NativeDetour Detour, MethodBase Replacement) native)
    {
        if (native.Replacement is not MethodInfo body) return "not a method";
        if (JALibBody.RefusalOf(original) is { } refusal) return refusal;
        try { JALibBody.AddTo(patchInfo); }
        catch (Exception ex) { return Why(ex); }
        try { JALibBody.SetSlot(original, body); }
        catch (Exception ex)
        {
            patchInfo.RemoveTranspiler(JALibBody.Owner);
            return Why(ex);
        }
        native.Detour.Dispose();
        NativeDetours.Remove(original);
        HandedOff.Add(original);
        return null;
    }

    /// <summary>Under <see cref="NativeDetours"/>: per method whose gap 2 handoff rolled back, the HarmonyX patches its record held then.</summary>
    static readonly Dictionary<MethodBase, Patch[]> RolledBack = new();

    /// <summary>
    /// Gap 2's rebuild threw: the native detour comes back with the same replacement. HarmonyX keeps the failing patch in
    /// its record, so every later update of the method fails and rolls back again (JALib's detour stays); only a patch
    /// that wasn't there at the last rollback, the one this update brought, is warned about and blamed.
    /// </summary>
    static void RollBack(MethodBase original, PatchInfo patchInfo, MethodBase replacement, Exception failure)
    {
        patchInfo.RemoveTranspiler(JALibBody.Owner);
        HandedOff.Remove(original);
        var patches = patchInfo.prefixes.Concat(patchInfo.postfixes).Concat(patchInfo.transpilers).Concat(patchInfo.finalizers).Concat(patchInfo.ilmanipulators).ToArray();
        var first = !RolledBack.TryGetValue(original, out var seen);
        var newest = patches.LastOrDefault(p => first || !seen.Contains(p));
        RolledBack[original] = patches;
        try { NativeDetours[original] = (new NativeDetour(original, replacement), replacement); }
        catch (Exception redetour)
        {
            // Left as if JALib had claimed it but not detoured yet: native-owned, no detour, no body. The next HarmonyX
            // update releases the claim; JALib's next detour writes a native one.
            Warn($"handoff of \"{Describe(original)}\" to HarmonyX failed ({Why(failure)}), and JALib's native detour could not be restored ({Why(redetour)}): " +
                 "JALib's patch there is not active, that HarmonyX patch is NOT applied");
            if (newest != null) ReportConflict(original, JALibSide(original, replacement), newest);
            return;
        }
        if (newest == null) return;
        Warn($"handoff of \"{Describe(original)}\" to HarmonyX failed ({Why(failure)}); JALib's native detour is back, " +
             $"{newest.PatchMethod.DeclaringType?.FullName ?? newest.owner}'s HarmonyX patch is NOT applied");
        ReportConflict(original, JALibSide(original, replacement), newest);
    }

    /// <summary>Under <see cref="NativeDetours"/>: (method, patch method) pairs already reported by <see cref="ReportClashes"/>.</summary>
    static readonly HashSet<(MethodBase, MethodInfo)> ReportedClashes = new();

    /// <summary>
    /// A HarmonyX transpiler or ILManipulator on a handed-off method rewrites IL that JALib's replacement has already
    /// replaced: it can't take effect. Logged and reported as a conflict once per (method, patch method).
    /// </summary>
    static void ReportClashes(MethodBase original, IEnumerable<Patch> rewrites)
    {
        foreach (var p in rewrites)
        {
            // A bridged UMM transpiler is a mirror on its way out (HandOff): 0Harmony_UMM's replacement already runs it.
            if (p.owner == JALibBody.Owner || TranspilerBridge.IsWrapper(p.PatchMethod) || !ReportedClashes.Add((original, p.PatchMethod))) continue;
            var ja = JALibSide(original, JALibBody.ReplacementOf(original));
            Warn($"{p.PatchMethod.DeclaringType?.FullName ?? p.owner} rewrites \"{Describe(original)}\", which {ja ?? "JALib"} also replaces; its rewrite is not active");
            ReportConflict(original, ja, p);
        }
    }

    /// <summary>
    /// Every clash becomes a conflict. Only names cross here: this runs inside HarmonyX's lock, and the mod lookup
    /// (every mod assembly, an unlocked cache) waits for Diagnosis.Pump. A JALib side no mod declares is "JALib";
    /// the other side falls back to its assembly, else its Harmony id. Never throws: HarmonyX has already applied the
    /// patch, and a throw here would fail its Patch call.
    /// </summary>
    static void ReportConflict(MethodBase original, string? ja, Patch other)
    {
        try
        {
            var type = other.PatchMethod.DeclaringType;
            ModErrors.Conflict(ja, "JALib", type?.FullName, type?.Assembly.GetName().Name ?? other.owner, original);
        }
        catch { }
    }

    /// <summary>[JAPatch] declaring type name per claimed method (<see cref="ClaimJALibPatchTargets"/>): the mod's assembly isn't loaded at claim time.</summary>
    static readonly ConcurrentDictionary<MethodBase, string> ClaimedBy = new();

    /// <summary>Full name of the JALib mod's type that patches <paramref name="original"/>: its [JAPatch] class, else the replacement's (a DynamicMethod has none).</summary>
    static string? JALibSide(MethodBase original, MethodBase? replacement)
        => ClaimedBy.TryGetValue(original, out var name) ? name : replacement?.DeclaringType?.FullName;

    // ── Routing (0Harmony_UMM's PatchFunctions.UpdateWrapper / HarmonySharedState.UpdatePatchInfo) ──

    /// <summary>
    /// Runs first in 0Harmony_UMM's <c>PatchFunctions.UpdateWrapper(original, patchInfo)</c> (patchInfo is a
    /// <c>HarmonyLib.PatchInfo</c>). Non-null: the method's entry belongs to HarmonyX, which now carries
    /// 0Harmony_UMM's record (<see cref="SyncRouted"/>), and UpdateWrapper returns this as the replacement without
    /// writing a detour. Null: UpdateWrapper carries on with its own body and detours natively.
    /// </summary>
    public static MethodInfo? RouteConflictUpdateWrapper(MethodBase original, object patchInfo)
    {
        if (original == null || patchInfo == null || !RoutesToHarmonyX(original)) return null;
        SetOwnership(original, false);
        return SyncRouted(original, patchInfo) ?? original as MethodInfo;
    }

    /// <summary>
    /// Runs first in 0Harmony_UMM's <c>HarmonySharedState.UpdatePatchInfo(original, replacement, patchInfo)</c>, where
    /// every change to its registry lands, before its <c>VersionCount++</c> and before Harmony stores the record;
    /// patchInfo (a <c>HarmonyLib.PatchInfo</c>) is already the new record. That includes JALib's Unpatch, which uses
    /// its own copy of UpdateWrapper: JALib's (original, patchInfo) reverse-patch copy keeps this call; its
    /// (original, replacement) copy does not. Keeps HarmonyX in step for a method whose entry HarmonyX owns.
    /// </summary>
    public static void OnPatchInfoUpdated(MethodBase original, object patchInfo)
    {
        if (original == null || patchInfo == null || IsNativeOwned(original) || !HasHarmonyXPatches(original)) return;
        SyncRouted(original, patchInfo);
    }

    /// <summary>
    /// True when this patch job must not write a native detour: a UMM mod's patch on an entry not claimed natively
    /// (with the transpiler bridge on), or an entry HarmonyX already owns.
    /// </summary>
    static bool RoutesToHarmonyX(MethodBase original)
    {
        var caller = GetCaller(); // one stack walk answers "a UMM mod?" and "which one?"

        if (TranspilerBridge.Enabled && !IsNativeOwned(original) && caller.IsMod)
        {
            Trace($"bridged {Describe(original)} to HarmonyX (caller [{caller.Name}])");
            return true;
        }

        if (PatchedMethods.TryGetValue(original, out var native))
        {
            Trace($"tracked {Describe(original)} native={native} (caller [{caller.Name}])");
            return !native;
        }

        // HarmonyX patches made outside the bridge (Celestine mods). Not cached: any assembly may add a patch at any
        // time, and a stale "clean" answer lets a native detour land on top of a HarmonyX one.
        try
        {
            if (HarmonyXPatched(original))
            {
                Trace($"HarmonyX owns {Describe(original)}, no native detour (caller [{caller.Name}])");
                SetOwnership(original, false);
                return true;
            }
        }
        catch (Exception ex)
        {
            Warn($"GetPatchInfo failed for \"{Describe(original)}\": {ex.Message}; assuming HarmonyX owns the method entry");
            return true;
        }

        Trace($"no conflict for {Describe(original)} (caller [{caller.Name}])");
        return false;
    }

    readonly struct Caller(bool isMod, string name)
    {
        public readonly bool IsMod = isMod;
        public readonly string Name = name;
    }

    /// <summary>
    /// The nearest stack frame outside Harmony, Celestine and corlib (reflection's Invoke frames: ProxyPatch reaches
    /// 0Harmony_UMM's Patch through one): who is patching, and whether it's a UMM mod assembly.
    /// </summary>
    static Caller GetCaller()
    {
        try
        {
            var corlib = typeof(object).Assembly;
            var stack = new StackTrace(false);
            for (var i = 0; i < stack.FrameCount; i++)
            {
                var assembly = stack.GetFrame(i)?.GetMethod()?.DeclaringType?.Assembly;
                if (assembly == null || assembly == corlib) continue;
                var name = assembly.GetName().Name;
                if (name is "0Harmony_UMM" or "0Harmony" or "Celestine.Core") continue;
                return new Caller(ModAssemblies.IsMod(assembly), name ?? "?");
            }
        }
        catch { }
        return new Caller(false, "?");
    }

    static readonly HarmonyPatchType[] RoutedKinds = { HarmonyPatchType.Prefix, HarmonyPatchType.Postfix, HarmonyPatchType.Transpiler, HarmonyPatchType.Finalizer };
    static readonly string[] RoutedLists = { "prefixes", "postfixes", "transpilers", "finalizers" };

    /// <summary>Harmony 2.4's infix lists: no HarmonyX form, so on a routed method they are reported, not applied.</summary>
    static readonly string[] InfixLists = { "innerprefixes", "innerpostfixes" };

    /// <summary>What the bridge itself put on HarmonyX, per method and (owner, kind): sync touches only these, never a Celestine mod's.</summary>
    static readonly Dictionary<MethodBase, Dictionary<(string Owner, HarmonyPatchType Kind), MethodInfo[]>> Routed = new();
    static readonly Dictionary<MethodBase, MethodInfo> RoutedReplacement = new();
    static readonly HashSet<string> ReportedRouteFailures = new();

    static bool IsRouted(MethodBase original)
    {
        lock (Routed) return Routed.ContainsKey(original);
    }

    /// <summary>
    /// Makes HarmonyX's patches on <paramref name="original"/> match 0Harmony_UMM's PatchInfo: each patch under its
    /// real owner id, so HarmonyBefore/After, owner queries and Unpatch by id work on either side, and transpilers
    /// through <see cref="TranspilerBridge"/>. Only (owner, kind) groups that changed are re-applied; one that
    /// disappeared is unpatched. Returns the latest HarmonyX replacement, or null when there is none.
    /// </summary>
    static MethodInfo? SyncRouted(MethodBase original, object patchInfo)
    {
        lock (Routed)
        {
            var want = DesiredPatches(original, patchInfo);
            if (want == null) return null;
            if (!Routed.TryGetValue(original, out var have)) Routed[original] = have = new();

            foreach (var key in ChangedGroups(want, have))
            {
                var hx = new Harmony(key.Owner);
                var applied = new List<MethodInfo>();
                try
                {
                    if (have.TryGetValue(key, out var old))
                    {
                        Trace($"unrouting {old.Length} {key.Kind}(es) of [{key.Owner}] on {Describe(original)}");
                        // By method, not (kind, owner): another mod's HarmonyX patch may share the owner id and kind.
                        foreach (var m in old) hx.Unpatch(original, m);
                        have.Remove(key);
                    }
                    if (!want.TryGetValue(key, out var patches)) continue;

                    // A HarmonyX PatchProcessor holds one patch per kind (Add* replaces), so each patch gets its own.
                    foreach (var hm in patches)
                    {
                        var proc = hx.CreateProcessor(original);
                        switch (key.Kind)
                        {
                            case HarmonyPatchType.Prefix: proc.AddPrefix(hm); break;
                            case HarmonyPatchType.Postfix: proc.AddPostfix(hm); break;
                            case HarmonyPatchType.Transpiler: proc.AddTranspiler(hm); break;
                            default: proc.AddFinalizer(hm); break;
                        }
                        var replacement = proc.Patch();
                        applied.Add(hm.method);
                        if (replacement != null) RoutedReplacement[original] = replacement;
                    }
                    Trace($"routed {applied.Count} {key.Kind}(es) of [{key.Owner}] on {Describe(original)} to HarmonyX");
                }
                catch (Exception ex)
                {
                    ReportRouteFailure($"a {key.Kind} of [{key.Owner}] on \"{Describe(original)}\" could not be applied on HarmonyX " +
                                       $"({ex.GetType().Name}: {ex.Message}); it and the ones after it are NOT active");
                }
                finally
                {
                    // Exactly what is on HarmonyX now, so the next sync diffs against the truth.
                    if (applied.Count > 0) have[key] = applied.ToArray();
                }
            }

            return RoutedReplacement.TryGetValue(original, out var latest) ? latest : null;
        }
    }

    /// <summary>
    /// 0Harmony_UMM's PatchInfo as HarmonyX patch groups, in registry order. Null when the PatchInfo cannot be read
    /// (0Harmony_UMM changed shape): HarmonyX is then left as it is rather than emptied.
    /// </summary>
    static Dictionary<(string Owner, HarmonyPatchType Kind), List<HarmonyMethod>>? DesiredPatches(MethodBase original, object patchInfo)
    {
        var piType = patchInfo.GetType();
        var lists = RoutedLists.Select(name => FieldOf(piType, name)?.GetValue(patchInfo) as Array).ToArray();
        if (lists.All(list => list == null))
        {
            ReportRouteFailure($"no patch lists on '{piType.FullName}' for \"{Describe(original)}\"; HarmonyX left unchanged");
            return null;
        }

        foreach (var name in InfixLists)
            if (FieldOf(piType, name)?.GetValue(patchInfo) is Array { Length: > 0 })
                ReportRouteFailure($"{name} of \"{Describe(original)}\" have no HarmonyX form; they are NOT active");

        var want = new Dictionary<(string Owner, HarmonyPatchType Kind), List<HarmonyMethod>>();
        for (var k = 0; k < RoutedKinds.Length; k++)
        {
            if (lists[k] is not { } list) continue;
            foreach (var patch in list)
            {
                var hm = PatchToHx(patch);
                if (hm == null)
                {
                    ReportRouteFailure($"could not read a {RoutedKinds[k]} of \"{Describe(original)}\"; that patch is NOT active");
                    continue;
                }
                if (RoutedKinds[k] == HarmonyPatchType.Transpiler)
                {
                    if (!TranspilerBridge.TryWrap(hm, out var wrapped, out var error))
                    {
                        ReportRouteFailure($"transpiler '{hm.method?.Name}' of \"{Describe(original)}\" could not be bridged ({error}); it does NOT run");
                        continue;
                    }
                    hm = wrapped!;
                }

                var owner = Read(patch, "owner") as string;
                var key = (string.IsNullOrEmpty(owner) ? "Celestine.UmmBridge.Unowned" : owner!, RoutedKinds[k]);
                if (!want.TryGetValue(key, out var group)) want[key] = group = new();
                group.Add(hm);
            }
        }
        return want;
    }

    /// <summary>(Owner, kind) groups whose patch methods differ between the two sides.</summary>
    static List<(string Owner, HarmonyPatchType Kind)> ChangedGroups(
        Dictionary<(string Owner, HarmonyPatchType Kind), List<HarmonyMethod>> want,
        Dictionary<(string Owner, HarmonyPatchType Kind), MethodInfo[]> have)
        => want.Keys.Union(have.Keys)
            .Where(key => !(want.TryGetValue(key, out var w) ? w.Select(hm => hm.method) : Enumerable.Empty<MethodInfo>())
                .SequenceEqual(have.TryGetValue(key, out var h) ? h : Enumerable.Empty<MethodInfo>()))
            .ToList();

    /// <summary>A routing problem repeats on every later sync of the method; say it once.</summary>
    static void ReportRouteFailure(string message)
    {
        lock (ReportedRouteFailures)
            if (!ReportedRouteFailures.Add(message)) return;
        Warn("route: " + message);
    }

    // Lookups into 0Harmony_UMM, cached per (type, name).
    static readonly ConcurrentDictionary<(Type Type, string Name), FieldInfo?> FieldCache = new();
    static readonly ConcurrentDictionary<(Type Type, string Name), PropertyInfo?> PropertyCache = new();
    const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static FieldInfo? FieldOf(Type type, string name) => FieldCache.GetOrAdd((type, name), key => key.Type.GetField(key.Name, InstanceAny));

    static PropertyInfo? PropertyOf(Type type, string name) => PropertyCache.GetOrAdd((type, name), key => key.Type.GetProperty(key.Name, InstanceAny));

    static object? Read(object? instance, string name) => instance == null ? null : FieldOf(instance.GetType(), name)?.GetValue(instance);

    /// <summary>
    /// A 0Harmony_UMM <c>Patch</c> as a HarmonyX HarmonyMethod, read by member name: the method, then priority,
    /// debug, before and after (the same CLR types on both sides).
    /// </summary>
    static HarmonyMethod? PatchToHx(object? patch)
    {
        if (patch == null) return null;
        var type = patch.GetType();
        if ((PropertyOf(type, "PatchMethod")?.GetValue(patch, null) ?? FieldOf(type, "patchMethod")?.GetValue(patch)) is not MethodInfo mi) return null;

        var hx = new HarmonyMethod(mi);
        if (Read(patch, "priority") is int priority) hx.priority = priority;
        if (Read(patch, "debug") is bool debug) hx.debug = debug;
        if (Read(patch, "before") is string[] before) hx.before = before;
        if (Read(patch, "after") is string[] after) hx.after = after;
        return hx;
    }

    // Harmony 2.4's Patches (what GetPatchInfo returns), not the PatchInfo record RoutedLists reads.
    static readonly string[] PatchesLists = { "Prefixes", "Postfixes", "Transpilers", "Finalizers", "InnerPrefixes", "InnerPostfixes" };

    /// <summary>
    /// Removes every patch in 0Harmony_UMM's registry whose patch method <paramref name="a"/> declares (a reload's
    /// teardown), by 0Harmony_UMM's own Unpatch: its UpdateWrapper then syncs the HarmonyX mirror, or rewrites the
    /// native detour of a natively claimed method. 0 when 0Harmony_UMM never loaded. Returns the count.
    /// </summary>
    internal static int UnpatchDeclaredIn(Assembly a)
    {
        var harmony = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "0Harmony_UMM")?.GetType("HarmonyLib.Harmony");
        if (harmony == null) return 0;
        var getInfo = harmony.GetMethod("GetPatchInfo", new[] { typeof(MethodBase) })!;
        var unpatch = harmony.GetMethod("Unpatch", new[] { typeof(MethodBase), typeof(MethodInfo) })!;
        var n = 0;
        foreach (var original in ((IEnumerable<MethodBase>)harmony.GetMethod("GetAllPatchedMethods", Type.EmptyTypes)!.Invoke(null, null)!).ToArray())
        {
            object? info;
            try { info = getInfo.Invoke(null, new object[] { original }); }
            catch (Exception e) { Warn($"unpatch: can't read the patches of \"{Describe(original)}\": {e.InnerException?.Message ?? e.Message}"); continue; }
            if (info == null) continue;
            foreach (var list in PatchesLists)
            {
                if (Member(info, list) is not System.Collections.IEnumerable patches) continue;
                foreach (var p in patches.Cast<object>().ToArray())
                {
                    try
                    {
                        // Harmony 2 keeps its records serialized and resolves PatchMethod to the first loaded module with the
                        // record's MVID, which can be an identical earlier copy: so the module's MVID says whose it is.
                        if (Member(p, "PatchMethod") is not MethodInfo m || m.Module.ModuleVersionId != a.ManifestModule.ModuleVersionId) continue;
                        var owner = Read(p, "owner") as string;
                        unpatch.Invoke(Activator.CreateInstance(harmony, string.IsNullOrEmpty(owner) ? "Celestine.UmmBridge.Unowned" : owner), new object[] { original, m });
                        n++;
                    }
                    // Each patch on its own: an unresolvable record (PatchMethod throws) or a failing re-patch stops only that one.
                    catch (Exception e) { Warn($"unpatch: a {list} entry of \"{Describe(original)}\" for {a.GetName().Name} failed: {e.InnerException?.Message ?? e.Message}"); }
                }
            }
        }
        return n;
    }

    /// <summary>
    /// Every patch method (with its list: "Transpilers", "Prefixes", ...) 0Harmony_UMM holds on the originals named
    /// <paramref name="type"/>.<paramref name="method"/>; empty when it never loaded. Diagnosis asks it for who patched a frame's method.
    /// </summary>
    internal static List<(string List, MethodInfo Method)> UmmPatchesOf(string type, string method)
    {
        var found = new List<(string, MethodInfo)>();
        var harmony = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "0Harmony_UMM")?.GetType("HarmonyLib.Harmony");
        if (harmony == null) return found;
        var getInfo = harmony.GetMethod("GetPatchInfo", new[] { typeof(MethodBase) })!;
        foreach (var original in ((IEnumerable<MethodBase>)harmony.GetMethod("GetAllPatchedMethods", Type.EmptyTypes)!.Invoke(null, null)!).ToArray())
        {
            if (original.Name != method || original.DeclaringType?.FullName != type) continue;
            try
            {
                if (getInfo.Invoke(null, new object[] { original }) is not { } info) continue;
                foreach (var list in PatchesLists)
                    if (Member(info, list) is System.Collections.IEnumerable patches)
                        foreach (var p in patches)
                            if (Member(p, "PatchMethod") is MethodInfo m) found.Add((list, m));
            }
            catch (Exception e) { Warn($"can't read the patches of \"{Describe(original)}\": {e.InnerException?.Message ?? e.Message}"); }
        }
        return found;
    }

    // A field or property, as 0Harmony_UMM's Patches and Patch have both.
    static object? Member(object o, string name)
    {
        var t = o.GetType();
        return FieldOf(t, name) is { } f ? f.GetValue(o) : PropertyOf(t, name)?.GetValue(o, null);
    }

    // ── ProxyPatch ──────────────────────────────────────────────────────

    static readonly ConcurrentDictionary<Type, MethodInfo?> UmmPatchMethods = new();

    /// <summary>
    /// Target of rewritten <c>Harmony.Patch(original, prefix, postfix, transpiler, finalizer)</c> calls in UMM mod
    /// assemblies (harmony and the HarmonyMethods are 0Harmony_UMM's). Fixes a cross-copy MethodBase, then patches
    /// through 0Harmony_UMM itself: one registry for every UMM patch, so Unpatch, UnpatchAll and owner queries see
    /// this one too. Routing to HarmonyX happens in its UpdateWrapper, as for PatchAll. Throws what Harmony throws, so
    /// the mod's Load sees a failed patch as it would under UMM.
    /// </summary>
    public static MethodInfo? ProxyPatch(object harmony, MethodBase original, object prefix, object postfix, object transpiler, object finalizer)
    {
        if (original != null && NeedsMethodRedirect(original, out var corrected))
        {
            ModAssemblies.Log.Info($"[umm-bridge] ProxyPatch: redirect {Describe(original)} to the game's copy of {corrected!.DeclaringType}");
            original = corrected;
        }

        var patch = UmmPatchMethods.GetOrAdd(harmony.GetType(), t =>
        {
            var hm = t.Assembly.GetType("HarmonyLib.HarmonyMethod");
            return hm == null ? null : t.GetMethod("Patch", new[] { typeof(MethodBase), hm, hm, hm, hm });
        });
        if (patch == null)
        {
            Warn($"ProxyPatch: 0Harmony_UMM Harmony.Patch(MethodBase, HarmonyMethod x4) not found for \"{Describe(original)}\"");
            return null;
        }
        try { return (MethodInfo?)patch.Invoke(harmony, new[] { original, prefix, postfix, transpiler, finalizer }); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// A mod's reference to a generic instantiation that resolved to a second copy of the type: Harmony detours on the
    /// wrong copy are silent no-ops. Only <c>PriorityQueue&lt;,&gt;.Enqueue</c> (scrController.sortedKeyQueue) is known.
    /// </summary>
    static bool NeedsMethodRedirect(MethodBase original, out MethodBase? corrected)
    {
        corrected = null;
        if (original.Name != "Enqueue" || original.DeclaringType?.Name != "PriorityQueue`2") return false;
        try
        {
            var gameType = AccessTools.TypeByName("scrController")?.GetField("sortedKeyQueue",
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.FieldType;
            if (gameType == null || original.DeclaringType == gameType) return false;
            corrected = AccessTools.Method(gameType, "Enqueue");
            return corrected != null;
        }
        catch { return false; }
    }

    // ── JALib claims ────────────────────────────────────────────────────

    /// <summary>
    /// Claims every game method a JALib mod targets with [JAPatch] for the native runtime, before any UMM mod loads.
    /// JALib boots after the other mods, so a bridged mod has usually put a HarmonyX patch on a shared method before
    /// JALib gets there, and the DetourMethod guard could then only refuse JALib's patch. Claiming the entry up front
    /// sends those earlier patches to the native table instead; JALib reads that table back and keeps them when it
    /// re-detours. Scans the mod folders registered with <see cref="ModAssemblies"/>.
    /// </summary>
    internal static void ClaimJALibPatchTargets()
    {
        var files = ModAssemblies.ModDirs().Where(Directory.Exists).SelectMany(d =>
        {
            try { return Directory.GetFiles(d, "*.dll", SearchOption.AllDirectories); }
            catch { return Array.Empty<string>(); }
        }).Distinct().ToList();

        // One index of the loaded types for the whole scan: TypeByName walks every type per lookup, and misses are
        // normal here (another game version's class, a mod not loaded yet).
        var types = new Lazy<Dictionary<string, Type>>(IndexLoadedTypes);
        var claimed = new HashSet<string>();
        foreach (var file in files)
        {
            try
            {
                // Decoding [JAPatch] resolves JALib for its PatchType enum; disposed per file so no handle stays open.
                using var resolver = ModAssemblies.CecilResolver(file);
                using var asm = AssemblyDefinition.ReadAssembly(file, new ReaderParameters { AssemblyResolver = resolver });
                if (asm.Name.Name != "JALib" && asm.MainModule.AssemblyReferences.All(r => r.Name != "JALib")) continue;

                foreach (var type in asm.MainModule.GetTypes())
                foreach (var method in type.Methods)
                foreach (var attr in method.CustomAttributes)
                {
                    if (attr.AttributeType.FullName != "JALib.Core.Patch.JAPatchAttribute") continue;
                    // [JAPatch(Type or string class, string method, PatchType, bool)]
                    var args = attr.ConstructorArguments;
                    if (args.Count < 2 || args[1].Value is not string methodName) continue;
                    var target = args[0].Value switch
                    {
                        TypeReference t => ResolveClaimType(t, types.Value),
                        string name => ResolveClaimType(name, types.Value),
                        _ => null,
                    };
                    if (target == null) continue;

                    // ponytail: claims every overload of that name (ArgumentTypes and GenericName ignored); an extra
                    // claim only moves that method's later mod patches to the native table.
                    // ".ctor" and ".cctor" as JALib's JAPatcher reads them: the instance constructors, the type initializer.
                    IEnumerable<MethodBase> candidates = methodName switch
                    {
                        ".ctor" => AccessTools.GetDeclaredConstructors(target, false),
                        ".cctor" => target.TypeInitializer is { } cctor ? new MethodBase[] { cctor } : Array.Empty<MethodBase>(),
                        _ => AccessTools.GetDeclaredMethods(target).Where(m => m.Name == methodName),
                    };
                    foreach (var m in candidates)
                    {
                        ClaimedBy[m] = type.FullName.Replace('/', '+');
                        if (ClaimNative(m))
                            claimed.Add(Describe(m));
                    }
                }
            }
            catch (BadImageFormatException) { } // a native library shipped next to a mod
            catch (Exception e) { Warn($"claim: could not read [JAPatch] targets from {Path.GetFileName(file)}: {e.Message}"); }
        }

        if (claimed.Count > 0) ModAssemblies.Log.Info($"[umm-bridge] claimed {claimed.Count} method(s) for JALib on 0Harmony_UMM: {string.Join(", ", claimed)}");
    }

    /// <summary>Every loaded type by full name, then by short name where that is free: TypeByName's two passes, done once.</summary>
    static Dictionary<string, Type> IndexLoadedTypes()
    {
        var all = new List<Type>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try { all.AddRange(assembly.GetTypes()); }
            catch (ReflectionTypeLoadException e) { all.AddRange(e.Types.Where(t => t != null)!); }
            catch { }
        }
        var index = new Dictionary<string, Type>();
        foreach (var type in all)
            if (type.FullName != null && !index.ContainsKey(type.FullName)) index[type.FullName] = type;
        foreach (var type in all)
            if (!index.ContainsKey(type.Name)) index[type.Name] = type;
        return index;
    }

    /// <summary>A [JAPatch] typeof() target; null when it is not loaded.</summary>
    internal static Type? ResolveClaimType(TypeReference type, Dictionary<string, Type> index)
    {
        if (type is GenericInstanceType generic)
        {
            var definition = ResolveClaimType(generic.ElementType, index);
            var arguments = generic.GenericArguments.Select(a => ResolveClaimType(a, index)).ToArray();
            if (definition == null || arguments.Any(a => a == null)) return null;
            try { return definition.MakeGenericType(arguments!); }
            catch (ArgumentException) { return null; }
        }
        return index.TryGetValue(type.FullName.Replace('/', '+'), out var found) ? found : null;
    }

    /// <summary>A [JAPatch] class-name target; null when it is not loaded.</summary>
    internal static Type? ResolveClaimType(string name, Dictionary<string, Type> index)
        => index.TryGetValue(name, out var found) ? found : name.Contains(',') ? Type.GetType(name, false) : null;
}
