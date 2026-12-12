using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MelonLoader;
using Mono.Cecil;
using NUnit.Framework;
using static Celestine.MelonRunner;

namespace Celestine.Tests;

/// <summary>The ML runner's relays, called as its components would call them (there is no Unity player loop here).</summary>
public class MelonRunnerTests
{
    string _root = "";
    ListLog _log = null!;
    MelonHost _host = null!;
    readonly List<IForeignMod> _loaded = new();

    static string Fixture => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.MelonMod.dll");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "melon-runner " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "Mods"));
        _host = new MelonHost(new GamePaths(_root), _log = new ListLog());
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var m in _loaded) new HarmonyLib.Harmony(m.Assembly!.FullName + ":" + m.Id).UnpatchSelf();
        _loaded.Clear();
        Directory.Delete(_root, true);
    }

    // A fixture copy named <name>, whose MelonInfo points at Fixtures.MelonMod.<type>.
    IForeignMod Load(string name, string type = "FixtureMelon")
    {
        var path = Path.Combine(_root, "Mods", name + ".dll");
        using (var asm = AssemblyDefinition.ReadAssembly(Fixture))
        {
            MelonFacadeTests.Rename(asm, name);
            var args = asm.CustomAttributes.Single(a => a.AttributeType.Name == "MelonInfoAttribute").ConstructorArguments;
            args[0] = new CustomAttributeArgument(args[0].Type, asm.MainModule.GetType("Fixtures.MelonMod." + type));
            asm.Write(path);
        }
        var (state, error, mod) = _host.Load(MelonInfoReader.Read(path)!, "2.9.0");
        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        _loaded.Add(mod!);
        return mod!;
    }

    static string[] Names(Cb c) => Overriders(c).Select(m => m.Info.Name).ToArray();

    [Test]
    public void Runner_ThrowingOnUpdate_LoggedOnce_OthersCalled()
    {
        var boom = Load("BoomMelon");
        var ok = Load("OkMelon");

        for (var i = 0; i < 3; i++) RunUpdate();

        Assert.That(MelonFacadeTests.Calls(ok).Count(c => c == "update"), Is.EqualTo(3));
        Assert.That(MelonFacadeTests.Calls(boom).Count(c => c == "update"), Is.EqualTo(3), "a throwing mod is still called");
        Assert.That(_log.Lines.Where(l => l.Contains("BoomMelon: OnUpdate threw")),
            Is.EqualTo(new[] { "ERROR BoomMelon: OnUpdate threw (further errors counted) update boom" }));

        boom.Unload();
        Assert.That(_log.Lines, Does.Contain("WARN BoomMelon: OnUpdate threw 3 times this session"));
    }

    [Test]
    public void Runner_ThrowingOnUpdate_ReachesModErrors()
    {
        Load("BoomMelon");
        var d = new Diagnosis(new GamePaths(_root), _log, _ => null, (_, _) => Array.Empty<string>(), () => null);
        ModErrors.Target = d;
        try
        {
            for (var i = 0; i < 3; i++) RunUpdate();
            d.Pump();
            Assert.That(d.ProblemsOf("BoomMelon").Single().Count, Is.EqualTo(3));
        }
        finally { ModErrors.Target = null; }
    }

    [Test]
    public void Runner_OnlyOverridersCalled()
    {
        Load("Updater");
        Load("Quiet", "QuietMelon");
        Load("Gui", "GuiMelon");

        Assert.That(Names(Cb.OnUpdate), Is.EqualTo(new[] { "Updater" }));
        Assert.That(Names(Cb.OnSceneWasLoaded), Is.EqualTo(new[] { "Updater" }));
        Assert.That(Names(Cb.OnApplicationQuit), Is.EqualTo(new[] { "Updater" }));
        Assert.That(Names(Cb.OnGUI), Is.EqualTo(new[] { "Gui" }));
        Assert.That(Names(Cb.OnFixedUpdate), Is.Empty);
        Assert.That(Names(Cb.OnLateUpdate), Is.Empty);
        Assert.That(Names(Cb.OnSceneWasUnloaded), Is.Empty);
    }

    [Test]
    public void Runner_NoOnGuiOverride_NoGuiComponent()
    {
        Load("Updater");
        Load("Quiet", "QuietMelon");
        Assert.That(NeedsGui, Is.False);

        Load("Gui", "GuiMelon");
        Assert.That(NeedsGui, Is.True);
    }

    // As ML: a coroutine started in init waits for the runner (its Start, after every mod loaded), then starts.
    [Test]
    public void Coroutine_FromInit_QueuedUntilDrained()
    {
        var m = Load("Co");
        Assert.That(MelonFacadeTests.Calls(m), Does.Not.Contain("coroutine"), "not run inside the mod's init");
        Assert.That(MelonCoroutines.Queued.Select(q => q.Owner), Is.EqualTo(new[] { m.Assembly }));

        MelonCoroutines.Drain(r => { r.MoveNext(); return null!; });

        Assert.That(MelonFacadeTests.Calls(m), Does.Contain("coroutine"));
        Assert.That(MelonCoroutines.Queued, Is.Empty);
        Assert.That(MelonCoroutines.Started.Select(s => s.Owner), Is.EqualTo(new[] { m.Assembly }), "recorded with its owner");
    }

    // As ML's SceneHandler: OnSceneWasLoaded at once, OnSceneWasInitialized at the second Update after it, before that frame's OnUpdate.
    [Test]
    public void Scene_InitializedOnSecondUpdate()
    {
        var m = Load("Scenes");

        SceneLoaded(3, "scnGame");
        RunUpdate();
        RunUpdate();

        Assert.That(MelonFacadeTests.Calls(m).SkipWhile(c => !c.StartsWith("loaded")),
            Is.EqualTo(new[] { "loaded 3 scnGame", "update", "initialized 3 scnGame", "update" }));
    }

    // OnApplicationQuit, then OnDeinitializeMelon, each once, whether Unity's quit message or Celestine's unload comes first.
    [Test]
    public void Quit_ThenDeinitialize_EachOnce()
    {
        var a = Load("A");
        ApplicationQuit();
        ApplicationQuit();
        a.Unload();
        Assert.That(MelonFacadeTests.Calls(a).Where(c => c is "quit" or "deinit"), Is.EqualTo(new[] { "quit", "deinit" }));

        _host = new MelonHost(new GamePaths(_root), _log);
        var b = Load("B");
        b.Unload();
        Assert.That(MelonFacadeTests.Calls(b).Where(c => c is "quit" or "deinit"), Is.EqualTo(new[] { "quit", "deinit" }));
    }
}
