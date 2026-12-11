using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Celestine;

/// <summary>
/// The menu's look, after FINAL's window (app/web/app.css in FINAL): flat, square corners, 1-pixel hairlines,
/// no shadows or gradients, one accent; the on/off switch is the one round shape. Every style is built here,
/// sized for one UI scale, so the game's skin never shows through and text is rasterised at its real size
/// (GUI.matrix scaling would blur it).
/// </summary>
internal sealed class MenuStyles
{
    // FINAL's dark palette.
    public static readonly Color Bg = Hex(0x1c1c1c), Panel = Hex(0x252525), Line = Hex(0x383838),
        Text = Hex(0xe6e6e6), Dim = Hex(0x9a9a9a), Acc = Hex(0x4a8cf0), AccFill = Hex(0x2f6fe2),
        Bad = Hex(0xef6a50), Ok = Hex(0x5fb36a), Sel = Hex(0x2e2e2e);
    static readonly Color Clear = new(0, 0, 0, 0);

    public readonly float Scale;
    public readonly GUIStyle Window, Bar, Title, Summary, Side, Section, List, Row, RowSel, Name, Pane, PaneTitle, Version,
        TagOk, TagBad, TagDim, Label, Small, Value, Error, Note, Reason, ReasonDim, Button, Primary, Switch, Field, Slider, Thumb, Swatch, Foot, Hint,
        SectionRow, SectionRowHover, RowEnd, Chevron, Fold, ListButton, PathDim, PathLast, PathBack;
    public readonly float ControlH, Grip;
    public readonly Texture2D Accent, GripTex;
    readonly int _line;
    readonly List<Texture2D> _textures = new();
    readonly Dictionary<string, Texture2D> _cache = new();

    public float Px(float logical) => Mathf.Round(logical * Scale);

    /// <summary>1 at 1080 p, in quarter steps, so a resize rarely rebuilds.</summary>
    public static float ScaleFor(int screenHeight) => Mathf.Clamp(Mathf.Round(screenHeight / 1080f * 4f) / 4f, 1f, 3f);

    public MenuStyles(float scale)
    {
        Scale = scale;
        _line = Mathf.Max(1, (int)Px(1));

        Window = Box(Bg, Line, Sides.All); Window.padding = new RectOffset(_line, _line, _line, _line);
        // One height for every control in a settings line, so labels sit level with what they name.
        ControlH = Px(28);
        Bar = Box(Panel, Line, Sides.Bottom); Bar.padding = Offsets(Px(18), Px(12), Px(10), Px(10));
        Title = TextStyle(18, Text); Title.alignment = TextAnchor.MiddleLeft; Title.fixedHeight = ControlH;
        Summary = TextStyle(12, Dim); Summary.alignment = TextAnchor.MiddleRight; Summary.margin = Offsets(0, Px(12), 0, 0);
        Summary.fixedHeight = ControlH;

        // Left: the mod list, a hairline to its right. Right: the chosen mod's pane.
        Side = Box(Bg, Line, Sides.Right); Side.padding = Offsets(Px(14), Px(14), Px(12), Px(14));
        Section = TextStyle(12, Dim); Section.fontStyle = FontStyle.Bold; Section.margin = Offsets(Px(2), 0, 0, Px(8));

        // Rows stack inside List: each draws its top and sides, List the bottom line under the last one.
        List = Box(Clear, Line, Sides.All);
        Row = Box(Panel, Line, Sides.Top | Sides.Left | Sides.Right); Row.padding = Offsets(Px(12), Px(12), Px(10), Px(10));
        RowSel = Box(Sel, Line, Sides.Top | Sides.Left | Sides.Right); RowSel.padding = Row.padding;
        Name = TextStyle(13, Text); Name.fontStyle = FontStyle.Bold; Name.alignment = TextAnchor.MiddleLeft;
        Name.clipping = TextClipping.Clip;
        Pane = new GUIStyle { padding = Offsets(Px(22), Px(22), Px(16), Px(18)) };
        PaneTitle = TextStyle(16, Text); PaneTitle.fontStyle = FontStyle.Bold; PaneTitle.alignment = TextAnchor.MiddleLeft;
        Version = TextStyle(13, Dim); Version.alignment = TextAnchor.MiddleLeft; Version.padding = Offsets(Px(8), 0, Px(2), 0);
        TagOk = TextStyle(12, Ok); TagBad = TextStyle(12, Bad); TagDim = TextStyle(12, Dim);
        // Left: the pane header gives the status a fixed width, and the text sits right after the switch.
        foreach (var t in new[] { TagOk, TagBad, TagDim }) t.alignment = TextAnchor.MiddleLeft;

        Label = TextStyle(13, Dim); Label.alignment = TextAnchor.MiddleLeft; Label.margin = Offsets(0, Px(12), 0, 0);
        Label.fixedHeight = ControlH;
        Small = TextStyle(12, Dim); Small.alignment = TextAnchor.MiddleLeft;
        Value = new GUIStyle(Small) { fixedHeight = ControlH, margin = Offsets(Px(8), 0, 0, 0) };
        Error = TextStyle(12, Bad); Error.wordWrap = true; Error.margin = Offsets(0, 0, Px(10), 0);
        Note = TextStyle(12, Dim); Note.wordWrap = true; Note.margin = Offsets(0, 0, Px(10), 0);
        Reason = TextStyle(12, Bad); Reason.alignment = TextAnchor.MiddleLeft; Reason.clipping = TextClipping.Clip;
        Reason.padding = Offsets(Px(10), 0, 0, 0);
        ReasonDim = new GUIStyle(Reason); SetText(ReasonDim, Dim);

        // .btn: an outline; hover darkens nothing, it lightens the outline. The chosen SelectionGrid cell is .chip.on.
        Button = Box(Clear, Line, Sides.All); Button.normal.textColor = Text;
        Button.fontSize = (int)Px(13); Button.alignment = TextAnchor.MiddleCenter; Button.wordWrap = false;
        Button.padding = Offsets(Px(12), Px(12), 0, 0); Button.margin = Offsets(0, Px(6), 0, 0); Button.fixedHeight = ControlH;
        Button.hover.background = BoxTex(Clear, Dim, Sides.All); Button.active.background = BoxTex(Line, Line, Sides.All);
        Button.onNormal.background = Button.onHover.background = Button.onActive.background = BoxTex(Clear, Acc, Sides.All);
        SetText(Button, Text);
        Primary = new GUIStyle(Button);
        Primary.normal.background = Primary.hover.background = Primary.active.background = BoxTex(AccFill, AccFill, Sides.All);
        SetText(Primary, Color.white);

        // The on/off switch: a pill track with a round knob, accent fill when on, line colour when off; centred in ControlH.
        int sh = Mathf.Max(12, (int)Px(16)), sw = sh * 7 / 4;
        Switch = new GUIStyle { fixedWidth = sw, fixedHeight = sh, margin = Offsets(0, Px(10), (ControlH - sh) / 2, (ControlH - sh) / 2) };
        Switch.normal.background = Switch.active.background = Pill(sw, sh, Line, false); Switch.hover.background = Pill(sw, sh, Dim, false);
        Switch.onNormal.background = Switch.onActive.background = Pill(sw, sh, AccFill, true); Switch.onHover.background = Pill(sw, sh, Acc, true);

        // Mod page rows (the list row's look, hover-lit; the last of a run adds RowEnd, the line List draws under the mod
        // list), their › at the row end, a foldout's ▸/▾, and the path bar's crumbs.
        SectionRow = new GUIStyle(Row);
        SectionRowHover = new GUIStyle(Row); SectionRowHover.normal.background = BoxTex(Sel, Line, Sides.Top | Sides.Left | Sides.Right);
        // Its bottom margin parts a section page's header row from the body under it (and the last root row from what follows).
        RowEnd = new GUIStyle { fixedHeight = _line, margin = Offsets(0, 0, 0, Px(10)), padding = new RectOffset() };
        RowEnd.normal.background = Flat(Line);
        Chevron = TextStyle(15, Dim); Chevron.alignment = TextAnchor.MiddleRight; Chevron.padding = Offsets(Px(8), 0, 0, 0);
        Fold = TextStyle(20, Dim); Fold.alignment = TextAnchor.MiddleCenter; Fold.fixedWidth = Px(16); Fold.fixedHeight = ControlH;
        Fold.margin = Offsets(0, Px(6), 0, 0);
        // A mod's button inside its own scroll view (JRP's font list): a flat list row, not an outlined button.
        ListButton = Box(Panel, Line, Sides.Bottom); ListButton.fontSize = (int)Px(13); ListButton.alignment = TextAnchor.MiddleLeft;
        ListButton.wordWrap = false; ListButton.clipping = TextClipping.Clip; ListButton.richText = true;
        ListButton.padding = Offsets(Px(10), Px(10), Px(6), Px(6));
        ListButton.hover.background = BoxTex(Sel, Line, Sides.Bottom); ListButton.active.background = BoxTex(Line, Line, Sides.Bottom);
        SetText(ListButton, Text);
        PathLast = new GUIStyle(PaneTitle);
        PathDim = new GUIStyle(PaneTitle); SetText(PathDim, Dim); PathDim.hover.textColor = Text;
        // The path bar's back button: a square outline button, dim until hovered.
        PathBack = new GUIStyle(Button) { fontSize = (int)Px(18), padding = new RectOffset(), margin = Offsets(0, Px(10), 0, 0), fixedWidth = ControlH };
        SetText(PathBack, Dim); PathBack.hover.textColor = Text;

        Field = Box(Bg, Line, Sides.All); Field.fontSize = (int)Px(13); Field.wordWrap = false; Field.clipping = TextClipping.Clip;
        Field.padding = Offsets(Px(8), Px(8), 0, 0); Field.margin = Offsets(0, Px(6), 0, 0); Field.fixedHeight = ControlH;
        Field.alignment = TextAnchor.MiddleLeft;
        Field.hover.background = BoxTex(Bg, Dim, Sides.All); Field.focused.background = BoxTex(Bg, Acc, Sides.All);
        SetText(Field, Text);

        // .meter: a 4-pixel line-coloured bar; the thumb is a flat accent block. Unity sizes the thumb from the
        // slider's own height, so both share one height h.
        int h = (int)Px(16), bar = Mathf.Max(2, (int)Px(4));
        Slider = new GUIStyle { fixedHeight = h, margin = Offsets(0, Px(10), (ControlH - h) / 2, (ControlH - h) / 2) };
        Slider.normal.background = Track(h, bar);
        Thumb = new GUIStyle { fixedWidth = Mathf.Max(4, (int)Px(6)), fixedHeight = h };
        Thumb.normal.background = Flat(AccFill); Thumb.hover.background = Thumb.active.background = Flat(Acc);

        Swatch = Box(Color.white, Line, Sides.All); Swatch.fixedWidth = Px(44); Swatch.fixedHeight = Px(44);
        Swatch.margin = Offsets(Px(6), 0, Px(4), Px(4));

        Foot = Box(Panel, Line, Sides.Top); Foot.padding = Offsets(Px(18), Px(18), Px(7), Px(8));
        Hint = TextStyle(12, Dim); Hint.alignment = TextAnchor.MiddleLeft;

        Accent = Flat(Acc);
        // The resize grip: three short diagonals in the bottom-right corner.
        Grip = Px(14);
        int g = (int)Grip;
        GripTex = Paint(g, g, (x, y) =>
        {
            int d = x - y; // y counts up from the bottom row: d = g - 1 is the corner's diagonal
            return (d == g - 1 - (int)Px(2) || d == g - 1 - (int)Px(6) || d == g - 1 - (int)Px(10)) ? Dim : Clear;
        });

        // SUIT on every menu style; a bold one takes SUIT Bold itself rather than Unity's synthetic bold.
        if (_regular == null) return;
        foreach (var f in typeof(MenuStyles).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (f.GetValue(this) is not GUIStyle st) continue;
            var bold = st.fontStyle is FontStyle.Bold && _bold != null;
            st.font = bold ? _bold : _regular;
            if (bold) st.fontStyle = FontStyle.Normal;
        }
    }

    static Font? _regular, _bold;

    /// <summary>
    /// Loads the menu font, SUIT Regular and Bold, shipped in celestine/Fonts; once per run. Missing or unreadable files
    /// leave the game's font in place.
    /// </summary>
    public static void LoadFonts(string dir, ILog log)
    {
        if (_regular != null) return;
        Font? Load(string name)
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path)) { log.Warn($"menu: {path} is missing; the menu uses the game's font"); return null; }
            return new Font(path) { hideFlags = HideFlags.HideAndDontSave }; // a path loads the file (Internal_CreateFontFromPath)
        }
        try { _regular = Load("SUIT-Regular.ttf"); _bold = _regular != null ? Load("SUIT-Bold.ttf") : null; }
        catch (Exception e) { _regular = _bold = null; log.Error("menu: could not load the SUIT font; the menu uses the game's font", e); }
    }

    GUISkin? _modSkin;
    readonly Dictionary<string, GUISkin> _modSkins = new();
    readonly Dictionary<(Font?, int, FontStyle, bool), GUIStyle> _chosen = new();

    readonly Dictionary<(Font?, int, FontStyle, bool), GUIStyle> _sized = new();

    /// <summary>
    /// A mod's chosen-option button (<see cref="PageHooks.Chosen"/>) with the accent outline the menu's toggles and
    /// dropdowns use, in every state; its font, size and padding kept. One copy per font, since mods build these each frame.
    /// </summary>
    /// <summary>
    /// A mod's own style with its own font size (AdofaiTweaks' 한국어 and 中文 buttons, NanumGothic at 15) at the menu's
    /// scale, in a cached copy: the size is in unscaled pixels, as under UMM. A size equal to the skin's was copied
    /// from the skin, already scaled, and is left alone.
    /// </summary>
    public GUIStyle ModSized(GUIStyle from, GUIStyle skin)
    {
        if (from.fontSize <= 0 || from.fontSize == skin.fontSize || Scale == 1f) return from;
        var key = (from.font, from.fontSize, from.fontStyle, from.richText);
        if (_sized.TryGetValue(key, out var s)) return s;
        s = new GUIStyle(from) { fontSize = Mathf.RoundToInt(from.fontSize * Scale) };
        return _sized[key] = s;
    }

    public GUIStyle ChosenButton(GUIStyle from)
    {
        var key = (from.font, from.fontSize, from.fontStyle, from.richText);
        if (_chosen.TryGetValue(key, out var s)) return s;
        s = new GUIStyle(from);
        s.normal.background = s.hover.background = s.onNormal.background = s.onHover.background = BoxTex(Clear, Acc, Sides.All);
        s.active.background = s.onActive.background = BoxTex(Line, Acc, Sides.All);
        return _chosen[key] = s;
    }

    /// <summary>
    /// The skin mod <paramref name="id"/>'s own section draws with: a copy of the mod template, one per mod, because
    /// mods change GUI.skin's styles in their OnGUI (AdofaiTweaks sets font sizes and replaces the toggle) and those
    /// changes stay. Built once per mod, in OnGUI.
    /// </summary>
    public GUISkin ModSkin(GUISkin from, string id)
    {
        var t = ModTemplate(from);
        if (!_modSkins.TryGetValue(id, out var k))
        {
            k = Object.Instantiate(t);
            k.hideFlags = HideFlags.HideAndDontSave;
            _modSkins[id] = k;
        }
        // Fonts and sizes back to the template's each frame: AdofaiTweaks sets them at the start of its OnGUI and
        // resets them to 0 (the font's unscaled default) at its end, which would shrink its next frame's text.
        k.label.font = t.label.font; k.label.fontSize = t.label.fontSize;
        k.button.font = t.button.font; k.button.fontSize = t.button.fontSize;
        k.toggle.font = t.toggle.font; k.toggle.fontSize = t.toggle.fontSize;
        k.textField.font = t.textField.font; k.textField.fontSize = t.textField.fontSize;
        k.textArea.font = t.textArea.font; k.textArea.fontSize = t.textArea.fontSize;
        return k;
    }

    /// <summary>
    /// The mod skin template (UMM and ML mods, native OnCustomGUI): the game's skin with the menu's scale and flat
    /// dark controls, as UMM hands its mods a scaled skin. Built once, from <paramref name="from"/>; never drawn with.
    /// </summary>
    GUISkin ModTemplate(GUISkin from)
    {
        if (_modSkin != null) return _modSkin;
        var k = Object.Instantiate(from);
        k.hideFlags = HideFlags.HideAndDontSave;
        int font = (int)Px(13);
        if (_regular != null) k.font = _regular; // every style below draws in the skin's font, SUIT
        foreach (var st in new[] { k.label, k.button, k.toggle, k.textField, k.textArea, k.box, k.window })
        {
            if (_regular != null) st.font = null;
            st.fontSize = font;
            st.fixedHeight = 0;
        }
        SetText(k.label, Text);
        // One line pitch for every control a mod lays out (ControlH): a one-line label pads its text out to it, buttons
        // and fields are ControlH less a 2-pixel margin above and below (buttons 4: touching margins collapse, so that is the gap between stacked buttons), and the
        // toggle centres its pill in it. Labels in a row with buttons then sit level with them.
        float pitch = ControlH, gap = Px(2), bgap = Px(4), lineH = Mathf.Ceil(font * 1.2f);
        k.label.padding = Offsets(0, 0, Mathf.Floor((pitch - lineH) / 2), Mathf.Ceil((pitch - lineH) / 2));
        k.label.margin = Offsets(0, Px(8), 0, 0);

        // Buttons and fields: the menu's outlines, sized by their text rather than ControlH (mods lay out their own rows).
        var button = Box(Clear, Line, Sides.All);
        k.button.normal.background = button.normal.background;
        k.button.hover.background = BoxTex(Clear, Dim, Sides.All);
        k.button.active.background = BoxTex(Line, Line, Sides.All);
        k.button.onNormal.background = k.button.onHover.background = k.button.onActive.background = BoxTex(Clear, Acc, Sides.All);
        k.button.border = button.border;
        k.button.padding = Offsets(Px(12), Px(12), 0, 0);
        k.button.margin = Offsets(0, Px(6), bgap, bgap); // GUILayout keeps the larger of two touching margins, not both
        k.button.fixedHeight = pitch - 2 * bgap;
        k.button.alignment = TextAnchor.MiddleCenter;
        SetText(k.button, Text);
        foreach (var f in new[] { k.textField, k.textArea })
        {
            // Every state: the game skin's active and on* states are a bright outline.
            f.normal.background = f.onNormal.background = BoxTex(Bg, Line, Sides.All);
            f.hover.background = f.onHover.background = BoxTex(Bg, Dim, Sides.All);
            f.focused.background = f.onFocused.background = f.active.background = f.onActive.background = BoxTex(Bg, Acc, Sides.All);
            f.border = button.border;
            f.overflow = new RectOffset();
            f.padding = Offsets(Px(8), Px(8), Px(4), Px(4));
            f.margin = Offsets(0, Px(6), gap, gap);
            SetText(f, Text);
        }
        k.textField.fixedHeight = pitch - 2 * gap; k.textField.alignment = TextAnchor.MiddleLeft;
        k.box.normal.background = BoxTex(Panel, Line, Sides.All);
        k.box.border = button.border;
        SetText(k.box, Text);

        // Toggle: the menu's switch at the left (one pill switch everywhere), drawn once at its real size from the
        // texture's fixed top-left corner. Unity stretches whatever lies past the border across the rest of the
        // control (behind the label), so that is one transparent column and row, not the pill's edge.
        int sh = (int)Switch.fixedHeight, sw = (int)Switch.fixedWidth;
        k.toggle.normal.background = k.toggle.active.background = k.toggle.focused.background = Pill(sw, sh, Line, false, true);
        k.toggle.hover.background = Pill(sw, sh, Dim, false, true);
        k.toggle.onNormal.background = k.toggle.onActive.background = k.toggle.onFocused.background = Pill(sw, sh, AccFill, true, true);
        k.toggle.onHover.background = Pill(sw, sh, Acc, true, true);
        k.toggle.border = new RectOffset(sw, 0, sh, 0);
        k.toggle.overflow = new RectOffset();
        k.toggle.padding = Offsets(sw + Px(8), 0, 0, 0);
        k.toggle.alignment = TextAnchor.MiddleLeft;
        k.toggle.imagePosition = ImagePosition.ImageLeft;
        k.toggle.contentOffset = Vector2.zero;
        // Exactly the pill's height, so a mod's smaller font never makes stacked toggles overlap; the text centres on it.
        k.toggle.fixedHeight = sh;
        k.toggle.margin = Offsets(0, Px(8), Mathf.Floor((pitch - sh) / 2), Mathf.Ceil((pitch - sh) / 2));
        SetText(k.toggle, Text);

        k.horizontalSlider.normal.background = Slider.normal.background;
        k.horizontalSlider.fixedHeight = Slider.fixedHeight;
        k.horizontalSlider.border = new RectOffset();
        k.horizontalSlider.margin = Offsets(0, Px(6), Px(4), Px(4));
        k.horizontalSlider.padding = new RectOffset();
        k.horizontalSliderThumb.normal.background = Thumb.normal.background;
        k.horizontalSliderThumb.hover.background = k.horizontalSliderThumb.active.background = Thumb.hover.background;
        k.horizontalSliderThumb.fixedWidth = Thumb.fixedWidth;
        k.horizontalSliderThumb.fixedHeight = Thumb.fixedHeight;
        k.horizontalSliderThumb.border = new RectOffset();
        k.horizontalSliderThumb.padding = new RectOffset();
        k.horizontalSliderThumb.overflow = new RectOffset();

        // Scroll views: a flat Dim thumb on a dark track, no arrow buttons (the game skin's bar is near-invisible on Panel).
        int bar = Mathf.Max(4, (int)Px(8));
        foreach (var (track, thumb) in new[] { (k.verticalScrollbar, k.verticalScrollbarThumb), (k.horizontalScrollbar, k.horizontalScrollbarThumb) })
        {
            track.normal.background = Flat(Bg);
            thumb.normal.background = Flat(Dim); thumb.hover.background = thumb.active.background = Flat(Text);
            foreach (var st in new[] { track, thumb }) { st.border = new RectOffset(); st.padding = new RectOffset(); st.overflow = new RectOffset(); }
        }
        k.verticalScrollbar.fixedWidth = bar; k.verticalScrollbar.margin = Offsets(Px(4), 0, 0, 0);
        k.horizontalScrollbar.fixedHeight = bar; k.horizontalScrollbar.margin = Offsets(0, 0, Px(4), 0);
        foreach (var b in new[] { k.verticalScrollbarUpButton, k.verticalScrollbarDownButton, k.horizontalScrollbarLeftButton, k.horizontalScrollbarRightButton })
        {
            b.fixedWidth = b.fixedHeight = 0;
            b.normal.background = b.hover.background = b.active.background = null;
        }

        k.settings.selectionColor = new Color(Acc.r, Acc.g, Acc.b, 0.45f);
        k.settings.cursorColor = Text;
        return _modSkin = k;
    }

    public GUIStyle TagFor(ModState s, bool off) => off ? TagDim : s switch
    {
        ModState.Loaded => TagOk,
        ModState.Failed => TagBad,
        _ => TagDim,
    };

    public void Destroy()
    {
        foreach (var t in _textures) Object.Destroy(t);
        if (_modSkin != null) { Object.Destroy(_modSkin); _modSkin = null; }
        foreach (var k in _modSkins.Values) Object.Destroy(k);
        _modSkins.Clear();
        _textures.Clear(); _cache.Clear();
    }

    [System.Flags] enum Sides { Top = 1, Right = 2, Bottom = 4, Left = 8, All = 15 }

    GUIStyle TextStyle(int size, Color c)
    {
        var s = new GUIStyle { fontSize = (int)Px(size), wordWrap = false, richText = false, padding = new RectOffset(), margin = new RectOffset() };
        SetText(s, c);
        return s;
    }

    static void SetText(GUIStyle s, Color c) =>
        s.normal.textColor = s.hover.textColor = s.active.textColor = s.focused.textColor =
            s.onNormal.textColor = s.onHover.textColor = s.onActive.textColor = s.onFocused.textColor = c;

    GUIStyle Box(Color fill, Color line, Sides sides)
    {
        var s = new GUIStyle { border = new RectOffset(_line, _line, _line, _line), padding = new RectOffset(), margin = new RectOffset() };
        s.normal.background = BoxTex(fill, line, sides);
        return s;
    }

    static RectOffset Offsets(float l, float r, float t, float b) => new((int)l, (int)r, (int)t, (int)b);
    static Color Hex(int rgb) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    /// <summary>A 9-slice box: <paramref name="fill"/> inside, a hairline of <paramref name="line"/> on the given sides.</summary>
    Texture2D BoxTex(Color fill, Color line, Sides sides)
    {
        var key = $"box{fill}{line}{(int)sides}";
        if (_cache.TryGetValue(key, out var hit)) return hit;
        int b = _line, n = b * 2 + 1;
        return _cache[key] = Paint(n, n, (x, y) =>
        {
            // y counts up from the bottom row in Unity textures.
            bool edge = ((sides & Sides.Left) != 0 && x < b) || ((sides & Sides.Right) != 0 && x >= n - b) ||
                        ((sides & Sides.Bottom) != 0 && y < b) || ((sides & Sides.Top) != 0 && y >= n - b);
            return edge ? line : fill;
        });
    }

    Texture2D Flat(Color c) => BoxTex(c, c, Sides.All);

    /// <summary>
    /// The switch: a w x h pill of <paramref name="track"/> with a Text-coloured knob at its right end when on, left when
    /// off; anti-aliased. <paramref name="corner"/> adds a clear column at the right and row at the bottom (the mod
    /// skin's toggle stretches those behind its label).
    /// </summary>
    Texture2D Pill(int w, int h, Color track, bool on, bool corner = false)
    {
        float r = h / 2f, kr = r - Mathf.Max(2, Px(3)), kx = on ? w - r : r;
        int e = corner ? 1 : 0;
        return Paint(w + e, h + e, (x, y) =>
        {
            if (x >= w || y < e) return Clear;
            y -= e; // y counts up from the bottom row
            float px = x + 0.5f, py = y + 0.5f, dy = py - r;
            float cx = Mathf.Clamp(px, r, w - r); // nearest point on the pill's centre line
            float pill = Mathf.Clamp01(r - Mathf.Sqrt((px - cx) * (px - cx) + dy * dy) + 0.5f);
            float knob = Mathf.Clamp01(kr - Mathf.Sqrt((px - kx) * (px - kx) + dy * dy) + 0.5f);
            var c = Color.Lerp(track, Text, knob);
            c.a = pill;
            return c;
        });
    }

    /// <summary>A slider track: an h-tall, 1-wide texture with a <paramref name="bar"/>-pixel line across its middle.</summary>
    Texture2D Track(int h, int bar)
    {
        int lo = (h - bar) / 2;
        return Paint(1, h, (_, y) => y >= lo && y < lo + bar ? Line : Clear);
    }

    Texture2D Paint(int w, int h, System.Func<int, int, Color> color)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
        };
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            px[y * w + x] = color(x, y);
        t.SetPixels32(px); t.Apply(false, true);
        _textures.Add(t);
        return t;
    }
}
