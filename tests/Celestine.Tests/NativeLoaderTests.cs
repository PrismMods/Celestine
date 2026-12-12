using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fixtures;
using HarmonyLib;
using NUnit.Framework;

namespace Celestine.Tests;

[SetUpFixture]
public class PatchingSetup
{
    // Harmony's static constructor installs detours; the arm64 backend must be chosen first.
    [OneTimeSetUp]
    public void Init() => Patching.Init(new ListLog());
}

public class NativeLoaderTests
{
    string _root = "";
    GamePaths _paths = null!;
    ListLog _log = null!;
    LoadReport _report = null!;
    readonly List<LoadedMod> _loaded = new();
    LoadResult _result = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "Celestine " + Guid.NewGuid().ToString("N"));
        _paths = new GamePaths(_root);
        _log = new ListLog();
        _report = new LoadReport();
        Directory.CreateDirectory(_paths.ModsDir);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var m in _loaded) m.Context.Harmony.UnpatchSelf();
        _loaded.Clear();
        foreach (var f in _result?.Foreign ?? Array.Empty<IForeignMod>())
            if (f.Assembly != null) new Harmony(f.Assembly.FullName + ":" + f.Id).UnpatchSelf(); // a Melon's patch id
        _result = null!;
        UnityModManagerNet.UnityModManager.modEntries.Clear();
        Directory.Delete(_root, true);
    }

    static string Fixture => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "Fixtures.Mods.dll");

    void NativeMod(string id, string type, string? extra = null)
    {
        var d = Path.Combine(_paths.ModsDir, id);
        Directory.CreateDirectory(d);
        File.Copy(Fixture, Path.Combine(d, "Fixtures.Mods.dll"));
        File.WriteAllText(Path.Combine(d, "mod.json"),
            $$"""{"id":"{{id}}","version":"1.0.0","entry":{"assembly":"Fixtures.Mods.dll","type":"Fixtures.Mods.{{type}}"}{{extra}}}""");
    }

    Dictionary<string, (ModState State, string? Error)> Run(string? gameVersion = "2.9.0", Func<IForeignHost>? umm = null, Func<IForeignHost>? melon = null, ISet<string>? off = null)
    {
        var plan = LoadOrder.Plan(Discovery.Scan(_paths, _log));
        _result = NativeLoader.LoadAll(plan, _paths, gameVersion, _report, _log, umm: umm, melon: melon, off: off);
        _loaded.AddRange(_result.Native);
        var path = Path.Combine(_root, "r.json");
        _report.WriteAtomically(path);
        var mods = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["mods"]!;
        return mods.ToDictionary(t => (string)t["id"]!, t => ((ModState)Enum.Parse(typeof(ModState), (string)t["state"]!, true), (string?)t["error"]));
    }

    // AWC only accepts official UMM's own files, so under Celestine it can only ever refuse.
    [Test]
    public void IncompatibleMod_IsNeverStarted_AndSaysWhy()
    {
        var d = Directory.CreateDirectory(Path.Combine(_paths.ModsDir, "AWC")).FullName;
        File.WriteAllText(Path.Combine(d, "Info.json"), """{"Id":"AWCSubmissionHelper","Version":"1.0.2","AssemblyName":"x.dll","EntryMethod":"X.Load"}""");
        var started = 0;
        IForeignHost Umm() { started++; throw new InvalidOperationException("started"); }
        var r = Run(umm: Umm)["AWCSubmissionHelper"];
        Assert.That(r, Is.EqualTo((ModState.Unsupported, "doesn't work with Celestine: it only accepts official UnityModManager")));
        Assert.That(started, Is.Zero);

        _report = new LoadReport();
        Assert.That(Run(umm: Umm, off: new HashSet<string> { "AWCSubmissionHelper" })["AWCSubmissionHelper"].State, Is.EqualTo(ModState.Off), "switched off stays off, no complaint");
    }

    [Test]
    public void LoadEach_YieldsOnePerPlannedMod_InPlanOrder()
    {
        NativeMod("a", "Good");
        NativeMod("b", "GoodB");
        var plan = LoadOrder.Plan(Discovery.Scan(_paths, _log));
        var loaded = new List<LoadedMod>();
        using var e = NativeLoader.LoadEach(plan, _paths, "2.9.0", _report, _log, null, null, null, loaded, new List<IForeignMod>(), null).GetEnumerator();
        Assert.That(_log.Lines.Any(l => l.Contains("Loaded ")), Is.False, "nothing loads before the first step");
        var outcomes = new List<ModOutcome>();
        while (e.MoveNext()) outcomes.Add(e.Current);
        _loaded.AddRange(loaded);
        Assert.That(outcomes.Select(o => o.Mod.Id), Is.EqualTo(plan.Select(p => p.Mod.Id)));
        Assert.That(outcomes.Select(o => o.State), Is.All.EqualTo(ModState.Loaded));
        Assert.That(outcomes.Select(o => o.Seconds), Is.All.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void LoadEach_GoesOnAfterAFailure()
    {
        NativeMod("a", "ThrowsInOnLoad");
        NativeMod("good", "Good");
        var plan = LoadOrder.Plan(Discovery.Scan(_paths, _log));
        var loaded = new List<LoadedMod>();
        var outcomes = NativeLoader.LoadEach(plan, _paths, "2.9.0", _report, _log, null, null, null, loaded, new List<IForeignMod>(), null).ToList();
        _loaded.AddRange(loaded);
        Assert.That(outcomes.Select(o => (o.Mod.Id, o.State)), Is.EqualTo(new[] { ("a", ModState.Failed), ("good", ModState.Loaded) }));
        Assert.That(_log.Lines, Has.Some.Contains("Loaded good"));
    }

    [Test]
    public void LoadEach_LeavesNoGuardFile()
    {
        NativeMod("a", "ThrowsInOnLoad");
        NativeMod("good", "Good");
        var plan = LoadOrder.Plan(Discovery.Scan(_paths, _log));
        var loaded = new List<LoadedMod>();
        NativeLoader.LoadEach(plan, _paths, "2.9.0", _report, _log, null, null, null, loaded, new List<IForeignMod>(), null).ToList();
        _loaded.AddRange(loaded);
        Assert.That(File.Exists(_paths.StartingPath), Is.False);
    }

    [Test]
    public void Off_SkippedInPlace_StateOff_NoError()
    {
        NativeMod("a", "Good");
        NativeMod("b", "GoodB");
        var r = Run(off: new HashSet<string> { "a" });
        Assert.That(r["a"], Is.EqualTo((ModState.Off, (string?)null)));
        Assert.That(r["b"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(_report.Entries.Select(e => e.Mod.Id), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(Target.Value(), Is.EqualTo("base+B"), "a's OnLoad never ran");
        Assert.That(_log.Lines, Does.Contain("INFO a: off").And.None.StartsWith("WARN"));
    }

    [Test]
    public void Off_Dependent_SkippedWithReason()
    {
        NativeMod("a", "Good");
        NativeMod("b", "GoodB", ",\"requires\":{\"a\":\"*\"}");
        var r = Run(off: new HashSet<string> { "a" });
        Assert.That(r["b"], Is.EqualTo((ModState.Skipped, "needs a, which is off")));
    }

    [Test]
    public void Off_ReportFile_SaysOff()
    {
        NativeMod("a", "Good");
        Run(off: new HashSet<string> { "a" });
        Assert.That(File.ReadAllText(Path.Combine(_root, "r.json")), Does.Contain("\"state\": \"off\""));
    }

    [Test]
    public void Good_mod_loads_and_its_postfix_applies()
    {
        NativeMod("good", "Good");
        var r = Run();
        Assert.That(r["good"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(Target.Value(), Is.EqualTo("base+A"));
    }

    [Test]
    public void Given_store_is_the_one_mods_save_through()
    {
        NativeMod("good", "Good");
        var store = new SettingsStore(_paths.SettingsDir, _log);
        string? saved = null;
        store.Changed += (id, _) => saved = id;
        _loaded.AddRange(NativeLoader.LoadAll(LoadOrder.Plan(Discovery.Scan(_paths, _log)), _paths, "2.9.0", _report, _log, store).Native);
        var ctx = _loaded.Single().Context;
        ctx.Settings<Sample>();
        ctx.SaveSettings();
        Assert.That(saved, Is.EqualTo("good"));
    }

    [Test]
    public void Ctor_throw_marks_failed_others_load()
    {
        NativeMod("a", "ThrowsInCtor");
        NativeMod("good", "Good");
        var r = Run();
        Assert.That(r["a"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["a"].Error, Does.Contain("ctor boom").And.Not.Contain("TargetInvocation"));
        Assert.That(r["good"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(Target.Value(), Is.EqualTo("base+A"));
    }

    [Test]
    public void OnLoad_throw_marks_failed_and_unpatches_partial_patches()
    {
        NativeMod("a", "ThrowsInOnLoad");
        NativeMod("good", "Good");
        var r = Run();
        Assert.That(r["a"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["a"].Error, Does.Contain("onload boom"));
        Assert.That(r["good"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(Target.Value(), Is.EqualTo("base+A"));
    }

    [Test]
    public void Dependent_of_failed_mod_is_skipped()
    {
        NativeMod("a", "ThrowsInCtor");
        NativeMod("b", "Plain", ",\"requires\":{\"a\":\"*\"}");
        var r = Run();
        Assert.That(r["b"], Is.EqualTo((ModState.Skipped, "needs a, which failed")));
    }

    [Test]
    public void Disable_unpatches_only_that_mod()
    {
        NativeMod("a", "Good");
        NativeMod("b", "GoodB");
        Run();
        Assert.That(Target.Value(), Is.EqualTo("base+A+B"));
        var a = _loaded.Single(m => m.Context.Id == "a");
        a.Disable();
        Assert.That(a.Enabled, Is.False);
        Assert.That(Target.Value(), Is.EqualTo("base+B"));
        a.Enable();
        Assert.That(a.Enabled, Is.True);
        Assert.That(Target.Value(), Is.EqualTo("base+B+A"));
    }

    [Test]
    public void Umm_and_melon_candidates_are_unsupported()
    {
        var umm = Path.Combine(_paths.ModsDir, "U");
        Directory.CreateDirectory(umm);
        File.WriteAllText(Path.Combine(umm, "Info.json"), """{"Id":"umm","Version":"1.0.0","AssemblyName":"U.dll"}""");
        var melon = new ModCandidate("mel", "mel", "1.0.0", null, ModKind.Melon, Path.Combine(_paths.ModsDir, "M.dll"), new List<Dependency>(), new List<string>(), 0, null);
        var plan = LoadOrder.Plan(Discovery.Scan(_paths, _log)).Append(new Planned(melon, null)).ToList();
        NativeLoader.LoadAll(plan, _paths, "2.9.0", _report, _log);
        var path = Path.Combine(_root, "r.json");
        _report.WriteAtomically(path);
        var r = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["mods"]!
            .ToDictionary(t => (string)t["id"]!, t => ((string)t["state"]!, (string?)t["error"]));
        Assert.That(r["umm"], Is.EqualTo(("unsupported", "the UMM layer is not available")));
        Assert.That(r["mel"], Is.EqualTo(("unsupported", "the ML layer is not available")));
    }

    [Test]
    public void Umm_NoUmmMods_FactoryNeverCalled()
    {
        NativeMod("good", "Good");
        var calls = 0;
        var r = Run(umm: () => { calls++; throw new InvalidOperationException("must not start"); });
        Assert.That(r["good"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public void Umm_EntryFails_OthersStillLoad_DependentsSkipped()
    {
        UmmFixture.Write(_paths.ModsDir, "bad", "Throws.Load");
        UmmFixture.Write(_paths.ModsDir, "good", "ReturnsVoid.Load", i => i["LoadAfter"] = new Newtonsoft.Json.Linq.JArray("zlast"));
        UmmFixture.Write(_paths.ModsDir, "dep", "ReturnsVoid.Load", i => i["Requirements"] = new Newtonsoft.Json.Linq.JArray("bad"));
        UmmFixture.Write(_paths.ModsDir, "zlast", "ReturnsVoid.Load");
        NativeMod("native", "Plain", ",\"requires\":{\"good\":\"*\"}");
        var calls = 0;
        var r = Run(umm: () => { calls++; return new CelestineHost(_paths, _log); });

        Assert.That(calls, Is.EqualTo(1));
        Assert.That(r["bad"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["bad"].Error, Does.Contain("fixture entry threw"));
        Assert.That(r["dep"], Is.EqualTo((ModState.Skipped, "needs bad, which failed")));
        Assert.That(r["good"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(r["native"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(_result.Foreign.Select(f => f.Id), Is.EqualTo(new[] { "zlast", "good" }), "LoadAfter orders UMM mods");
    }

    [Test]
    public void Umm_HostFails_UmmModsFail_FactoryCalledOnce()
    {
        UmmFixture.Write(_paths.ModsDir, "a", "ReturnsVoid.Load");
        UmmFixture.Write(_paths.ModsDir, "b", "ReturnsVoid.Load");
        NativeMod("native", "Plain");
        var calls = 0;
        var r = Run(umm: () => { calls++; throw new FileNotFoundException("no UnityModManager.dll"); });
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(r["a"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["b"].Error, Does.Contain("no UnityModManager.dll"));
        Assert.That(r["native"].State, Is.EqualTo(ModState.Loaded));
    }

    // Fixtures.MelonMod in Mods/ under another MelonInfo name; a name ending in "Throws" fails OnInitializeMelon.
    void MelonMod(string name)
    {
        using var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "Fixtures.MelonMod.dll"));
        MelonFacadeTests.Rename(asm, name);
        asm.Write(Path.Combine(_paths.ModsDir, name + ".dll"));
    }

    [Test]
    public void Melon_NoMelons_FactoryNeverCalled()
    {
        NativeMod("good", "Good");
        var calls = 0;
        var r = Run(melon: () => { calls++; throw new InvalidOperationException("must not start"); });
        Assert.That(r["good"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public void Melon_InitFails_OthersLoad_DependentsSkipped()
    {
        MelonMod("BadMelonThrows");
        MelonMod("GoodMelon");
        NativeMod("dep", "Plain", ",\"requires\":{\"BadMelonThrows\":\"*\"}");
        NativeMod("native", "Plain", ",\"requires\":{\"GoodMelon\":\"*\"}");
        var calls = 0;
        var r = Run(melon: () => { calls++; return new MelonHost(_paths, _log); });

        Assert.That(calls, Is.EqualTo(1));
        Assert.That(r["BadMelonThrows"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["BadMelonThrows"].Error, Does.Contain("fixture init failed"));
        Assert.That(r["dep"], Is.EqualTo((ModState.Skipped, "needs BadMelonThrows, which failed")));
        Assert.That(r["GoodMelon"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(r["native"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(_result.Foreign.Select(f => f.Id), Is.EqualTo(new[] { "GoodMelon" }));
        Assert.That(_result.Foreign.Single().CanToggle, Is.False);
    }

    [Test]
    public void Melon_HostFails_MelonsFail_FactoryCalledOnce()
    {
        MelonMod("A");
        MelonMod("B");
        var calls = 0;
        var r = Run(melon: () => { calls++; throw new FileNotFoundException("no MelonLoader.dll"); });
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(r["A"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["B"].Error, Does.Contain("ML layer: ").And.Contain("no MelonLoader.dll"));
    }

    [Test]
    public void Game_version_outside_range_skips()
    {
        NativeMod("a", "Good", ",\"gameVersion\":\">=3.0.0\"");
        NativeMod("b", "Plain", ",\"gameVersion\":\">=2.0.0\"");
        var r = Run("2.9.0");
        Assert.That(r["a"], Is.EqualTo((ModState.Skipped, "needs game >=3.0.0, found 2.9.0")));
        Assert.That(r["b"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(Target.Value(), Is.EqualTo("base"));
    }

    [Test]
    public void Unreadable_game_version_skips_checks_and_warns()
    {
        NativeMod("a", "Good", ",\"gameVersion\":\">=3.0.0\"");
        var r = Run("2.9 beta!");
        Assert.That(r["a"].State, Is.EqualTo(ModState.Loaded));
        Assert.That(_log.Lines, Has.Some.EqualTo("WARN game version '2.9 beta!' is unreadable; skipping gameVersion checks"));
    }

    [Test]
    public void Unreadable_mod_range_skips()
    {
        NativeMod("a", "Good", ",\"gameVersion\":\">>x\"");
        var r = Run();
        Assert.That(r["a"], Is.EqualTo((ModState.Skipped, "unreadable gameVersion '>>x'")));
    }

    [Test]
    public void Null_game_version_skips_check()
    {
        NativeMod("a", "Good", ",\"gameVersion\":\">=3.0.0\"");
        Assert.That(Run(null)["a"].State, Is.EqualTo(ModState.Loaded));
    }

    [Test]
    public void Disable_when_OnDisable_throws_still_unpatches()
    {
        NativeMod("a", "ThrowsInOnDisable");
        Run();
        Assert.That(Target.Value(), Is.EqualTo("base+D"));
        _loaded.Single().Disable();
        Assert.That(_loaded.Single().Enabled, Is.False);
        Assert.That(Target.Value(), Is.EqualTo("base"));
        Assert.That(_log.Lines, Has.Some.StartsWith("ERROR a: OnDisable failed"));
    }

    [Test]
    public void Enable_when_OnEnable_throws_unpatches_and_stays_disabled()
    {
        NativeMod("a", "ThrowsInOnEnable");
        Run();
        var m = _loaded.Single();
        m.Disable();
        m.Enable();
        Assert.That(m.Enabled, Is.False);
        Assert.That(Target.Value(), Is.EqualTo("base"));
        Assert.That(_log.Lines, Has.Some.StartsWith("ERROR a: OnEnable failed"));
    }

    [Test]
    public void CanToggle_false_makes_enable_and_disable_noops()
    {
        NativeMod("a", "NoToggle");
        Run();
        var m = _loaded.Single();
        m.Disable();
        Assert.That(m.Enabled, Is.True);
        Assert.That(Target.Value(), Is.EqualTo("base+N"));
        m.Enable();
        Assert.That(Target.Value(), Is.EqualTo("base+N"));
    }

    [Test]
    public void NotAMod_type_fails()
    {
        NativeMod("a", "NotAMod");
        var r = Run();
        Assert.That(r["a"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["a"].Error, Does.Contain("does not derive from Celestine.Mod"));
    }

    [Test]
    public void Missing_type_fails()
    {
        NativeMod("a", "Nope");
        var r = Run();
        Assert.That(r["a"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["a"].Error, Does.Contain("Fixtures.Mods.Nope not found"));
    }

    [Test]
    public void Missing_dll_fails()
    {
        NativeMod("a", "Good");
        File.Delete(Path.Combine(_paths.ModsDir, "a", "Fixtures.Mods.dll"));
        var r = Run();
        Assert.That(r["a"].State, Is.EqualTo(ModState.Failed));
        Assert.That(r["a"].Error, Does.Contain("Fixtures.Mods.dll not found"));
    }

    [Test]
    public void Missing_entry_fails()
    {
        var d = Path.Combine(_paths.ModsDir, "a");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "mod.json"), """{"id":"a","version":"1.0.0"}""");
        var c = new ModCandidate("a", "a", "1.0.0", null, ModKind.Native, d, new List<Dependency>(), new List<string>(), 0, null);
        NativeLoader.LoadAll(new[] { new Planned(c, null) }, _paths, "2.9.0", _report, _log);
        var path = Path.Combine(_root, "r.json");
        _report.WriteAtomically(path);
        var m = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["mods"]![0]!;
        Assert.That(((string)m["state"]!, (string)m["error"]!), Is.EqualTo(("failed", "mod.json has no entry")));
    }

    [Test]
    public void Dependent_of_skipped_mod_is_skipped()
    {
        NativeMod("a", "Good", ",\"gameVersion\":\">=3.0.0\"");
        var d = Path.Combine(_paths.ModsDir, "b");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "mod.json"), """{"id":"b","version":"1.0.0","requires":{"a":"*"},"entry":{"assembly":"x.dll","type":"X"}}""");
        // Plan only sees mod.json, so 'a' is plannable; the loader then skips it on gameVersion and must skip b.
        var r = Run("2.9.0");
        Assert.That(r["a"].State, Is.EqualTo(ModState.Skipped));
        Assert.That(r["b"], Is.EqualTo((ModState.Skipped, "needs a, which was skipped")));
    }

    [Test]
    public void File_log_writes_format_and_rotates()
    {
        var dir = Path.Combine(_root, "Logs");
        var first = new FileLog(dir, "celestine");
        first.Info("one");
        first.For("mod").Error("bad", new InvalidOperationException("x"));
        var lines = File.ReadAllLines(Path.Combine(dir, "latest.log"));
        Assert.That(lines[0], Does.Match(@"^\[\d\d:\d\d:\d\d\.\d{3}\] \[INFO\] \[celestine\] one$"));
        Assert.That(lines[1], Does.Match(@"^\[\d\d:\d\d:\d\d\.\d{3}\] \[ERROR\] \[mod\] bad$"));
        Assert.That(lines[2], Does.Contain("InvalidOperationException: x"));
        first.Dispose();
        new FileLog(dir, "celestine").Info("two");
        Assert.That(File.ReadAllText(Path.Combine(dir, "previous.log")), Does.Contain("one"));
        Assert.That(File.ReadAllText(Path.Combine(dir, "latest.log")), Does.Contain("two").And.Not.Contain("one"));
    }

    [Test]
    public void A_failed_log_write_is_dropped_not_thrown()
    {
        var log = new FileLog(Path.Combine(_root, "Logs"), "celestine");
        log.Dispose(); // writing to the closed file throws ObjectDisposedException inside
        Assert.DoesNotThrow(() => log.Info("lost"));
        Assert.DoesNotThrow(() => log.For("mod").Error("lost", new InvalidOperationException("x")));
    }
}
