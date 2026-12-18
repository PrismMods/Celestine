using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

    // The JIT helper is for macOS on Apple Silicon only; elsewhere (Intel Macs, Linux) stock MonoMod patches.
    static bool MacArm64 => RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
    static string HostBackend => MacArm64 ? "arm64-jit" : "stock";

    [Test]
    public void Init_is_idempotent_and_picks_the_hosts_backend()
    {
        Patching.Init(new ListLog());
        Assert.That(Patching.Backend, Is.EqualTo(HostBackend));
        var native = DetourHelper.Native;

        var again = new ListLog();
        Patching.Init(again);
        Assert.That(Patching.Backend, Is.EqualTo(HostBackend));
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
            if (MacArm64) Assert.That(lines, Has.Some.StartsWith("ERROR").And.Contains(MissingHelper).And.Contains("no such file"));
            else Assert.That(lines, Has.None.StartsWith("ERROR"), "the helper is never looked for off Apple Silicon");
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
