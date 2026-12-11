using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Fixtures.UmmMod;

/// <summary>UMM-side Harmony 2.3.6 patches for UmmHarmonyTests. Each <c>Harmony.Patch</c> here is rewritten to UmmBridge.ProxyPatch.</summary>
public static class Patches
{
    public const string HxId = "celestine.tests.hx";

    public static void Prefix(string id, MethodBase target)
        => new Harmony(id).Patch(target, prefix: new HarmonyMethod(typeof(Patches), nameof(SkipWithUmm)));

    public static void PostfixBeforeHx(string id, MethodBase target)
        => new Harmony(id).Patch(target, postfix: new HarmonyMethod(typeof(Patches), nameof(AppendUmm)) { before = new[] { HxId } });

    public static void Transpile(string id, MethodBase target)
        => new Harmony(id).Patch(target, transpiler: new HarmonyMethod(typeof(Patches), nameof(BaseToTranspiled)));

    public static void BadPrefix(string id, MethodBase target)
        => new Harmony(id).Patch(target, prefix: new HarmonyMethod(typeof(Patches), nameof(NoSuchArgument)));

    // AdofaiTweaks runs every nested class of its patch holders through this; UMM's Harmony 2.3 skips one with no
    // [HarmonyPatch] (AT patches those itself, by game version). Null means skipped.
    public static List<MethodInfo>? ProcessUnannotated(string id) => new Harmony(id).CreateClassProcessor(typeof(Unannotated)).Patch();

    static class Unannotated
    {
        static void Prefix() { }
    }

    public static void Remove(string id) => new Harmony(id).UnpatchAll(id);

    public static string[] Owners(MethodBase target) => Harmony.GetPatchInfo(target)?.Owners.ToArray() ?? new string[0];

    // Harmony refuses it: the target has no parameter named nosuch.
    static void NoSuchArgument(int nosuch) { }

    static bool SkipWithUmm(ref string __result)
    {
        __result = "umm";
        return false;
    }

    // `before` set on the HarmonyMethod, not as [HarmonyBefore]: HarmonyX reads that attribute off the method by
    // itself, so only this form proves UmmBridge carries 0Harmony_UMM's record across.
    static void AppendUmm(ref string __result) => __result += "+umm";

    static IEnumerable<CodeInstruction> BaseToTranspiled(IEnumerable<CodeInstruction> instructions)
        => instructions.Select(i => i.opcode == OpCodes.Ldstr && (string)i.operand == "base" ? new CodeInstruction(OpCodes.Ldstr, "transpiled") : i);
}
