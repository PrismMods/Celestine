using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// A JALib method handed to HarmonyX: HarmonyX owns the entry, and JALib's whole replacement (static, <c>this</c>
/// first, as 0Harmony_UMM builds it) runs as the method's body. The body is one transpiler under <see cref="Owner"/>
/// that calls through a per-method slot, so a JALib re-detour only rewrites the slot.
/// The slot holds a delegate, not a function pointer: HarmonyX 2.10.2's ILManipulator.WriteTo throws
/// NotSupportedException for any InlineSig operand (no calli from a transpiler), and MonoMod's GetLdftnPointer
/// refuses DynamicMethods (0Harmony_UMM's replacements are DynamicMethods).
/// </summary>
internal static class JALibBody
{
    internal const string Owner = "celestine.jalib-body";

    static readonly object Gate = new();
    static readonly Dictionary<MethodBase, int> Index = new();
    static readonly List<MethodInfo> Replacements = new(); // keeps each DynamicMethod alive while its slot is in use
    static readonly List<Type> DelegateTypes = new(); // one per slot: a replacement's shape never changes for its original
    static readonly HashSet<MethodBase> Warned = new();

    /// <summary>Read by the body's IL on every call. Grows by doubling: copied, then the new array published.</summary>
    internal static Delegate[] Slots = new Delegate[16];

    internal static readonly HarmonyMethod Transpiler = new(typeof(JALibBody).GetMethod(nameof(Body), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last };

    /// <summary>False for generic methods and by-ref returns (warned once per method).</summary>
    internal static bool CanHandOff(MethodBase original)
    {
        string? reason = original.IsGenericMethod || original.ContainsGenericParameters ? "generic"
            : original is MethodInfo { ReturnType.IsByRef: true } ? "by-ref return" : null;
        if (reason == null) return true;
        lock (Gate)
            if (Warned.Add(original)) UmmBridge.Warn($"handoff: \"{UmmBridge.Describe(original)}\" can't be handed to HarmonyX ({reason})");
        return false;
    }

    /// <summary>Points <paramref name="original"/>'s slot at <paramref name="replacement"/>, allocating it on first call.</summary>
    internal static void SetSlot(MethodBase original, MethodInfo replacement)
    {
        lock (Gate)
        {
            // Both calls that can throw run before any state changes, on the first call and on a swap.
            var known = Index.TryGetValue(original, out var i);
            var type = known ? DelegateTypes[i] : DelegateTypeFactory.instance.CreateDelegateType(replacement);
            var body = replacement.CreateDelegate(type);
            if (known) Replacements[i] = replacement;
            else
            {
                i = Replacements.Count;
                Replacements.Add(replacement);
                DelegateTypes.Add(type);
                Index[original] = i;
                if (i == Slots.Length)
                {
                    var grown = new Delegate[Slots.Length * 2];
                    Array.Copy(Slots, grown, Slots.Length);
                    Volatile.Write(ref Slots, grown);
                }
            }
            Volatile.Write(ref Slots[i], body);
        }
    }

    internal static bool IsApplied(MethodBase original)
        => Harmony.GetPatchInfo(original)?.Transpilers.Any(p => p.owner == Owner) == true;

    internal static void Apply(MethodBase original)
        => new Harmony(Owner).CreateProcessor(original).AddTranspiler(Transpiler).Patch();

    /// <summary>The body: the slot's delegate, every argument (<c>this</c> first), <c>Invoke</c>, <c>ret</c>.</summary>
    static IEnumerable<CodeInstruction> Body(IEnumerable<CodeInstruction> _, MethodBase original)
    {
        int i;
        Type type;
        lock (Gate)
        {
            if (!Index.TryGetValue(original, out i)) throw new InvalidOperationException($"no JALib slot for \"{UmmBridge.Describe(original)}\"");
            type = DelegateTypes[i];
        }
        var invoke = type.GetMethod("Invoke")!;
        yield return new CodeInstruction(OpCodes.Ldsfld, AccessTools.Field(typeof(JALibBody), nameof(Slots)));
        yield return new CodeInstruction(OpCodes.Ldc_I4, i);
        yield return new CodeInstruction(OpCodes.Ldelem_Ref);
        yield return new CodeInstruction(OpCodes.Castclass, type);
        for (var a = 0; a < invoke.GetParameters().Length; a++) yield return new CodeInstruction(OpCodes.Ldarg, a);
        yield return new CodeInstruction(OpCodes.Callvirt, invoke);
        yield return new CodeInstruction(OpCodes.Ret);
    }
}
