using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Fixtures;

public static class Target
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string Value() => "base";

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int One() => 1;
}

/// <summary>One method per UmmHarmonyTests case, so no patch state leaks between them.</summary>
public static class UmmTargets
{
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Stacked() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string UmmUnpatched() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HxUnpatched() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Transpiled() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Ordered() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Listed() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Claimed() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string ILManipulated() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string BadPatched() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string LoadedFrom() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HostClaimed() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Shared() => "base";

    // JALibBody / handoff cases: no target is shared between test classes
    // (handed-off state lives for the test process, and the hook puts a removed body back).
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffA() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffB() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffHxFirst() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffRoutedPrefix() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffOnlyJa() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffOnlyHx() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffUnresolved() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffHxUnresolved() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffResolvedInPump() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffNoAddTranspilers() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffSwapped() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffUmmGone() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffApplyFails() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffNative() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffClaimed() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffRollback() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffUnpatchAll() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffTranspiled() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffThrows() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffMixed() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffRace() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffDynamic() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffBadSlot() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffAfterBad() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffNoType() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffGrowEarly() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffGrowLate() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffRetry() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffRedetour() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffMirrorFails() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffInProgress() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffNoAddNative() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffDeclared() => "base";
    [MethodImpl(MethodImplOptions.NoInlining)] public static string HandoffNoHook() => "base";
    static int _byRef;
    [MethodImpl(MethodImplOptions.NoInlining)] public static ref int HandoffByRefRouted() => ref _byRef;
    [MethodImpl(MethodImplOptions.NoInlining)] public static ref int HandoffByRefLater() => ref _byRef;
    [MethodImpl(MethodImplOptions.NoInlining)] public static ref int HandoffByRef() => ref _byRef;
    [MethodImpl(MethodImplOptions.NoInlining)] public static void HandoffVoid(List<string> log) => log.Add("base");
    [MethodImpl(MethodImplOptions.NoInlining)] public static T HandoffGeneric<T>(T x) => x;
}

/// <summary>An instance handoff target: <c>this</c>, a by-ref parameter and a return value.</summary>
public class UmmInstanceTarget
{
    public int Bias = 10;
    [MethodImpl(MethodImplOptions.NoInlining)] public int Add(int a, ref int b) { b = a; return a + Bias; }
}

/// <summary>A value-type handoff target: <c>this</c> arrives by reference.</summary>
public struct UmmStructTarget
{
    public int X;
    [MethodImpl(MethodImplOptions.NoInlining)] public int Get(int a) => X + a;
    [MethodImpl(MethodImplOptions.NoInlining)] public int Mismatched(int a) => X + a;
}

/// <summary>A [JAPatch(".ctor")] target for the host's up-front JALib claim.</summary>
public class UmmCtorTarget
{
    [MethodImpl(MethodImplOptions.NoInlining)] public UmmCtorTarget() { }
}

/// <summary>Patched by Fixtures.MelonMod through MelonLoader's auto-PatchAll.</summary>
public static class MelonTargets
{
    [MethodImpl(MethodImplOptions.NoInlining)] public static string Value() => "base";
}
