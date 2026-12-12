using System;
using System.Linq;
using NUnit.Framework;
using UnityModManagerNet;

namespace Celestine.Tests;

public class NoticeTextTests
{
    [TearDown] public void English() => MenuText.Current = MenuLang.En;

    static string Name(string id) => id == "q" ? "Quartz" : id.ToUpperInvariant();

    [Test]
    public void NoticeText_OneMod_GameVersion()
    {
        var (title, body) = NoticeText.Of(new Notice(new[] { "q" }, ProblemKind.GameVersion, "Foo.bar", false), Name);
        Assert.That(title, Is.EqualTo("Quartz is causing errors"));
        Assert.That(body, Does.StartWith("Made for a different game version"));
        Assert.That(body, Does.Contain("Turn it off, or update it if a newer version exists"));
    }

    [Test]
    public void NoticeText_Missing_NamesWhatIsMissing_ModError_AdvisesTellingTheAuthor()
    {
        Assert.That(NoticeText.KindLine(ProblemKind.Missing, "Foo.dll"), Is.EqualTo("Missing something it needs: Foo.dll"));
        Assert.That(NoticeText.KindLine(ProblemKind.ModError, "boom"), Is.EqualTo("Error in the mod"));
        Assert.That(NoticeText.Advice(ProblemKind.ModError), Is.EqualTo("Turn it off and tell its author"));
    }

    static ModProblem P(ProblemKind k, string detail, int n) => new(k, detail, "text", "", n, new[] { "q" });

    // KeyLimiter's one failed save is two log lines ("can't save …" and its exception): the player sees one problem.
    [Test]
    public void Conflict_LineNamesBothMods()
    {
        var p = new ModProblem(ProblemKind.Conflict, "scrController.Hit", "", "", 1, new[] { "a", "b" });
        Assert.That(NoticeText.Line(p, id => id.ToUpper()), Is.EqualTo("A and B change the same game code (scrController.Hit)"));
        Assert.That(NoticeText.Advice(ProblemKind.Conflict), Is.EqualTo("These two mods change the same game code; turn one of them off."));
    }

    // A conflict is one fact, not a tally of errors: its line has no count.
    [Test]
    public void Count_ConflictHasNone()
    {
        Assert.That(NoticeText.Count(ProblemKind.Conflict, 1), Is.Null);
        Assert.That(NoticeText.Count(ProblemKind.ModError, 1), Is.EqualTo("1 error"));
        var lines = NoticeText.Lines(new[] { new ModProblem(ProblemKind.Conflict, "X.Y", "", "", 1, new[] { "a", "b" }) }, Name);
        Assert.That(lines.Single().Problem, Is.EqualTo(ProblemKind.Conflict));
    }

    // Details: a conflict reads in the menu's language and names the mods, not the raw English report.
    [Test]
    public void Details_ConflictLocalized()
    {
        MenuText.Current = MenuLang.Ko;
        var p = new ModProblem(ProblemKind.Conflict, "X.Y", "a and b change X.Y", "", 1, new[] { "a", "b" });
        var e = new ModProblem(ProblemKind.ModError, "boom", "boom happened", "at A.B ()\n  at C.D ()", 1, new[] { "a" });
        Assert.That(NoticeText.Details(new[] { p, e }, id => id.ToUpper()),
            Is.EqualTo("A, B: 같은 게임 코드를 바꿉니다 (X.Y)\n\nboom happened\nat A.B ()\nat C.D ()"));
    }

    // The Problems view is rebuilt when its stamp changes: the same method clashing with another mod must change it.
    [Test]
    public void Stamp_ChangesWithTheConflictPair()
    {
        ModProblem C(string other) => new(ProblemKind.Conflict, "X.Y", "", "", 1, new[] { "a", other });
        Assert.That(NoticeText.Stamp(new[] { C("b") }), Is.Not.EqualTo(NoticeText.Stamp(new[] { C("c") })));
        Assert.That(NoticeText.Stamp(new[] { C("b") }), Is.EqualTo(NoticeText.Stamp(new[] { C("b") })));
    }

    [Test]
    public void Lines_SameWords_MergedWithTotal()
    {
        var lines = NoticeText.Lines(new[] { P(ProblemKind.ModError, "can't save", 1), P(ProblemKind.GameVersion, "A.b", 2), P(ProblemKind.ModError, "InvalidOperationException", 1) }, Name);
        Assert.That(lines.Select(l => (l.Kind, l.Count)), Is.EqualTo(new[] { ("Error in the mod", 2), ("Made for a different game version", 2) }));
        Assert.That(lines[0].Advice, Is.EqualTo("Turn it off and tell its author"));
    }

    // A mod error's detail is its text's first line; a missing member's is not.
    [Test]
    public void Details_FirstLineSaidOnce()
    {
        var own = new ModProblem(ProblemKind.ModError, "boom", "boom", "  at A.B ()\n", 1, new[] { "q" });
        var version = new ModProblem(ProblemKind.GameVersion, "Foo.bar", "Field not found: Foo.bar", "", 1, new[] { "q" });
        Assert.That(NoticeText.Details(new[] { own, version }), Is.EqualTo("boom\nat A.B ()\n\nFoo.bar\nField not found: Foo.bar"));
    }

    [Test]
    public void Errors_One_Singular() =>
        Assert.That((NoticeText.Errors(1), NoticeText.Errors(3)), Is.EqualTo(("1 error", "3 errors")));

    [Test]
    public void NoticeText_TwoMods_ListsBoth()
    {
        var (title, _) = NoticeText.Of(new Notice(new[] { "q", "b" }, ProblemKind.ModError, "x", false), Name);
        Assert.That(title, Is.EqualTo("One of these mods is causing errors: Quartz, B"));
    }

    [Test]
    public void NoticeText_Crash()
    {
        var (title, body) = NoticeText.Of(new Notice(new[] { "q" }, ProblemKind.ModError, "", true), Name);
        Assert.That(title, Is.EqualTo("Quartz was turned off because the game closed while it was starting"));
        Assert.That(body, Is.Empty);
    }

    [Test]
    public void NoticeText_Incompatible()
    {
        var (title, body) = NoticeText.Of(new Notice(new[] { "q" }, ProblemKind.Incompatible, "", false), Name);
        Assert.That(title, Is.EqualTo("Quartz doesn't work with Celestine"));
        Assert.That(body, Is.EqualTo("It only accepts official UnityModManager, so Celestine didn't start it."));
    }

    [Test]
    public void NoticeText_FollowsTheMenuLanguage()
    {
        MenuText.Current = MenuLang.Ko;
        var (title, _) = NoticeText.Of(new Notice(new[] { "q" }, ProblemKind.GameVersion, "", false), Name);
        Assert.That(title, Is.EqualTo(MenuText.Table["{0} is causing errors"].Ko.Replace("{0}", "Quartz")));
    }

    [Test]
    public void GameVersionAdvice_WithHint_Switch()
    {
        var hint = new UpdateHint(null, "3.3.2 r140", "public", true);
        Assert.That(NoticeText.KindLine(ProblemKind.GameVersion, "Foo.bar", hint), Is.EqualTo("Made for game 3.3.2 r140"));
        Assert.That(NoticeText.Advice(ProblemKind.GameVersion, hint), Is.EqualTo("Switch the game to the public branch"));
    }

    [Test]
    public void GameVersionAdvice_WithHint_Wait()
    {
        var hint = new UpdateHint(null, "3.3.2 r140", "public", false);
        Assert.That(NoticeText.Advice(ProblemKind.GameVersion, hint), Is.EqualTo("Wait for a mod update"));
        MenuText.Current = MenuLang.Ko;
        Assert.That(NoticeText.KindLine(ProblemKind.GameVersion, "Foo.bar", hint), Is.EqualTo("게임 3.3.2 r140용으로 만들어졌습니다"));
    }

    [Test]
    public void GameVersionAdvice_WithoutHint_Unchanged()
    {
        Assert.That(NoticeText.KindLine(ProblemKind.GameVersion, "Foo.bar", null), Is.EqualTo("Made for a different game version"));
        Assert.That(NoticeText.Advice(ProblemKind.GameVersion, new UpdateHint("2.0", null, null, false)), Is.EqualTo("Turn it off, or update it if a newer version exists"));
        Assert.That(NoticeText.Advice(ProblemKind.GameVersion, new UpdateHint(null, "3.4.0 r150", "public", false, UpdateGame: true)), Is.EqualTo("Update the game in Steam"));
        Assert.That(NoticeText.Advice(ProblemKind.ModError, new UpdateHint(null, "3.3.2 r140", "public", true)), Is.EqualTo("Turn it off and tell its author"));
        var lines = NoticeText.Lines(new[] { new ModProblem(ProblemKind.GameVersion, "X.y", "t", "", 1, new string[0]) }, id => id, new UpdateHint(null, "3.3.2 r140", "alpha", true));
        Assert.That(lines[0].Kind, Is.EqualTo("Made for game 3.3.2 r140"));
        Assert.That(lines[0].Advice, Is.EqualTo("Switch the game to the alpha branch"));
    }

}

public class UpdateLinkTests
{
    [Test]
    public void UpdateLink_HomePageOnly_NeverTheRepositoryJson()
    {
        var both = new UnityModManager.ModInfo { Repository = "https://r.example/repo.json", HomePage = "https://h.example/" };
        Assert.That(CelestineHost.UpdateLink(both), Is.EqualTo("https://h.example/"));
        both.HomePage = "";
        Assert.That(CelestineHost.UpdateLink(both), Is.Null, "an empty home page is no link; the repository is UMM's update JSON");
        both.HomePage = null;
        Assert.That(CelestineHost.UpdateLink(both), Is.Null);
    }

}
