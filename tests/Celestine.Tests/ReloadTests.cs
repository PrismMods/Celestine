using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fixtures;
using HarmonyLib;
using MelonLoader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

/// <summary>
/// In-place reload (reload spec). Every fixture copy gets an assembly name of its own, so no two mods share an
/// assembly and Mono never hands one test another test's copy; "v2" of a mod is the same copy with a constant changed.
/// </summary>
[NonParallelizable]
public class ReloadTests
{
    string _root = "";
    GamePaths _paths = null!;
    ListLog _log = null!;
    LoadReport _report = null!;
    ModSession _session = null!;
    MelonHost? _ml;
    CelestineHost? _umm;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "reload " + Guid.NewGuid().ToString("N"));
        _paths = new GamePaths(_root);
        _log = new ListLog();
        _report = new LoadReport();
        _ml = null;
        _umm = null;
        Directory.CreateDirectory(_paths.ModsDir);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            if (a.GetName().Name!.StartsWith("Rl", StringComparison.Ordinal)) PatchOwners.Unpatch(a);
        UnityModManagerNet.UnityModManager.modEntries.Clear();
        Directory.Delete(_root, true);
    }

    static string Fixture(string file) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", file);

    static void Unique(AssemblyDefinition a)
    {
        a.Name.Name = "Rl" + Guid.NewGuid().ToString("N");
        a.MainModule.Name = a.Name.Name + ".dll";
    }

    string NativeDll(string id) => Path.Combine(_paths.ModsDir, id, "Fixtures.Mods.dll");

    void NativeMod(string id, string type, string? extra = null)
    {
        Directory.CreateDirectory(Path.Combine(_paths.ModsDir, id));
        using (var a = AssemblyDefinition.ReadAssembly(Fixture("Fixtures.Mods.dll")))
        {
            Unique(a);
            a.Write(NativeDll(id));
        }
        File.WriteAllText(Path.Combine(_paths.ModsDir, id, "mod.json"),
            $$"""{"id":"{{id}}","version":"1.0.0","entry":{"assembly":"Fixtures.Mods.dll","type":"Fixtures.Mods.{{type}}"}{{extra}}}""");
    }

    string MelonDll(string name) => Path.Combine(_paths.ModsDir, name + ".dll");

    // Fixtures.MelonMod under MelonInfo name <name>; dontPatchAll keeps its prefix off MelonTargets.Value.
    void MelonMod(string name, bool dontPatchAll = false)
    {
        using var a = AssemblyDefinition.ReadAssembly(Fixture("Fixtures.MelonMod.dll"));
        Unique(a);
        MelonFacadeTests.Rename(a, name);
        if (dontPatchAll)
        {
            var ml = a.MainModule.AssemblyReferences.Single(r => r.Name == "MelonLoader");
            var attr = new TypeReference("MelonLoader", "HarmonyDontPatchAllAttribute", a.MainModule, ml);
            a.CustomAttributes.Add(new CustomAttribute(new MethodReference(".ctor", a.MainModule.TypeSystem.Void, attr) { HasThis = true }));
        }
        a.Write(MelonDll(name));
    }

    // The copy on disk with one string constant changed: "v2" of the mod.
    static void ChangeConstant(string dll, string from, string to)
    {
        var bytes = File.ReadAllBytes(dll);
        using var a = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
        var i = a.MainModule.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Single(x => x.OpCode == OpCodes.Ldstr && (string)x.Operand == from);
        i.Operand = to;
        a.Write(dll);
    }

    // A native mod in its own generated assembly whose N.Dep.Call() returns Fixtures.Mods.Lib.Version() of <lib>'s copy, requiring <lib>.
    void DependentMod(string id, string lib)
    {
        var dir = Path.Combine(_paths.ModsDir, id);
        Directory.CreateDirectory(dir);
        using var libDef = AssemblyDefinition.ReadAssembly(NativeDll(lib));
        var name = "Rl" + Guid.NewGuid().ToString("N");
        using var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);
        var m = a.MainModule;
        var t = new TypeDefinition("N", "Dep", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, m.ImportReference(typeof(Mod)));
        var ctor = new MethodDefinition(".ctor", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.HideBySig
            | Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName, m.TypeSystem.Void);
        var il = ctor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, m.ImportReference(typeof(Mod).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)));
        il.Emit(OpCodes.Ret);
        var call = new MethodDefinition("Call", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.TypeSystem.String);
        il = call.Body.GetILProcessor();
        il.Emit(OpCodes.Call, m.ImportReference(libDef.MainModule.GetType("Fixtures.Mods.Lib").Methods.Single(x => x.Name == "Version")));
        il.Emit(OpCodes.Ret);
        t.Methods.Add(ctor);
        t.Methods.Add(call);
        m.Types.Add(t);
        a.Write(Path.Combine(dir, "Dep.dll"));
        File.WriteAllText(Path.Combine(dir, "mod.json"),
            $$$"""{"id":"{{{id}}}","version":"1.0.0","entry":{"assembly":"Dep.dll","type":"N.Dep"},"requires":{"{{{lib}}}":"*"}}""");
    }

    string DepCall(string id) => (string)Native(id).Instance.GetType().GetMethod("Call")!.Invoke(null, null)!;

    ModSession Start(ISet<string>? off = null)
    {
        var plan = LoadOrder.Plan(Discovery.Scan(_paths, _log));
        var store = new SettingsStore(_paths.SettingsDir, _log);
        Func<IForeignHost> umm = () => _umm ??= new CelestineHost(_paths, _log);
        Func<IForeignHost> ml = () => _ml ??= new MelonHost(_paths, _log);
        var loaded = NativeLoader.LoadAll(plan, _paths, "2.9.0", _report, _log, store, umm, ml, off);
        return _session = new ModSession(plan, loaded, _report, _paths, "2.9.0", _log, store, umm, ml, off);
    }

    LoadedMod Native(string id) => _session.Loaded.Native.Single(m => m.Context.Id == id);
    IForeignMod Foreign(string id) => _session.Loaded.Foreign.Single(m => m.Id == id);

    Dictionary<string, (string State, string? Error)> ReportFile() =>
        JObject.Parse(File.ReadAllText(_paths.ReportPath))["mods"]!.ToDictionary(t => (string)t["id"]!, t => ((string)t["state"]!, (string?)t["error"]));

    // ── Patch ownership ──

    static int _hxCalls;
    static void CountingPrefix() => _hxCalls++;

    static object? Call(Type t, string name, params object[] args)
    {
        try { return t.GetMethod(name)!.Invoke(null, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    [Test]
    public void Teardown_RemovesOwnPatches_KeepsOthers()
    {
        // Both pick the same owner id and kind: ownership is by the assembly that declares the patch method.
        const string owner = "celestine.tests.shared";
        var dir = Path.Combine(_paths.ModsDir, "U");
        Directory.CreateDirectory(dir);
        File.Copy(Fixture("Fixtures.UmmMod.dll"), Path.Combine(dir, "Fixtures.UmmMod.dll"));
        ModAssemblies.Init(Path.Combine(_root, "Cache"), _log);
        var umm = ModAssemblies.Load(Path.Combine(dir, "Fixtures.UmmMod.dll"));
        var patches = umm.GetType("Fixtures.UmmMod.Patches", true)!;
        var target = typeof(UmmTargets).GetMethod(nameof(UmmTargets.Shared))!;
        _hxCalls = 0;
        try
        {
            new Harmony(owner).Patch(target, prefix: new HarmonyMethod(typeof(ReloadTests), nameof(CountingPrefix)) { priority = Priority.First });
            Call(patches, "Prefix", owner, target);
            Assert.That(UmmTargets.Shared(), Is.EqualTo("umm"));
            Assert.That(_hxCalls, Is.EqualTo(1));

            Assert.That(PatchOwners.Unpatch(umm), Is.EqualTo(1));
            Assert.That(UmmTargets.Shared(), Is.EqualTo("base"), "the UMM prefix is gone");
            Assert.That(_hxCalls, Is.EqualTo(2), "the HarmonyX prefix of the same owner and kind still runs");
            Assert.That(Call(patches, "Owners", target), Is.Empty, "gone from 0Harmony's registry");

            Call(patches, "Prefix", owner, target);
            Assert.That(PatchOwners.Unpatch(typeof(ReloadTests).Assembly), Is.GreaterThanOrEqualTo(1));
            Assert.That(UmmTargets.Shared(), Is.EqualTo("umm"), "the UMM prefix stays");
            Assert.That(_hxCalls, Is.EqualTo(2), "the HarmonyX prefix is gone");
            Assert.That(Harmony.GetPatchInfo(target)!.Prefixes.Select(p => p.PatchMethod.Name), Is.EqualTo(new[] { "SkipWithUmm" }),
                "HarmonyX carries only the UMM prefix's mirror");
        }
        finally
        {
            Call(patches, "Remove", owner);
            new Harmony(owner).UnpatchSelf();
        }
    }

    // ── Dependents ──

    static ModCandidate C(string id, params string[] requires) => new(id, id, "1.0.0", null, ModKind.Native, "/m/" + id,
        requires.Select(r => new Dependency(r, VersionRange.Parse("*"))).ToList(), new List<string>(), 0, null);

    [Test]
    public void Dependents_Transitive_InLoadOrder()
    {
        var mods = new[] { C("lib"), C("a", "LIB"), C("other"), C("b", "a"), C("c", "other", "b"), C("d", "other") };
        Assert.That(LoadOrder.Dependents("lib", mods), Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(LoadOrder.Dependents("other", mods), Is.EqualTo(new[] { "c", "d" }));
        Assert.That(LoadOrder.Dependents("c", mods), Is.Empty);
    }

    // ── Reload ──

    [Test]
    public void Reload_ChangedDll_NewCodeRuns_OldDoesNot_Native()
    {
        NativeMod("a", "Good");
        NativeMod("b", "GoodB");
        var s = Start();
        Assert.That(Target.Value(), Is.EqualTo("base+A+B"));
        var old = Native("a");

        ChangeConstant(NativeDll("a"), "+A", "+A2");
        var r = s.Reload("a");

        Assert.That(r.Mods, Is.EqualTo(new[] { ("a", ModState.Loaded, (string?)null) }));
        Assert.That(Target.Value(), Is.EqualTo("base+B+A2"), "the new postfix runs, the old one doesn't, b's stays");
        var fresh = Native("a");
        Assert.That(fresh, Is.Not.SameAs(old));
        var asm = fresh.Instance.GetType().Assembly;
        Assert.That(asm.GetName().Name, Does.StartWith(old.Instance.GetType().Assembly.GetName().Name + ".r"));
        Assert.That(asm.Location, Is.EqualTo(Path.GetFullPath(NativeDll("a"))));
        Assert.That(s.Rows.Single(x => x.Id == "a").Mod, Is.SameAs(fresh), "the row shows the new copy");
        Assert.That(s.Rows.Single(x => x.Id == "b").Mod, Is.SameAs(Native("b")));
    }

    [Test]
    public void Reload_ChangedDll_NewCodeRuns_OldDoesNot_Melon()
    {
        MelonMod("Mel");
        MelonMod("Other", dontPatchAll: true);
        var s = Start();
        Assert.That(MelonTargets.Value(), Is.EqualTo("melon"));
        var old = Foreign("Mel");
        var other = Foreign("Other");

        ChangeConstant(MelonDll("Mel"), "melon", "melon2");
        var r = s.Reload("Mel");

        Assert.That(r.Mods, Is.EqualTo(new[] { ("Mel", ModState.Loaded, (string?)null) }));
        Assert.That(MelonTargets.Value(), Is.EqualTo("melon2"));
        var fresh = Foreign("Mel");
        Assert.That(fresh.Assembly, Is.Not.SameAs(old.Assembly));
        Assert.That(MelonFacadeTests.Calls(old).Count(c => c == "deinit"), Is.EqualTo(1));
        Assert.That(MelonFacadeTests.Calls(old), Does.Not.Contain("quit"), "a reload is not a quit");
        Assert.That(MelonFacadeTests.Calls(other), Does.Not.Contain("quit").And.Not.Contain("deinit"), "the other Melon is untouched");
        Assert.That(MelonCoroutines.Queued.Select(q => q.Owner), Does.Not.Contain(old.Assembly).And.Contain(fresh.Assembly));

        MelonFacadeTests.Calls(old).Clear();
        MelonRunner.RunUpdate();
        Assert.That(MelonFacadeTests.Calls(old), Is.Empty, "the old copy gets no callbacks");
        Assert.That(MelonFacadeTests.Calls(fresh).Last(), Is.EqualTo("update"));

        // Quit after a reload: each current Melon gets OnApplicationQuit then OnDeinitializeMelon, once; the old copy nothing.
        NativeLoader.SaveAll(s.Loaded, _log);
        NativeLoader.UnloadAll(s.Loaded, _log);
        Assert.That(MelonFacadeTests.Calls(fresh).SkipWhile(c => c != "quit"), Is.EqualTo(new[] { "quit", "deinit" }));
        Assert.That(MelonFacadeTests.Calls(other).SkipWhile(c => c != "quit"), Is.EqualTo(new[] { "quit", "deinit" }));
        Assert.That(MelonFacadeTests.Calls(old), Is.Empty);
    }

    [Test]
    public void Reload_WithDependent_DependentRunsAgainstNewCopy()
    {
        NativeMod("q", "Plain");
        DependentMod("d", "q");
        var s = Start();
        Assert.That(DepCall("d"), Is.EqualTo("lib-v1"));

        ChangeConstant(NativeDll("q"), "lib-v1", "lib-v2");
        Assert.That(s.Reload("q").Mods, Is.EqualTo(new[] { ("q", ModState.Loaded, (string?)null), ("d", ModState.Loaded, null) }));
        Assert.That(DepCall("d"), Is.EqualTo("lib-v2"));
    }

    // A later reload of the dependent alone must bind to the library's current copy, not the launch one.
    [Test]
    public void Reload_DependentAlone_AfterLibReload_BindsCurrentLib()
    {
        NativeMod("q", "Plain");
        DependentMod("d", "q");
        var s = Start();
        ChangeConstant(NativeDll("q"), "lib-v1", "lib-v2");
        s.Reload("q");

        Assert.That(s.Reload("d").Mods, Is.EqualTo(new[] { ("d", ModState.Loaded, (string?)null) }));
        Assert.That(DepCall("d"), Is.EqualTo("lib-v2"));
    }

    static bool _transpilerThrows;
    static IEnumerable<CodeInstruction> Fragile(IEnumerable<CodeInstruction> code) => _transpilerThrows ? throw new InvalidOperationException("transpiler boom") : code;

    // Removing a patch re-runs the method's other transpilers; one that throws stops only that removal.
    [Test]
    public void Unpatch_OneRemovalThrows_RestStillRemoved()
    {
        NativeMod("a", "Plain");
        Start();
        var asm = Native("a").Instance.GetType().Assembly;
        var post = new HarmonyMethod(asm.GetType("Fixtures.Mods.Good", true), "Post");
        var h = new Harmony("celestine.tests.fragile");
        try
        {
            h.Patch(AccessTools.Method(typeof(Target), nameof(Target.Value)), postfix: post, transpiler: new HarmonyMethod(typeof(ReloadTests), nameof(Fragile)));
            h.Patch(AccessTools.Method(typeof(UmmTargets), nameof(UmmTargets.Shared)), postfix: post);
            Assert.That(UmmTargets.Shared(), Is.EqualTo("base+A"));

            _transpilerThrows = true;
            Assert.That(() => PatchOwners.Unpatch(asm), Throws.Nothing);
            Assert.That(UmmTargets.Shared(), Is.EqualTo("base"), "the other patch was still removed");
            Assert.That(_log.Lines, Has.Some.Contains("Target.Value"), "the failed removal is logged");
        }
        finally
        {
            _transpilerThrows = false;
            h.UnpatchSelf();
        }
    }

    [Test]
    public void Reload_FailedInit_LeavesNothing_GoodCopyLoads()
    {
        MelonMod("Mel");
        var s = Start();
        var good = File.ReadAllBytes(MelonDll("Mel"));

        ChangeConstant(MelonDll("Mel"), "Throws", ""); // every name ends with "": init throws after its preferences and coroutine
        var failed = s.Reload("Mel").Mods.Single();
        Assert.That(failed.State, Is.EqualTo(ModState.Failed));
        Assert.That(failed.Error, Does.Contain("fixture init failed"));
        Assert.That(MelonPreferences.GetCategory("Mel"), Is.Null, "the failed copy's category is unregistered");
        Assert.That(MelonCoroutines.Queued, Is.Empty, "and its coroutine dropped");

        File.WriteAllBytes(MelonDll("Mel"), good);
        Assert.That(s.Reload("Mel").Mods.Single(), Is.EqualTo(("Mel", ModState.Loaded, (string?)null)));
        Assert.That(MelonPreferences.GetCategory("Mel")!.GetEntry("Mode")!.GetReflectedType().Assembly, Is.SameAs(Foreign("Mel").Assembly));
    }

    [Test]
    public void Reload_StartFails_ModAndDependentsFailed_OthersUntouched()
    {
        NativeMod("a", "Good");
        NativeMod("b", "Plain", ",\"requires\":{\"a\":\"*\"}");
        NativeMod("c", "GoodB");
        var s = Start();
        var c = Native("c");

        File.WriteAllText(NativeDll("a"), "not a dll");
        var r = s.Reload("a");

        Assert.That(r.Mods.Select(m => (m.Id, m.State)), Is.EqualTo(new[] { ("a", ModState.Failed), ("b", ModState.Failed) }));
        Assert.That(r.Mods[0].Error, Is.Not.Null);
        Assert.That(r.Mods[1].Error, Is.EqualTo("needs a, which failed to reload"));
        Assert.That(Target.Value(), Is.EqualTo("base+B"), "a's old patch is gone, c's stays");
        Assert.That(Native("c"), Is.SameAs(c));
        Assert.That(s.Loaded.Native.Select(m => m.Context.Id), Is.EqualTo(new[] { "c" }));
        Assert.That(s.Rows.Single(x => x.Id == "b").State, Is.EqualTo(ModState.Failed));
        Assert.That(s.Rows.Single(x => x.Id == "c").State, Is.EqualTo(ModState.Loaded));
    }

    [Test]
    public void Reload_FailedThenFixed_Loads()
    {
        NativeMod("a", "Good");
        var s = Start();
        var good = File.ReadAllBytes(NativeDll("a"));

        File.WriteAllText(NativeDll("a"), "not a dll");
        Assert.That(s.Reload("a").Mods.Single().State, Is.EqualTo(ModState.Failed));
        Assert.That(s.WhyNotReloadable("a"), Is.Null, "a failed mod stays reloadable");

        File.WriteAllBytes(NativeDll("a"), good);
        Assert.That(s.Reload("a").Mods.Single(), Is.EqualTo(("a", ModState.Loaded, (string?)null)));
        Assert.That(Target.Value(), Is.EqualTo("base+A"));
    }

    [Test]
    public void Reload_SettingsSurvive_Native()
    {
        NativeMod("a", "WithSettings");
        var s = Start();
        var o = Native("a").Context.SettingsObject!;
        o.GetType().GetField("Count")!.SetValue(o, 7);

        s.Reload("a");

        var fresh = Native("a").Context.SettingsObject!;
        Assert.That(fresh.GetType(), Is.Not.SameAs(o.GetType()), "the new copy's settings type");
        Assert.That(fresh.GetType().GetField("Count")!.GetValue(fresh), Is.EqualTo(7));
    }

    [Test]
    public void Reload_SettingsSurvive_Melon()
    {
        MelonMod("Mel");
        var s = Start();
        var before = MelonPreferences.GetCategory("Mel")!;
        before.GetEntry("Show")!.BoxedValue = false;

        s.Reload("Mel");

        var after = MelonPreferences.GetCategory("Mel")!;
        Assert.That(after, Is.Not.SameAs(before), "the old copy's category was unregistered");
        Assert.That(MelonPreferences.Categories.Count(c => c.Identifier == "Mel"), Is.EqualTo(1));
        Assert.That(after.GetEntry("Show")!.BoxedValue, Is.EqualTo(false));
        Assert.That(Foreign("Mel").Fields.Select(f => (f.Name, f.Get(null!))), Is.EqualTo(new[] { ("Mel.Show", (object?)false) }));
    }

    [Test]
    public void Reload_CategoryAlsoCreatedByAnother_Stays()
    {
        MelonMod("Mel");
        var s = Start();
        var shared = MelonPreferences.CreateCategory("Mel"); // this assembly creates it too, after the Melon

        s.Reload("Mel");

        Assert.That(MelonPreferences.GetCategory("Mel"), Is.SameAs(shared), "unregistering one creator leaves the other's");
        Assert.That(Foreign("Mel").Fields.Select(f => f.Name), Is.EqualTo(new[] { "Mel.Show" }), "the reloaded copy created it last");
    }

    [Test]
    public void Reload_UpdatesLoadReport()
    {
        NativeMod("a", "Good");
        var s = Start();
        var good = File.ReadAllBytes(NativeDll("a"));

        File.WriteAllText(NativeDll("a"), "not a dll");
        s.Reload("a");
        Assert.That(ReportFile()["a"].State, Is.EqualTo("failed"));
        Assert.That(ReportFile()["a"].Error, Is.Not.Null);

        File.WriteAllBytes(NativeDll("a"), good);
        s.Reload("a");
        Assert.That(ReportFile()["a"], Is.EqualTo(("loaded", (string?)null)));
    }

    [Test]
    public void NotReloadable_DependentBlocks_WithReason()
    {
        NativeMod("a", "Plain");
        UmmFixture.Write(_paths.ModsDir, "u", "ReturnsVoid.Load", i => i["Requirements"] = new JArray("a"));
        var s = Start();
        Assert.That(_report.Entries.Select(e => e.State), Is.All.EqualTo(ModState.Loaded));

        Assert.That(s.AlsoReloads("a"), Is.EqualTo(new[] { "u" }));
        Assert.That(s.WhyNotReloadable("a"), Is.EqualTo("Can't reload: u depends on it"));
        Assert.That(s.Answer("a"), Is.EqualTo(ReloadAnswer.DependsOn("u")));
        Assert.That(s.Answer("u").BlockedBy, Is.Null, "its own rule, not a dependent");
        Assert.That(() => s.Reload("a"), Throws.InvalidOperationException);
        Assert.That(s.WhyNotReloadable("u"), Is.EqualTo("Can't reload: UMM reloads only mods marked [EnableReloading]"));
    }

    [Test]
    public void Reload_ChangedDll_NewCodeRuns_Umm_KeepsOff()
    {
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "Main.Load").Path;
        UmmFixture.Edit(dir, reloadable: true, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        Assert.That(s.WhyNotReloadable("u"), Is.Null);
        var old = UnityModManagerNet.UnityModManager.FindMod("u")!;
        Foreign("u").SetEnabled(false);
        ChangeConstant(Path.Combine(dir, "Fixtures.UmmMod.dll"), "main loaded", "v2 loaded");

        Assert.That(s.Reload("u").Mods.Single(), Is.EqualTo(("u", ModState.Loaded, (string?)null)));

        var now = UnityModManagerNet.UnityModManager.FindMod("u")!;
        Assert.That(now, Is.Not.SameAs(old));
        Assert.That(UnityModManagerNet.UnityModManager.modEntries.Count(e => e.Info.Id == "u"), Is.EqualTo(1));
        Assert.That(now.Assembly, Is.Not.SameAs(old.Assembly));
        Assert.That(_log.Lines, Does.Contain("INFO [u] v2 loaded"));
        Assert.That(Foreign("u").Enabled, Is.False, "the player's off carries over to the new copy");
        Assert.That(s.Rows.Single(r => r.Id == "u").Foreign, Is.SameAs(Foreign("u")));
        Assert.That(s.WhyNotReloadable("u"), Is.Null, "reloadable again");
    }

    // The menu keeps dirty mods by id: a flush after a reload saves the new copy's settings, never the stale old object's.
    [Test]
    public void Menu_LateFlushAfterReload_SavesTheNewCopy()
    {
        NativeMod("a", "WithSettings");
        var s = Start();
        var old = Native("a").Context.SettingsObject!;
        s.Reload("a");
        var fresh = Native("a").Context.SettingsObject!;
        fresh.GetType().GetField("Count")!.SetValue(fresh, 3);
        old.GetType().GetField("Count")!.SetValue(old, 9);

        MenuSave.Flush(new[] { "a" }, s.Rows, _log, (_, e) => throw e);

        Assert.That((int)JObject.Parse(File.ReadAllText(Path.Combine(_paths.SettingsDir, "a.json")))["Count"]!, Is.EqualTo(3));
    }

    // Spec: a dependent skipped because what it needs failed has no copy calling the old one, so it doesn't block.
    [Test]
    public void FailedLib_SkippedUmmDependent_DoesNotBlock_StartsWithFixedLib()
    {
        NativeMod("m", "Plain");
        var good = File.ReadAllBytes(NativeDll("m"));
        File.WriteAllText(NativeDll("m"), "not a dll");
        var dir = UmmFixture.Write(_paths.ModsDir, "d", "ReturnsVoid.Load", i => i["Requirements"] = new JArray("m")).Path;
        UmmFixture.Edit(dir, reloadable: true, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        Assert.That(_report.Entries.Select(e => e.State), Is.EqualTo(new[] { ModState.Failed, ModState.Skipped }));

        Assert.That(s.Answer("m"), Is.EqualTo(new ReloadAnswer(null, null)));
        Assert.That(s.AlsoReloads("m"), Is.EqualTo(new[] { "d" }));
        Assert.That(_umm, Is.Null, "asking made no UMM host");

        File.WriteAllBytes(NativeDll("m"), good);
        Assert.That(s.Reload("m").Mods, Is.EqualTo(new[] { ("m", ModState.Loaded, (string?)null), ("d", ModState.Loaded, (string?)null) }));
        Assert.That(UnityModManagerNet.UnityModManager.FindMod("d"), Is.Not.Null);
    }

    // Ruling T8-SaveOnReload: UMM's Reload carries [SaveOnReload] statics over to the new copy's same-named type.
    [Test]
    public void Reload_Umm_SaveOnReloadStaticsKept_OthersReset()
    {
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "Main.Load").Path;
        UmmFixture.Edit(dir, reloadable: true, name: "Rl" + Guid.NewGuid().ToString("N"), statics: true);
        var s = Start();
        Type Main() => UnityModManagerNet.UnityModManager.FindMod("u")!.Assembly!.GetType("Fixtures.UmmMod.Main")!;
        var old = Main();
        old.GetField("Kept")!.SetValue(null, 7);
        old.GetField("Reset")!.SetValue(null, 7);
        old.GetField("KeptSettings")!.SetValue(null, Activator.CreateInstance(old.Assembly.GetType("Fixtures.UmmMod.FixtureSettings")!));

        s.Reload("u");

        var now = Main();
        Assert.That(now, Is.Not.SameAs(old));
        Assert.That(now.GetField("Kept")!.GetValue(null), Is.EqualTo(7));
        Assert.That(now.GetField("Reset")!.GetValue(null), Is.EqualTo(0));
        Assert.That(now.GetField("KeptSettings")!.GetValue(null), Is.Null, "its type is the old copy's: not carried");
        Assert.That(_log.Lines.Count(l => l.StartsWith("WARN") && l.Contains("KeptSettings")), Is.EqualTo(1));
    }

    // ── Switching ──

    HashSet<string> OffFile() => OffList.Read(_paths.OffListPath, _log);
    ModState ReportState(string id) => _report.Entries.Single(e => e.Mod.Id == id).State;
    static HashSet<string> Ids(params string[] ids) => new(ids, StringComparer.OrdinalIgnoreCase);

    [Test]
    public void Switch_OffToggleable_DisablesLive_WritesList()
    {
        NativeMod("a", "Good");
        var s = Start();
        var a = Native("a");

        var r = s.Switch("a", false);
        Assert.That(r.Live, Is.True);
        Assert.That(r.Also, Is.Empty);
        Assert.That(a.Enabled, Is.False);
        Assert.That(Native("a"), Is.SameAs(a), "still loaded: its own toggle, not an unload");
        Assert.That(Target.Value(), Is.EqualTo("base"));
        Assert.That(s.IsOn("a"), Is.False);
        Assert.That(OffFile(), Is.EquivalentTo(new[] { "a" }));
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    [Test]
    public void Switch_RaisesRestarted_ForGroupAndUnloaded()
    {
        NativeMod("lib", "Plain");
        DependentMod("d", "lib");
        var s = Start();
        var seen = new List<string>();
        s.Restarted += seen.Add;

        s.Switch("lib", false);

        Assert.That(seen.Distinct(), Is.EquivalentTo(new[] { "lib", "d" }));
    }

    [Test]
    public void Switch_WaitingForRestart_NoRestarted()
    {
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "NoToggle.Load").Path;
        UmmFixture.Edit(dir, reloadable: false, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        var seen = new List<string>();
        s.Restarted += seen.Add;

        Assert.That(s.Switch("u", false).Live, Is.False);

        Assert.That(seen, Is.Empty, "still running: what the diagnosis learned about it stands");
    }

    [Test]
    public void Reload_RaisesRestarted_ForSet()
    {
        NativeMod("lib", "Plain");
        DependentMod("d", "lib");
        NativeMod("other", "Good");
        var s = Start();
        var seen = new List<string>();
        s.Restarted += seen.Add;

        s.Reload("lib");

        Assert.That(seen.Distinct(), Is.EquivalentTo(new[] { "lib", "d" }));
    }

    [Test]
    public void Switch_OffNoToggle_UnloadsLive()
    {
        NativeMod("q", "Plain");
        var s = Start();

        Assert.That(s.Preview("q", false).Live, Is.True);
        s.Switch("q", false);

        Assert.That(s.Loaded.Native, Is.Empty);
        Assert.That(ReportState("q"), Is.EqualTo(ModState.Off));
        Assert.That(ReportFile()["q"].State, Is.EqualTo("off"));
        Assert.That(s.Rows.Single(r => r.Id == "q").Off, Is.True);
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    // Course Mod failed and AWC Submission Helper was skipped for it: neither has a copy to ask whether it is on.
    [Test]
    public void Switch_OffFailedAndSkipped_RowsAreOff_OnShowsTheFailureAgain()
    {
        NativeMod("a", "ThrowsInOnLoad");
        NativeMod("b", "Plain", ",\"requires\":{\"a\":\"*\"}");
        var s = Start();
        Assert.That((ReportState("a"), ReportState("b")), Is.EqualTo((ModState.Failed, ModState.Skipped)));
        MenuDot Dot(string id) { var r = s.Rows.Single(x => x.Id == id); return MenuModel.DotOf(r.State, r.Off, r.Error, 1); }
        Assert.That((Dot("a"), Dot("b")), Is.EqualTo((MenuDot.Failed, MenuDot.Attention)));

        s.Switch("a", false);
        Assert.That((Dot("a"), Dot("b")), Is.EqualTo((MenuDot.Off, MenuDot.Off)));

        s.Switch("a", true);
        Assert.That((Dot("a"), Dot("b")), Is.EqualTo((MenuDot.Failed, MenuDot.Off)));
    }

    [Test]
    public void Switch_OffThenOn_FreshCopyRuns()
    {
        NativeMod("q", "Plain");
        var s = Start();
        var old = Native("q").Instance.GetType().Assembly;
        string Version() => (string)Native("q").Instance.GetType().Assembly.GetType("Fixtures.Mods.Lib", true)!.GetMethod("Version")!.Invoke(null, null)!;

        s.Switch("q", false);
        ChangeConstant(NativeDll("q"), "lib-v1", "lib-v2");
        Assert.That(s.Preview("q", true).Live, Is.True);
        s.Switch("q", true);

        Assert.That(ReportState("q"), Is.EqualTo(ModState.Loaded));
        Assert.That(Version(), Is.EqualTo("lib-v2"));
        Assert.That(Native("q").Instance.GetType().Assembly.GetName().Name, Does.StartWith(old.GetName().Name + ".r"));
        Assert.That(s.Rows.Single(r => r.Id == "q").Mod, Is.SameAs(Native("q")));

        // Again: another fresh copy, not the first one back.
        var first = Native("q").Instance.GetType().Assembly;
        s.Switch("q", false);
        ChangeConstant(NativeDll("q"), "lib-v2", "lib-v3");
        s.Switch("q", true);
        Assert.That(Native("q").Instance.GetType().Assembly, Is.Not.SameAs(first));
        Assert.That(Version(), Is.EqualTo("lib-v3"));
    }

    [Test]
    public void Switch_OffAtLaunch_OnLoadsLive()
    {
        NativeMod("q", "Plain");
        var s = Start(off: Ids("q"));
        Assert.That(ReportState("q"), Is.EqualTo(ModState.Off));
        Assert.That(s.IsOn("Q"), Is.False);

        s.Switch("q", true);

        Assert.That(s.Loaded.Native.Select(m => m.Context.Id), Is.EqualTo(new[] { "q" }));
        Assert.That(OffFile(), Is.Empty);
        Assert.That(s.Rows.Single(r => r.Id == "q").State, Is.EqualTo(ModState.Loaded));
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    [Test]
    public void Switch_OffLib_TurnsDependentOff()
    {
        NativeMod("a", "Good");
        DependentMod("d", "a");
        var s = Start();

        var p = s.Preview("a", false);
        Assert.That(p.Also, Is.EqualTo(new[] { "d" }));
        Assert.That(p.Live, Is.True);
        s.Switch("a", false);

        Assert.That(OffFile(), Is.EquivalentTo(new[] { "a", "d" }));
        Assert.That(Native("a").Enabled, Is.False);
        Assert.That(s.Loaded.Native.Select(m => m.Context.Id), Is.EqualTo(new[] { "a" }), "d has no toggle: unloaded");
        Assert.That(ReportState("d"), Is.EqualTo(ModState.Off));
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    [Test]
    public void Switch_OnDependent_TurnsLibOn_BindsIt()
    {
        NativeMod("a", "Good");
        DependentMod("d", "a");
        var s = Start(off: Ids("a", "d"));
        Assert.That(s.Preview("d", true).Also, Is.EqualTo(new[] { "a" }));

        s.Switch("d", true);

        Assert.That(s.Loaded.Native.Select(m => m.Context.Id), Is.EqualTo(new[] { "a", "d" }));
        Assert.That(DepCall("d"), Is.EqualTo("lib-v1"));
        Assert.That(Native("d").Instance.GetType().Assembly.GetReferencedAssemblies().Select(r => r.Name),
            Does.Contain(Native("a").Instance.GetType().Assembly.GetName().Name), "d binds the copy that just started");
        Assert.That(OffFile(), Is.Empty);
    }

    [Test]
    public void Switch_UmmNoToggleUnmarked_NeedsRestart_FlipBackClears()
    {
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "NoToggle.Load").Path;
        UmmFixture.Edit(dir, reloadable: false, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        Assert.That(Foreign("u").CanToggle, Is.False);

        Assert.That(s.Preview("u", false).Live, Is.False);
        Assert.That(s.Switch("u", false).Live, Is.False);

        Assert.That(Foreign("u").Enabled, Is.True, "still loaded and running");
        Assert.That(OffFile(), Is.EquivalentTo(new[] { "u" }));
        Assert.That(s.NeedsRestart, Is.EqualTo(new[] { "u" }));

        Assert.That(s.Switch("u", true).Live, Is.True);
        Assert.That(s.NeedsRestart, Is.Empty);
        Assert.That(OffFile(), Is.Empty);
    }

    [Test]
    public void Switch_OffListNamesMissingMod_Ignored()
    {
        NativeMod("q", "Plain");
        Directory.CreateDirectory(_paths.LoaderDir);
        File.WriteAllText(_paths.OffListPath, "[\"gone\"]");
        var s = Start(OffFile());
        Assert.That(ReportState("q"), Is.EqualTo(ModState.Loaded));
        Assert.That(_log.Lines, Has.None.StartsWith("ERROR"));

        s.Switch("q", false);
        Assert.That(OffFile(), Is.EquivalentTo(new[] { "gone", "q" }));
        s.Switch("q", true);
        Assert.That(OffFile(), Is.EquivalentTo(new[] { "gone" }));
    }

    [Test]
    public void Switch_DependentAlreadyFailed_DoesNotBlock()
    {
        NativeMod("a", "Plain");
        DependentMod("d", "a");
        File.WriteAllText(Path.Combine(_paths.ModsDir, "d", "Dep.dll"), "not a dll");
        var s = Start();
        Assert.That(ReportState("d"), Is.EqualTo(ModState.Failed));

        Assert.That(s.Preview("a", false).Live, Is.True);
        s.Switch("a", false);
        Assert.That(ReportState("a"), Is.EqualTo(ModState.Off));
        Assert.That(ReportState("d"), Is.EqualTo(ModState.Failed));
    }

    // A dependent switched off for the restart still runs and calls the lib: the lib can't be unloaded under it.
    [Test]
    public void Switch_OffLib_DependentStillRunning_Blocks()
    {
        NativeMod("a", "Plain");
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "NoToggle.Load", i => i["Requirements"] = new JArray("a")).Path;
        UmmFixture.Edit(dir, reloadable: false, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        s.Switch("u", false);

        Assert.That(s.Preview("a", false).Live, Is.False);
        s.Switch("a", false);
        Assert.That(ReportState("a"), Is.EqualTo(ModState.Loaded));
        Assert.That(s.NeedsRestart, Is.EqualTo(new[] { "a", "u" }));
    }

    // Reloading a lib must not start a dependent that is off.
    [Test]
    public void Reload_Lib_LeavesOffDependentOff()
    {
        NativeMod("q", "Plain");
        DependentMod("d", "q");
        var s = Start(off: Ids("d"));

        Assert.That(s.Reload("q").Mods, Is.EqualTo(new[] { ("q", ModState.Loaded, (string?)null) }));
        Assert.That(ReportState("d"), Is.EqualTo(ModState.Off));
    }

    [Test]
    public void Switch_LiveStartFails_ReportsFailed_DoesNotThrow()
    {
        NativeMod("q", "Plain");
        var s = Start(off: Ids("q"));
        File.WriteAllText(NativeDll("q"), "not a dll");

        Assert.That(() => s.Switch("q", true), Throws.Nothing);
        Assert.That(ReportState("q"), Is.EqualTo(ModState.Failed));
        Assert.That(s.IsOn("q"), Is.True);
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    // A mod switched off through its own toggle stays off across a reload, its own or its lib's.
    [Test]
    public void Reload_ToggledOff_StaysOff()
    {
        NativeMod("q", "Plain");
        NativeMod("a", "Good", ",\"requires\":{\"q\":\"*\"}");
        var s = Start();
        s.Switch("a", false);
        Assert.That(Native("a").Enabled, Is.False);

        s.Reload("a");
        Assert.That(ReportState("a"), Is.EqualTo(ModState.Loaded));
        Assert.That(Native("a").Enabled, Is.False);
        Assert.That(Target.Value(), Is.EqualTo("base"));
        Assert.That(s.NeedsRestart, Is.Empty);

        s.Reload("q");
        Assert.That(ReportState("a"), Is.EqualTo(ModState.Loaded));
        Assert.That(Native("a").Enabled, Is.False);
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    // A UMM mod toggled off, then unloaded with its lib, comes back running when switched on: UMM's saved Enabled
    // (false, from before the unload) must not leave the fresh copy inactive.
    [Test]
    public void Switch_On_UmmToggledOffThenUnloadedWithLib_Runs()
    {
        NativeMod("l", "Plain");
        var dir = UmmFixture.Write(_paths.ModsDir, "d", "Main.Load", i => i["Requirements"] = new JArray("l")).Path;
        UmmFixture.Edit(dir, reloadable: true, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        s.Switch("d", false);
        Assert.That(Foreign("d").Enabled, Is.False, "off through its toggle");
        s.Switch("l", false);
        Assert.That(ReportState("d"), Is.EqualTo(ModState.Off), "unloaded with l");

        Assert.That(s.Switch("d", true).Live, Is.True);
        Assert.That(ReportState("d"), Is.EqualTo(ModState.Loaded));
        Assert.That(Foreign("d").Enabled, Is.True, "the fresh copy runs");
        Assert.That(s.NeedsRestart, Is.Empty);
    }

    // ── Celestine Client's switches: outside edits of the off list, and switches.json ──

    int _clientWrites;

    // As Celestine Client's edits come, each with a write time of its own: the session tells them apart by it.
    void ClientWrites(params string[] ids)
    {
        OffList.Write(_paths.OffListPath, ids);
        File.SetLastWriteTimeUtc(_paths.OffListPath, new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(++_clientWrites));
    }

    Dictionary<string, (bool On, bool Live)> SwitchesFile() =>
        JObject.Parse(File.ReadAllText(_paths.SwitchesPath))["mods"]!.ToDictionary(t => (string)t["id"]!, t => ((bool)t["on"]!, (bool)t["live"]!));

    [Test]
    public void Client_SwitchesToggleableUmm_Live_SwitchesFileFollows()
    {
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "Main.Load").Path;
        UmmFixture.Edit(dir, reloadable: false, name: "Rl" + Guid.NewGuid().ToString("N"));
        var s = Start();
        s.WriteSwitches();
        Assert.That(SwitchesFile()["u"], Is.EqualTo((true, true)), "its own toggle: live, though not reloadable");

        ClientWrites("U");
        var asked = s.OutsideSwitches();
        Assert.That(asked, Is.EqualTo(new[] { ("u", false) }), "ids compare ignoring case");
        foreach (var (id, on) in asked) s.Switch(id, on);
        Assert.That(Foreign("u").Enabled, Is.False);
        s.WriteSwitches();
        Assert.That(SwitchesFile()["u"], Is.EqualTo((false, true)));
        Assert.That(s.OutsideSwitches(), Is.Empty, "the switch's own write of the list asks for nothing");
        File.Delete(_paths.SwitchesPath);
        s.WriteSwitches();
        Assert.That(SwitchesFile()["u"], Is.EqualTo((false, true)), "written again once gone, though unchanged");

        ClientWrites();
        foreach (var (id, on) in s.OutsideSwitches()) s.Switch(id, on);
        Assert.That(Foreign("u").Enabled, Is.True);
        Assert.That(s.OutsideSwitches(), Is.Empty);
    }

    [Test]
    public void Switches_UmmWithoutToggleNotReloadable_NotLive_OffAtLaunchStartable()
    {
        var dir = UmmFixture.Write(_paths.ModsDir, "u", "NoToggle.Load").Path;
        UmmFixture.Edit(dir, reloadable: false, name: "Rl" + Guid.NewGuid().ToString("N"));
        NativeMod("a", "Good");
        var s = Start(Ids("a"));
        s.WriteSwitches();
        Assert.That(SwitchesFile()["u"], Is.EqualTo((true, false)));
        Assert.That(SwitchesFile()["a"], Is.EqualTo((false, true)), "off at launch, starts live");

        var t = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(_paths.SwitchesPath, t);
        s.WriteSwitches();
        Assert.That(File.GetLastWriteTimeUtc(_paths.SwitchesPath), Is.EqualTo(t), "unchanged: not written again");
    }

    [Test]
    public void OutsideSwitches_UnreadableList_SwitchesNothing_IdsOfNoModKept()
    {
        NativeMod("a", "Good");
        ClientWrites("a");
        var s = Start(OffFile());
        Assert.That(s.OutsideSwitches(), Is.Empty, "as at launch");

        File.WriteAllText(_paths.OffListPath, "[\"a\", ");
        File.SetLastWriteTimeUtc(_paths.OffListPath, new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.That(s.OutsideSwitches(), Is.Empty, "half a list is not an empty one");
        Assert.That(s.IsOn("a"), Is.False);

        ClientWrites("a", "gone");
        Assert.That(s.OutsideSwitches(), Is.Empty);
        s.Switch("a", true);
        Assert.That(OffFile(), Is.EquivalentTo(new[] { "gone" }));
    }
}
