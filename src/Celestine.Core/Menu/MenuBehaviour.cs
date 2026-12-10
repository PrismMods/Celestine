using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Celestine;

internal sealed class CelestineSettings
{
    [Keybind("Menu key")] public KeyCode menuKey = KeyCode.F10;
}

/// <summary>The Ctrl+F10 menu. Pure IMGUI, every style built here so the game's skin never shows through.</summary>
public sealed class MenuBehaviour : MonoBehaviour
{
    IReadOnlyList<MenuRow> _rows = Array.Empty<MenuRow>();
    ILog _log = null!;
    CelestineSettings _cfg = new();
    bool _visible;
    Vector2 _scroll;
    (string Row, string Field)? _capturing;
    readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    // A failure is logged once (_failed) but the section only disappears on the next Layout event (_hidden),
    // so Layout and Repaint of the failing frame see the same controls.
    readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);

    public void Init(IReadOnlyList<MenuRow> rows, SettingsStore store, ILog log)
    {
        _rows = rows; _log = log;
        try { _cfg = store.Load<CelestineSettings>("celestine"); }
        catch (Exception e) { log.Error("menu: could not load celestine settings", e); }
    }

    // ---- look ----
    static readonly Color Bg = new(0.07f, 0.07f, 0.08f, 0.97f), Card = new(0.12f, 0.12f, 0.14f, 1f), Hover = new(0.2f, 0.2f, 0.23f, 1f),
        Text = new(0.9f, 0.9f, 0.92f, 1f), Muted = new(0.5f, 0.5f, 0.55f, 1f), Accent = new(0.35f, 0.6f, 1f, 1f);
    GUIStyle? _panel, _title, _card, _name, _label, _muted, _button, _toggle, _field, _slider, _thumb, _swatch;

    static GUIStyle Flat(Color? bg, Color text, int pad = 0, int margin = 0)
    {
        var s = new GUIStyle { border = new RectOffset(), overflow = new RectOffset(), padding = new RectOffset(pad, pad, pad, pad), margin = new RectOffset(margin, margin, margin, margin), wordWrap = true };
        s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor = s.onNormal.textColor = s.onHover.textColor = s.onActive.textColor = s.onFocused.textColor = text;
        if (bg is { } c) s.normal.background = Tex(c);
        return s;
    }

    static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        t.SetPixel(0, 0, c); t.Apply();
        return t;
    }

    void BuildStyles()
    {
        _panel = Flat(Bg, Text, 12);
        _title = Flat(null, Accent); _title.fontSize = 18; _title.fontStyle = FontStyle.Bold;
        _card = Flat(Card, Text, 8, 0); _card.margin = new RectOffset(0, 0, 0, 6);
        _name = Flat(null, Text); _name.fontStyle = FontStyle.Bold;
        _label = Flat(null, Text); _label.margin = new RectOffset(0, 8, 2, 2);
        _muted = Flat(null, Muted);
        _button = Flat(Hover, Text, 5, 2); _button.alignment = TextAnchor.MiddleCenter; _button.hover.background = Tex(Accent); _button.active.background = Tex(Accent);
        _toggle = Flat(Hover, Text, 5, 2); _toggle.onNormal.background = _toggle.onHover.background = _toggle.onActive.background = Tex(Accent);
        _toggle.hover.background = Tex(new Color(0.28f, 0.28f, 0.32f)); _toggle.alignment = TextAnchor.MiddleLeft;
        _field = Flat(new Color(0.04f, 0.04f, 0.05f), Text, 4, 2); _field.focused.background = Tex(new Color(0.02f, 0.02f, 0.03f)); _field.wordWrap = false; _field.clipping = TextClipping.Clip;
        _slider = Flat(Hover, Text); _slider.fixedHeight = 6; _slider.margin = new RectOffset(0, 0, 8, 8);
        _thumb = Flat(Accent, Text); _thumb.fixedWidth = 12; _thumb.fixedHeight = 16;
        _swatch = Flat(Color.white, Text); _swatch.fixedHeight = 14; _swatch.margin = new RectOffset(0, 0, 4, 4);
    }

    // ---- frame ----
    void OnGUI()
    {
        var e = Event.current;
        var type = e.type; // controls Use() the event, so read it first
        if (type == EventType.Layout) _hidden.UnionWith(_failed);
        if (_panel == null) BuildStyles();

        // The hotkey wins over a capture in progress (Toggle cancels it), so Ctrl+menuKey never rebinds a field to Control.
        if (type == EventType.KeyDown && e.keyCode == _cfg.menuKey && e.control) { Toggle(); e.Use(); return; }
        if (_capturing != null && type == EventType.KeyDown)
        {
            if (e.keyCode == KeyCode.Escape) { _capturing = null; e.Use(); return; }
            if (MenuKeys.IsCapturable(e.keyCode)) CaptureKey(e.keyCode);
            e.Use(); return; // modifiers and None: keep waiting for a real key
        }
        if (!_visible) return;

        float w = Mathf.Min(760f, Screen.width - 40f), h = Screen.height - 80f;
        var area = new Rect((Screen.width - w) / 2f, 40f, w, h);
        GUI.Box(area, GUIContent.none, _panel);
        GUILayout.BeginArea(area, GUIContent.none, _panel);
        try
        {
            GUILayout.Label($"Celestine {LoaderInfo.Version.ToString(3)}", _title);
            GUILayout.Space(8);
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUIStyle.none, GUIStyle.none);
            try { foreach (var row in _rows) DrawRow(row); }
            finally { GUILayout.EndScrollView(); }
            GUILayout.Label(GUI.tooltip ?? "", _muted);
        }
        finally { GUILayout.EndArea(); }

        if (type == EventType.MouseUp || type == EventType.KeyUp) FlushDirty();
    }

    void Toggle()
    {
        _visible = !_visible;
        _capturing = null;
        if (!_visible) FlushDirty();
    }

    void FlushDirty()
    {
        if (_dirty.Count == 0) return;
        foreach (var id in _dirty.ToArray())
        {
            var row = _rows.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            try { row?.Mod?.Context.SaveSettings(); }
            catch (Exception ex) { _log.Error($"menu: could not save settings of {id}", ex); }
        }
        _dirty.Clear();
    }

    void Fail(MenuRow row, string what, Exception ex)
    {
        if (ex is ExitGUIException) throw ex;
        ex = LoadedMod.Unwrap(ex);
        if (_failed.Add(row.Id)) _log.Error($"menu: {what} of {row.Id} failed; hiding its section for this session", ex);
    }

    // ---- rows ----
    void DrawRow(MenuRow row)
    {
        GUILayout.BeginVertical(_card);
        try
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{row.Name}  {row.Version}", _name);
            GUILayout.FlexibleSpace();
            GUILayout.Label(row.State.ToString().ToLowerInvariant(), row.State == ModState.Loaded ? _label : _muted);
            GUILayout.EndHorizontal();

            if (row.Mod == null)
            {
                var err = row.Error ?? "";
                var nl = err.IndexOfAny(new[] { '\r', '\n' });
                GUILayout.Label(nl < 0 ? err : err.Substring(0, nl), _muted);
                return;
            }

            if (row.CanToggleNow)
            {
                var on = GUILayout.Toggle(row.Mod.Enabled, row.Mod.Enabled ? "Enabled (this session)" : "Disabled (this session)", _toggle);
                if (on != row.Mod.Enabled)
                {
                    try { if (on) row.Mod.Enable(); else row.Mod.Disable(); }
                    catch (Exception ex) { Fail(row, "enable/disable", ex); }
                }
            }

            if (_hidden.Contains(row.Id)) { GUILayout.Label("section hidden after an error; see the log", _muted); return; }
            var obj = row.Mod.Context.SettingsObject;
            if (obj != null && row.Fields.Count > 0) Guarded(row, "settings", () => { foreach (var f in row.Fields) DrawField(row, obj, f); });
            if (row.HasCustomSection) Guarded(row, "OnCustomGUI", row.Mod.Instance.OnCustomGUI);
        }
        finally { GUILayout.EndVertical(); }
    }

    // Our own group around the mod's code. A mod that leaves its own groups open on throw can still upset Unity's layout stack for that frame.
    void Guarded(MenuRow row, string what, Action draw)
    {
        GUILayout.BeginVertical();
        try { draw(); }
        catch (Exception ex) { Fail(row, what, ex); }
        finally { GUILayout.EndVertical(); }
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

    void DrawField(MenuRow row, object obj, SettingField f)
    {
        var cur = f.Get(obj);
        var label = new GUIContent(f.Label, f.Tooltip ?? "");
        GUILayout.BeginHorizontal();
        try
        {
            switch (f.Kind)
            {
                case SettingKind.Toggle:
                    var b = GUILayout.Toggle(cur is true, label, _toggle);
                    if (b != (cur is true)) Apply(row, obj, f, b);
                    break;
                case SettingKind.Slider:
                    GUILayout.Label(label, _label, GUILayout.Width(180));
                    var cv = Convert.ToSingle(cur, CultureInfo.InvariantCulture);
                    var nv = GUILayout.HorizontalSlider(cv, f.Min, f.Max, _slider, _thumb);
                    GUILayout.Label(cv.ToString("0.##", CultureInfo.InvariantCulture), _label, GUILayout.Width(60));
                    if (nv != cv) Apply(row, obj, f, nv);
                    break;
                case SettingKind.Dropdown:
                    GUILayout.Label(label, _label, GUILayout.Width(180));
                    var opts = f.Options.ToArray();
                    var idx = Array.IndexOf(opts, cur?.ToString());
                    var ni = GUILayout.SelectionGrid(idx, opts, Mathf.Clamp(opts.Length, 1, 4), _button);
                    if (ni != idx && ni >= 0) Apply(row, obj, f, ni);
                    break;
                case SettingKind.Keybind:
                    GUILayout.Label(label, _label, GUILayout.Width(180));
                    var capturing = _capturing is { } c && c.Row == row.Id && c.Field == f.Name;
                    if (GUILayout.Button(capturing ? "Press a key (Esc cancels)" : cur?.ToString() ?? "", _button)) _capturing = (row.Id, f.Name);
                    break;
                case SettingKind.Text:
                    GUILayout.Label(label, _label, GUILayout.Width(180));
                    var s = cur as string ?? "";
                    var ns = GUILayout.TextField(s, f.MaxLength, _field);
                    if (ns != s) Apply(row, obj, f, ns);
                    break;
                case SettingKind.Color:
                    GUILayout.Label(label, _label, GUILayout.Width(180));
                    var col = cur is Color cc ? cc : Color.white;
                    GUILayout.BeginVertical();
                    var r = GUILayout.HorizontalSlider(col.r, 0f, 1f, _slider, _thumb);
                    var g = GUILayout.HorizontalSlider(col.g, 0f, 1f, _slider, _thumb);
                    var bl = GUILayout.HorizontalSlider(col.b, 0f, 1f, _slider, _thumb);
                    var a = GUILayout.HorizontalSlider(col.a, 0f, 1f, _slider, _thumb);
                    GUILayout.EndVertical();
                    var old = GUI.color; GUI.color = new Color(col.r, col.g, col.b, 1f);
                    GUILayout.Box(GUIContent.none, _swatch, GUILayout.Width(48));
                    GUI.color = old;
                    var nc = new Color(r, g, bl, a);
                    if (nc != col) Apply(row, obj, f, nc);
                    break;
            }
        }
        finally { GUILayout.EndHorizontal(); }
    }
}
