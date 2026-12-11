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
        Bad = Hex(0xef6a50), Ok = Hex(0x5fb36a);
    static readonly Color Clear = new(0, 0, 0, 0);

    public readonly float Scale;
    public readonly GUIStyle Window, Bar, Title, TitleDim, Summary, Body, Section, List, Row, Name, Version,
        TagOk, TagBad, TagDim, Label, Small, Error, Button, Primary, Dot, Field, Slider, Thumb, Swatch, Foot, Hint;
    public readonly float DotSize;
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
        Bar = Box(Panel, Line, Sides.Bottom); Bar.padding = Offsets(Px(18), Px(14), Px(12), Px(12));
        Title = TextStyle(20, Text); Title.alignment = TextAnchor.MiddleLeft;
        TitleDim = TextStyle(13, Dim); TitleDim.alignment = TextAnchor.MiddleLeft; TitleDim.padding = Offsets(Px(6), 0, Px(4), 0);
        Summary = TextStyle(12, Dim); Summary.alignment = TextAnchor.MiddleRight; Summary.margin = Offsets(0, Px(12), 0, 0);
        Body = new GUIStyle { padding = Offsets(Px(18), Px(18), Px(4), Px(14)) };
        Section = TextStyle(12, Dim); Section.fontStyle = FontStyle.Bold; Section.margin = Offsets(0, 0, Px(10), Px(6));

        // Rows stack inside List: each draws its top and sides, List the bottom line under the last one.
        List = Box(Clear, Line, Sides.All);
        Row = Box(Panel, Line, Sides.Top | Sides.Left | Sides.Right); Row.padding = Offsets(Px(12), Px(12), Px(9), Px(9));
        Name = TextStyle(13, Text); Name.fontStyle = FontStyle.Bold; Name.alignment = TextAnchor.MiddleLeft;
        Version = TextStyle(13, Dim); Version.alignment = TextAnchor.MiddleLeft; Version.padding = Offsets(Px(6), 0, 0, 0);
        TagOk = TextStyle(12, Ok); TagBad = TextStyle(12, Bad); TagDim = TextStyle(12, Dim);
        foreach (var t in new[] { TagOk, TagBad, TagDim }) t.alignment = TextAnchor.MiddleRight;

        Label = TextStyle(13, Dim); Label.alignment = TextAnchor.MiddleLeft; Label.margin = Offsets(0, Px(10), Px(3), Px(3));
        Small = TextStyle(12, Dim); Small.alignment = TextAnchor.MiddleLeft;
        Error = TextStyle(12, Bad); Error.wordWrap = true; Error.margin = Offsets(0, 0, Px(4), 0);

        // .btn: an outline; hover darkens nothing, it lightens the outline. The chosen SelectionGrid cell is .chip.on.
        Button = Box(Clear, Line, Sides.All); Button.normal.textColor = Text;
        Button.fontSize = (int)Px(13); Button.alignment = TextAnchor.MiddleCenter; Button.wordWrap = false;
        Button.padding = Offsets(Px(12), Px(12), Px(4), Px(5)); Button.margin = Offsets(0, Px(6), Px(3), Px(3));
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

        Field = Box(Bg, Line, Sides.All); Field.fontSize = (int)Px(13); Field.wordWrap = false; Field.clipping = TextClipping.Clip;
        Field.padding = Offsets(Px(8), Px(8), Px(4), Px(5)); Field.margin = Offsets(0, Px(6), Px(3), Px(3));
        Field.hover.background = BoxTex(Bg, Dim, Sides.All); Field.focused.background = BoxTex(Bg, Acc, Sides.All);
        SetText(Field, Text);

        // .meter: a 4-pixel line-coloured bar; the thumb is a flat accent block. Unity sizes the thumb from the
        // slider's own height, so both share one height h.
        int h = (int)Px(16), bar = Mathf.Max(2, (int)Px(4));
        Slider = new GUIStyle { fixedHeight = h, margin = Offsets(0, Px(10), Px(4), Px(4)) };
        Slider.normal.background = Track(h, bar);
        Thumb = new GUIStyle { fixedWidth = Mathf.Max(4, (int)Px(6)), fixedHeight = h };
        Thumb.normal.background = Flat(AccFill); Thumb.hover.background = Thumb.active.background = Flat(Acc);

        Swatch = Box(Color.white, Line, Sides.All); Swatch.fixedWidth = Px(44); Swatch.fixedHeight = Px(44);
        Swatch.margin = Offsets(Px(6), 0, Px(4), Px(4));

        Foot = Box(Panel, Line, Sides.Top); Foot.padding = Offsets(Px(18), Px(18), Px(6), Px(7));
        Hint = TextStyle(12, Dim); Hint.alignment = TextAnchor.MiddleLeft;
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
