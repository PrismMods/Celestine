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
