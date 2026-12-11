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

    class Overloaded : Mod
    {
        public override void OnCustomGUI() { }
        public void OnCustomGUI(int x) { }
    }

    [Test]
    public void Overloaded_OnCustomGUI_does_not_remove_any_row()
    {
        var r = new LoadReport();
        r.Add(Cand("o"), ModState.Loaded, null);
        r.Add(Cand("p"), ModState.Loaded, null);
        var rows = MenuModel.Build(new[] { Load("o", new Overloaded()), Load("p", new Plain()) }, r);
        Assert.That(rows.Select(x => x.HasCustomSection), Is.EqualTo(new[] { true, false }));
    }

    class Notified : Mod
    {
        public static readonly System.Collections.Generic.List<string> Calls = new();
        public bool Throw;
        public string Name = "";
        public override void OnLoad(ModContext ctx) { ctx.Settings<S>(); }
        public override void OnSettingsChanged() { Calls.Add(Name); if (Throw) throw new InvalidOperationException("boom"); }
    }

    [Test]
    public void Flush_saves_then_notifies_and_a_throwing_callback_fails_only_its_row()
    {
        Notified.Calls.Clear();
        var r = new LoadReport();
        r.Add(Cand("a"), ModState.Loaded, null);
        r.Add(Cand("b"), ModState.Loaded, null);
        var a = new Notified { Name = "a", Throw = true };
        var b = new Notified { Name = "b" };
        var la = Load("a", a); var lb = Load("b", b);
        var rows = MenuModel.Build(new[] { la, lb }, r);
        var failed = new System.Collections.Generic.List<string>();
        MenuSave.Flush(new[] { "a", "b" }, rows, new ListLog(), (row, ex) => failed.Add(row.Id + ":" + ex.Message));
        Assert.That(Notified.Calls, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(failed, Is.EqualTo(new[] { "a:boom" }));
    }

    [Test]
    public void Flush_does_not_notify_when_the_save_wrote_nothing()
    {
        Notified.Calls.Clear();
        var r = new LoadReport();
        r.Add(Cand("p"), ModState.Loaded, null);
        var rows = MenuModel.Build(new[] { Load("p", new Plain()) }, r); // no settings object: SaveSettings is false
        MenuSave.Flush(new[] { "p" }, rows, new ListLog(), (row, ex) => { });
        Assert.That(Notified.Calls, Is.Empty);
    }

    class Unloads : Mod
    {
        public static readonly System.Collections.Generic.List<string> Order = new();
        public string Name = ""; public bool Throw;
        public override void OnUnload() { Order.Add(Name); if (Throw) throw new InvalidOperationException("unload boom"); }
    }

    [Test]
    public void UnloadAll_runs_in_reverse_order_and_isolates_failures()
    {
        Unloads.Order.Clear();
        var log = new ListLog();
        var mods = new[] { Load("a", new Unloads { Name = "a" }), Load("b", new Unloads { Name = "b", Throw = true }), Load("c", new Unloads { Name = "c" }) };
        NativeLoader.UnloadAll(mods, log);
        Assert.That(Unloads.Order, Is.EqualTo(new[] { "c", "b", "a" }));
        Assert.That(log.Lines.Single(), Does.Contain("b: OnUnload failed").And.Contain("unload boom"));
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
