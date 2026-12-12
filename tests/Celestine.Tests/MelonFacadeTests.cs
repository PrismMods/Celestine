using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fixtures;
using MelonLoader;
using MelonLoader.Utils;
using Mono.Cecil;
using NUnit.Framework;

namespace Celestine.Tests;

/// <summary>Fixtures.MelonMod is built against the real MelonLoader 0.7.3, so these load a real ML mod through the facade.</summary>
public class MelonFacadeTests
{
    string _root = "";
    ListLog _log = null!;
    MelonHost _host = null!;
    readonly List<IForeignMod> _loaded = new();

    static string Fixture => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.MelonMod.dll");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "melon-facade " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "Mods"));
        _host = new MelonHost(new GamePaths(_root), _log = new ListLog());
    }

    [TearDown]
    public void TearDown()
    {
        // The fixture's patch id is "<assembly>:<MelonInfo name>"; undo it so the next test starts from "base".
        foreach (var m in _loaded) new HarmonyLib.Harmony(m.Assembly!.FullName + ":" + m.Id).UnpatchSelf();
        _loaded.Clear();
        Directory.Delete(_root, true);
    }

    // A copy of the fixture in Mods/, edited with Cecil when a test needs another MelonInfo name or attribute.
    ModCandidate Melon(string file = "Fixtures.MelonMod.dll", Action<AssemblyDefinition>? edit = null)
    {
        var path = Path.Combine(_root, "Mods", file);
        if (edit == null) File.Copy(Fixture, path);
        else
        {
            using var asm = AssemblyDefinition.ReadAssembly(Fixture);
            edit(asm);
            asm.Write(path);
        }
        return MelonInfoReader.Read(path)!;
    }

    (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate c)
    {
        var r = _host.Load(c, "2.9.0");
        if (r.Mod != null) _loaded.Add(r.Mod);
        return r;
    }

    internal static List<string> Calls(IForeignMod m) => (List<string>)m.Assembly!.GetType("Fixtures.MelonMod.FixtureMelon", true)!.GetField("Calls")!.GetValue(null)!;

    internal static void Rename(AssemblyDefinition asm, string name)
        => asm.CustomAttributes.Single(a => a.AttributeType.Name == "MelonInfoAttribute").ConstructorArguments[1]
            = new CustomAttributeArgument(asm.MainModule.TypeSystem.String, name);

    [Test]
    public void FixtureMelon_LoadsAndInitializes()
    {
        var (state, error, mod) = Load(Melon());

        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        Assert.That(mod!.Id, Is.EqualTo("FixtureMelon"));
        Assert.That(mod.CanToggle, Is.False);
        // ML's order: Info, HarmonyInstance and Melon<T>.Instance set before OnEarlyInitializeMelon; PatchAll between it and OnInitializeMelon.
        var harmonyId = mod.Assembly!.FullName + ":FixtureMelon";
        Assert.That(Calls(mod), Is.EqualTo(new[] { $"early FixtureMelon {harmonyId} True base", "init melon" }));
        Assert.That(MelonTargets.Value(), Is.EqualTo("melon"));

        _host.LateStart();
        _host.LateStart();
        Assert.That(Calls(mod).Last(), Is.EqualTo("late"));
        Assert.That(Calls(mod).Count(c => c == "late"), Is.EqualTo(1));

        // Loaded after the late start: late-initialised at once, as in ML.
        var (_, _, second) = Load(Melon("Second.dll", a => Rename(a, "SecondMelon")));
        Assert.That(Calls(second!).Last(), Is.EqualTo("late"));
    }

    [Test]
    public void DontPatchAll_SkipsAutoPatch()
    {
        var c = Melon(edit: a =>
        {
            var ml = a.MainModule.AssemblyReferences.Single(r => r.Name == "MelonLoader");
            var attr = new TypeReference("MelonLoader", "HarmonyDontPatchAllAttribute", a.MainModule, ml);
            a.CustomAttributes.Add(new CustomAttribute(new MethodReference(".ctor", a.MainModule.TypeSystem.Void, attr) { HasThis = true }));
        });

        var (state, error, mod) = Load(c);

        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        Assert.That(Calls(mod!).Last(), Is.EqualTo("init base"));
        Assert.That(MelonTargets.Value(), Is.EqualTo("base"));
    }

    [Test]
    public void InitializeThrows_IsFailedWithMessage()
    {
        var (state, error, mod) = Load(Melon(edit: a => Rename(a, "FixtureMelonThrows")));

        Assert.That(state, Is.EqualTo(ModState.Failed));
        Assert.That(mod, Is.Null);
        Assert.That(error, Does.Contain("fixture init failed"));
        // A failed Melon keeps none of its patches.
        Assert.That(MelonTargets.Value(), Is.EqualTo("base"));

        // Others still load.
        Assert.That(Load(Melon("Other.dll", a => Rename(a, "OtherMelon"))).State, Is.EqualTo(ModState.Loaded));
    }

    [Test]
    public void Environment_PathsMatchMl()
    {
        Assert.That(MelonEnvironment.GameRootDirectory, Is.EqualTo(_root));
        Assert.That(MelonEnvironment.MelonBaseDirectory, Is.EqualTo(_root));
        Assert.That(MelonEnvironment.ModsDirectory, Is.EqualTo(Path.Combine(_root, "Mods")));
        Assert.That(MelonEnvironment.UserDataDirectory, Is.EqualTo(Path.Combine(_root, "UserData")));
        Assert.That(MelonEnvironment.UserLibsDirectory, Is.EqualTo(Path.Combine(_root, "UserLibs")));
        Assert.That(MelonUtils.UserDataDirectory, Is.EqualTo(MelonEnvironment.UserDataDirectory));
    }

    [Test]
    public void MelonLogger_Error_ReachesModErrors()
    {
        var d = new Diagnosis(new GamePaths(_root), _log, _ => null, (_, _) => Array.Empty<string>(), () => null);
        ModErrors.Target = d;
        try
        {
            var log = new MelonLogger.Instance("X");
            log.Error("bad {0}", 1);
            log.Error("bad two", new InvalidOperationException("boom"));
            MelonLogger.Error("nameless"); // no mod to blame
            d.Pump();
            Assert.That(d.ProblemsOf("X").Select(p => p.Text), Is.EquivalentTo(new[] { "bad 1", "bad two" }));
        }
        finally { ModErrors.Target = null; }
    }

    [Test]
    public void Logger_PrefixesName()
    {
        Assert.That(Load(Melon()).State, Is.EqualTo(ModState.Loaded));

        Assert.That(_log.Lines, Does.Contain("INFO [FixtureMelon] initialized"));
        Assert.That(_log.Lines, Does.Contain("INFO static line"));
        new MelonLogger.Instance("X").Warning("w {0}", 1);
        MelonLogger.Error("e", new InvalidOperationException("boom"));
        Assert.That(_log.Lines.Skip(_log.Lines.Count - 2), Is.EqualTo(new[] { "WARN [X] w 1", "ERROR e boom" }));
    }

    [Test]
    public void Preferences_EntryValueChangedFires()
    {
        var cat = MelonPreferences.CreateCategory("FacadeTest", "Facade test");
        var e = cat.CreateEntry("n", 3);
        var seen = new List<string>();
        e.OnEntryValueChanged.Subscribe((a, b) => seen.Add($"{a}->{b}"));

        e.Value = 3;
        e.Value = 5;

        Assert.That(seen, Is.EqualTo(new[] { "3->5" }));
        Assert.That(MelonPreferences.CreateCategory("FacadeTest"), Is.SameAs(cat));
        Assert.That(cat.CreateEntry("n", 0), Is.SameAs(e));
    }

    // Adds a method that calls Assembly.LoadFrom, never run: what a bootstrap that loads its real code from another DLL has (Quartz).
    static void AddLoadFrom(AssemblyDefinition asm)
    {
        var t = asm.MainModule.GetType("Fixtures.MelonMod.FixtureMelon");
        var m = new MethodDefinition("LoadPayload", Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.Private, asm.MainModule.TypeSystem.Void);
        var il = m.Body.GetILProcessor();
        il.Emit(Mono.Cecil.Cil.OpCodes.Ldstr, "payload.dll");
        il.Emit(Mono.Cecil.Cil.OpCodes.Call, asm.MainModule.ImportReference(typeof(System.Reflection.Assembly).GetMethod("LoadFrom", new[] { typeof(string) })));
        il.Emit(Mono.Cecil.Cil.OpCodes.Pop);
        il.Emit(Mono.Cecil.Cil.OpCodes.Ret);
        t.Methods.Add(m);
    }

    const string LoadsOwnCode = "Can't reload: it loads more of its own code with Assembly.LoadFrom, which only a restart starts fresh";

    [Test] public void WhyNotStartable_Plain_Null() => Assert.That(_host.WhyNotStartable(Melon()), Is.Null);

    [Test] public void WhyNotStartable_LoadsFrom_NeedsRestart() => Assert.That(_host.WhyNotStartable(Melon(edit: AddLoadFrom)), Is.EqualTo(LoadsOwnCode));

    [Test]
    public void WhyNotReloadable_LoadedLoadsFrom_NeedsRestart()
    {
        var (state, error, mod) = Load(Melon(edit: AddLoadFrom));
        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        Assert.That(_host.WhyNotReloadable(mod!.Id, mod), Is.EqualTo(LoadsOwnCode));
    }

    [Test]
    public void WhyNotReloadable_LoadedPlain_Null()
    {
        var (state, error, mod) = Load(Melon());
        Assert.That(state, Is.EqualTo(ModState.Loaded), error);
        Assert.That(_host.WhyNotReloadable(mod!.Id, mod), Is.Null);
    }
}
