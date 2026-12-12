using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Fixtures;
using HarmonyLib;
using NUnit.Framework;

namespace Celestine.Tests;

/// <summary>
/// <see cref="JALibBody"/>: HarmonyX owns the entry, a JALib-style replacement (static, <c>this</c> first) runs as the
/// body through the per-method slot. One target per test, so no patch state leaks between them.
/// </summary>
public class JALibBodyTests
{
    const string Hx = "celestine.tests.jalib-body.hx";

    static readonly MethodBase A = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffA));
    static readonly MethodBase B = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffB));
    static readonly MethodBase Throws = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffThrows));
    static readonly MethodBase Dynamic = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffDynamic));
    static readonly MethodBase Void = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffVoid));
    static readonly MethodBase Instance = AccessTools.Method(typeof(UmmInstanceTarget), nameof(UmmInstanceTarget.Add));
    static readonly MethodBase BadSlot = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffBadSlot));
    static readonly MethodBase AfterBad = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffAfterBad));
    static readonly MethodBase NoType = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffNoType));
    static readonly MethodBase GrowEarly = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffGrowEarly));
    static readonly MethodBase GrowLate = AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffGrowLate));
    static readonly MethodBase Struct = AccessTools.Method(typeof(UmmStructTarget), nameof(UmmStructTarget.Get));
    static readonly MethodBase StructMismatched = AccessTools.Method(typeof(UmmStructTarget), nameof(UmmStructTarget.Mismatched));
    static readonly MethodBase[] Targets = { A, B, Throws, Dynamic, Void, Instance, BadSlot, AfterBad, NoType, GrowEarly, GrowLate, Struct, StructMismatched };

    static Exception? _finalized;

    [TearDown]
    public void UnpatchTargets()
    {
        foreach (var target in Targets)
        {
            new Harmony(JALibBody.Owner).Unpatch(target, HarmonyPatchType.All, JALibBody.Owner);
            new Harmony(Hx).Unpatch(target, HarmonyPatchType.All, Hx);
        }
        _finalized = null;
    }

    static MethodInfo M(string name) => AccessTools.Method(typeof(JALibBodyTests), name);

    static string Ja() => "ja";
    static string Ja2() => "ja2";
    static string Ja3() => "ja3";
    static int StructR(ref UmmStructTarget self, int a) { self.X++; return self.X * 100 + a; }
    static int StructByValue(UmmStructTarget self, int a) => 0;
    static int StructNoArg(ref UmmStructTarget self) => 0;
    static string WrongReturn(ref UmmStructTarget self, int a) => "";
    static int InstanceR(UmmInstanceTarget self, int a, ref int b) { b = a * 2; return self.Bias + 100; }
    static void VoidR(List<string> log) => log.Add("ja");
    static string ThrowR() => throw new InvalidOperationException("x");
    string NotStatic() => "instance";
    static void RecordFinalizer(Exception __exception) => _finalized = __exception;

    [Test]
    public void Slot_StaticReturn_RunsReplacement()
    {
        JALibBody.SetSlot(A, M(nameof(Ja)));
        Assert.That(JALibBody.IsApplied(A), Is.False);
        JALibBody.Apply(A);
        Assert.That(JALibBody.IsApplied(A), Is.True);
        Assert.That(UmmTargets.HandoffA(), Is.EqualTo("ja"));
    }

    [Test]
    public void Slot_Swap_NoRepatch()
    {
        JALibBody.SetSlot(B, M(nameof(Ja)));
        JALibBody.Apply(B);
        Assert.That(UmmTargets.HandoffB(), Is.EqualTo("ja"));

        JALibBody.SetSlot(B, M(nameof(Ja2)));
        Assert.That(UmmTargets.HandoffB(), Is.EqualTo("ja2"));
        Assert.That(Harmony.GetPatchInfo(B)!.Transpilers.Count, Is.EqualTo(1));
    }

    [Test]
    public void Slot_InstanceRefAndReturn()
    {
        JALibBody.SetSlot(Instance, M(nameof(InstanceR)));
        JALibBody.Apply(Instance);
        int b = 0;
        Assert.That(new UmmInstanceTarget().Add(3, ref b), Is.EqualTo(110));
        Assert.That(b, Is.EqualTo(6));
    }

    [Test]
    public void Slot_StaticVoid()
    {
        JALibBody.SetSlot(Void, M(nameof(VoidR)));
        JALibBody.Apply(Void);
        var log = new List<string>();
        UmmTargets.HandoffVoid(log);
        Assert.That(log, Is.EqualTo(new[] { "ja" }));
    }

    [Test]
    public void Slot_ReplacementThrows_PropagatesUnchanged()
    {
        JALibBody.SetSlot(Throws, M(nameof(ThrowR)));
        JALibBody.Apply(Throws);
        new Harmony(Hx).Patch(Throws, finalizer: new HarmonyMethod(M(nameof(RecordFinalizer))));

        var e = Assert.Throws<InvalidOperationException>(() => UmmTargets.HandoffThrows());
        Assert.That(e!.Message, Is.EqualTo("x"));
        Assert.That(_finalized, Is.SameAs(e));
    }

    /// <summary>0Harmony_UMM's replacements are DynamicMethods, not compiled methods: the slot pointer must work for one.</summary>
    [Test]
    public void Slot_DynamicMethodReplacement()
    {
        var dm = new DynamicMethod("JaDyn", typeof(string), Type.EmptyTypes, typeof(JALibBodyTests).Module, true);
        var il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldstr, "dyn");
        il.Emit(OpCodes.Ret);
        JALibBody.SetSlot(Dynamic, dm);
        JALibBody.Apply(Dynamic);
        Assert.That(UmmTargets.HandoffDynamic(), Is.EqualTo("dyn"));
    }

    /// <summary>
    /// The slot takes JALib's replacement as 0Harmony_UMM builds it (static, <c>this</c> by reference for a struct, the
    /// original's parameters and return): any other shape would build a body that breaks at call time, so SetSlot refuses it.
    /// </summary>
    [Test]
    public void SetSlot_MismatchedShape_Refused()
    {
        foreach (var name in new[] { nameof(StructByValue), nameof(StructNoArg), nameof(WrongReturn) })
            Assert.Catch<ArgumentException>(() => JALibBody.SetSlot(StructMismatched, M(name)), name);
        Assert.That(JALibBody.ReplacementOf(StructMismatched), Is.Null);
    }

    [Test]
    public void Slot_ValueTypeThis_ByRef()
    {
        JALibBody.SetSlot(Struct, M(nameof(StructR)));
        JALibBody.Apply(Struct);
        var s = new UmmStructTarget { X = 1 };
        Assert.That(s.Get(3), Is.EqualTo(203));
        Assert.That(s.X, Is.EqualTo(2), "the replacement got the caller's struct, not a copy");
    }

    /// <summary>The slot array starts at 16 and doubles: a slot allocated before the growth and one after both work.</summary>
    [Test]
    public void Slot_ArrayGrows_OldAndNewSlotsWork()
    {
        JALibBody.SetSlot(GrowEarly, M(nameof(Ja)));
        JALibBody.Apply(GrowEarly);
        var length = JALibBody.Slots.Length;
        // Stand-in originals (any static string() method keys a slot) until the array has grown.
        for (var n = 0; JALibBody.Slots.Length == length; n++)
            JALibBody.SetSlot(new DynamicMethod("SlotFiller" + n, typeof(string), Type.EmptyTypes, typeof(JALibBodyTests).Module, true), M(nameof(Ja2)));
        JALibBody.SetSlot(GrowLate, M(nameof(Ja2)));
        JALibBody.Apply(GrowLate);
        Assert.That(JALibBody.Slots.Length, Is.EqualTo(length * 2));
        Assert.That(UmmTargets.HandoffGrowEarly(), Is.EqualTo("ja"));
        Assert.That(UmmTargets.HandoffGrowLate(), Is.EqualTo("ja2"));
    }

    /// <summary>The first call for a method builds its delegate type; when that throws, no slot is allocated.</summary>
    [Test]
    public void SetSlot_DelegateTypeThrows_LeavesNoSlot()
    {
        // HarmonyX caches delegate types per method: a null cache entry makes CreateDelegateType throw for this replacement.
        var cache = (System.Collections.IDictionary)typeof(DelegateTypeFactory).GetField("TypeCache", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var r = M(nameof(Ja3));
        lock (cache) cache[r] = null;
        try
        {
            Assert.Catch(() => JALibBody.SetSlot(NoType, r));
            Assert.That(JALibBody.ReplacementOf(NoType), Is.Null);
            Assert.Catch(() => JALibBody.Apply(NoType), "no slot, so the body transpiler must refuse");
        }
        finally
        {
            lock (cache) cache.Remove(r);
        }
        JALibBody.SetSlot(NoType, r);
        JALibBody.Apply(NoType);
        Assert.That(UmmTargets.HandoffNoType(), Is.EqualTo("ja3"));
    }

    /// <summary>An instance method can't bind to the slot's static delegate: SetSlot throws and allocates nothing.</summary>
    [Test]
    public void SetSlot_DelegateCreationThrows_LeavesNoSlot()
    {
        Assert.Catch(() => JALibBody.SetSlot(BadSlot, M(nameof(NotStatic))));
        Assert.Catch(() => JALibBody.Apply(BadSlot), "no slot, so the body transpiler must refuse");
        Assert.That(UmmTargets.HandoffBadSlot(), Is.EqualTo("base"));

        JALibBody.SetSlot(AfterBad, M(nameof(Ja)));
        JALibBody.Apply(AfterBad);
        Assert.That(UmmTargets.HandoffAfterBad(), Is.EqualTo("ja"));
    }

    [Test]
    public void GenericAndByRefReturn_Refused()
    {
        Assert.That(JALibBody.RefusalOf(AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffGeneric)).MakeGenericMethod(typeof(int))), Is.EqualTo("generic"));
        Assert.That(JALibBody.RefusalOf(AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffGeneric))), Is.EqualTo("generic"));
        Assert.That(JALibBody.RefusalOf(AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.HandoffByRef))), Is.EqualTo("by-ref return"));
        Assert.That(JALibBody.RefusalOf(A), Is.Null);
    }
}
