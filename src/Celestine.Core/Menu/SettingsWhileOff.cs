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
/// <para>A feature may need what turning it on sets up (AdofaiTweaks' key viewer makes its first profile in OnEnable,
/// and its settings index into the profile list). If drawing an off feature's settings throws, the pass ends quietly
/// (ExitGUIException, which unwinds IMGUI's groups) and that feature's settings stay hidden while it is off.</para>
/// </summary>
internal static class SettingsWhileOff
{
    static readonly (string Type, string Method, string Getter)[] Targets =
    {
        ("JALib.Core.Feature", "OnGUI0", "Enabled"),
        ("AdofaiTweaks.Core.TweakRunner", "OnGUI", "IsEnabled"),
    };

    /// <summary>Patches each target whose mod is loaded; a target whose code has a different shape is left alone.</summary>
    static ILog? _log;
    static readonly HashSet<object> _drawingOff = new(), _needsOn = new();

    public static void Install(Harmony h, ILog log)
    {
        _log = log;
        var types = new UmmBridge.LoadedTypes(); // not TypeByName: it lists all 30,000 game types for each mod that isn't installed
        foreach (var (typeName, method, getter) in Targets)
        {
            var type = types.Find(typeName);
            var target = type == null ? null : AccessTools.DeclaredMethod(type, method);
            if (target == null) continue;
            try { h.Patch(target, transpiler: new HarmonyMethod(typeof(SettingsWhileOff), nameof(Transpile)), finalizer: new HarmonyMethod(typeof(SettingsWhileOff), nameof(Finalizer))); }
            catch (Exception e) { log.Error($"menu: could not let {typeName} show its settings while off", e); }
        }
    }

    static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> code, MethodBase original)
        => original.IsStatic ? code : Rewrite(code.ToList(), Targets.First(t => t.Type == original.DeclaringType!.FullName).Getter);

    /// <summary>The first read becomes <c>true</c>; the last, the gate, goes through <see cref="Gate"/>. For instance methods (<c>this</c> names the feature).</summary>
    internal static List<CodeInstruction> Rewrite(List<CodeInstruction> list, string getter)
    {
        var reads = Reads(list, getter);
        if (reads.Count < 3) return list; // not the shape this was written for: draw as the mod does
        int last = reads[^1], first = reads[0];
        list.Insert(last + 1, new CodeInstruction(OpCodes.Ldarg_0));
        list.Insert(last + 2, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SettingsWhileOff), nameof(Gate))));
        list[first].opcode = OpCodes.Pop; // the instance the getter was called on
        list[first].operand = null;
        list.Insert(first + 1, new CodeInstruction(OpCodes.Ldc_I4_1));
        return list;
    }

    /// <summary>The gate before the settings body: open while the feature is on, and while it is off unless its settings failed off.</summary>
    public static bool Gate(bool on, object feature)
    {
        if (on) return true;
        if (_needsOn.Contains(feature)) return false;
        _drawingOff.Add(feature);
        return true;
    }

    // What ends the pass. A lambda, so the tests (off Unity, where IMGUIModule doesn't load) can swap it.
    internal static Func<Exception> Abort = () => new UnityEngine.ExitGUIException();

    static Exception? Finalizer(Exception? __exception, object __instance)
    {
        if (!_drawingOff.Remove(__instance) || __exception == null || __exception.GetType().Name == "ExitGUIException") return __exception;
        _needsOn.Add(__instance);
        _log?.Info($"menu: {__instance.GetType().Name}'s settings need it on ({__exception.GetType().Name}); shown only while it is on");
        return Abort();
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
