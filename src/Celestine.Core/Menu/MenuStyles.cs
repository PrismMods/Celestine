using System.Collections.Generic;
using UnityEngine;

namespace Celestine;

/// <summary>
/// The menu's look, after FINAL's window (app/web/app.css in FINAL): flat, square corners, 1-pixel hairlines,
/// no shadows or gradients, one accent; the on/off circle is the one round shape. Every style is built here,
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
        TagOk, TagBad, TagDim, Label, Small, Value, Error, Note, Reason, ReasonDim, Button, Primary, Dot, FieldDot, Field, Slider, Thumb, Swatch, Foot, Hint;
    public readonly float DotSize, ControlH, Grip;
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
        foreach (var t in new[] { TagOk, TagBad, TagDim }) t.alignment = TextAnchor.MiddleRight;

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

        // The on/off circle: filled accent when on, a dim ring when off.
        DotSize = Mathf.Max(9, (int)Px(12)) | 1;
        Dot = new GUIStyle { fixedWidth = DotSize, fixedHeight = DotSize, margin = Offsets(0, Px(10), Px(3), Px(3)) };
        Dot.normal.background = Ring(Dim, false); Dot.hover.background = Dot.active.background = Ring(Text, false);
        Dot.onNormal.background = Dot.onHover.background = Dot.onActive.background = Ring(Acc, true);
        FieldDot = new GUIStyle(Dot);
        FieldDot.margin = Offsets(0, Px(8), (ControlH - DotSize) / 2, (ControlH - DotSize) / 2);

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
    }

    GUISkin? _modSkin;

    /// <summary>
    /// The skin a mod's own section draws with (UMM and ML mods, native OnCustomGUI): the game's skin with the
    /// menu's scale and flat dark controls, as UMM hands its mods a scaled skin. Built once, in OnGUI, from <paramref name="from"/>.
    /// </summary>
    public GUISkin ModSkin(GUISkin from)
    {
        if (_modSkin != null) return _modSkin;
        var k = Object.Instantiate(from);
        k.hideFlags = HideFlags.HideAndDontSave;
        int font = (int)Px(13);
        foreach (var st in new[] { k.label, k.button, k.toggle, k.textField, k.textArea, k.box, k.window })
        {
            st.fontSize = font;
            st.fixedHeight = 0;
        }
        SetText(k.label, Text);
        k.label.padding = Offsets(0, 0, Px(3), Px(3));

        // Buttons and fields: the menu's outlines, sized by their text rather than ControlH (mods lay out their own rows).
        var button = Box(Clear, Line, Sides.All);
        k.button.normal.background = button.normal.background;
        k.button.hover.background = BoxTex(Clear, Dim, Sides.All);
        k.button.active.background = BoxTex(Line, Line, Sides.All);
        k.button.onNormal.background = k.button.onHover.background = k.button.onActive.background = BoxTex(Clear, Acc, Sides.All);
        k.button.border = button.border;
        k.button.padding = Offsets(Px(10), Px(10), Px(5), Px(5));
        SetText(k.button, Text);
        foreach (var f in new[] { k.textField, k.textArea })
        {
            f.normal.background = BoxTex(Bg, Line, Sides.All);
            f.hover.background = BoxTex(Bg, Dim, Sides.All);
            f.focused.background = f.onFocused.background = BoxTex(Bg, Acc, Sides.All);
            f.border = button.border;
            f.padding = Offsets(Px(6), Px(6), Px(4), Px(4));
            SetText(f, Text);
        }
        k.box.normal.background = BoxTex(Panel, Line, Sides.All);
        k.box.border = button.border;
        SetText(k.box, Text);

        // Toggle: a square at the left (an outline off, filled accent on), drawn once at its real size from the
        // texture's fixed top-left n x n corner. Unity stretches whatever lies past the border across the rest of
        // the control (behind the label), so that is one transparent column and row, not the square's edge.
        int n = Mathf.Max(10, (int)Px(14));
        Color Square(int x, int y, Color edge, Color fill)
        {
            if (x >= n || y < 1) return Clear; // the stretched column (right) and row (bottom; y counts up)
            int sy = y - 1;
            return x < _line || sy < _line || x >= n - _line || sy >= n - _line ? edge : fill;
        }
        var off = Paint(n + 1, n + 1, (x, y) => Square(x, y, Dim, Bg));
        var on = Paint(n + 1, n + 1, (x, y) => Square(x, y, Acc, AccFill));
        k.toggle.normal.background = k.toggle.hover.background = k.toggle.active.background = k.toggle.focused.background = off;
        k.toggle.onNormal.background = k.toggle.onHover.background = k.toggle.onActive.background = k.toggle.onFocused.background = on;
        k.toggle.border = new RectOffset(n, 0, n, 0);
        k.toggle.overflow = new RectOffset();
        k.toggle.padding = Offsets(n + Px(6), 0, Px(1), 0);
        k.toggle.alignment = TextAnchor.UpperLeft;
        k.toggle.imagePosition = ImagePosition.ImageLeft;
        k.toggle.contentOffset = Vector2.zero;
        k.toggle.fixedHeight = 0;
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

    /// <summary>The on/off circle: a filled disc or a one-hairline ring, anti-aliased.</summary>
    Texture2D Ring(Color c, bool filled)
    {
        var key = $"ring{c}{filled}";
        if (_cache.TryGetValue(key, out var hit)) return hit;
        int d = (int)DotSize;
        float r = d / 2f;
        return _cache[key] = Paint(d, d, (x, y) =>
        {
            float dist = Mathf.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r));
            float outer = Mathf.Clamp01(r - dist + 0.5f);
            float a = filled ? outer : outer * Mathf.Clamp01(dist - (r - _line) + 0.5f);
            return new Color(c.r, c.g, c.b, c.a * a);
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
