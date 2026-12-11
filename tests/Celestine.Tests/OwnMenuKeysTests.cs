using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public class OwnMenuKeysTests
{
    static OwnMenuKeys Keys(out string file)
    {
        file = Path.Combine(Path.GetTempPath(), $"own-menu-keys-{System.Guid.NewGuid():N}.txt");
        return new OwnMenuKeys(file);
    }

    [Test]
    public void SameKeyShowsThenHides_IsLearned()
    {
        var k = Keys(out var file);
        k.KeyDown("Ctrl + K", 100);
        k.Changed(1, "Quartz", 101);
        Assert.That(k.For("Quartz"), Is.Null, "one show could be anything that opened with that key");
        k.KeyDown("Ctrl + K", 200);
        k.Changed(1, "Quartz", 200);
        Assert.That(k.For("Quartz"), Is.EqualTo("Ctrl + K"));
        Assert.That(new OwnMenuKeys(file).For("Quartz"), Is.EqualTo("Ctrl + K"), "kept across runs");
    }

    [Test]
    public void TheToggledCanvasIsRemembered()
    {
        var k = Keys(out var file);
        k.KeyDown("Option + K", 100); k.Changed(1, "Quartz", 100, "QuartzCanvas");
        k.KeyDown("Option + K", 200); k.Changed(1, "Quartz", 200, "QuartzCanvas");
        var again = new OwnMenuKeys(file);
        Assert.That(again.For("Quartz"), Is.EqualTo("Option + K"));
        Assert.That(again.CanvasName("Quartz"), Is.EqualTo("QuartzCanvas"), "kept across runs");
    }

    [Test]
    public void DifferentKeys_OrNoKey_AreNotLearned()
    {
        var k = Keys(out _);
        k.KeyDown("K", 100); k.Changed(1, "Quartz", 100);
        k.KeyDown("Escape", 200); k.Changed(1, "Quartz", 201);
        Assert.That(k.For("Quartz"), Is.Null, "opened with K, closed with Escape");
        k.Changed(1, "Quartz", 300); // a click, long after the last key
        k.KeyDown("K", 400); k.Changed(1, "Quartz", 400);
        Assert.That(k.For("Quartz"), Is.Null, "the click broke the pair");
        k.KeyDown("K", 500); k.Changed(2, "Quartz", 500);
        Assert.That(k.For("Quartz"), Is.Null, "another window of the same mod");
    }

    [Test]
    public void Describe_NamesModifiersAndKey()
    {
        Assert.That(OwnMenuKeys.Describe(KeyCode.K, ctrl: true, alt: false, shift: true, cmd: false), Is.EqualTo("Ctrl + Shift + K"));
        Assert.That(OwnMenuKeys.Describe(KeyCode.Alpha1, false, false, false, cmd: true), Is.EqualTo("Cmd + 1"));
        Assert.That(OwnMenuKeys.Describe(KeyCode.F2, false, false, false, false), Is.EqualTo("F2"));
        Assert.That(OwnMenuKeys.Describe(KeyCode.K, false, alt: true, false, false, mac: true), Is.EqualTo("Option + K"));
    }

    [Test]
    public void Owner_FollowsWhoLoadedWhat()
    {
        var mods = new Dictionary<string, string> { ["Quartz.Bootstrap"] = "Quartz" };
        var loadedBy = new Dictionary<string, string[]>
        {
            ["Quartz"] = new[] { "mscorlib", "Quartz.Bootstrap" },
            ["Quartz.UI"] = new[] { "Quartz" },
            ["Cycle"] = new[] { "Cycle" },
        };
        string? Mod(string a) => mods.TryGetValue(a, out var id) ? id : null;
        IEnumerable<string> Parents(string a) => loadedBy.TryGetValue(a, out var p) ? p : new string[0];
        Assert.That(OwnMenuKeys.Owner("Quartz.UI", Mod, Parents), Is.EqualTo("Quartz"));
        Assert.That(OwnMenuKeys.Owner("Assembly-CSharp", Mod, Parents), Is.Null);
        Assert.That(OwnMenuKeys.Owner("Cycle", Mod, Parents), Is.Null);
    }
}
