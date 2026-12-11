using System;
using Celestine;
using HarmonyLib;

namespace Fixtures.Mods;

static class P
{
    public static void Patch(Harmony h, Type t) =>
        h.Patch(AccessTools.Method(typeof(Target), nameof(Target.Value)), postfix: new HarmonyMethod(t, "Post"));
}

public class Good : Mod
{
    ModContext _ctx = null!;
    public override bool CanToggle => true;
    public override void OnLoad(ModContext ctx) { _ctx = ctx; P.Patch(ctx.Harmony, typeof(Good)); }
    public override void OnEnable() => P.Patch(_ctx.Harmony, typeof(Good));
    static void Post(ref string __result) => __result += "+A";
}

public class GoodB : Mod
{
    ModContext _ctx = null!;
    public override bool CanToggle => true;
    public override void OnLoad(ModContext ctx) { _ctx = ctx; P.Patch(ctx.Harmony, typeof(GoodB)); }
    public override void OnEnable() => P.Patch(_ctx.Harmony, typeof(GoodB));
    static void Post(ref string __result) => __result += "+B";
}

public class ThrowsInCtor : Mod
{
    public ThrowsInCtor() => throw new InvalidOperationException("ctor boom");
}

public class ThrowsInOnLoad : Mod
{
    public override void OnLoad(ModContext ctx)
    {
        P.Patch(ctx.Harmony, typeof(ThrowsInOnLoad));
        throw new InvalidOperationException("onload boom");
    }
    static void Post(ref string __result) => __result += "+partial";
}

public class Plain : Mod { }

public class NotAMod { }

public class ThrowsInOnDisable : Mod
{
    public override bool CanToggle => true;
    public override void OnLoad(ModContext ctx) => P.Patch(ctx.Harmony, typeof(ThrowsInOnDisable));
    public override void OnDisable() => throw new InvalidOperationException("disable boom");
    static void Post(ref string __result) => __result += "+D";
}

public class ThrowsInOnEnable : Mod
{
    ModContext _ctx = null!;
    public override bool CanToggle => true;
    public override void OnLoad(ModContext ctx) => _ctx = ctx;
    public override void OnEnable() { P.Patch(_ctx.Harmony, typeof(ThrowsInOnEnable)); throw new InvalidOperationException("enable boom"); }
    static void Post(ref string __result) => __result += "+E";
}

// CanToggle stays false: Disable/Enable must not touch it.
public class NoToggle : Mod
{
    public override void OnLoad(ModContext ctx) => P.Patch(ctx.Harmony, typeof(NoToggle));
    public override void OnDisable() => throw new InvalidOperationException("must not run");
    public override void OnEnable() => throw new InvalidOperationException("must not run");
    static void Post(ref string __result) => __result += "+N";
}

// Its settings survive a reload.
public class WithSettings : Mod
{
    public sealed class Opts { [Slider("Count", 0, 10, 1)] public int Count; }
    public override void OnLoad(ModContext ctx) => ctx.Settings<Opts>();
}

// A library mod's code: ReloadTests' dependents call it to see which copy they bound to.
public static class Lib
{
    public static string Version() => "lib-v1";
}
