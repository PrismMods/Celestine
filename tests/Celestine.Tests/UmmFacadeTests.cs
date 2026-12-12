using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Fixtures;
using HarmonyLib;
using AssemblyDefinition = Mono.Cecil.AssemblyDefinition;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityModManagerNet;

namespace Celestine.Tests;

/// <summary>The shape of AdofaiTweaks 2.8.0's KeyLimiterSettings, as XmlSerializer sees it. Defaults differ from the fixture file.</summary>
public class KeyLimiterSettings : UnityModManager.ModSettings
{
    public bool IsEnabled { get; set; } = true;
    public bool IsExpanded { get; set; }
    public List<KeyCode> ActiveKeys { get; set; } = new(); // XmlSerializer adds to a list it finds, so a non-empty default would stay
    public List<ushort> ActiveAsyncKeys { get; set; } = new();
    public bool ShowKeyViewer { get; set; } = true;
    public bool ViewerOnlyGameplay { get; set; }
    public bool AnimateKeys { get; set; }
    public float KeyViewerSize { get; set; }
    public float KeyViewerXPos { get; set; }
    public float KeyViewerYPos { get; set; }
    public bool LimitKeyOnCLS { get; set; }
    public bool LimitKeyOnMainScreen { get; set; }
    public Color PressedOutlineColor { get; set; }
    public Color ReleasedOutlineColor { get; set; }
    public Color PressedBackgroundColor { get; set; }
    public Color ReleasedBackgroundColor { get; set; }
    public Color PressedTextColor { get; set; }
    public Color ReleasedTextColor { get; set; }

    public override string GetPath(UnityModManager.ModEntry modEntry) => Path.Combine(modEntry.Path, "KeyLimiterSettings.xml");
}

public class PlainSettings : UnityModManager.ModSettings
{
    public int N;
}

public class UmmFacadeTests
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    string _root = "";
    ListLog _log = null!;
    CelestineHost _host = null!;

    static string Fixture => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.UmmMod.dll");
    static string Data(string file) => Path.Combine(TestContext.CurrentContext.TestDirectory, "data", file);

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "umm-facade " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _host = new CelestineHost(new GamePaths(_root), _log = new ListLog());
    }

    [TearDown]
    public void TearDown()
    {
        UnityModManager.modEntries.Clear();
        Directory.Delete(_root, true);
    }

    string ModDir(string id)
    {
        var dir = Path.Combine(_root, "Mods", id);
        Directory.CreateDirectory(dir);
        return dir;
    }

    ModCandidate Mod(string id, string entryMethod, string? gameVersion = null, string? managerVersion = null)
    {
        var dir = ModDir(id);
        File.Copy(Fixture, Path.Combine(dir, "Fixtures.UmmMod.dll"));
        var info = new JObject
        {
            ["Id"] = id, ["DisplayName"] = id + " name", ["Version"] = "1.2.3", ["AssemblyName"] = "Fixtures.UmmMod.dll",
            ["EntryMethod"] = entryMethod, ["HomePage"] = "https://example.invalid/" + id,
        };
        if (gameVersion != null) info["GameVersion"] = gameVersion;
        if (managerVersion != null) info["ManagerVersion"] = managerVersion;
        File.WriteAllText(Path.Combine(dir, "Info.json"), info.ToString());
        return UmmInfo.Read(dir);
    }

    static UnityModManager.ModEntry Entry(string dir) => new(new UnityModManager.ModInfo { Id = "AdofaiTweaks", Version = "2.8.0" }, dir + Path.DirectorySeparatorChar);

    [Test]
    public void ModSettings_LoadsUmmWrittenXml()
    {
        var dir = ModDir("AdofaiTweaks");
        File.Copy(Data("KeyLimiterSettings.xml"), Path.Combine(dir, "KeyLimiterSettings.xml"));

        var s = UnityModManager.ModSettings.Load<KeyLimiterSettings>(Entry(dir));

        Assert.That(s.IsEnabled, Is.False);
        Assert.That(s.IsExpanded, Is.True);
        Assert.That(s.ActiveKeys, Is.Empty);
        Assert.That(s.ShowKeyViewer, Is.False);
        Assert.That(s.AnimateKeys, Is.True);
        Assert.That(s.KeyViewerSize, Is.EqualTo(100f));
        Assert.That(s.KeyViewerXPos, Is.EqualTo(0.89f));
        Assert.That(s.KeyViewerYPos, Is.EqualTo(0.03f));
        Assert.That(s.ReleasedTextColor, Is.EqualTo(new Color(0f, 0f, 0f, 1f)));
    }

    [Test]
    public void ModSettings_SaveRoundTrips()
    {
        var dir = ModDir("AdofaiTweaks");
        var file = Path.Combine(dir, "KeyLimiterSettings.xml");
        File.Copy(Data("KeyLimiterSettings.xml"), file);
        var entry = Entry(dir);

        UnityModManager.ModSettings.Load<KeyLimiterSettings>(entry).Save(entry);

        Assert.That(File.ReadAllText(file), Is.EqualTo(File.ReadAllText(Data("KeyLimiterSettings.xml"))));

        // No override: <mod folder>/Settings.xml, through the generic Save.
        Assert.That(new PlainSettings().GetPath(entry), Is.EqualTo(Path.Combine(entry.Path, "Settings.xml")));
        UnityModManager.ModSettings.Save(new PlainSettings { N = 5 }, entry);
        Assert.That(File.Exists(Path.Combine(dir, "Settings.xml")));
        Assert.That(UnityModManager.ModSettings.Load<PlainSettings>(entry).N, Is.EqualTo(5));
    }

    [Test]
    public void JALibReflectionNames_Exist()
    {
        var me = typeof(UnityModManager.ModEntry);
        foreach (var name in new[] { "mActive", "mErrorOnLoading", "mAssembly" })
            Assert.That(me.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.IsPrivate, Is.True, name);
        foreach (var name in new[] { "Info", "Version", "OnSessionStart", "OnSessionStop" })
            Assert.That(me.GetField(name, BindingFlags.Instance | BindingFlags.Public), Is.Not.Null, name);
        var load = me.GetMethod("Load", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
        Assert.That(load?.ReturnType, Is.EqualTo(typeof(bool)));
        Assert.That(load!.MethodImplementationFlags & MethodImplAttributes.NoInlining, Is.EqualTo(MethodImplAttributes.NoInlining));

        var getParams = typeof(UnityModManager).GetMethod("get_Params", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(((UnityModManager.Param)getParams!.Invoke(null, null)!).ModParams, Is.Not.Null);

        var logger = typeof(UnityModManager.Logger);
        Assert.That(logger.GetField("buffer", Any)?.GetValue(null), Is.InstanceOf<List<string>>());
        Assert.That(logger.GetField("history", Any)?.GetValue(null), Is.InstanceOf<List<string>>());
        Assert.That((int)logger.GetField("historyCapacity", Any)!.GetValue(null)!, Is.GreaterThan(0));
    }

    [Test]
    public void ModLogger_Error_ReachesModErrors()
    {
        var d = new Diagnosis(new GamePaths(_root), _log, _ => null, (_, _) => Array.Empty<string>(), () => null);
        ModErrors.Target = d;
        try
        {
            var logger = new UnityModManager.ModEntry.ModLogger("Mod");
            logger.Error("bad one");
            logger.Critical("bad two");
            logger.LogException("key", new InvalidOperationException("boom"));
            logger.LogException(new InvalidOperationException("boom2"));
            d.Pump();
            Assert.That(d.ProblemsOf("Mod").Select(p => p.Text), Is.EquivalentTo(new[] { "bad one", "bad two", "key", "boom2" }));
        }
        finally { ModErrors.Target = null; }
    }

    [Test]
    public void UmmModLogger_LogExceptionNull_DoesNotThrow()
    {
        var logger = new UnityModManager.ModEntry.ModLogger("Mod");
        Assert.DoesNotThrow(() => logger.LogException(null!));
        Assert.DoesNotThrow(() => logger.LogException(null!, null!));
    }

    [Test]
    public void Logger_WritesIdPrefixAndJALibsBufferedLines()
    {
        var buffer = (List<string>)typeof(UnityModManager.Logger).GetField("buffer", Any)!.GetValue(null)!;
        var history = (List<string>)typeof(UnityModManager.Logger).GetField("history", Any)!.GetValue(null)!;
        lock (buffer) buffer.Add("[JALib] buffered");

        new UnityModManager.ModEntry.ModLogger("Mod").Log("hello");

        Assert.That(_log.Lines, Is.EqualTo(new[] { "INFO [JALib] buffered", "INFO [Mod] hello" }));
        Assert.That(history.Last(), Is.EqualTo("[Mod] hello"));
        lock (buffer) Assert.That(buffer, Is.Empty);
    }

    [Test]
    public void EntryMethod_BoolTrue_IsLoadedActiveAndBindsUmmMembers()
    {
        var (state, error, mod) = _host.Load(Mod("mainmod", "Fixtures.UmmMod.Main.Load"), "2.9.4");

        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        Assert.That(mod!.Id, Is.EqualTo("mainmod"));
        Assert.That(mod.Enabled && mod.CanToggle && mod.HasGUI, Is.True);
        var dir = Path.Combine(_root, "Mods", "mainmod") + Path.DirectorySeparatorChar;
        var seen = (List<string>)UnityModManager.FindMod("mainmod")!.Assembly!.GetType("Fixtures.UmmMod.Main")!.GetField("Seen")!.GetValue(null)!;
        Assert.That(seen, Is.EqualTo(new[]
        {
            "param=True", "listed=True", "id=mainmod", "name=mainmod name", "assembly=Fixtures.UmmMod.dll",
            "home=https://example.invalid/mainmod", "version=1.2.3/1.2.3/1.2.3", "path=" + dir, "active=False", "asm=True",
            "mods=" + Path.Combine(_root, "Mods"), "find=True", "settings=1@" + dir + "Settings.xml", "json=parsed/4.5.6",
            "toggle=True",
        }));
        Assert.That(_log.Lines, Does.Contain("INFO [mainmod] main loaded"));
        Assert.That(_log.Lines, Does.Contain("ERROR [mainmod] [Error] an error line"));

        mod.OnMenuShown();
        mod.OnGUI();
        mod.OnMenuHidden();
        mod.SetEnabled(false);
        Assert.That(mod.Enabled, Is.False);
        mod.Unload();
        Assert.That(seen.Skip(15), Is.EqualTo(new[] { "show", "gui", "hide", "save", "toggle=False", "unload" }));
    }

    [Test]
    public void EntryMethod_BoolFalse_IsFailed()
    {
        var (state, error, mod) = _host.Load(Mod("falsemod", "Fixtures.UmmMod.ReturnsFalse.Load"), "2.9.4");

        Assert.That(state, Is.EqualTo(ModState.Failed));
        Assert.That(error, Does.Contain("returned false"));
        Assert.That(mod, Is.Null);
        Assert.That(UnityModManager.FindMod("falsemod")!.ErrorOnLoading, Is.True);
    }

    // Course Mod logs why it can't run, then returns false: one failure, told once, in the mod's words.
    [TestCase("ReturnsFalseSayingWhy", "the mod's own reason")]
    [TestCase("ReturnsFalse", "load failed: entry method Fixtures.UmmMod.ReturnsFalse.Load returned false")]
    public void EntryMethod_BoolFalse_IsOneProblem(string entry, string text)
    {
        var d = new Diagnosis(new GamePaths(_root), _log, _ => null, (_, _) => Array.Empty<string>(), () => null);
        ModErrors.Target = d;
        try
        {
            _host.Load(Mod("falsemod", $"Fixtures.UmmMod.{entry}.Load"), "2.9.4");
            d.Pump();
            Assert.That(d.ProblemsOf("falsemod").Select(p => (p.Text, p.Count)), Is.EqualTo(new[] { (text, 1) }));
            Assert.That(_log.Lines, Has.Some.Contains("load failed: entry method"), "the log still has it");
        }
        finally { ModErrors.Target = null; }
    }

    [Test]
    public void EntryMethod_Void_IsLoaded()
    {
        var (state, error, mod) = _host.Load(Mod("voidmod", "Fixtures.UmmMod.ReturnsVoid.Load"), "2.9.4");

        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        Assert.That(mod!.Enabled, Is.True);
        Assert.That(mod.CanToggle, Is.False);
        Assert.That(_log.Lines, Does.Contain("INFO [voidmod] void entry ran"));
    }

    [Test]
    public void SetEnabled_WithoutOnToggle_KeepsRunningButRecordsOff()
    {
        var mod = _host.Load(Mod("notoggle", "Fixtures.UmmMod.ReturnsVoid.Load"), null).Mod!;
        mod.SetEnabled(false);
        var entry = UnityModManager.FindMod("notoggle")!;
        Assert.That(entry.Active && mod.Enabled, Is.True, "no OnToggle: it cannot stop");
        Assert.That(entry.Enabled, Is.False, "the player's off sticks");
        var param = (UnityModManager.Param)typeof(UnityModManager).GetMethod("get_Params", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        Assert.That(param.ModParams.Find(p => p.Id == "notoggle")!.Enabled, Is.False);
    }

    [Test]
    public void SetEnabled_OnToggleRefuses_RecordsNothing()
    {
        var mod = _host.Load(Mod("refuses", "Fixtures.UmmMod.ReturnsVoid.Load"), null).Mod!;
        var entry = UnityModManager.FindMod("refuses")!;
        entry.OnToggle = (_, on) => on; // will not stop
        mod.SetEnabled(false);
        Assert.That(entry.Active && entry.Enabled, Is.True);
        var param = (UnityModManager.Param)typeof(UnityModManager).GetMethod("get_Params", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        Assert.That(param.ModParams.Find(p => p.Id == "refuses")!.Enabled, Is.True);
    }

    // JALib's bootstraps LoadFrom JALib.dll and each JA mod: inside a UMM mod folder that load is rewritten too, so the
    // sibling binds to 0Harmony_UMM and its Harmony.Patch goes through UmmBridge.
    [Test]
    public void LoadFrom_InUmmModFolder_IsRewrittenAndPatchesThroughBridge()
    {
        const string id = "celestine.tests.loadfrom";
        var boot = Mod("boot", "Fixtures.UmmMod.ReturnsVoid.Load");
        var sibling = Path.Combine(boot.Path, "Fixtures.UmmSibling.dll");
        using (var a = AssemblyDefinition.ReadAssembly(Fixture))
        {
            a.Name.Name = "Fixtures.UmmSibling";
            a.MainModule.Name = "Fixtures.UmmSibling.dll";
            a.Write(sibling);
        }
        // A Celestine mod's folder (mod.json, no Info.json) under the same Mods/: its LoadFrom stays the runtime's.
        var native = Path.Combine(ModDir("native"), "NativeSide.dll");
        using (var a = AssemblyDefinition.CreateAssembly(new Mono.Cecil.AssemblyNameDefinition("NativeSide", new Version(1, 0)), "NativeSide", Mono.Cecil.ModuleKind.Dll))
            a.Write(native);
        _host = new CelestineHost(new GamePaths(_root), _log);
        Assert.That(Assembly.LoadFrom(native).Location, Does.EndWith(Path.Combine("native", "NativeSide.dll")), "not byte-loaded");
        Assert.That(_host.Load(boot, null).State, Is.EqualTo(ModState.Loaded));

        var load = UnityModManager.FindMod("boot")!.Assembly!.GetType("Fixtures.UmmMod.Bootstrap")!.GetMethod("LoadSibling")!;
        var asm = (Assembly)load.Invoke(null, new object[] { sibling })!;
        Assert.That(asm.GetReferencedAssemblies().Select(r => r.Name), Does.Contain("0Harmony_UMM").And.Not.Contain("0Harmony"));
        Assert.That(ModAssemblies.IsMod(asm), Is.True, "UmmBridge routes its patches");
        Assert.That(load.Invoke(null, new object[] { sibling }), Is.SameAs(asm), "one identity");

        var patches = asm.GetType("Fixtures.UmmMod.Patches")!;
        var target = typeof(UmmTargets).GetMethod(nameof(UmmTargets.LoadedFrom))!;
        try
        {
            patches.GetMethod("Prefix")!.Invoke(null, new object[] { id, target });
            Assert.That(UmmTargets.LoadedFrom(), Is.EqualTo("umm"));
            Assert.That(patches.GetMethod("Owners")!.Invoke(null, new object[] { target }), Is.EqualTo(new[] { id }), "in 0Harmony_UMM's registry");
            Assert.That(Harmony.GetPatchInfo(target)!.Prefixes.Select(p => p.owner), Is.EqualTo(new[] { id }), "mirrored onto HarmonyX");
        }
        finally { patches.GetMethod("Remove")!.Invoke(null, new object[] { id }); }
    }

    [Test]
    public void Host_ClaimsJALibPatchTargets_BeforeAnyModLoads()
    {
        foreach (var (folder, type, method) in new[] { ("JALib", typeof(UmmTargets), nameof(UmmTargets.HostClaimed)), ("JACtor", typeof(UmmCtorTarget), ".ctor") })
        {
            var dir = ModDir(folder);
            File.WriteAllText(Path.Combine(dir, "Info.json"), "{\"Id\":\"" + folder + "\"}");
            UmmHarmonyTests.WriteJALibStandIn(Path.Combine(dir, "JALib.dll"), type, method);
        }
        _host = new CelestineHost(new GamePaths(_root), _log);
        Assert.That(UmmBridge.IsNativeOwned(typeof(UmmTargets).GetMethod(nameof(UmmTargets.HostClaimed))!), Is.True, "method");
        Assert.That(UmmBridge.IsNativeOwned(typeof(UmmCtorTarget).GetConstructor(Type.EmptyTypes)!), Is.True, "constructor");
    }

    [Test]
    public void EntryMethod_Throws_IsFailedWithMessage()
    {
        var (state, error, mod) = _host.Load(Mod("throwmod", "Fixtures.UmmMod.Throws.Load"), "2.9.4");

        Assert.That(state, Is.EqualTo(ModState.Failed));
        Assert.That(error, Does.Contain("fixture entry threw"));
        Assert.That(mod, Is.Null);
    }

    [Test]
    public void EntryMethod_Missing_IsFailed()
    {
        var (state, error, _) = _host.Load(Mod("nomethod", "Fixtures.UmmMod.Nowhere.Load"), "2.9.4");

        Assert.That(state, Is.EqualTo(ModState.Failed));
        Assert.That(error, Does.Contain("Fixtures.UmmMod.Nowhere.Load"));
    }

    [Test]
    public void GameVersion_TooOld_IsSkipped_ManagerVersion_OnlyLogged()
    {
        var (state, error, _) = _host.Load(Mod("newgame", "Fixtures.UmmMod.ReturnsVoid.Load", gameVersion: "2.10.0"), "2.9.4");
        Assert.That(state, Is.EqualTo(ModState.Skipped));
        Assert.That(error, Does.Contain("2.10.0"));

        Assert.That(_host.Load(Mod("newmanager", "Fixtures.UmmMod.ReturnsVoid.Load", managerVersion: "9.0.0"), "2.9.4").State, Is.EqualTo(ModState.Loaded));
        Assert.That(_log.Lines.Any(l => l.StartsWith("WARN") && l.Contains("newmanager") && l.Contains("9.0.0")), Is.True);
    }

    [Test]
    public void FindMod_ReturnsEntryById()
    {
        _host.Load(Mod("findme", "Fixtures.UmmMod.ReturnsVoid.Load"), null);

        Assert.That(UnityModManager.FindMod("findme")?.Info.Id, Is.EqualTo("findme"));
        Assert.That(UnityModManager.FindMod("nobody"), Is.Null);
    }

    // Ruling T8-UMM: UMM draws Reload for a mod whose assembly has a type with [EnableReloading]. T8-JALib: never for JALib's.
    [Test]
    public void UmmReloadable_FollowsUmmRule()
    {
        IForeignMod? Loaded(string id, string entry, bool reloadable, bool jalib = false)
        {
            var c = Mod(id, entry);
            UmmFixture.Edit(c.Path, reloadable, jalib);
            return _host.Load(c, null).Mod;
        }

        var plain = Loaded("plain", "Fixtures.UmmMod.ReturnsVoid.Load", reloadable: false)!;
        Assert.That(_host.WhyNotReloadable("plain", plain), Is.EqualTo("Can't reload: UMM reloads only mods marked [EnableReloading]"));
        Assert.That(UnityModManager.FindMod("plain")!.CanReload, Is.False);

        var marked = Loaded("marked", "Fixtures.UmmMod.ReturnsVoid.Load", reloadable: true)!;
        Assert.That(_host.WhyNotReloadable("marked", marked), Is.Null);
        Assert.That(UnityModManager.FindMod("marked")!.CanReload, Is.True);

        var ja = Loaded("ja", "Fixtures.UmmMod.ReturnsVoid.Load", reloadable: true, jalib: true)!;
        Assert.That(_host.WhyNotReloadable("ja", ja), Is.Not.Null, "a JALib mod, even marked");

        // A marked mod whose entry fails stays reloadable (its fixed DLL can be tried); an unmarked one doesn't.
        Assert.That(Loaded("failsmarked", "Fixtures.UmmMod.Throws.Load", reloadable: true), Is.Null);
        Assert.That(_host.WhyNotReloadable("failsmarked", null), Is.Null);
        Assert.That(Loaded("fails", "Fixtures.UmmMod.Throws.Load", reloadable: false), Is.Null);
        Assert.That(_host.WhyNotReloadable("fails", null), Is.Not.Null);
    }

    [Test]
    public void UmmTeardown_SavesHidesAndUnloads()
    {
        var mod = _host.Load(Mod("down", "Fixtures.UmmMod.Main.Load"), null).Mod!;
        var entry = UnityModManager.FindMod("down")!;
        var seen = (List<string>)entry.Assembly!.GetType("Fixtures.UmmMod.Main")!.GetField("Seen")!.GetValue(null)!;
        var save = entry.OnSaveGUI!;
        entry.OnSaveGUI = e => { save(e); throw new InvalidOperationException("save threw"); };
        var before = seen.Count;

        Assert.DoesNotThrow(() => _host.Teardown(mod));

        Assert.That(seen.Skip(before), Is.EqualTo(new[] { "save", "toggle=False", "unload" }), "a throwing step doesn't stop the rest");
        Assert.That(UnityModManager.modEntries, Does.Not.Contain(entry));
        Assert.That(_log.Lines.Any(l => l.StartsWith("ERROR") && l.Contains("down") && l.Contains("OnSaveGUI")), Is.True);
    }

    static int _loadPostfixRuns;
    static void LoadPostfix() => _loadPostfixRuns++;

    [Test]
    public void ModEntryLoad_IsPatchable()
    {
        var h = new Harmony("celestine.tests.umm-facade");
        _loadPostfixRuns = 0;
        try
        {
            h.Patch(typeof(UnityModManager.ModEntry).GetMethod("Load"), postfix: new HarmonyMethod(typeof(UmmFacadeTests), nameof(LoadPostfix)));
            _host.Load(Mod("patched", "Fixtures.UmmMod.ReturnsVoid.Load"), null);
            Assert.That(_loadPostfixRuns, Is.EqualTo(1));
        }
        finally { h.UnpatchSelf(); }
    }
}
