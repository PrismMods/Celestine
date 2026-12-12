using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Fixtures;
using HarmonyLib;
using Mono.Cecil;
using NUnit.Framework;

namespace Celestine.Tests;

/// <summary>Stack type → mod and patched method → owner mods, on fixture assemblies loaded through ModAssemblies with Fixtures.Target as the game.</summary>
[NonParallelizable]
public class ModLookupTests
{
    string _root = "";
    readonly List<Assembly> _loaded = new();
    readonly List<ModCandidate> _mods = new();

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "modlookup " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _loaded.Clear();
        _mods.Clear(); // one fixture instance serves every test
        ModAssemblies.Init(Path.Combine(_root, "Cache"), new ListLog());
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var a in _loaded) PatchOwners.Unpatch(a);
        Directory.Delete(_root, true);
    }

    static string Fixture(string file) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", file);

    ModLookup Lookup() => new(() => _mods);

    // A native mod folder holding its own uniquely named copy of Fixtures.Mods.dll, so no test meets another's assembly.
    string AddMod(string id, ModKind kind = ModKind.Native)
    {
        var dir = Path.Combine(_root, id);
        Directory.CreateDirectory(dir);
        var dll = Path.Combine(dir, "Fixtures.Mods.dll");
        using (var a = AssemblyDefinition.ReadAssembly(Fixture("Fixtures.Mods.dll")))
        {
            a.Name.Name = "Ml" + Guid.NewGuid().ToString("N");
            a.MainModule.Name = a.Name.Name + ".dll";
            a.Write(dll);
        }
        _mods.Add(new ModCandidate(id, id, "1.0.0", null, kind, kind == ModKind.Melon ? dll : dir, new Dependency[0], new string[0], 0, null));
        var asm = ModAssemblies.Load(dll);
        _loaded.Add(asm);
        return dll;
    }

    static void PostfixFrom(Assembly mod, string type, string owner) =>
        new Harmony(owner).Patch(typeof(Target).GetMethod(nameof(Target.Value))!, postfix: new HarmonyMethod(mod.GetType(type, true)!, "Post"));

    [Test]
    public void ModOfType_ModAssembly_ItsId()
    {
        AddMod("a");
        Assert.That(Lookup().ModOfType("Fixtures.Mods.Good"), Is.EqualTo("a"));
    }

    [Test]
    public void ModOfType_Melon_MatchesItsDll()
    {
        AddMod("m", ModKind.Melon);
        Assert.That(Lookup().ModOfType("Fixtures.Mods.Good"), Is.EqualTo("m"));
    }

    [Test]
    public void ModOfType_ReloadCopy_SameId()
    {
        var dll = AddMod("a");
        var own = AssemblyName.GetAssemblyName(dll).Name!;
        var copy = ModAssemblies.LoadFresh(dll, new Dictionary<string, string> { [own] = own + ".r1" });
        _loaded.Add(copy);
        Assert.That(copy, Is.Not.SameAs(_loaded[0]));
        Assert.That(Lookup().ModOfType("Fixtures.Mods.Good"), Is.EqualTo("a"));
    }

    [Test]
    public void ModOfType_SameTypeNameInTwoMods_Null()
    {
        AddMod("a");
        AddMod("b");
        Assert.That(Lookup().ModOfType("Fixtures.Mods.Good"), Is.Null, "can't say which one: say nothing");
    }

    [Test]
    public void ModOfType_MissCachedUntilInvalidate()
    {
        var known = new List<ModCandidate>();
        AddMod("a");
        known.AddRange(_mods);
        _mods.Clear(); // the mod is on, but wasn't planned when the first miss was cached
        var late = new ModLookup(() => _mods);
        Assert.That(late.ModOfType("Fixtures.Mods.Good"), Is.Null);
        _mods.AddRange(known);
        Assert.That(late.ModOfType("Fixtures.Mods.Good"), Is.Null, "cached");
        late.Invalidate();
        Assert.That(late.ModOfType("Fixtures.Mods.Good"), Is.EqualTo("a"));
    }

    [Test]
    public void ModOfType_GameType_Null()
    {
        AddMod("a");
        Assert.That(Lookup().ModOfType(typeof(Target).FullName!), Is.Null);
    }

    [Test]
    public void OwnersOf_PatchedByMod_ItsId()
    {
        AddMod("a");
        var h = new Harmony("celestine.tests.lookup.a");
        try
        {
            PostfixFrom(_loaded[0], "Fixtures.Mods.Good", "celestine.tests.lookup.a");
            new Harmony("celestine.tests.lookup.test").Patch(typeof(Target).GetMethod(nameof(Target.Value))!, postfix: new HarmonyMethod(typeof(ModLookupTests), nameof(NonModPost)));
            Assert.That(Lookup().OwnersOf("Fixtures.Target", "Value"), Is.EqualTo(new[] { "a" }), "the test's own patch is no mod's");
        }
        finally { h.UnpatchSelf(); new Harmony("celestine.tests.lookup.test").UnpatchSelf(); }
    }

    static void NonModPost(ref string __result) { }

    [Test]
    public void OwnersOf_TranspilerOwnerFirst()
    {
        AddMod("a");
        AddMod("b");
        // UMM-side transpiler from a UMM fixture mod registered as "t"; "a" patches after it, yet the transpiler's owner comes first.
        var dir = Path.Combine(_root, "t");
        Directory.CreateDirectory(dir);
        var dll = Path.Combine(dir, "Fixtures.UmmMod.dll");
        using (var d = AssemblyDefinition.ReadAssembly(Fixture("Fixtures.UmmMod.dll")))
        {
            d.Name.Name = "Ml" + Guid.NewGuid().ToString("N"); // else Mono hands back UmmHarmonyTests' copy (and its path)
            d.MainModule.Name = d.Name.Name + ".dll";
            d.MainModule.Mvid = Guid.NewGuid(); // 0Harmony_UMM resolves a patch method by MVID
            d.Write(dll);
        }
        _mods.Add(new ModCandidate("t", "t", "1.0.0", null, ModKind.Umm, dir, new Dependency[0], new string[0], 0, null));
        var umm = ModAssemblies.Load(dll);
        _loaded.Add(umm);
        var patches = umm.GetType("Fixtures.UmmMod.Patches", true)!;
        var target = typeof(UmmTargets).GetMethod(nameof(UmmTargets.Transpiled))!;
        try
        {
            new Harmony("celestine.tests.lookup.a").Patch(target, postfix: new HarmonyMethod(_loaded[0].GetType("Fixtures.Mods.Good", true)!, "Post"));
            new Harmony("celestine.tests.lookup.b").Patch(target, postfix: new HarmonyMethod(_loaded[1].GetType("Fixtures.Mods.GoodB", true)!, "Post"));
            patches.GetMethod("Transpile")!.Invoke(null, new object[] { "celestine.tests.lookup.t", target });
            Assert.That(Lookup().OwnersOf("Fixtures.UmmTargets", "Transpiled"), Is.EqualTo(new[] { "t", "a", "b" }));
        }
        finally
        {
            patches.GetMethod("Remove")!.Invoke(null, new object[] { "celestine.tests.lookup.t" });
            new Harmony("celestine.tests.lookup.a").UnpatchSelf();
            new Harmony("celestine.tests.lookup.b").UnpatchSelf();
        }
    }

    [Test]
    public void OwnersOf_NotPatched_Empty()
    {
        AddMod("a");
        Assert.That(Lookup().OwnersOf("Fixtures.Target", "One"), Is.Empty);
    }
}
