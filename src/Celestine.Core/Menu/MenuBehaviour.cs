using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Celestine;

internal sealed class CelestineSettings
{
    [Keybind("Menu key")] public KeyCode menuKey = KeyCode.F10;
}

/// <summary>
/// The Ctrl+F10 menu. Pure IMGUI with its own styles (<see cref="MenuStyles"/>).
/// It draws itself once offscreen right after startup, during the splash, so the first open does not pay for
/// JIT-compiling the IMGUI paths, building textures and rasterising glyphs.
/// </summary>
public sealed class MenuBehaviour : MonoBehaviour
{
    static readonly char[] Newlines = { '\r', '\n' };
    static readonly string[] StateNames = Enum.GetNames(typeof(ModState)); // Loaded, Failed, ... as FINAL's tags read
    static GUIContent? _close, _on, _off, _fieldOn, _fieldOff;

    IReadOnlyList<MenuRow> _rows = Array.Empty<MenuRow>();
    ILog _log = null!;
    CelestineSettings _cfg = new();
    bool _visible, _warmup, _openLogged;
    Vector2 _scroll;
    (string Row, string Field)? _capturing;
    readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    // A failure is logged once (_failed) but the section only disappears on the next Layout event (_hidden),
    // so Layout and Repaint of the failing frame see the same controls.
    readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<SettingField, string[]> _options = new();
    readonly Dictionary<SettingField, GUIContent> _labels = new();
    MenuStyles? _s;
    float _contentH, _chromeH; // measured on Repaint; the panel shrinks to its content, up to the screen height
    readonly Stopwatch _drawTime = new(); // draw work only, for the warm-up and first-open log lines
    string _summary = "", _hint = "", _section = "";

    public void Init(IReadOnlyList<MenuRow> rows, SettingsStore store, ILog log)
    {
        _rows = rows; _log = log;
        try { _cfg = store.LoadOrCreate<CelestineSettings>("celestine"); }
        catch (Exception e) { log.Error("menu: could not load celestine settings", e); }
        var loaded = rows.Count(r => r.State == ModState.Loaded);
        _summary = rows.Count == 0 ? "No mods" : $"{loaded} of {rows.Count} loaded";
        _section = $"Mods · {rows.Count}";
        _hint = $"Changes save automatically · Ctrl+{_cfg.menuKey} closes";
        _warmup = true;
        useGUILayout = true; // one Layout+Repaint for the warm-up, then only while open
    }

    // ---- frame ----
    void OnGUI()
    {
        var e = Event.current;
        var type = e.type; // controls Use() the event, so read it first
        if (type == EventType.Layout && _failed.Count > 0) _hidden.UnionWith(_failed);

        // The hotkey wins over a capture in progress (Toggle cancels it), so Ctrl+menuKey never rebinds a field to Control.
        if (type == EventType.KeyDown && e.keyCode == _cfg.menuKey && e.control) { Toggle(); e.Use(); return; }
        if (_capturing != null && type == EventType.KeyDown)
        {
            if (e.keyCode == KeyCode.Escape) { _capturing = null; e.Use(); return; }
            if (MenuKeys.IsCapturable(e.keyCode)) CaptureKey(e.keyCode);
            e.Use(); return; // modifiers and None: keep waiting for a real key
        }
        if (!_visible && !(_warmup && (type == EventType.Layout || type == EventType.Repaint))) return; // the warm-up never handles input

        var timed = _visible ? !_openLogged : _warmup;
        if (timed) _drawTime.Start();
        try { DrawMenu(offscreen: !_visible); }
        catch (Exception ex) when (ex is not ExitGUIException)
        {
            _log.Error("menu: drawing failed; closing the menu", ex);
            _visible = _warmup = false; useGUILayout = false;
            return;
        }
        finally { if (timed) _drawTime.Stop(); }

        if (timed && type == EventType.Repaint) LogDrawTime();
        if (_visible && (type == EventType.MouseUp || type == EventType.KeyUp)) FlushDirty();
    }

    void LogDrawTime()
    {
        var ms = _drawTime.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture);
        if (_visible) { _openLogged = true; _log.Info($"menu: first open drawn in {ms} ms"); }
        else { _warmup = false; useGUILayout = false; _log.Info($"menu: warmed up in {ms} ms"); }
        _drawTime.Reset();
    }

    void Toggle()
    {
        _visible = !_visible;
        useGUILayout = _visible || _warmup;
        _capturing = null;
        if (!_visible) FlushDirty();
    }

    internal void FlushDirty()
    {
        if (_dirty.Count == 0) return;
        MenuSave.Flush(_dirty.ToArray(), _rows, _log, (row, ex) => Fail(row, "OnSettingsChanged", ex));
        _dirty.Clear();
    }

    void Fail(MenuRow row, string what, Exception ex)
    {
        if (ex is ExitGUIException) throw ex;
        ex = LoadedMod.Unwrap(ex);
        if (_failed.Add(row.Id)) _log.Error($"menu: {what} of {row.Id} failed; hiding its section for this session", ex);
    }

    void OnDestroy() => _s?.Destroy();

    // ---- layout (FINAL's window: a bar, a list of rows, a footer) ----
    void DrawMenu(bool offscreen)
    {
        var scale = MenuStyles.ScaleFor(Screen.height);
        if (_s == null || _s.Scale != scale) { _s?.Destroy(); _s = new MenuStyles(scale); }
        var s = _s;
        _close ??= new GUIContent("Close");
        _on ??= new GUIContent("", "On: click to turn this mod off for this session");
        _off ??= new GUIContent("", "Off: click to turn this mod on for this session");
        _fieldOn ??= new GUIContent("On"); _fieldOff ??= new GUIContent("Off");

        float w = Mathf.Min(s.Px(720), Screen.width - s.Px(32)), maxH = Screen.height - s.Px(80);
        float x = offscreen ? -w - 1000f : (Screen.width - w) / 2f;
        float min = s.Px(60), room = Mathf.Max(min, maxH - _chromeH);
        float scrollH = _contentH > 0 ? Mathf.Clamp(_contentH, min, room) : room;

        GUILayout.BeginArea(new Rect(x, s.Px(40), w, maxH));
        try
        {
            GUILayout.BeginVertical(s.Window);
            try
            {
                DrawHeader(s);
                GUILayout.BeginVertical(s.Body);
                try
                {
                    _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUIStyle.none, GUIStyle.none, GUILayout.Height(scrollH));
                    try
                    {
                        GUILayout.BeginVertical();
                        try
                        {
                            GUILayout.Label(_section, s.Section);
                            if (_rows.Count == 0) GUILayout.Label("Put mods in the game's Mods folder, each with a mod.json.", s.Small);
                            else
                            {
                                GUILayout.BeginVertical(s.List);
                                try { foreach (var row in _rows) DrawRow(s, row); }
                                finally { GUILayout.EndVertical(); }
                            }
                        }
                        finally { GUILayout.EndVertical(); }
                        if (Event.current.type == EventType.Repaint) _contentH = GUILayoutUtility.GetLastRect().height;
                    }
                    finally { GUILayout.EndScrollView(); }
                }
                finally { GUILayout.EndVertical(); }
                var tip = GUI.tooltip;
                GUILayout.BeginHorizontal(s.Foot);
                GUILayout.Label(string.IsNullOrEmpty(tip) ? _hint : tip, s.Hint);
                GUILayout.EndHorizontal();
            }
            finally { GUILayout.EndVertical(); }
            if (Event.current.type == EventType.Repaint) _chromeH = GUILayoutUtility.GetLastRect().height - scrollH;
        }
        finally { GUILayout.EndArea(); }
    }

    void DrawHeader(MenuStyles s)
    {
        GUILayout.BeginHorizontal(s.Bar);
        GUILayout.Label("Celestine", s.Title, GUILayout.ExpandWidth(false));
        GUILayout.Label("for ADOFAI", s.TitleDim, GUILayout.ExpandWidth(false));
        GUILayout.FlexibleSpace();
        GUILayout.Label(_summary, s.Summary, GUILayout.ExpandWidth(false));
        if (GUILayout.Button(_close, s.Button, GUILayout.ExpandWidth(false))) Toggle();
        GUILayout.EndHorizontal();
    }

    // ---- rows ----
    void DrawRow(MenuStyles s, MenuRow row)
    {
        GUILayout.BeginVertical(s.Row);
        try
        {
            var off = row.Mod != null && !row.Mod.Enabled;
            GUILayout.BeginHorizontal();
            // The row's circle is its session on/off switch, as on FINAL's Installed tab.
            if (row.Mod != null && row.CanToggleNow)
            {
                var on = GUILayout.Toggle(row.Mod.Enabled, row.Mod.Enabled ? _on : _off, s.Dot);
                if (on != row.Mod.Enabled)
                {
                    try { if (on) row.Mod.Enable(); else row.Mod.Disable(); }
                    catch (Exception ex) { Fail(row, "enable/disable", ex); }
                }
            }
            else GUILayout.Space(s.DotSize + s.Dot.margin.right);
            GUILayout.Label(row.Name, s.Name, GUILayout.ExpandWidth(false));
            GUILayout.Label(row.Version, s.Version, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.Label(off ? "Off" : StateNames[(int)row.State], s.TagFor(row.State, off), GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            // Details line up under the name, past the circle.
            GUILayout.BeginHorizontal();
            GUILayout.Space(s.DotSize + s.Dot.margin.right);
            GUILayout.BeginVertical();
            try { DrawDetails(s, row); }
            finally { GUILayout.EndVertical(); GUILayout.EndHorizontal(); }
        }
        finally { GUILayout.EndVertical(); }
    }

    void DrawDetails(MenuStyles s, MenuRow row)
    {
        if (row.Mod == null)
        {
            var err = row.Error ?? "";
            var nl = err.IndexOfAny(Newlines);
            if (err.Length > 0) GUILayout.Label(nl < 0 ? err : err.Substring(0, nl), row.State == ModState.Failed ? s.Error : s.Small);
            return;
        }

        if (_hidden.Contains(row.Id)) { GUILayout.Label("Section hidden after an error; see celestine/Logs/latest.log", s.Error); return; }
        var obj = row.Mod.Context.SettingsObject;
        var hasFields = obj != null && row.Fields.Count > 0;
        if (hasFields || row.HasCustomSection) GUILayout.Space(s.Px(6));

        // Our own group around the mod's code. A mod that leaves its own groups open on throw can still upset Unity's layout stack for that frame.
        if (hasFields)
        {
            GUILayout.BeginVertical();
            try { foreach (var f in row.Fields) DrawField(s, row, obj!, f); }
            catch (Exception ex) { Fail(row, "settings", ex); }
            finally { GUILayout.EndVertical(); }
        }
        // Not during the offscreen warm-up: mods may read game state that doesn't exist yet at the splash.
        if (row.HasCustomSection && _visible)
        {
            GUILayout.BeginVertical();
            try { row.Mod.Instance.OnCustomGUI(); }
            catch (Exception ex) { Fail(row, "OnCustomGUI", ex); }
            finally { GUILayout.EndVertical(); }
        }
    }

    void Apply(MenuRow row, object obj, SettingField f, object? value)
    {
        try { f.Set(obj, value); _dirty.Add(row.Id); }
        catch (Exception ex) { Fail(row, $"setting '{f.Name}'", ex); }
    }

    void CaptureKey(KeyCode k)
    {
        var (id, name) = _capturing!.Value;
        _capturing = null;
        var row = _rows.FirstOrDefault(r => r.Id == id);
        var obj = row?.Mod?.Context.SettingsObject;
        var f = row?.Fields.FirstOrDefault(x => x.Name == name);
        if (row != null && obj != null && f != null) { Apply(row, obj, f, k); FlushDirty(); }
    }

    void DrawField(MenuStyles s, MenuRow row, object obj, SettingField f)
    {
        var cur = f.Get(obj);
        GUILayout.BeginHorizontal();
        try
        {
            if (!_labels.TryGetValue(f, out var label)) _labels[f] = label = new GUIContent(f.Label, f.Tooltip ?? "");
            GUILayout.Label(label, s.Label, GUILayout.Width(s.Px(160)));
            switch (f.Kind)
            {
                case SettingKind.Toggle:
                    var b = GUILayout.Toggle(cur is true, GUIContent.none, s.Dot);
                    GUILayout.Label(cur is true ? _fieldOn : _fieldOff, s.Small, GUILayout.ExpandWidth(false));
                    GUILayout.FlexibleSpace();
                    if (b != (cur is true)) Apply(row, obj, f, b);
                    break;
                case SettingKind.Slider:
                    var cv = Convert.ToSingle(cur, CultureInfo.InvariantCulture);
                    var nv = GUILayout.HorizontalSlider(cv, f.Min, f.Max, s.Slider, s.Thumb);
                    GUILayout.Label(cv.ToString("0.##", CultureInfo.InvariantCulture), s.Small, GUILayout.Width(s.Px(48)));
                    if (nv != cv) Apply(row, obj, f, nv);
                    break;
                case SettingKind.Dropdown:
                    if (!_options.TryGetValue(f, out var opts)) _options[f] = opts = f.Options.ToArray();
                    var idx = Array.IndexOf(opts, cur?.ToString());
                    var ni = GUILayout.SelectionGrid(idx, opts, Mathf.Clamp(opts.Length, 1, 4), s.Button);
                    if (ni != idx && ni >= 0) Apply(row, obj, f, ni);
                    break;
                case SettingKind.Keybind:
                    var capturing = _capturing is { } c && c.Row == row.Id && c.Field == f.Name;
                    if (GUILayout.Button(capturing ? "Press a key… (Esc cancels)" : cur?.ToString() ?? "", capturing ? s.Primary : s.Button, GUILayout.Width(s.Px(220))))
                        _capturing = (row.Id, f.Name);
                    GUILayout.FlexibleSpace();
                    break;
                case SettingKind.Text:
                    var str = cur as string ?? "";
                    var ns = GUILayout.TextField(str, f.MaxLength, s.Field);
                    if (ns != str) Apply(row, obj, f, ns);
                    break;
                case SettingKind.Color:
                    var col = cur is Color cc ? cc : Color.white;
                    GUILayout.BeginVertical();
                    var r = Channel(s, "R", col.r); var g = Channel(s, "G", col.g); var bl = Channel(s, "B", col.b); var a = Channel(s, "A", col.a);
                    GUILayout.EndVertical();
                    GUILayout.BeginVertical(GUILayout.Width(s.Px(84)));
                    var old = GUI.color; GUI.color = col;
                    GUILayout.Box(GUIContent.none, s.Swatch);
                    GUI.color = old;
                    GUILayout.Label("#" + ColorUtility.ToHtmlStringRGBA(col), s.Small);
                    GUILayout.EndVertical();
                    var nc = new Color(r, g, bl, a);
                    if (nc != col) Apply(row, obj, f, nc);
                    break;
            }
        }
        finally { GUILayout.EndHorizontal(); }
    }

    static float Channel(MenuStyles s, string name, float v)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, s.Small, GUILayout.Width(s.Px(16)));
        var nv = GUILayout.HorizontalSlider(v, 0f, 1f, s.Slider, s.Thumb);
        GUILayout.Label(Mathf.RoundToInt(v * 255).ToString(CultureInfo.InvariantCulture), s.Small, GUILayout.Width(s.Px(32)));
        GUILayout.EndHorizontal();
        return nv;
    }
}
