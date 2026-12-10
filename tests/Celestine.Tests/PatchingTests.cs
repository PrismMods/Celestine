using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MonoMod.RuntimeDetour;
using NUnit.Framework;

namespace Celestine.Tests;

public class PatchingTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int One() => 1;

    static void Two(ref int __result) => __result = 2;

    [Test]
    public void Postfix_applies_and_UnpatchSelf_restores()
    {
        Patching.Init(new ListLog());
        var h = new Harmony("celestine.tests.patching");
        try
        {
            h.Patch(AccessTools.Method(typeof(PatchingTests), nameof(One)), postfix: new HarmonyMethod(typeof(PatchingTests), nameof(Two)));
            Assert.That(One(), Is.EqualTo(2), "patched");
        }
        finally { h.UnpatchSelf(); }
        Assert.That(One(), Is.EqualTo(1), "unpatched");
    }

    [Test]
    public void Init_is_idempotent_and_picks_arm64_jit_here()
    {
        Patching.Init(new ListLog());
        Assert.That(Patching.Backend, Is.EqualTo("arm64-jit"));
        var native = DetourHelper.Native;

        var again = new ListLog();
        Patching.Init(again);
        Assert.That(Patching.Backend, Is.EqualTo("arm64-jit"));
        Assert.That(DetourHelper.Native, Is.SameAs(native));
        Assert.That(again.Lines, Is.Empty);
    }

    // Patching state is process-wide (DetourHelper.Native, Backend): a child AppDomain keeps the stock fallback out of this one.
    [Test]
    public void Missing_helper_falls_back_to_stock_with_error()
    {
        var d = AppDomain.CreateDomain("missing-helper", null, AppDomain.CurrentDomain.SetupInformation);
        try
        {
            d.DoCallBack(InitWithMissingHelper);
            Assert.That(d.GetData("backend"), Is.EqualTo("stock"));
            var lines = (string[])d.GetData("lines");
            Assert.That(lines, Has.Some.StartsWith("ERROR").And.Contains(MissingHelper).And.Contains("no such file"));
            Assert.That(lines, Has.Some.StartsWith("INFO").And.Contains("stock"));
        }
        finally { AppDomain.Unload(d); }
    }

    // A constant, not a random path: the child domain re-runs static initializers.
    const string MissingHelper = "/nonexistent-celestine/libcelestine_jit.dylib";

    static void InitWithMissingHelper()
    {
        var log = new ListLog();
        Patching.Init(log, MissingHelper);
        AppDomain.CurrentDomain.SetData("backend", Patching.Backend);
        AppDomain.CurrentDomain.SetData("lines", log.Lines.ToArray());
    }
}
