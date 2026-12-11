using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// Lets a feature's settings be edited while the feature is off. JALib's <c>Feature.OnGUI0</c> and AdofaiTweaks'
/// <c>TweakRunner.OnGUI</c> first read their enabled flag for the fold arrow and last for the gate before the settings body,
/// with the switch and its change check in between (four reads in AdofaiTweaks, five in JALib). The first and the last read become <c>true</c>, so the arrow and the body
/// show; the switch and what it turns on are untouched.
/// </summary>
internal static class SettingsWhileOff
{
    static readonly (string Type, string Method, string Getter)[] Targets =
    {
        ("JALib.Core.Feature", "OnGUI0", "Enabled"),
        ("AdofaiTweaks.Core.TweakRunner", "OnGUI", "IsEnabled"),
    };

    /// <summary>Patches each target whose mod is loaded; a target whose code has a different shape is left alone.</summary>
    public static void Install(Harmony h, ILog log)
    {
        foreach (var (typeName, method, getter) in Targets)
        {
            var type = AccessTools.TypeByName(typeName);
            var target = type == null ? null : AccessTools.DeclaredMethod(type, method);
            if (target == null) continue;
            try { h.Patch(target, transpiler: new HarmonyMethod(typeof(SettingsWhileOff), nameof(Transpile))); }
            catch (Exception e) { log.Error($"menu: could not let {typeName} show its settings while off", e); }
        }
    }

    static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code, MethodBase original)
        => Rewrite(code.ToList(), Targets.First(t => t.Type == original.DeclaringType!.FullName).Getter);

    internal static List<CodeInstruction> Rewrite(List<CodeInstruction> list, string getter)
    {
        var reads = Reads(list, getter);
        if (reads.Count < 3) return list; // not the shape this was written for: draw as the mod does
        foreach (var i in new[] { reads[^1], reads[0] }) // the later one first, so the earlier index stays put
        {
            list[i].opcode = OpCodes.Pop; // the instance the getter was called on
            list[i].operand = null;
            list.Insert(i + 1, new CodeInstruction(OpCodes.Ldc_I4_1));
        }
        return list;
    }

    /// <summary>Indexes of the calls to the property getter named <paramref name="getter"/> (get_Enabled, get_IsEnabled).</summary>
    internal static List<int> Reads(IReadOnlyList<CodeInstruction> list, string getter)
    {
        var name = "get_" + getter;
        var r = new List<int>();
        for (int i = 0; i < list.Count; i++)
            if ((list[i].opcode == OpCodes.Call || list[i].opcode == OpCodes.Callvirt) && list[i].operand is MethodInfo m && m.Name == name && m.ReturnType == typeof(bool))
                r.Add(i);
        return r;
    }
}
