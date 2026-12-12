using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Celestine.Tests;

public class MenuTextTests
{
    [TearDown] public void English() => MenuText.Current = MenuLang.En;

    static string[] Holes(string s) => Regex.Matches(s, @"\{\d+\}").Cast<Match>().Select(m => m.Value).Distinct().OrderBy(x => x).ToArray();

    [Test]
    public void EveryEntry_HasKoreanAndChinese_WithTheEnglishPlaceholders()
    {
        Assert.That(MenuText.Table, Is.Not.Empty);
        foreach (var kv in MenuText.Table)
        {
            Assert.That(kv.Value.Ko, Is.Not.Empty, kv.Key);
            Assert.That(kv.Value.Zh, Is.Not.Empty, kv.Key);
            Assert.That(Holes(kv.Value.Ko), Is.EqualTo(Holes(kv.Key)), "ko: " + kv.Key);
            Assert.That(Holes(kv.Value.Zh), Is.EqualTo(Holes(kv.Key)), "zh: " + kv.Key);
        }
    }

    static readonly string[] DiagnosisKeys =
    {
        "{0} is causing errors", "One of these mods is causing errors: {0}", "Made for a different game version",
        "Missing something it needs: {0}", "Error in the mod", "Turn it off, or update it if a newer version exists",
        "Turn it off and tell its author", "Turn off", "Ignore", "Don't ask again", "Update", "1 error", "Animation", "{0} ms", "Turned off. Turn it on to change its settings.",
        "{0} was turned off because the game closed while it was starting", "Turn back on", "Keep off", "Problems", "Details",
        "{0} errors", "Notify me about this mod",
        "{0} and {1} change the same game code ({2})", "These two mods change the same game code; turn one of them off.",
        "Update {0} available in Celestine Client", "Made for game {0}", "Switch the game to the {0} branch", "Wait for a mod update",
    };

    [Test]
    public void TheDiagnosisKeys_AreTranslated()
    {
        foreach (var k in DiagnosisKeys)
        {
            Assert.That(MenuText.Table.ContainsKey(k), Is.True, k);
            Assert.That(MenuText.Table[k].Ko, Is.Not.EqualTo(k), "ko: " + k);
            Assert.That(MenuText.Table[k].Zh, Is.Not.EqualTo(k), "zh: " + k);
        }
    }

    [Test]
    public void AnUnknownKey_ShowsAsWritten_InEveryLanguage()
    {
        foreach (var l in new[] { MenuLang.En, MenuLang.Ko, MenuLang.Zh })
        {
            MenuText.Current = l;
            Assert.That(MenuText.T("no such string"), Is.EqualTo("no such string"));
            Assert.That(MenuText.T("no {0} string", 3), Is.EqualTo("no 3 string"));
        }
    }

    [Test]
    public void T_UsesTheCurrentLanguage()
    {
        var key = MenuText.Table.Keys.First();
        MenuText.Current = MenuLang.Ko;
        Assert.That(MenuText.T(key), Is.EqualTo(MenuText.Table[key].Ko));
        MenuText.Current = MenuLang.Zh;
        Assert.That(MenuText.T(key), Is.EqualTo(MenuText.Table[key].Zh));
        MenuText.Current = MenuLang.En;
        Assert.That(MenuText.T(key), Is.EqualTo(key));
    }

    [TestCase(23, MenuLang.Ko)]
    [TestCase(40, MenuLang.Zh)]
    [TestCase(6, MenuLang.Zh)]
    [TestCase(41, MenuLang.En)] // Traditional Chinese: not translated
    [TestCase(10, MenuLang.En)]
    public void FromGame(int systemLanguage, MenuLang expected) => Assert.That(MenuText.FromGame(systemLanguage), Is.EqualTo(expected));

    [TestCase(0, 23, MenuLang.Ko)]
    [TestCase(1, 23, MenuLang.En)]
    [TestCase(2, 10, MenuLang.Ko)]
    [TestCase(3, null, MenuLang.Zh)]
    [TestCase(0, null, MenuLang.En)]
    public void Resolve_TheSettingWins_ElseTheGame(int setting, int? game, MenuLang expected) =>
        Assert.That(MenuText.Resolve(setting, game), Is.EqualTo(expected));
}
