using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class TriageTests
{
    [Test] public void Classify_MissingField_GameVersion()
    {
        var p = Triage.Classify("MissingFieldException: Field not found: UnityEngine.GameObject .scrHitErrorMeter.straightMeter Due to: Could not find field in class");
        Assert.That(p.Kind, Is.EqualTo(ProblemKind.GameVersion));
        Assert.That(p.Detail, Is.EqualTo("scrHitErrorMeter.straightMeter"));
    }

    [Test] public void Classify_MissingMethod_And_TypeLoad_GameVersion()
    {
        var m = Triage.Classify("System.MissingMethodException: Method not found: void scrPlanet.Foo()");
        Assert.That(m, Is.EqualTo(new Problem(ProblemKind.GameVersion, "scrPlanet.Foo")));
        var t = Triage.Classify("System.TypeLoadException: Could not load type 'Bar' from assembly 'Assembly-CSharp'.");
        Assert.That(t, Is.EqualTo(new Problem(ProblemKind.GameVersion, "Bar")));
    }

    // Course Mod checks for the members it needs itself and says so in its log line; no exception is thrown. It guesses the
    // game is too old, but says the same on the newest game: a missing member doesn't tell which of the two is behind.
    [Test] public void Classify_ModSaysGameTooOld_OnlyThatVersionsDiffer()
    {
        var p = Triage.Classify("This game version is too old for CourseMod; update the game. Missing: scrMarginTracker.progressiveXAcc");
        Assert.That(p, Is.EqualTo(new Problem(ProblemKind.GameVersion, "scrMarginTracker.progressiveXAcc")));
        const string bare = "Sorry, your game version is too old";
        Assert.That(Triage.Classify(bare), Is.EqualTo(new Problem(ProblemKind.GameVersion, bare)));
        Assert.That(Triage.Classify("could not update the game object").Kind, Is.EqualTo(ProblemKind.ModError));
    }

    [Test] public void Classify_FileNotFound_Missing()
    {
        var p = Triage.Classify("System.IO.FileNotFoundException: Could not load file or assembly 'JALib, Version=1.0.0.0, Culture=neutral' or one of its dependencies.");
        Assert.That(p, Is.EqualTo(new Problem(ProblemKind.Missing, "JALib")));
    }

    [Test] public void Classify_Wrapped_UsesInner()
    {
        var p = Triage.Classify("System.Reflection.TargetInvocationException: Exception has been thrown by the target of an invocation. ---> System.MissingFieldException: Field not found: UnityEngine.GameObject .scrHitErrorMeter.straightMeter Due to: x\n  at Foo.Bar ()");
        Assert.That(p.Kind, Is.EqualTo(ProblemKind.GameVersion));
        Assert.That(p.Detail, Is.EqualTo("scrHitErrorMeter.straightMeter"));
    }

    [Test] public void Classify_Prefixed_FindsExceptionType()
    {
        var p = Triage.Classify("load failed: System.MissingMethodException: Method not found: void scrPlanet.Foo()");
        Assert.That(p, Is.EqualTo(new Problem(ProblemKind.GameVersion, "scrPlanet.Foo")));
    }

    [Test] public void Classify_Other_ModError()
    {
        var p = Triage.Classify("NullReferenceException: Object reference not set to an instance of an object\n  at Foo.Bar ()");
        Assert.That(p, Is.EqualTo(new Problem(ProblemKind.ModError, "NullReferenceException: Object reference not set to an instance of an object")));
    }

    [Test] public void Frames_ReadsMonoAndUnityAndDmd()
    {
        var f = Triage.Frames("  at (wrapper dynamic-method) scrHitErrorMeter.DMD<scrHitErrorMeter::UpdateLayout>(scrHitErrorMeter,ErrorMeterSize,ErrorMeterShape)\n  at scrHitErrorMeter.Awake () [0x00077] in <fd03>:0 \nscrController:DMD<scrController::Awake>(scrController)\nUnityEngine.Object:Instantiate(GameObject)");
        Assert.That(f.Select(x => (x.Type, x.Method, x.PatchedType, x.PatchedMethod)), Is.EqualTo(new (string, string, string?, string?)[] {
            ("scrHitErrorMeter", "DMD<scrHitErrorMeter::UpdateLayout>", "scrHitErrorMeter", "UpdateLayout"),
            ("scrHitErrorMeter", "Awake", null, null),
            ("scrController", "DMD<scrController::Awake>", "scrController", "Awake"),
            ("UnityEngine.Object", "Instantiate", null, null) }));
    }

    [Test] public void Frames_Constructor_TypeAndMethod()
    {
        var f = Triage.Frames("  at Mine.Thing..ctor () [0x0] in <h>:0\n  at Mine.Thing..cctor () [0x0] in <h>:0\nMine.Thing:.ctor()");
        Assert.That(f.Select(x => (x.Type, x.Method)), Is.EqualTo(new[] {
            ("Mine.Thing", ".ctor"), ("Mine.Thing", ".cctor"), ("Mine.Thing", ".ctor") }));
    }

    [Test] public void Culprits_ModConstructor_Attributed()
    {
        var r = Triage.Culprits("  at Mine.Thing..ctor () [0x0] in <h>:0", t => t == "Mine.Thing" ? "Mine" : null, (t, m) => new string[0]);
        Assert.That(r, Is.EqualTo(new[] { "Mine" }));
    }

    static IReadOnlyList<string> None(string t, string m) => new string[0];

    [Test] public void Culprits_ModFrame_Wins()
    {
        var stack = "  at Mine.Thing.Run () [0x0] in <h>:0\n  at (wrapper dynamic-method) scrHitErrorMeter.DMD<scrHitErrorMeter::UpdateLayout>(scrHitErrorMeter)";
        var r = Triage.Culprits(stack, t => t == "Mine.Thing" ? "Mine" : null, (t, m) => new[] { "A", "B" });
        Assert.That(r, Is.EqualTo(new[] { "Mine" }));
    }

    [Test] public void Culprits_PatchedFrameAboveModFrame_Owners()
    {
        var stack = "  at (wrapper dynamic-method) scrHitErrorMeter.DMD<scrHitErrorMeter::UpdateLayout>(scrHitErrorMeter)\n  at Mine.Thing.Run () [0x0] in <h>:0";
        var r = Triage.Culprits(stack, t => t == "Mine.Thing" ? "Mine" : null, (t, m) => new[] { "A", "B" });
        Assert.That(r, Is.EqualTo(new[] { "A", "B" }));
    }

    [Test] public void Culprits_GameFrameAbovePatchedFrame_Empty()
    {
        var stack = "  at scrController.Hit () [0x0] in <h>:0\n  at (wrapper dynamic-method) scrController.DMD<scrController::Update>(scrController)";
        var r = Triage.Culprits(stack, _ => null, (t, m) => new[] { "A", "B" });
        Assert.That(r, Is.Empty);
    }

    [Test] public void Culprits_PatchedFrame_Owners()
    {
        var stack = "  at (wrapper dynamic-method) scrHitErrorMeter.DMD<scrHitErrorMeter::UpdateLayout>(scrHitErrorMeter)\n  at scrHitErrorMeter.Awake () [0x0] in <h>:0";
        var r = Triage.Culprits(stack, _ => null,
            (t, m) => t == "scrHitErrorMeter" && m == "UpdateLayout" ? new[] { "B", "A" } : new string[0]);
        Assert.That(r, Is.EqualTo(new[] { "B", "A" }));
    }

    [Test] public void Culprits_OnlySharedFrames_Empty()
    {
        var stack = "HarmonyLib.Foo:Bar()\nMonoMod.Utils.X:Y()\nCelestine.Z:Q()\nUnityEngine.Object:Instantiate(GameObject)\n  at System.Reflection.MethodBase.Invoke () [0x0] in <h>:0";
        var asked = new List<string>();
        var r = Triage.Culprits(stack, t => { asked.Add(t); return "X"; }, None);
        Assert.That(r, Is.Empty);
        Assert.That(asked, Is.Empty);
    }
}
