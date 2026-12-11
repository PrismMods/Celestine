using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// A mod's Harmony patches are the ones whose patch method its assembly declares (reload spec): owner ids can't say,
/// since mods pick their own, make several and can share one. Found by scanning the patched methods when asked.
/// </summary>
internal static class PatchOwners
{
    static readonly Harmony Remover = new("celestine.reload");

    /// <summary>Removes every patch <paramref name="a"/> declares, from 0Harmony_UMM (with its HarmonyX mirror) and from HarmonyX. Returns the count.</summary>
    internal static int Unpatch(Assembly a)
    {
        // UMM side first: its unpatch takes each patch's HarmonyX mirror along, so the bridge's record stays true.
        // Each removal on its own: one that throws (it re-runs the method's other transpilers) must not keep the rest in place.
        var n = 0;
        try { n = UmmBridge.UnpatchDeclaredIn(a); }
        catch (Exception e) { ModAssemblies.Log.Error($"unpatching {a.GetName().Name} in 0Harmony_UMM failed", e); }
        foreach (var original in Harmony.GetAllPatchedMethods().ToArray())
        {
            if (Harmony.GetPatchInfo(original) is not { } info) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Concat(info.ILManipulators).ToArray())
            {
                try
                {
                    if (p.PatchMethod.DeclaringType?.Assembly != a) continue;
                    Remover.Unpatch(original, p.PatchMethod); // by method: the id doesn't matter
                    n++;
                }
                catch (Exception e) { ModAssemblies.Log.Error($"unpatching {UmmBridge.Describe(original)} of {a.GetName().Name} failed", e); }
            }
        }
        return n;
    }
}
