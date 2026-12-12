using System;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class LoadingProgressTests
{
    static readonly string[] Names = { "AdofaiTweaks", "EnhancedEffectRemover", "OldMod", "JALib", "BetterCalibration", "JipperResourcePack", "KeyLimiter", "Quartz" };

    static LoadingProgress Make(int n, string? branch = null, bool isPublic = true, GameStartupLog? game = null) =>
        new(Names.Take(n).Select(x => (x, "1.0")).ToList(), "r150", "0.1.0", branch, isPublic, game);

    static ModOutcome O(string id, ModState s, string? error = null) =>
        new(new ModCandidate(id, id, "1.0", null, default, "", Array.Empty<Dependency>(), Array.Empty<string>(), 0, null), s, error, 0.01);

    [Test]
    public void MidLoad()
    {
        var p = Make(8);
        p.Done(O("AdofaiTweaks", ModState.Loaded)); p.Done(O("EnhancedEffectRemover", ModState.Loaded));
        p.Done(O("OldMod", ModState.Skipped, "needs ADOFAI r160 or later")); p.Done(O("JALib", ModState.Loaded));
        Assert.That(p.Line, Is.EqualTo("Loading BetterCalibration · 5 of 8 mods"));
        Assert.That(p.Current, Is.EqualTo("BetterCalibration"));
        Assert.That(p.Fraction, Is.EqualTo(5 / 9f).Within(1e-6));
        Assert.That(p.Tone, Is.EqualTo(BarTone.Acc));
        Assert.That(p.ForceDetails, Is.True);
    }

    [Test]
    public void CleanDone()
    {
        var p = Make(3);
        foreach (var x in Names.Take(3)) p.Done(O(x, ModState.Loaded));
        p.Phase = LoadPhase.Opening; p.Target = Scene.LevelSelect;
        Assert.That(p.Line, Is.EqualTo("3 mods loaded · Opening level select"));
        Assert.That(p.Tone, Is.EqualTo(BarTone.Ok));
        Assert.That(p.Problem, Is.False);
        p.Target = Scene.Calibration;
        Assert.That(p.Line, Is.EqualTo("3 mods loaded · Opening calibration"));
    }

    [Test]
    public void UnknownTarget()
    {
        var p = Make(3);
        foreach (var x in Names.Take(3)) p.Done(O(x, ModState.Loaded));
        p.Phase = LoadPhase.Opening;
        Assert.That(p.Line, Is.EqualTo("3 mods loaded · Starting ADOFAI"));
    }

    [Test]
    public void Preparing()
    {
        var p = Make(1);
        p.Done(O("AdofaiTweaks", ModState.Loaded));
        p.Phase = LoadPhase.Preparing;
        Assert.That(p.Line, Is.EqualTo("Preparing menu"));
    }

    [Test]
    public void AllFailed()
    {
        var p = Make(3);
        foreach (var x in Names.Take(3)) p.Done(O(x, ModState.Failed, "boom"));
        p.Phase = LoadPhase.Opening;
        Assert.That(p.Line, Is.EqualTo("0 of 3 mods loaded · 3 failed · Starting ADOFAI"));
        Assert.That(p.Tone, Is.EqualTo(BarTone.Bad));
        Assert.That(p.ForceDetails, Is.True);
    }

    [Test]
    public void SkippedAndFailed()
    {
        var p = Make(3);
        p.Done(O("AdofaiTweaks", ModState.Unsupported)); p.Done(O("EnhancedEffectRemover", ModState.Failed)); p.Done(O("OldMod", ModState.Loaded));
        p.Phase = LoadPhase.Waiting; p.Target = Scene.LevelSelect;
        Assert.That(p.Line, Is.EqualTo("1 of 3 mods loaded · 1 skipped · 1 failed · Opening level select"));
    }

    [Test]
    public void NoMods()
    {
        var p = Make(0);
        p.Phase = LoadPhase.Opening; p.Target = Scene.LevelSelect;
        Assert.That(p.Fraction, Is.EqualTo(1));
        Assert.That(p.Line, Is.EqualTo("No mods · Opening level select"));
        Assert.That(p.Problem, Is.False);
    }

    [Test]
    public void BranchLabel()
    {
        Assert.That(Make(0, "alpha", false).Branch, Is.EqualTo(" · beta branch \"alpha\""));
        Assert.That(Make(0, "alpha", true).Branch, Is.Null);
        Assert.That(Make(0, null, false).Branch, Is.Null);
        Assert.That(Make(0, "", false).Branch, Is.Null);
        Assert.That(Make(0).Corner, Is.EqualTo("ADOFAI r150 · Celestine 0.1.0"));
    }

    [Test]
    public void LineParts_LightTheModLoading_ThenWhereItGoes()
    {
        var p = Make(3);
        Assert.That(p.LineParts, Is.EqualTo(("Loading ", "AdofaiTweaks", " · 1 of 3 mods")));
        foreach (var x in Names.Take(3)) p.Done(O(x, ModState.Loaded));
        p.Phase = LoadPhase.Preparing;
        Assert.That(p.LineParts, Is.EqualTo(("Preparing menu", "", "")));
        p.Phase = LoadPhase.Opening; p.Target = Scene.LevelSelect;
        Assert.That(p.LineParts, Is.EqualTo(("3 mods loaded · ", "Opening level select", "")));
    }

    [Test]
    public void LineParts_KeepAngleBracketsAsText()
    {
        var p = new LoadingProgress(new[] { ("<b>Mod</b>", "1.0") }, "3.4.0", "0.1.0", null, true);
        Assert.That(p.LineParts.Lit, Is.EqualTo("<b>Mod</b>"));
    }

    [Test]
    public void GameLabel_JoinsVersionAndRelease()
    {
        Assert.That(LoadingProgress.GameLabel("3.4.0", "150"), Is.EqualTo("3.4.0 (r150)"));
        Assert.That(LoadingProgress.GameLabel("3.4.0", null), Is.EqualTo("3.4.0"));
        Assert.That(LoadingProgress.GameLabel(null, "150"), Is.EqualTo("r150"));
        Assert.That(LoadingProgress.GameLabel(null, null), Is.Null);
    }

    [Test]
    public void AGameStartupError_OpensDetails()
    {
        var g = new GameStartupLog();
        g.Add("no Steam", 1, true);
        Assert.That(Make(1, game: g).ForceDetails, Is.True);
        Assert.That(Make(1).ForceDetails, Is.False);
    }

    [Test]
    public void TheLine_NamesTheStep_AndModsOnlyWithTheDetails()
    {
        var p = Make(3);
        Assert.That(LoadingScreen.Line(p, details: false), Is.EqualTo(("Loading mods ", "0/3", "")));
        p.Done(O(Names[0], ModState.Loaded));
        Assert.That(LoadingScreen.Line(p, details: false), Is.EqualTo(("Loading mods ", "1/3", "")));
        Assert.That(LoadingScreen.Line(p, details: true), Is.EqualTo(p.LineParts));
        Assert.That(LoadingScreen.Line(Make(0), details: false), Is.EqualTo(Make(0).LineParts), "no mods: not 0/0");
        p.Phase = LoadPhase.Preparing;
        Assert.That(LoadingScreen.Line(p, details: false), Is.EqualTo(("Preparing menu", "", "")));
        p.Phase = LoadPhase.Opening; p.Target = Scene.LevelSelect;
        Assert.That(LoadingScreen.Line(p, details: false), Is.EqualTo(("", "Opening level select", "")));
    }

    [Test]
    public void AFrameHeldByAMod_DoesNotSkipTheDetailsOpening()
    {
        var t = LoadingScreen.Step(0f, true, 1.76f, 0.25f);
        Assert.That(t, Is.InRange(0.01f, 0.2f));
        var frames = 1;
        while (t < 1f) { t = LoadingScreen.Step(t, true, 1 / 60f, 0.25f); frames++; }
        Assert.That(frames, Is.InRange(14, 16));
        Assert.That(LoadingScreen.Step(1f, false, 1 / 60f, 0.25f), Is.LessThan(1f), "closes too");
        Assert.That(LoadingScreen.Step(0f, true, 1 / 60f, 0f), Is.EqualTo(1f), "animation off: at once");
    }
}
