using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Celestine;

/// <summary>One mod's line in the menu: what happened to it and what can be drawn for it.</summary>
public sealed class MenuRow
{
    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public ModState State { get; }
    public string? Error { get; }
    /// <summary>Loaded and the mod allows a session on/off toggle.</summary>
    // A UMM mod's are read live, as UMM does per draw: JALib sets OnToggle/OnGUI after its entry method returns.
    public bool CanToggleNow => Foreign != null ? State == ModState.Loaded && Foreign.CanToggle : _canToggle;
    /// <summary>A native mod's settings fields; a foreign mod's own (ML preference entries), read live as it may add more.</summary>
    public IReadOnlyList<SettingField> Fields => Foreign?.Fields ?? _fields;
    public bool HasCustomSection => Foreign?.HasGUI ?? _custom;
    readonly bool _canToggle, _custom;
    readonly Func<string, bool>? _switchedOff;
    readonly IReadOnlyList<SettingField> _fields = Array.Empty<SettingField>();
    /// <summary>Null unless the mod loaded.</summary>
    public LoadedMod? Mod { get; }
    /// <summary>Null unless a UMM or ML mod loaded.</summary>
    public IForeignMod? Foreign { get; }
    /// <summary>The version as its author writes it.</summary>
    internal string Shown { get; }
    /// <summary>Null unless it is one of the Prism mods, which the overview shows instead of the list.</summary>
    internal PrismMod? Prism { get; }

    internal MenuRow(string id, string name, string version, ModState state, string? error, LoadedMod? mod, IForeignMod? foreign = null, Func<string, bool>? switchedOff = null, string? shown = null)
    {
        Id = id; Name = name; Version = version; Shown = shown ?? version; State = state; Error = error; Mod = mod; Foreign = foreign; _switchedOff = switchedOff; Prism = PrismMod.Of(id);
        // UMM: the switch only with OnToggle (spec §6), the custom section is its OnGUI.
        if (foreign != null || mod == null) return;
        _canToggle = state == ModState.Loaded && mod.Instance.CanToggle;
        if (mod.Context.SettingsObject is { } o) _fields = SettingsModel.Of(o.GetType());
        _custom = mod.Instance.GetType().GetMethod("OnCustomGUI", Type.EmptyTypes)!.DeclaringType != typeof(Mod);
    }

    /// <summary>
    /// Switched off at launch (the off list), or loaded and switched off this session (one still running until the
    /// restart is not off yet). A failed or skipped mod has no copy to ask: the off list says, read live.
    /// </summary>
    internal bool Off => State == ModState.Off || (Mod != null ? !Mod.Enabled : Foreign != null ? !Foreign.Enabled : _switchedOff?.Invoke(Id) == true);

    internal void SetEnabled(bool on)
    {
        if (Foreign != null) Foreign.SetEnabled(on);
        else if (on) Mod?.Enable();
        else Mod?.Disable();
    }

    internal void DrawCustom()
    {
        if (Foreign != null) Foreign.OnGUI();
        else Mod?.Instance.OnCustomGUI();
    }
}

/// <summary>
/// A scroll view the wheel moves smoothly: the wheel sets a target, and each Layout event eases the shown position
/// toward it, so Layout and Repaint of one frame see the same position. A mod's own scroll view inside takes the wheel
/// first (it uses the event); only a wheel left unused over this view moves it.
/// </summary>
sealed class SmoothScroll
{
    public Vector2 Pos;
    float _target, _content;
    Rect _view;
    bool _wheel;
    float _grab; // where on the thumb the drag holds it

    public void Reset() { Pos = Vector2.zero; _target = 0; }

    /// <summary>Exponential ease toward the target, snapping when under half a pixel off.</summary>
    internal static float Ease(float pos, float target, float dt)
    {
        var next = Mathf.Lerp(pos, target, 1f - Mathf.Exp(-dt * 14f));
        return Mathf.Abs(target - next) < 0.5f ? target : next;
    }

    /// <summary>Call before BeginScrollView, then Begin with <see cref="Pos"/> and pass what it returns to <see cref="Got"/>.</summary>
    public void Before(MenuStyles s)
    {
        var e = Event.current;
        Drag(s, e);
        _wheel = e.type == EventType.ScrollWheel && _view.Contains(e.mousePosition);
        if (e.type == EventType.Layout) Pos.y = Ease(Pos.y, _target, Time.unscaledDeltaTime);
    }

    /// <summary>IMGUI moved it itself (keyboard focus): follow without easing.</summary>
    public void Got(Vector2 p) { if (p != Pos) { Pos = p; _target = p.y; } }

    /// <summary>Call inside the scroll view after its content, before EndScrollView: a wheel no inner view used is ours.</summary>
    public void Wheel(float step)
    {
        var e = Event.current;
        if (!_wheel || e.type != EventType.ScrollWheel) return;
        _target = Mathf.Clamp(_target + e.delta.y * step, 0, Mathf.Max(0, _content - _view.height));
        e.Use();
    }

    /// <summary>At Repaint: the view's rect (its parent's space) and its content's height. Draws the scrollbar over its right edge.</summary>
    public void Measured(MenuStyles s, Rect view, float content)
    {
        _view = view; _content = content;
        _target = Mathf.Clamp(_target, 0, Mathf.Max(0, content - view.height));
        DrawBar(s, view, content, Pos.y, GUIUtility.hotControl == _id || Strip(s).Contains(Event.current.mousePosition));
    }

    int _id;
    Rect Strip(MenuStyles s) => new(_view.xMax - s.Px(15), _view.y, s.Px(10), _view.height);

    // Before the view's content, so a press on the bar is not a press on the row under it.
    void Drag(MenuStyles s, Event e)
    {
        _id = GUIUtility.GetControlID(FocusType.Passive);
        var (y, h) = Thumb(_view.height, _content, Pos.y, s.Px(24));
        if (e.type == EventType.MouseDown && e.button == 0 && h > 0 && Strip(s).Contains(e.mousePosition))
        {
            GUIUtility.hotControl = _id;
            float at = e.mousePosition.y - _view.y - y;
            _grab = at >= 0 && at <= h ? at : h / 2; // off the thumb: it jumps to the pointer
        }
        else if (GUIUtility.hotControl != _id || e.type is not (EventType.MouseDrag or EventType.MouseUp)) return;
        if (h > 0 && e.type != EventType.MouseUp)
            Pos.y = _target = Mathf.Clamp01((e.mousePosition.y - _view.y - _grab) / (_view.height - h)) * (_content - _view.height);
        if (e.type == EventType.MouseUp) GUIUtility.hotControl = 0;
        e.Use();
    }

    /// <summary>The scrollbar's thumb in a view: its top and height, no shorter than <paramref name="min"/>; height 0 when everything fits.</summary>
    internal static (float Y, float H) Thumb(float view, float content, float pos, float min)
    {
        if (content - view < 1 || view <= min) return (0, 0);
        float h = Mathf.Max(min, view * view / content);
        return ((view - h) * Mathf.Clamp01(pos / (content - view)), h);
    }

    public static void DrawBar(MenuStyles s, Rect view, float content, float pos, bool lit)
    {
        var (y, h) = Thumb(view.height, content, pos, s.Px(24));
        if (h <= 0) return;
        var c = MenuStyles.Dim;
        float w = s.Px(4);
        GUI.DrawTexture(new Rect(view.xMax - s.Px(6) - w, view.y + y, w, h), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0,
            new Color(c.r, c.g, c.b, (lit ? 1f : 0.45f) * GUI.color.a), 0, w / 2);
    }
}

/// <summary>The mod list's status dot: green, yellow (needs the player: skipped, or an error), red, grey (off this session), blue (an update; Celestine Client reports them).</summary>
internal enum MenuDot { Ok, Attention, Failed, Off, Update }

static class MenuModel
{
    public static MenuDot DotOf(ModState state, bool off, string? error, int guiErrors, bool update = false)
    {
        if (off) return MenuDot.Off;
        if (state is ModState.Failed or ModState.Unsupported) return MenuDot.Failed;
        if (state == ModState.Skipped || error != null || guiErrors > 0) return MenuDot.Attention;
        return update ? MenuDot.Update : MenuDot.Ok;
    }

    /// <summary>One row per report entry, in report order; loaded ones are matched to their <see cref="LoadedMod"/> or UMM mod by id.</summary>
    /// <param name="switchedOff">Whether the player has a mod (by id) off now; null without a session.</param>
    public static IReadOnlyList<MenuRow> Build(LoadResult mods, LoadReport report, Func<string, bool>? switchedOff = null)
    {
        var byId = new Dictionary<string, LoadedMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods.Native) byId.TryAdd(m.Context.Id, m);
        var foreign = new Dictionary<string, IForeignMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in mods.Foreign) foreign.TryAdd(f.Id, f);
        return report.Entries.Select(e =>
        {
            var loaded = e.State == ModState.Loaded;
            byId.TryGetValue(e.Mod.Id, out var lm);
            foreign.TryGetValue(e.Mod.Id, out var fm);
            return new MenuRow(e.Mod.Id, e.Mod.Name, e.Mod.Version, e.State, e.Error, loaded ? lm : null, loaded ? fm : null, switchedOff, e.Mod.Shown);
        }).ToList();
    }

    /// <summary>Tells each UMM row the menu opened (OnShowGUI) or closed (OnHideGUI, then OnSaveGUI); a throwing mod goes to <paramref name="fail"/> for its row only.</summary>
    internal static void Notify(IReadOnlyList<MenuRow> rows, bool shown, Action<MenuRow, Exception> fail)
    {
        foreach (var row in rows)
        {
            if (row.Foreign == null) continue;
            try { if (shown) row.Foreign.OnMenuShown(); else row.Foreign.OnMenuHidden(); }
            catch (Exception ex) { fail(row, ex); }
        }
    }
}

// Kept apart from MenuBehaviour so tests can call it without loading the IMGUI assembly.
static class MenuSave
{
    /// <summary>Saves each dirty mod's settings, then calls its OnSettingsChanged once; a throwing callback goes to <paramref name="fail"/> for its row only.</summary>
    internal static void Flush(IEnumerable<string> ids, IReadOnlyList<MenuRow> rows, ILog log, Action<MenuRow, Exception> fail)
    {
        foreach (var id in ids)
        {
            var row = rows.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (row?.Mod == null) continue;
            bool saved;
            try { saved = row.Mod.Context.SaveSettings(); }
            catch (Exception ex) { log.Error($"menu: could not save settings of {id}", ex); continue; }
            if (!saved) continue;
            try { row.Mod.Instance.OnSettingsChanged(); }
            catch (Exception ex) { fail(row, ex); }
        }
    }
}

// Kept apart from MenuBehaviour so tests can call it without loading the IMGUI assembly.
static class MenuKeys
{
    /// <summary>False for None, Escape (cancels) and the modifier keys.</summary>
    internal static bool IsCapturable(KeyCode k) => k switch
    {
        KeyCode.None or KeyCode.Escape or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftShift or KeyCode.RightShift
            or KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftCommand or KeyCode.RightCommand => false,
        _ => true,
    };

    const EventModifiers Held = EventModifiers.Control | EventModifiers.Alt | EventModifiers.Shift | EventModifiers.Command;

    /// <summary>"Ctrl + Shift + F10": the held modifiers (not Fn, Caps Lock or the keypad flag), then the key.</summary>
    internal static string Name(KeyCode k, EventModifiers m)
    {
        var s = "";
        if ((m & EventModifiers.Control) != 0) s += "Ctrl + ";
        if ((m & EventModifiers.Alt) != 0) s += "Alt + ";
        if ((m & EventModifiers.Shift) != 0) s += "Shift + ";
        if ((m & EventModifiers.Command) != 0) s += "Cmd + ";
        return s + k;
    }

    /// <summary>The menu key fires, except a bare key (no modifier) while a text field is being typed in.</summary>
    internal static bool Fires(KeyCode pressed, EventModifiers with, KeyCode key, EventModifiers mods, bool typing) =>
        Matches(pressed, with, key, mods) && !(typing && (mods & Held) == 0);

    /// <summary>The key pressed with exactly these held modifiers.</summary>
    internal static bool Matches(KeyCode pressed, EventModifiers with, KeyCode key, EventModifiers mods) =>
        pressed == key && (with & Held) == (mods & Held);
}

// Kept apart from MenuBehaviour so tests can call it without loading the IMGUI assembly.
static class MenuWindow
{
    /// <summary>
    /// <paramref name="r"/> fully on screen: at least <paramref name="min"/> in each size (the whole screen when that is
    /// smaller), at most the screen, moved back inside any edge it crosses.
    /// </summary>
    internal static Rect Clamp(Rect r, Vector2 screen, Vector2 min)
    {
        float w = Mathf.Clamp(r.width, Mathf.Min(min.x, screen.x), screen.x);
        float h = Mathf.Clamp(r.height, Mathf.Min(min.y, screen.y), screen.y);
        return new Rect(Mathf.Clamp(r.x, 0, screen.x - w), Mathf.Clamp(r.y, 0, screen.y - h), w, h);
    }

    /// <summary>The mod list's width: at least <paramref name="min"/>, and never so wide the pane gets under <paramref name="paneMin"/>.</summary>
    internal static float Sidebar(float want, float windowW, float min, float paneMin) =>
        Mathf.Clamp(want, min, Mathf.Max(min, windowW - paneMin));
}

// Kept apart from MenuBehaviour so tests can call it without loading the IMGUI assembly.
static class MenuOverview
{
    /// <summary>"2 loaded · 1 off · 1 failed": how many mods are in each state, zeros left out; a mod off this session counts as off.</summary>
    internal static string Counts(IEnumerable<(ModState State, bool Off)> rows)
    {
        int loaded = 0, off = 0, failed = 0, skipped = 0, unsupported = 0;
        foreach (var (state, isOff) in rows)
        {
            if (isOff) { off++; continue; }
            switch (state)
            {
                case ModState.Loaded: loaded++; break;
                case ModState.Failed: failed++; break;
                case ModState.Skipped: skipped++; break;
                case ModState.Unsupported: unsupported++; break;
            }
        }
        var parts = new List<string>();
        void Add(int n, string what) { if (n > 0) parts.Add(MenuText.T("{0} " + what, n)); }
        Add(loaded, "loaded"); Add(off, "off"); Add(failed, "failed"); Add(skipped, "skipped"); Add(unsupported, "unsupported");
        return parts.Count == 0 ? MenuText.T("No mods") : string.Join(" · ", parts);
    }
}

/// <summary>
/// A mod's settings section that throws: the first error is logged, the rest counted. One failure (a bad click on a
/// tweak that can't patch this game version) keeps the section, as UMM does; three failing calls in a row hide it.
/// </summary>
sealed class MenuErrors
{
    const int HideAfter = 3;
    readonly Dictionary<string, (int Total, int Streak)> _byRow = new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _pendingHide = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records a failure; true when it's the row's first, so the caller logs it.</summary>
    public bool Failed(string id)
    {
        _byRow.TryGetValue(id, out var c);
        c = (c.Total + 1, c.Streak + 1);
        _byRow[id] = c;
        if (c.Streak >= HideAfter) _pendingHide.Add(id);
        return c.Total == 1;
    }

    public void Succeeded(string id)
    {
        if (_byRow.TryGetValue(id, out var c) && c.Streak > 0) _byRow[id] = (c.Total, 0);
    }

    public int Count(string id) => _byRow.TryGetValue(id, out var c) ? c.Total : 0;

    /// <summary>The mod was reloaded: its new copy starts with no errors and its section shown. Call at a Layout event.</summary>
    public void Forget(string id) { _byRow.Remove(id); Hidden.Remove(id); _pendingHide.Remove(id); }

    /// <summary>Call at each Layout event: a section disappears only then, so Layout and Repaint of one frame see the same controls.</summary>
    public void AtLayout() { if (_pendingHide.Count == 0) return; Hidden.UnionWith(_pendingHide); _pendingHide.Clear(); }
}
