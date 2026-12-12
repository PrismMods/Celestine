using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityModManagerNet;

namespace Celestine.Tests;

/// <summary>Writes a UMM mod folder around Fixtures.UmmMod.dll.</summary>
static class UmmFixture
{
    public static ModCandidate Write(string modsDir, string id, string entryMethod, Action<JObject>? edit = null)
    {
        var dir = Path.Combine(modsDir, id);
        Directory.CreateDirectory(dir);
        File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "Fixtures.UmmMod.dll"), Path.Combine(dir, "Fixtures.UmmMod.dll"));
        var info = new JObject { ["Id"] = id, ["Version"] = "1.0.0", ["AssemblyName"] = "Fixtures.UmmMod.dll", ["EntryMethod"] = "Fixtures.UmmMod." + entryMethod };
        edit?.Invoke(info);
        File.WriteAllText(Path.Combine(dir, "Info.json"), info.ToString());
        return UmmInfo.Read(dir);
    }

    /// <summary>
    /// Rewrites the mod's DLL: UMM's [EnableReloading] on Main when <paramref name="reloadable"/>, a reference to JALib
    /// when <paramref name="jalib"/>, and a name of its own when <paramref name="name"/> is given. <paramref name="statics"/>
    /// adds to Main <c>static int Kept</c> and <c>static FixtureSettings KeptSettings</c> with UMM's [SaveOnReload], and an unmarked <c>static int Reset</c>.
    /// </summary>
    public static void Edit(string dir, bool reloadable, bool jalib = false, string? name = null, bool statics = false)
    {
        var dll = Path.Combine(dir, "Fixtures.UmmMod.dll");
        using var a = Mono.Cecil.AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(dll)));
        var m = a.MainModule;
        if (name != null) { a.Name.Name = name; m.Name = name + ".dll"; }
        if (reloadable)
        {
            var attr = new Mono.Cecil.TypeReference("UnityModManagerNet", "EnableReloadingAttribute", m, m.AssemblyReferences.Single(r => r.Name == "UnityModManager"));
            m.GetType("Fixtures.UmmMod.Main").CustomAttributes.Add(new Mono.Cecil.CustomAttribute(new Mono.Cecil.MethodReference(".ctor", m.TypeSystem.Void, attr) { HasThis = true }));
        }
        if (statics)
        {
            var main = m.GetType("Fixtures.UmmMod.Main");
            var attr = new Mono.Cecil.TypeReference("UnityModManagerNet", "SaveOnReloadAttribute", m, m.AssemblyReferences.Single(r => r.Name == "UnityModManager"));
            Mono.Cecil.FieldDefinition Field(string n, Mono.Cecil.TypeReference t, bool marked)
            {
                var f = new Mono.Cecil.FieldDefinition(n, Mono.Cecil.FieldAttributes.Public | Mono.Cecil.FieldAttributes.Static, t);
                if (marked) f.CustomAttributes.Add(new Mono.Cecil.CustomAttribute(new Mono.Cecil.MethodReference(".ctor", m.TypeSystem.Void, attr) { HasThis = true }));
                main.Fields.Add(f);
                return f;
            }
            Field("Kept", m.TypeSystem.Int32, true);
            Field("KeptSettings", m.GetType("Fixtures.UmmMod.FixtureSettings"), true);
            Field("Reset", m.TypeSystem.Int32, false);
        }
        if (jalib) m.AssemblyReferences.Add(new Mono.Cecil.AssemblyNameReference("JALib", new Version(1, 0)));
        a.Write(dll);
    }
}

public class UmmRunnerTests
{
    string _root = "";

    [SetUp]
    public void SetUp() => _root = Path.Combine(Path.GetTempPath(), "umm-runner " + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        UnityModManager.modEntries.Clear();
        Directory.Delete(_root, true);
    }

    [Test]
    public void Runner_ThrowingMod_LoggedOnce_OthersStillCalled()
    {
        var paths = new GamePaths(_root);
        var log = new ListLog();
        var host = new CelestineHost(paths, log);
        var thrower = host.Load(UmmFixture.Write(paths.ModsDir, "thrower", "ReturnsVoid.Load"), null).Mod!;
        host.Load(UmmFixture.Write(paths.ModsDir, "counter", "ReturnsVoid.Load"), null);
        var dts = new List<float>();
        UnityModManager.FindMod("thrower")!.OnUpdate = (_, _) => throw new InvalidOperationException("update boom");
        UnityModManager.FindMod("counter")!.OnUpdate = (_, dt) => dts.Add(dt);

        for (var i = 0; i < 3; i++) Runner.Tick("OnUpdate", e => e.OnUpdate, 0.25f);

        Assert.That(dts, Is.EqualTo(new[] { 0.25f, 0.25f, 0.25f }));
        Assert.That(log.Lines.Where(l => l.Contains("thrower: OnUpdate threw")),
            Is.EqualTo(new[] { "ERROR thrower: OnUpdate threw (further errors counted) update boom" }));

        thrower.Unload();
        Assert.That(log.Lines.Last(), Is.EqualTo("WARN thrower: OnUpdate threw 3 times this session"));
    }

    [Test]
    public void Runner_ThrowingMod_ReachesModErrors()
    {
        var paths = new GamePaths(_root);
        var log = new ListLog();
        var d = new Diagnosis(paths, log, _ => null, (_, _) => Array.Empty<string>(), () => null);
        new CelestineHost(paths, log).Load(UmmFixture.Write(paths.ModsDir, "thrower", "ReturnsVoid.Load"), null);
        UnityModManager.FindMod("thrower")!.OnUpdate = (_, _) => throw new InvalidOperationException("update boom");
        ModErrors.Target = d;
        try
        {
            for (var i = 0; i < 3; i++) Runner.Tick("OnUpdate", e => e.OnUpdate, 0f);
            d.Pump();
            Assert.That(d.ProblemsOf("thrower").Single().Count, Is.EqualTo(3));
        }
        finally { ModErrors.Target = null; }
    }

    [Test]
    public void Runner_SkipsInactiveEntries()
    {
        var paths = new GamePaths(_root);
        var host = new CelestineHost(paths, new ListLog());
        var mod = host.Load(UmmFixture.Write(paths.ModsDir, "toggler", "ReturnsVoid.Load"), null).Mod!;
        var calls = 0;
        var entry = UnityModManager.FindMod("toggler")!;
        entry.OnToggle = (_, _) => true;
        entry.OnLateUpdate = (_, _) => calls++;

        mod.SetEnabled(false);
        Runner.Tick("OnLateUpdate", e => e.OnLateUpdate, 0f);
        Assert.That(calls, Is.Zero);
        mod.SetEnabled(true);
        Runner.Tick("OnLateUpdate", e => e.OnLateUpdate, 0f);
        Assert.That(calls, Is.EqualTo(1));
    }

    string? WhyNotStartable(Action<string>? edit, bool reloadable = true, bool jalib = false, bool loadedBefore = false)
    {
        var mod = UmmFixture.Write(_root, "start", "Main.Load");
        UmmFixture.Edit(mod.Path, reloadable, jalib);
        edit?.Invoke(mod.Path);
        var host = new CelestineHost(new GamePaths(_root), new ListLog());
        if (loadedBefore) host.Load(mod, null);
        return host.WhyNotStartable(mod);
    }

    [Test] public void WhyNotStartable_Marked_Null() => Assert.That(WhyNotStartable(null), Is.Null);

    // Off at launch: no copy of it ever ran, so a first load is a launch-time load, marked or not.
    [Test] public void WhyNotStartable_UnmarkedNeverLoaded_Null() => Assert.That(WhyNotStartable(null, reloadable: false), Is.Null);

    [Test]
    public void WhyNotStartable_UnmarkedLoadedBefore_NotMarked() =>
        Assert.That(WhyNotStartable(null, reloadable: false, loadedBefore: true), Is.EqualTo("Can't reload: UMM reloads only mods marked [EnableReloading]"));

    // As any mod off at launch: JALib starts it as it would have at launch.
    [Test] public void WhyNotStartable_JALibNeverLoaded_Null() => Assert.That(WhyNotStartable(null, jalib: true), Is.Null);

    [Test]
    public void WhyNotStartable_JALibLoadedBefore_No() =>
        Assert.That(WhyNotStartable(null, jalib: true, loadedBefore: true), Is.EqualTo("Can't reload: JALib and its mods reload through JALib"));

    [Test]
    public void WhyNotStartable_Unreadable_SaysWhy() =>
        Assert.That(WhyNotStartable(d => File.WriteAllText(Path.Combine(d, "Fixtures.UmmMod.dll"), "not a dll")), Does.StartWith("Can't start: "));
}
