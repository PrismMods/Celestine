using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public class MenuModelTests
{
    sealed class S { [Toggle("On")] public bool on = true; [Slider("Vol", 0, 1, 0.1f)] public float vol = 0.5f; public int notAField = 0; }

    class Plain : Mod { }
    class Toggleable : Mod { public override bool CanToggle => true; }
    class Custom : Mod
    {
        public override bool CanToggle => true;
        public override void OnLoad(ModContext ctx) => ctx.Settings<S>();
        public override void OnCustomGUI() { }
    }

    static ModCandidate Cand(string id) =>
        new(id, id + " name", "1.0.0", null, ModKind.Native, "/m/" + id, new Dependency[0], new string[0], 0, null);

    static LoadedMod Load(string id, Mod m)
    {
        var ctx = new ModContext(id, "/m/" + id, new ListLog(), new SettingsStore(Path.Combine(Path.GetTempPath(), "cel-menu-" + Guid.NewGuid().ToString("N")), new ListLog()));
        m.OnLoad(ctx);
        return new LoadedMod(m, ctx);
    }

    [Test]
    public void Rows_for_every_state()
    {
        var r = new LoadReport();
        r.Add(Cand("a"), ModState.Loaded, null);
        r.Add(Cand("b"), ModState.Failed, "boom\nstack");
        r.Add(Cand("c"), ModState.Skipped, "dup");
        r.Add(Cand("d"), ModState.Unsupported, "x");
        var rows = MenuModel.Build(new[] { Load("A", new Plain()) }, r);
        Assert.That(rows.Select(x => x.Id), Is.EqualTo(new[] { "a", "b", "c", "d" }));
        Assert.That(rows.Select(x => x.State), Is.EqualTo(new[] { ModState.Loaded, ModState.Failed, ModState.Skipped, ModState.Unsupported }));
        Assert.That(rows[0].Mod, Is.Not.Null, "matched by id, ignoring case");
        Assert.That(rows[1].Mod, Is.Null);
        Assert.That(rows[1].Error, Is.EqualTo("boom\nstack"));
        Assert.That(rows[0].Name, Is.EqualTo("a name"));
        Assert.That(rows[0].Version, Is.EqualTo("1.0.0"));
    }

    [Test]
    public void Toggle_only_when_loaded_and_toggleable()
    {
        var r = new LoadReport();
        r.Add(Cand("p"), ModState.Loaded, null);
        r.Add(Cand("t"), ModState.Loaded, null);
        r.Add(Cand("f"), ModState.Failed, "x");
        var rows = MenuModel.Build(new[] { Load("p", new Plain()), Load("t", new Toggleable()) }, r);
        Assert.That(rows.Select(x => x.CanToggleNow), Is.EqualTo(new[] { false, true, false }));
    }

    [Test]
    public void Custom_section_detected_by_override()
    {
        var r = new LoadReport();
        r.Add(Cand("p"), ModState.Loaded, null);
        r.Add(Cand("c"), ModState.Loaded, null);
        var rows = MenuModel.Build(new[] { Load("p", new Plain()), Load("c", new Custom()) }, r);
        Assert.That(rows.Select(x => x.HasCustomSection), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void Settings_fields_come_from_the_settings_object()
    {
        var r = new LoadReport();
        r.Add(Cand("p"), ModState.Loaded, null);
        r.Add(Cand("c"), ModState.Loaded, null);
        var rows = MenuModel.Build(new[] { Load("p", new Plain()), Load("c", new Custom()) }, r);
        Assert.That(rows[0].Fields, Is.Empty);
        Assert.That(rows[1].Fields.Select(f => f.Name), Is.EqualTo(new[] { "on", "vol" }));
    }

    [Test]
    public void Modifiers_and_escape_are_not_capturable()
    {
        foreach (var k in new[] { KeyCode.None, KeyCode.Escape, KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.LeftCommand, KeyCode.RightCommand })
            Assert.That(MenuKeys.IsCapturable(k), Is.False, k.ToString());
        Assert.That(MenuKeys.IsCapturable(KeyCode.G), Is.True);
        Assert.That(MenuKeys.IsCapturable(KeyCode.F10), Is.True);
    }
}
