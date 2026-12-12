using System;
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
        Assert.That(title, Is.EqualTo("The game closed while Quartz was starting, so it's off now"));
        Assert.That(body, Is.Empty);
    }

    [Test]
    public void NoticeText_FollowsTheMenuLanguage()
    {
        MenuText.Current = MenuLang.Ko;
        var (title, _) = NoticeText.Of(new Notice(new[] { "q" }, ProblemKind.GameVersion, "", false), Name);
        Assert.That(title, Is.EqualTo(MenuText.Table["{0} is causing errors"].Ko.Replace("{0}", "Quartz")));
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
