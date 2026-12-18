using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public class MenuModelTests
{
    [Test]
    public void Jamod_settings_status_tracks_the_live_bootstrap_name()
    {
        const string prefix = "JipperResourcePack<color=red> ";
        Assert.That(CelestineHost.BootstrapStatus(prefix + "[Waiting Install JALib]</color>"), Does.StartWith("Waiting"));
        Assert.That(CelestineHost.BootstrapStatus(prefix + "[JALib Install Failed]</color>"), Does.Contain("Install or enable JALib"));
        Assert.That(CelestineHost.BootstrapStatus("JipperResourcePack"), Is.Null);
    }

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

    static LoadResult Native(params LoadedMod[] mods) => new(mods, Array.Empty<IForeignMod>());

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
        var rows = MenuModel.Build(Native(Load("A", new Plain())), r);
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
        var rows = MenuModel.Build(Native(Load("p", new Plain()), Load("t", new Toggleable())), r);
        Assert.That(rows.Select(x => x.CanToggleNow), Is.EqualTo(new[] { false, true, false }));
    }

    [Test]
    public void Custom_section_detected_by_override()
    {
        var r = new LoadReport();
        r.Add(Cand("p"), ModState.Loaded, null);
        r.Add(Cand("c"), ModState.Loaded, null);
        var rows = MenuModel.Build(Native(Load("p", new Plain()), Load("c", new Custom())), r);
        Assert.That(rows.Select(x => x.HasCustomSection), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void Settings_fields_come_from_the_settings_object()
    {
        var r = new LoadReport();
        r.Add(Cand("p"), ModState.Loaded, null);
        r.Add(Cand("c"), ModState.Loaded, null);
        var rows = MenuModel.Build(Native(Load("p", new Plain()), Load("c", new Custom())), r);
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
        var rows = MenuModel.Build(Native(Load("o", new Overloaded()), Load("p", new Plain())), r);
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
        var rows = MenuModel.Build(Native(la, lb), r);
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
        var rows = MenuModel.Build(Native(Load("p", new Plain())), r); // no settings object: SaveSettings is false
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

    sealed class FakeForeign : IForeignMod
    {
        public FakeForeign(string id, bool canToggle, bool hasGUI) { Id = id; CanToggle = canToggle; HasGUI = hasGUI; }
        public string Id { get; }
        public bool Enabled => true;
        public bool CanToggle { get; set; }
        public bool HasGUI { get; set; }
        public string? UpdateUrl => null;
        public System.Reflection.Assembly? Assembly => null;
        public System.Collections.Generic.IReadOnlyList<SettingField> Fields => Array.Empty<SettingField>();
        public void SetEnabled(bool on) { }
        public void OnGUI() { }
        public void OnMenuShown() { }
        public void OnMenuHidden() { }
        public void SaveOnQuit() { }
        public void Unload() { }
    }

    static ModCandidate UmmCand(string id) =>
        new(id, id + " name", "1.0.0", null, ModKind.Umm, "/m/" + id, new Dependency[0], new string[0], 0, null);

    [Test]
    public void MenuRow_UmmWithoutOnToggle_HasNoSwitch()
    {
        var r = new LoadReport();
        r.Add(UmmCand("plain"), ModState.Loaded, null);
        r.Add(UmmCand("tog"), ModState.Loaded, null);
        r.Add(UmmCand("bad"), ModState.Failed, "x");
        var rows = MenuModel.Build(new LoadResult(Array.Empty<LoadedMod>(), new IForeignMod[] { new FakeForeign("plain", false, true), new FakeForeign("tog", true, false) }), r);
        Assert.That(rows.Select(x => x.CanToggleNow), Is.EqualTo(new[] { false, true, false }));
        Assert.That(rows.Select(x => x.HasCustomSection), Is.EqualTo(new[] { true, false, false }));
        Assert.That(rows.Select(x => x.Foreign?.Id), Is.EqualTo(new[] { "plain", "tog", null }));
        Assert.That(rows.All(x => x.Mod == null));
    }

    // An ML mod: no switch (spec §6), no custom section, its preference entries as the row's fields.
    [Test]
    public void MenuRow_Melon_HasNoSwitch_ShowsPreferenceFields()
    {
        var root = Path.Combine(Path.GetTempPath(), "menu-melon " + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "Mods", "Fixtures.MelonMod.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.MelonMod.dll"), path);
        var cand = MelonInfoReader.Read(path)!;
        var mod = new MelonHost(new GamePaths(root), new ListLog()).Load(cand, null).Mod!;
        try
        {
            var r = new LoadReport();
            r.Add(cand, ModState.Loaded, null);
            var row = MenuModel.Build(new LoadResult(Array.Empty<LoadedMod>(), new[] { mod }), r).Single();

            Assert.That(row.Foreign, Is.SameAs(mod));
            Assert.That(row.CanToggleNow, Is.False);
            Assert.That(row.HasCustomSection, Is.False);
            Assert.That(row.Fields.Select(f => (f.Label, f.Kind)), Is.EqualTo(new[] { ("Show", SettingKind.Toggle) }));
            row.Fields[0].Set(row.Foreign!, false);
            Assert.That(row.Fields[0].Get(row.Foreign!), Is.False);
        }
        finally
        {
            new HarmonyLib.Harmony(mod.Assembly!.FullName + ":" + mod.Id).UnpatchSelf();
            Directory.Delete(root, true);
        }
    }

    // JALib sets OnToggle/OnGUI after its entry method returns (Task.Run / MainThread.Run): the row reads them live.
    [Test]
    public void MenuRow_Umm_ReflectsOnToggleAndOnGUISetAfterBuild()
    {
        var r = new LoadReport();
        r.Add(UmmCand("late"), ModState.Loaded, null);
        var late = new FakeForeign("late", false, false);
        var row = MenuModel.Build(new LoadResult(Array.Empty<LoadedMod>(), new IForeignMod[] { late }), r).Single();
        late.CanToggle = true;
        late.HasGUI = true;
        Assert.That(row.CanToggleNow, Is.True);
        Assert.That(row.HasCustomSection, Is.True);
    }

    [Test]
    public void MenuHidden_CallsHideThenSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "cel-menu-umm-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new GamePaths(root);
            var host = new CelestineHost(paths, new ListLog());
            var cand = UmmFixture.Write(paths.ModsDir, "gui", "ReturnsVoid.Load");
            var mod = host.Load(cand, null).Mod!;
            var calls = new System.Collections.Generic.List<string>();
            var e = UnityModManagerNet.UnityModManager.FindMod("gui")!;
            e.OnShowGUI = _ => calls.Add("show");
            e.OnHideGUI = _ => calls.Add("hide");
            e.OnSaveGUI = _ => calls.Add("save");
            var r = new LoadReport();
            r.Add(cand, ModState.Loaded, null);
            r.Add(Cand("native"), ModState.Loaded, null);
            var rows = MenuModel.Build(new LoadResult(new[] { Load("native", new Plain()) }, new[] { mod }), r);
            var failed = new System.Collections.Generic.List<string>();

            MenuModel.Notify(rows, shown: true, (row, ex) => failed.Add(row.Id));
            MenuModel.Notify(rows, shown: false, (row, ex) => failed.Add(row.Id));

            Assert.That(calls, Is.EqualTo(new[] { "show", "hide", "save" }));
            Assert.That(failed, Is.Empty);
        }
        finally
        {
            UnityModManagerNet.UnityModManager.modEntries.Clear();
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void Quit_SavesEveryStartedUmmMod_OnceBeforeUnload()
    {
        var root = Path.Combine(Path.GetTempPath(), "cel-quit-umm-" + Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new GamePaths(root);
            var log = new ListLog();
            var host = new CelestineHost(paths, log);
            var calls = new System.Collections.Generic.List<string>();
            var mods = new System.Collections.Generic.List<IForeignMod>();
            foreach (var id in new[] { "closed", "open" })
            {
                mods.Add(host.Load(UmmFixture.Write(paths.ModsDir, id, "ReturnsVoid.Load"), null).Mod!);
                var e = UnityModManagerNet.UnityModManager.FindMod(id)!;
                var n = id;
                e.OnHideGUI = _ => calls.Add(n + ":hide");
                e.OnSaveGUI = _ => calls.Add(n + ":save");
                e.OnUnload = _ => { calls.Add(n + ":unload"); return true; };
            }
            // "open" had its menu open at quit: the menu flush (hide, then save) covers it, SaveAll must not repeat it.
            mods[1].OnMenuShown();
            var loaded = new LoadResult(Array.Empty<LoadedMod>(), mods);

            NativeLoader.SaveAll(loaded, log);
            mods[1].OnMenuHidden();
            NativeLoader.UnloadAll(loaded, log);

            Assert.That(calls, Is.EqualTo(new[] { "closed:save", "open:hide", "open:save", "open:unload", "closed:unload" }));
            Assert.That(log.Lines, Has.None.StartWith("ERROR"));
        }
        finally
        {
            UnityModManagerNet.UnityModManager.modEntries.Clear();
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void Modifiers_and_escape_are_not_capturable()
    {
        foreach (var k in new[] { KeyCode.None, KeyCode.Escape, KeyCode.LeftControl, KeyCode.RightControl, KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.LeftCommand, KeyCode.RightCommand })
            Assert.That(MenuKeys.IsCapturable(k), Is.False, k.ToString());
        Assert.That(MenuKeys.IsCapturable(KeyCode.G), Is.True);
        Assert.That(MenuKeys.IsCapturable(KeyCode.F10), Is.True);
    }

    [Test]
    public void MenuKey_NamesItsModifiers()
    {
        Assert.That(MenuKeys.Name(KeyCode.F10, EventModifiers.Control), Is.EqualTo("Ctrl + F10"));
        Assert.That(MenuKeys.Name(KeyCode.F10, EventModifiers.None), Is.EqualTo("F10"));
        Assert.That(MenuKeys.Name(KeyCode.M, EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command),
            Is.EqualTo("Ctrl + Alt + Shift + Cmd + M"));
    }

    [Test]
    public void MenuKey_MatchesExactModifiers_IgnoringFunctionAndCapsLock()
    {
        Assert.That(MenuKeys.Matches(KeyCode.F10, EventModifiers.Control | EventModifiers.FunctionKey | EventModifiers.CapsLock, KeyCode.F10, EventModifiers.Control), Is.True);
        Assert.That(MenuKeys.Matches(KeyCode.F10, EventModifiers.Control | EventModifiers.Shift, KeyCode.F10, EventModifiers.Control), Is.False);
        Assert.That(MenuKeys.Matches(KeyCode.F10, EventModifiers.None, KeyCode.F10, EventModifiers.Control), Is.False);
        Assert.That(MenuKeys.Matches(KeyCode.F10, EventModifiers.FunctionKey, KeyCode.F10, EventModifiers.None), Is.True);
        Assert.That(MenuKeys.Matches(KeyCode.F9, EventModifiers.Control, KeyCode.F10, EventModifiers.Control), Is.False);
    }

    [Test]
    public void ABareMenuKey_WaitsWhileTyping_AComboDoesNot()
    {
        Assert.That(MenuKeys.Fires(KeyCode.M, EventModifiers.None, KeyCode.M, EventModifiers.None, typing: true), Is.False);
        Assert.That(MenuKeys.Fires(KeyCode.M, EventModifiers.None, KeyCode.M, EventModifiers.None, typing: false), Is.True);
        Assert.That(MenuKeys.Fires(KeyCode.M, EventModifiers.Control, KeyCode.M, EventModifiers.Control, typing: true), Is.True);
    }

    [Test]
    public void MenuKey_DefaultsToCtrlF10() =>
        Assert.That((new CelestineSettings().menuKey, new CelestineSettings().menuMods), Is.EqualTo((KeyCode.F10, EventModifiers.Control)));

    [Test]
    public void Window_StaysOnScreen()
    {
        var screen = new Vector2(1920, 1080);
        var min = new Vector2(560, 360);
        // Dragged past the bottom-right corner: pulled back so the whole window shows.
        Assert.That(MenuWindow.Clamp(new Rect(1800, 1000, 900, 600), screen, min), Is.EqualTo(new Rect(1020, 480, 900, 600)));
        // Resized below the minimum, or above the screen.
        Assert.That(MenuWindow.Clamp(new Rect(10, 10, 100, 100), screen, min), Is.EqualTo(new Rect(10, 10, 560, 360)));
        Assert.That(MenuWindow.Clamp(new Rect(-50, -50, 4000, 3000), screen, min), Is.EqualTo(new Rect(0, 0, 1920, 1080)));
        // A screen smaller than the minimum: the window fills it.
        Assert.That(MenuWindow.Clamp(new Rect(0, 0, 900, 600), new Vector2(400, 300), min), Is.EqualTo(new Rect(0, 0, 400, 300)));
    }

    [Test]
    public void Sidebar_KeepsRoomForThePane()
    {
        // Within its own bounds it is what was dragged to.
        Assert.That(MenuWindow.Sidebar(250, windowW: 1000, min: 160, paneMin: 320), Is.EqualTo(250));
        Assert.That(MenuWindow.Sidebar(40, 1000, 160, 320), Is.EqualTo(160));
        // Dragged wide, it stops where the pane would get too narrow.
        Assert.That(MenuWindow.Sidebar(900, 1000, 160, 320), Is.EqualTo(680));
        // A window too small for both: the sidebar keeps its minimum.
        Assert.That(MenuWindow.Sidebar(300, 400, 160, 320), Is.EqualTo(160));
    }

    [Test]
    public void Overview_CountsEachStateAndSkipsZeros()
    {
        var rows = new[]
        {
            (ModState.Loaded, false), (ModState.Loaded, false), (ModState.Loaded, true),
            (ModState.Failed, false), (ModState.Unsupported, false),
        };
        // A mod turned off this session counts as off, not loaded.
        Assert.That(MenuOverview.Counts(rows), Is.EqualTo("2 loaded · 1 off · 1 failed · 1 unsupported"));
        Assert.That(MenuOverview.Counts(new[] { (ModState.Loaded, false) }), Is.EqualTo("1 loaded"));
        Assert.That(MenuOverview.Counts(Array.Empty<(ModState, bool)>()), Is.EqualTo("No mods"));
    }

    [Test]
    public void Errors_OneFailureIsLoggedAndKept_RepeatedFailuresHide()
    {
        var e = new MenuErrors();
        Assert.That(e.Failed("at"), Is.True, "the first failure is logged");
        e.Succeeded("at");
        Assert.That(e.Failed("at"), Is.False, "later failures are counted, not logged again");
        e.AtLayout();
        Assert.That(e.Hidden, Is.Empty, "one bad click doesn't hide a mod's settings");
        e.Failed("at"); e.Failed("at");
        Assert.That(e.Hidden, Is.Empty, "hidden only from the next Layout event");
        e.AtLayout();
        Assert.That(e.Hidden, Is.EquivalentTo(new[] { "at" }), "three failing calls in a row hide them");
        Assert.That(e.Count("at"), Is.EqualTo(4));

        e.Forget("at"); // the mod was reloaded: its new copy starts clean
        Assert.That(e.Hidden, Is.Empty);
        Assert.That(e.Count("at"), Is.EqualTo(0));
    }

    [Test]
    public void Pane_ReloadState()
    {
        Assert.That(MenuReload.State(new ReloadAnswer(null, null), Array.Empty<string>()), Is.EqualTo(new ReloadState(true, null, null)));
        Assert.That(MenuReload.State(new ReloadAnswer(null, null), new[] { "A", "B" }), Is.EqualTo(new ReloadState(true, null, "Also reloads: A, B")));
        // A dependent that can't follow: the button shows, disabled, with the reason.
        var blocked = ReloadAnswer.DependsOn("u");
        Assert.That(blocked.Reason, Is.EqualTo("Can't reload: u depends on it"));
        Assert.That(MenuReload.State(blocked, new[] { "u" }), Is.EqualTo(new ReloadState(false, "Can't reload: u depends on it", null)));
        // The mod's own rule says no (UMM's, JALib, skipped): no button and no reason, whatever the reason's wording.
        Assert.That(MenuReload.State(new ReloadAnswer("Can't reload: UMM reloads only mods marked [EnableReloading]", null), Array.Empty<string>()), Is.Null);
        Assert.That(MenuReload.State(new ReloadAnswer("Can't reload: x depends on it", null), Array.Empty<string>()), Is.Null);
        Assert.That(MenuReload.Note, Is.EqualTo("The old copy stays in memory until the game quits."));
    }

    [Test]
    public void OffState_RowIsOff_GreyDot_CountedOff()
    {
        var row = new MenuRow("a", "A", "1.0.0", ModState.Off, null, null);
        Assert.That(row.Off, Is.True);
        Assert.That(MenuModel.DotOf(row.State, row.Off, row.Error, 0), Is.EqualTo(MenuDot.Off));
        Assert.That(MenuOverview.Counts(new[] { (row.State, row.Off) }), Is.EqualTo("1 off"));
    }

    [Test]
    public void Dots()
    {
        Assert.That(MenuModel.DotOf(ModState.Loaded, false, null, 0), Is.EqualTo(MenuDot.Ok));
        Assert.That(MenuModel.DotOf(ModState.Loaded, false, null, 0, update: true), Is.EqualTo(MenuDot.Update));
        Assert.That(MenuModel.DotOf(ModState.Loaded, false, null, 2, update: true), Is.EqualTo(MenuDot.Attention), "an error before an update");
        Assert.That(MenuModel.DotOf(ModState.Skipped, false, "needs JALib", 0), Is.EqualTo(MenuDot.Attention));
        Assert.That(MenuModel.DotOf(ModState.Failed, false, "boom", 0), Is.EqualTo(MenuDot.Failed));
        Assert.That(MenuModel.DotOf(ModState.Failed, false, "boom", 0, update: true), Is.EqualTo(MenuDot.Failed), "red before an update");
        Assert.That(MenuModel.DotOf(ModState.Unsupported, false, null, 0), Is.EqualTo(MenuDot.Failed));
        Assert.That(MenuModel.DotOf(ModState.Failed, true, "boom", 0), Is.EqualTo(MenuDot.Off), "off says off");
    }

    [Test]
    public void SmoothScroll_ThumbSpansTheViewAndHidesWhenAllFits()
    {
        Assert.That(SmoothScroll.Thumb(100, 100, 0, 24), Is.EqualTo((0f, 0f)), "everything fits");
        Assert.That(SmoothScroll.Thumb(100, 200, 0, 24), Is.EqualTo((0f, 50f)));
        Assert.That(SmoothScroll.Thumb(100, 200, 100, 24), Is.EqualTo((50f, 50f)), "at the end it touches the bottom");
        Assert.That(SmoothScroll.Thumb(100, 10000, 0, 24).H, Is.EqualTo(24), "never too short to grab");
    }

    [Test]
    public void SmoothScroll_EasesThenSnaps()
    {
        var p = SmoothScroll.Ease(0, 100, 1 / 60f);
        Assert.That(p, Is.GreaterThan(10).And.LessThan(30), "a fifth of the way in one frame");
        Assert.That(SmoothScroll.Ease(99.7f, 100, 1 / 60f), Is.EqualTo(100), "snaps when under half a pixel off");
        Assert.That(SmoothScroll.Ease(100, 0, 1 / 60f), Is.LessThan(100).And.GreaterThan(70), "and back up");
    }
}
