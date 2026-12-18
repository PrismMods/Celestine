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
        Assert.That(p.Fraction, Is.EqualTo(5 / 11f).Within(1e-6), "startup and 4 mods of startup, 8 mods, the menu and the opening");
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
        Assert.That(p.Fraction, Is.EqualTo(2 / 3f).Within(1e-6), "startup and the menu done, the opening still to go");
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

    static BarMotion Walk(params (double At, float From, float To, float Seconds)[] gos)
    {
        var m = new BarMotion();
        foreach (var g in gos) m.Go(g.At, g.From, g.To, g.Seconds);
        return m;
    }

    [Test]
    public void TheBar_KeepsMovingThroughASlowMod_AndNeverPassesItsEnd()
    {
        var m = Walk((10, 0.2f, 0.6f, 1.5f));
        for (var t = 10.1; t < 11.4; t += 0.1) Assert.That(m.At(t + 0.1).At, Is.GreaterThan(m.At(t).At + 0.005f), $"moving at {t:0.0}");
        Assert.That(m.Keys, Is.Ordered);
        Assert.That(m.Keys.Max(), Is.LessThanOrEqualTo(0.6f));
        Assert.That(m.At(100).At, Is.EqualTo(0.6f).Within(0.002f), "late: waits at the mod's end");
    }

    [Test]
    public void TheBar_HasNoJoltWhenAModFinishesEarly()
    {
        var m = Walk((0, 0f, 0.5f, 2f));
        var (at, speed) = m.At(0.8);
        m.Go(0.8, 0.5f, 0.7f, 0.5f);
        Assert.That(m.At(0.8).At, Is.EqualTo(at).Within(1e-5f), "goes on from where it was");
        Assert.That(m.At(0.8).Speed, Is.EqualTo(speed).Within(0.6f), "at about the speed it had");
        var fastest = m.Keys.Zip(m.Keys.Skip(1), (a, b) => (b - a) / BarMotion.Step).Max();
        Assert.That(fastest, Is.LessThan(2f), "no jump");
        m.Go(1.0, 0.1f, 0.2f, 1f);
        Assert.That(m.At(5).At, Is.GreaterThanOrEqualTo(m.At(1.0).At), "never goes back");
    }

    [Test]
    public void TheBar_GivesEachModTheTimeItTookLastLaunch()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "celestine-times-" + Guid.NewGuid().ToString("N"), "load-times.txt");
        try
        {
            Assert.That(LoadTimes.Expect(path, Names), Is.All.EqualTo(0.4f), "the first launch");
            LoadTimes.Write(path, new[] { O("A b", ModState.Loaded) with { Seconds = 3 }, O("C", ModState.Loaded) with { Seconds = 1 } },
                (LoadTimes.MenuStep, 0.5f), (LoadTimes.OpeningStep, 1.5f));
            var s = LoadTimes.Expect(path, new[] { "C", "A b", "new" });
            Assert.That(s, Is.EqualTo(new[] { 1f, 3f, 2f }), "the steps after the mods don't count towards a new mod's guess");
            var steps = LoadTimes.Expect(path, new[] { LoadTimes.MenuStep, LoadTimes.OpeningStep });
            Assert.That(steps, Is.EqualTo(new[] { 0.5f, 1.5f }));
            var p = new LoadingProgress(new[] { ("C", "1"), ("A b", "1"), ("new", "1") }, null, "0.1.0", null, true, null, s.Concat(steps).ToList());
            // Startup 2 (an average mod), the mods 6, the menu 0.5, the opening 1.5: 10 in all.
            Assert.That(Enumerable.Range(0, 6).Select(p.FractionAt), Is.EqualTo(new[] { 2 / 10f, 3 / 10f, 6 / 10f, 8 / 10f, 8.5f / 10f, 1f }).Within(1e-5f));
            p.Done(O("C", ModState.Loaded));
            p.Phase = LoadPhase.Preparing;
            Assert.That(p.Fraction, Is.EqualTo(0.8f).Within(1e-5f), "loading ended early: the menu's stretch all the same");
            p.Phase = LoadPhase.Loading;
            p.Done(O("A b", ModState.Loaded)); p.Done(O("new", ModState.Loaded));
            Assert.That((p.Fraction, p.Expected), Is.EqualTo((0.8f, 0.5f)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) < 1e-5f && a.Item2 == b.Item2),
                "after the last mod, the bar sets off across the menu's stretch");
            p.Phase = LoadPhase.Opening;
            Assert.That(p.Fraction, Is.EqualTo(0.85f).Within(1e-5f)); Assert.That(p.Expected, Is.EqualTo(1.5f));
            p.Phase = LoadPhase.Done;
            Assert.That(p.Fraction, Is.EqualTo(1f)); Assert.That(p.Expected, Is.EqualTo(0f));
            System.IO.File.WriteAllText(path, "junk\nNaN C\n-1 C\n");
            Assert.That(LoadTimes.Expect(path, new[] { "C" }), Is.EqualTo(new[] { 0.4f }));
        }
        finally { try { System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(path)!, true); } catch { } }
    }

    // The names native/celestine_screen.m reads.
    [Test]
    public void TheNativeScene_IsJsonWithBothPlacesOfEachItem()
    {
        UnityEngine.Rect a = new(1, 2, 3, 4), b = new(5, 6, 7, 8.5f);
        using var scene = new NativeScreen.Scene(1600, 250, true, false, (a, b), new UnityEngine.Color(1, 0, 0, 1), (b, a));
        scene.Logo(a, b);
        scene.Text(a, b, "\"모드\" <b>", 13, UnityEngine.Color.white, align: 2, oa: 0, details: true);
        scene.Text(a, b, "", 13, UnityEngine.Color.white);
        scene.Box(a, a, UnityEngine.Color.white, 4, line: 1);
        var j = Newtonsoft.Json.Linq.JObject.Parse(scene.Json());
        Assert.That(((float)j["w"]!, (float)j["ms"]!, (bool)j["open"]!, (bool)j["force"]!), Is.EqualTo((1600f, 250f, true, false)));
        Assert.That(j["bar"]!["o"]!.Select(x => (float)x), Is.EqualTo(new[] { 5, 6, 7, 8.5f }));
        Assert.That(j["clip"]!["c"]!.Select(x => (float)x), Is.EqualTo(new[] { 5, 6, 7, 8.5f }));
        Assert.That(j["items"]!.Select(x => (string)x["k"]!), Is.EqualTo(new[] { "logo", "text", "box" }), "no empty text");
        var t = j["items"]![1]!;
        Assert.That(((string)t["s"]!, (int)t["al"]!, (float)t["ca"]!, (float)t["oa"]!, (bool)t["d"]!, (float)t["size"]!), Is.EqualTo(("\"모드\" <b>", 2, 1f, 0f, true, 13f)));
    }
}
