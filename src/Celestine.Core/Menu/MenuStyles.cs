using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Celestine;

/// <summary>
/// The menu's look: Celestine Client's dark palette (app/web/app.css there), made quiet. Tonal fills and space part things
/// instead of hairlines: soft rounded controls a step lighter than the window, fields a step darker, the chosen row a
/// filled pill, one accent. No shadows or gradients. Every style is built here,
/// sized for one UI scale, so the game's skin never shows through and text is rasterised at its real size
/// (GUI.matrix scaling would blur it).
/// </summary>
internal sealed class MenuStyles
{
    // Celestine Client's dark palette.
    public static readonly Color Bg = Hex(0x1c1c1c), Panel = Hex(0x252525), Line = Hex(0x383838),
        Text = Hex(0xe6e6e6), Dim = Hex(0x9a9a9a), Acc = Hex(0x4a8cf0), AccFill = Hex(0x2f6fe2),
        Bad = Hex(0xef6a50), Ok = Hex(0x5fb36a), Sel = Hex(0x2b2b2b),
        // The quiet steps: controls raised a step, fields inset a step, hover a half step; the chosen option a dark accent tint.
        Raised = Hex(0x2a2a2a), RaisedHover = Hex(0x323232), Pressed = Hex(0x3a3a3a), Inset = Hex(0x161616),
        RowHover = Hex(0x232323), Chosen = Hex(0x1f3354), Warn = Hex(0xe0b341);
    static readonly Color Clear = new(0, 0, 0, 0);

    public readonly float Scale;
    public readonly GUIStyle Window, Bar, Title, Summary, Side, Section, List, Row, RowSel, CrystalBox, CrystalName, CrystalNote, CrystalHint, CrystalBad, Power, Name, Pane, PaneTitle, Version,
        Label, Small, Value, Error, Problem, ProblemCount, ProblemAdvice, Note, Reason, ReasonDim, Button, Primary, Switch, SwitchHead, Field, Slider, Thumb, Swatch, Foot, Hint,
        SectionRow, SectionRowHover, SectionPlain, SectionHead, Chevron, Fold, ListButton, PathDim, PathLast, PathBack, Logo, Card, NoticeCard, NoticeTitle, TitleVersion, Select, Option, OptionOn;
    public readonly float ControlH, Grip;
    public readonly Texture2D GripTex, Divider;
    public float Hair => _line;
    readonly int _line, _rs, _rr; // hairline; small and row corner radii
    readonly GUIStyle[] _dots = new GUIStyle[5];
    readonly List<Texture2D> _textures = new();
    readonly Dictionary<string, Texture2D> _cache = new();

    public float Px(float logical) => Mathf.Round(logical * Scale);

    /// <summary>1 at 1080 p, in quarter steps, so a resize rarely rebuilds.</summary>
    public static float ScaleFor(int screenHeight) => Mathf.Clamp(Mathf.Round(screenHeight / 1080f * 4f) / 4f, 1f, 3f);

    public MenuStyles(float scale)
    {
        Scale = scale;
        _line = Mathf.Max(1, (int)Px(1));
        _rs = (int)Px(3); _rr = (int)Px(4);

        // The one outline left: the window's edge against the game.
        Window = Soft(Bg, Line, (int)Px(6)); Window.padding = new RectOffset(_line, _line, _line, _line);
        // One height for every control in a settings line, so labels sit level with what they name.
        ControlH = Px(31);
        Bar = new GUIStyle { padding = Offsets(Px(18), Px(12), Px(12), Px(6)) };
        Title = TextStyle(18, Text); Title.alignment = TextAnchor.MiddleLeft; Title.fixedHeight = ControlH;
        // The logo (docs/brand/celestine-logo.svg): the crystal and the name. Without one, the header writes the name.
        Logo = new GUIStyle();
        if (Wordmark() is { } wm)
        {
            float lh = Px(28);
            Logo = new GUIStyle { fixedHeight = lh, fixedWidth = Mathf.Round(lh * wm.width / wm.height), margin = Offsets(0, 0, (ControlH - lh) / 2, (ControlH - lh) / 2) };
            Logo.normal.background = wm;
        }
        Summary = TextStyle(12, Dim); Summary.alignment = TextAnchor.MiddleRight; Summary.margin = Offsets(0, Px(12), 0, 0);
        Summary.fixedHeight = ControlH;

        // Left: the mod list, a hairline to its right. Right: the chosen mod's pane.
        Side = new GUIStyle { padding = Offsets(Px(10), Px(6), Px(8), Px(14)) };
        Section = TextStyle(12, Dim); Section.fontStyle = FontStyle.Bold; Section.margin = Offsets(Px(2), 0, 0, Px(8));

        // Rows: no lines; two pixels apart, the chosen one a filled rounded pill.
        List = new GUIStyle();
        Row = new GUIStyle { border = new RectOffset(_rr, _rr, _rr, _rr), padding = Offsets(Px(12), Px(10), Px(9), Px(9)), margin = Offsets(0, 0, 0, Px(2)) };
        RowSel = new GUIStyle(Row); RowSel.normal.background = RoundTex(Sel, Sel, _rr);
        Name = TextStyle(13, Text); Name.alignment = TextAnchor.MiddleLeft;
        Name.clipping = TextClipping.Clip;
        Pane = new GUIStyle { padding = Offsets(Px(22), Px(22), Px(16), Px(18)) };
        PaneTitle = TextStyle(16, Text); PaneTitle.fontStyle = FontStyle.Bold; PaneTitle.alignment = TextAnchor.MiddleLeft;
        Version = TextStyle(13, Dim); Version.alignment = TextAnchor.MiddleLeft; Version.padding = Offsets(Px(8), 0, Px(2), 0);

        Label = TextStyle(13, Dim); Label.alignment = TextAnchor.MiddleLeft; Label.margin = Offsets(0, Px(12), 0, 0);
        Label.fixedHeight = ControlH;
        Small = TextStyle(12, Dim); Small.alignment = TextAnchor.MiddleLeft;
        Value = new GUIStyle(Small) { fixedHeight = ControlH, margin = Offsets(Px(8), 0, 0, 0) };
        Error = TextStyle(12, Bad); Error.wordWrap = true; Error.margin = Offsets(0, 0, Px(10), 0);
        Note = TextStyle(12, Dim); Note.wordWrap = true; Note.margin = Offsets(0, 0, Px(10), 0);
        // A problem's kind line: the dot's yellow, not the failed red; its count sits beside it in Small.
        // One fixed line height for both, so the count centres on the kind line; the advice sits under it, the buttons a gap below.
        Problem = TextStyle(13, Warn); Problem.alignment = TextAnchor.MiddleLeft; Problem.fixedHeight = Px(20);
        Problem.margin = Offsets(0, Px(8), Px(6), 0);
        ProblemCount = new GUIStyle(Problem) { fontSize = (int)Px(12) }; SetText(ProblemCount, Dim); ProblemCount.margin = Offsets(0, 0, Px(6), 0);
        ProblemAdvice = new GUIStyle(Note) { margin = Offsets(0, 0, Px(2), Px(12)) };
        Reason = TextStyle(12, Bad); Reason.alignment = TextAnchor.MiddleLeft; Reason.clipping = TextClipping.Clip;
        Reason.padding = Offsets(Px(10), 0, 0, 0);
        ReasonDim = new GUIStyle(Reason); SetText(ReasonDim, Dim);
        // A Prism mod on the overview: its crystal, lit like a list row under the mouse, over its centred name and version.
        CrystalBox = new GUIStyle { border = new RectOffset(_rr, _rr, _rr, _rr) };
        CrystalBox.hover.background = RoundTex(RowHover, RowHover, _rr); CrystalBox.active.background = RoundTex(Pressed, Pressed, _rr);
        CrystalName = new GUIStyle(Name) { alignment = TextAnchor.MiddleCenter };
        CrystalNote = new GUIStyle(ReasonDim) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset() };
        CrystalHint = new GUIStyle(CrystalNote); SetText(CrystalHint, Acc);
        CrystalBad = new GUIStyle(Reason) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset() };

        // .btn: an outline; hover darkens nothing, it lightens the outline. The chosen SelectionGrid cell is .chip.on.
        Button = Soft(Raised, Raised, _rs);
        Button.fontSize = (int)Px(13); Button.alignment = TextAnchor.MiddleCenter; Button.wordWrap = false;
        Button.padding = Offsets(Px(12), Px(12), 0, 0); Button.margin = Offsets(0, Px(6), 0, 0); Button.fixedHeight = ControlH;
        Button.hover.background = RoundTex(RaisedHover, RaisedHover, _rs); Button.active.background = RoundTex(Pressed, Pressed, _rs);
        Button.onNormal.background = Button.onHover.background = Button.onActive.background = RoundTex(Chosen, Chosen, _rs);
        SetText(Button, Text);
        Primary = new GUIStyle(Button);
        Primary.normal.background = Primary.active.background = RoundTex(AccFill, AccFill, _rs); Primary.hover.background = RoundTex(Acc, Acc, _rs);
        SetText(Primary, Color.white);

        // The on/off switch: a pill track with a round knob, accent fill when on, line colour when off; centred in ControlH.
        int sh = Mathf.Max(10, (int)Px(14)), sw = sh * 12 / 7;
        Switch = new GUIStyle { fixedWidth = sw, fixedHeight = sh, margin = Offsets(0, Px(10), (ControlH - sh) / 2, (ControlH - sh) / 2) };
        // No backgrounds: DrawSwitch paints the track and slides the knob.
        _art = SwitchArt(sw, sh);
        // A mod's power button: round, lit under the mouse.
        Power = new GUIStyle(CrystalBox) { fixedWidth = ControlH, fixedHeight = ControlH };
        // A section page's heading switch (JRP's 콤보): a size up, beside its title in the PaneTitle style.
        int bh = Mathf.Max(12, (int)Px(19)), bw = bh * 12 / 7;
        SwitchHead = new GUIStyle { fixedWidth = bw, fixedHeight = bh, margin = Offsets(0, Px(10), (ControlH - bh) / 2, (ControlH - bh) / 2) };
        _artHead = SwitchArt(bw, bh);

        // Mod page rows (the list row's look, hover-lit), their › at the row end, a foldout's ▸/▾, and the path bar's crumbs.
        SectionRow = new GUIStyle(Row);
        SectionRowHover = new GUIStyle(Row); SectionRowHover.normal.background = RoundTex(RowHover, RowHover, _rr);
        SectionHead = new GUIStyle(Row); SectionHead.normal.background = SectionHead.hover.background = null; // a section page's header: no box
        SectionHead.margin = Offsets(0, 0, 0, Px(14)); // and room before its settings
        // Every row at the mod's own row pitch (BetterCalibration's 보정 팝업 beside 보정 노래 설정): no vertical padding.
        // One that opens and folds nothing has no hover box.
        foreach (var st in new[] { SectionRow, SectionRowHover }) { st.padding.top = st.padding.bottom = 0; st.margin = new RectOffset(); }
        SectionPlain = new GUIStyle(SectionRow);
        SectionPlain.normal.background = SectionPlain.hover.background = null;
        // Their text starts where the mod's own rows do (BetterCalibration's 소수점 입력 오프셋 over 입력 오프셋): the box
        // reaches out to the left past it instead of pushing it in.
        foreach (var st in new[] { SectionRow, SectionRowHover, SectionPlain, SectionHead })
        {
            st.overflow = Offsets(st.padding.left, 0, 0, 0);
            st.padding.left = 0;
        }
        Chevron = TextStyle(15, Dim); Chevron.alignment = TextAnchor.MiddleRight; Chevron.padding = Offsets(Px(8), 0, 0, 0);
        Fold = TextStyle(20, Dim); Fold.alignment = TextAnchor.MiddleCenter; Fold.fixedWidth = Px(16); Fold.fixedHeight = ControlH;
        Fold.margin = Offsets(0, Px(6), 0, 0);
        // A mod's button inside its own scroll view (JRP's font list): a flat list row, not an outlined button.
        ListButton = new GUIStyle { border = new RectOffset(_rs, _rs, _rs, _rs) }; ListButton.fontSize = (int)Px(13); ListButton.alignment = TextAnchor.MiddleLeft;
        ListButton.wordWrap = false; ListButton.clipping = TextClipping.Clip; ListButton.richText = true;
        ListButton.padding = Offsets(Px(10), Px(10), Px(6), Px(6));
        ListButton.hover.background = RoundTex(RowHover, RowHover, _rs); ListButton.active.background = RoundTex(Pressed, Pressed, _rs);
        // A dropdown (Dropdown): the button with its text at the left and room for its ▾; its list's rows, the chosen one tinted.
        Select = new GUIStyle(Button) { alignment = TextAnchor.MiddleLeft, padding = Offsets(Px(12), Px(30), 0, 0) };
        Option = TextStyle(13, Text); Option.alignment = TextAnchor.MiddleLeft; Option.padding = Offsets(Px(10), Px(10), 0, 0);
        Option.hover.background = RoundTex(Pressed, Pressed, _rs); Option.border = new RectOffset(_rs, _rs, _rs, _rs); // 9-sliced, not stretched
        OptionOn = new GUIStyle(Option); OptionOn.normal.background = OptionOn.hover.background = RoundTex(Chosen, Chosen, _rs);
        SetText(ListButton, Text);
        PathLast = new GUIStyle(PaneTitle);
        PathDim = new GUIStyle(PaneTitle); SetText(PathDim, Dim); PathDim.hover.textColor = Text;
        // IMGUI uses a state's text colour only when the state has a background: a clear one, so the crumbs brighten.
        var clear = Paint(1, 1, (_, _) => Clear);
        PathDim.hover.background = PathDim.active.background = clear;
        // The path bar's back button: an arrow (not the crumbs' ›), dim until hovered, from the pane's left edge.
        float arrow = Px(20);
        PathBack = new GUIStyle { fixedWidth = arrow, fixedHeight = arrow, margin = Offsets(0, Px(14), (ControlH - arrow) / 2, 0) };
        PathBack.normal.background = Arrow((int)arrow, Dim);
        PathBack.hover.background = PathBack.active.background = Arrow((int)arrow, Text);

        Field = Soft(Inset, Inset, _rs); Field.fontSize = (int)Px(13); Field.wordWrap = false; Field.clipping = TextClipping.Clip;
        Field.padding = Offsets(Px(8), Px(8), 0, 0); Field.margin = Offsets(0, Px(6), 0, 0); Field.fixedHeight = ControlH;
        Field.alignment = TextAnchor.MiddleLeft;
        Field.hover.background = RoundTex(Inset, Line, _rs); Field.focused.background = RoundTex(Inset, Acc, _rs);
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

        Foot = new GUIStyle { padding = Offsets(Px(18), Px(18), Px(6), Px(9)) };
        Hint = TextStyle(12, Dim); Hint.alignment = TextAnchor.MiddleLeft;

        // A hover note: a small raised card by the pointer.
        Card = Soft(RaisedHover, Pressed, _rs); Card.padding = Offsets(Px(10), Px(10), Px(6), Px(7));
        Card.fontSize = (int)Px(12); Card.wordWrap = true; SetText(Card, Text);

        // The compatibility notice: the hover card's look, roomier; its title wraps in bold.
        NoticeCard = new GUIStyle(Card) { padding = Offsets(Px(14), Px(14), Px(14), Px(14)) };
        NoticeTitle = TextStyle(14, Text); NoticeTitle.fontStyle = FontStyle.Bold; NoticeTitle.wordWrap = true;

        // The loader's version beside the title, small and dim.
        TitleVersion = TextStyle(11, Dim); TitleVersion.alignment = TextAnchor.MiddleLeft; TitleVersion.fixedHeight = ControlH;
        TitleVersion.margin = Offsets(Px(6), 0, Px(2), 0);

        // The resize grip: three short diagonals in the bottom-right corner.
        Grip = Px(14);
        int g = (int)Grip;
        GripTex = Paint(g, g, (x, y) =>
        {
            int d = x - y; // y counts up from the bottom row: d = g - 1 is the corner's diagonal
            return (d == g - 1 - (int)Px(2) || d == g - 1 - (int)Px(6) || d == g - 1 - (int)Px(10)) ? Dim : Clear;
        });

        Divider = Flat(new Color(1, 1, 1, 0.06f));

        // Status dots, centred on a list row's name: green, yellow, red, a grey ring (off), blue.
        int dd = (int)Px(8);
        var dotColors = new[] { (Ok, false), (Warn, false), (Bad, false), (Dim, true), (Acc, false) };
        for (int i = 0; i < _dots.Length; i++)
            _dots[i] = new GUIStyle { fixedWidth = dd, fixedHeight = dd, margin = Offsets(Px(8), 0, 0, 0), normal = { background = Dot(dd, dotColors[i].Item1, dotColors[i].Item2) } };

        // SUIT on every menu style; a bold one takes SUIT Bold itself rather than Unity's synthetic bold.
        if (_regular == null) return;
        foreach (var f in typeof(MenuStyles).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (f.GetValue(this) is not GUIStyle st) continue;
            var bold = st.fontStyle is FontStyle.Bold && _bold != null;
            st.font = bold ? _bold : _regular;
            if (bold) st.fontStyle = FontStyle.Normal;
            if (UsesSystemFont && st.fontSize > 0 && st.alignment is TextAnchor.MiddleLeft or TextAnchor.MiddleCenter or TextAnchor.MiddleRight)
                CenterSystemText(st);
        }
    }

    /// <summary>A plain text style in SUIT (bold: SUIT Bold), for the loading screen.</summary>
    public GUIStyle TextOf(int size, Color c, bool bold = false)
    {
        var st = TextStyle(size, c);
        st.font = bold ? _bold : _regular;
        return st;
    }

    internal const int Crystals = 6, CrystalSize = 160; // as tools/brand/crystals.py writes them
    readonly Texture2D?[] _crystals = new Texture2D?[Crystals];
    readonly float[] _lift = new float[Crystals]; // how far each has come towards the mouse on it, 0..1

    /// <summary>A Prism mod's crystal as a button that fills <paramref name="r"/>; it grows a little under the mouse.</summary>
    public bool DrawCrystal(Rect r, int i, bool on)
    {
        var was = GUI.enabled;
        GUI.enabled = was && on;
        var hit = GUI.Button(r, GUIContent.none, CrystalBox);
        var hover = GUI.enabled && r.Contains(Event.current.mousePosition);
        GUI.enabled = was;
        if (Event.current.type != EventType.Repaint) return hit;
        _lift[i] = Mathf.MoveTowards(_lift[i], hover ? 1f : 0f, Time.unscaledDeltaTime / 0.12f);
        if (_crystals[i] == null && Pixels("Celestine.crystals", Crystals * CrystalSize * CrystalSize * 4) is { } px)
            for (int k = 0; k < Crystals; k++) _crystals[k] = Picture(px, k * CrystalSize * CrystalSize * 4, CrystalSize, CrystalSize);
        if (_crystals[i] is not { } tex) return hit;
        float e = _lift[i] * _lift[i] * (3f - 2f * _lift[i]), d = r.width * Mathf.Lerp(0.82f, 0.9f, e);
        var c = GUI.color;
        GUI.color = new Color(c.r, c.g, c.b, c.a * (on ? Mathf.Lerp(0.9f, 1f, e) : 0.3f));
        GUI.DrawTexture(new Rect(r.center.x - d / 2, r.center.y - d / 2, d, d), tex);
        GUI.color = c;
        return hit;
    }

    public Texture2D DotTex(MenuDot d) => _dots[(int)d].normal.background;

    /// <summary>The list row's status dot, its top margin centring it on <paramref name="lineH"/> (the row's text line).</summary>
    public GUIStyle DotFor(MenuDot d, float lineH)
    {
        var st = _dots[(int)d];
        st.margin.top = Mathf.Max(0, (int)Mathf.Round((lineH - st.fixedHeight) / 2));
        return st;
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
        // Unity 2022 treats path-loaded fonts as static, so IMGUI cannot resize them.
        if (int.TryParse(Application.unityVersion.Split(new[] { '.' })[0], out var major) && major < 6000)
        {
            try
            {
                _regular = _typing = SystemFont();
                log.Info("menu: using a dynamic system font for Unity " + Application.unityVersion);
            }
            catch (Exception e) { log.Error("menu: using the game font because the system font failed", e); }
            return;
        }
        try { _regular = Load("SUIT-Regular.ttf"); _bold = _regular != null ? Load("SUIT-Bold.ttf") : null; }
        catch (Exception e) { _regular = _bold = null; log.Error("menu: could not load the SUIT font; the menu uses the game's font", e); }
    }

    public static bool UsesSystemFont => _regular != null && _regular == _typing;

    // Unity 2022 places the system font's visible glyphs below the middle of the
    // line box. Shift only the text, keeping control backgrounds and hit areas intact.
    static void CenterSystemText(GUIStyle style) =>
        style.contentOffset = new Vector2(0, -Mathf.Round(style.fontSize / 8f));

    static Font SystemFont()
    {
        var font = Font.CreateDynamicFontFromOSFont(new[] { "Helvetica Neue", "Apple SD Gothic Neo", "PingFang SC", "Hiragino Sans", "Arial", "Arial Unicode MS",
            "Noto Sans", "Noto Sans CJK KR", "Noto Sans CJK SC", "DejaVu Sans", "Liberation Sans" }, 16); // macOS, Windows, then Linux
        font.hideFlags = HideFlags.HideAndDontSave;
        return font;
    }

    static Font? _typing;

    /// <summary>
    /// For the KeyDown pass that types a character: the text fields' font swapped to an OS font, then back. IMGUI
    /// inserts a typed character only if the field's font HasCharacter it, and SUIT, loaded from a path, is not dynamic
    /// and answers false for every character, so nothing could be typed. Nothing is drawn in a KeyDown pass.
    /// </summary>
    public void TypingFont(bool on)
    {
        if (_regular == null) return;
        if (on && _typing == null)
        {
            _typing = SystemFont();
        }
        var f = on ? _typing : _regular;
        Field.font = f; // Celestine's own fields (strings, hex)
        foreach (var k in _modSkins.Values) k.font = f; // mods' fields draw in the skin's font
    }

    GUISkin? _modSkin;
    readonly Dictionary<string, GUISkin> _modSkins = new();
    readonly Dictionary<(Font?, int, FontStyle, bool), GUIStyle> _chosen = new();

    // Keyed also by the skin style it was sized against: AdofaiTweaks' bold "언어:" label and bold 한국어 button share
    // font, size and style, and the button was drawn as the label's copy, its outline stretched into a solid fill.
    readonly Dictionary<(GUIStyle, Font?, int, FontStyle, bool), GUIStyle> _sized = new();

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
        if (from.fontSize <= 0 || from.fontSize == skin.fontSize) return from;
        // Body-sized text (UMM's is 13-16) takes the menu's own size: AdofaiTweaks' 15-pixel language strip then matches
        // BetterCalibration's, which uses the skin. Larger sizes are headings and keep their proportion.
        int size = from.fontSize <= 16 ? skin.fontSize : Mathf.RoundToInt(from.fontSize * Scale);
        if (size == from.fontSize) return from;
        var key = (skin, from.font, from.fontSize, from.fontStyle, from.richText);
        if (_sized.TryGetValue(key, out var s)) return s;
        s = new GUIStyle(from) { fontSize = size };
        return _sized[key] = s;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GUIStyle, GUIStyle> _noWrap = new();

    /// <summary>
    /// <paramref name="from"/> without word wrap, cached per style. A wrapping style in a row gets its narrowest width,
    /// so JRP's gradient stop, a Button in the label style, broke "0%" over two lines.
    /// </summary>
    public static GUIStyle NoWrap(GUIStyle from) => from.wordWrap ? _noWrap.GetValue(from, f => new GUIStyle(f) { wordWrap = false }) : from;

    public GUIStyle ChosenButton(GUIStyle from)
    {
        var key = (from.font, from.fontSize, from.fontStyle, from.richText);
        if (_chosen.TryGetValue(key, out var s)) return s;
        s = new GUIStyle(from);
        s.normal.background = s.hover.background = s.onNormal.background = s.onHover.background = s.active.background = s.onActive.background = RoundTex(Chosen, Chosen, _rs);
        s.border = new RectOffset(_rs, _rs, _rs, _rs);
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
        _drawing = k; _drawingFrom = t;
        return k;
    }

    GUISkin? _drawing, _drawingFrom;

    /// <summary>
    /// Call before a mod's control draws: the skin's text styles back to the menu's size if the mod changed them since
    /// <see cref="ModSkin"/>. AdofaiTweaks sets size 15 (unscaled) with its own font at the start of every OnGUI in
    /// Korean, Chinese and Japanese, which drew smaller than its English. Its font stays (it has the glyphs).
    /// </summary>
    public void KeepModTextSize()
    {
        var k = _drawing;
        if (k == null || GUI.skin != k) return;
        var t = _drawingFrom!;
        if (k.label.fontSize != t.label.fontSize) k.label.fontSize = t.label.fontSize;
        if (k.button.fontSize != t.button.fontSize) k.button.fontSize = t.button.fontSize;
        if (k.toggle.fontSize != t.toggle.fontSize) k.toggle.fontSize = t.toggle.fontSize;
        if (k.textField.fontSize != t.textField.fontSize) k.textField.fontSize = t.textField.fontSize;
        if (k.textArea.fontSize != t.textArea.fontSize) k.textArea.fontSize = t.textArea.fontSize;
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
        if (_regular != null) k.font = _regular;
        foreach (var st in new[] { k.label, k.button, k.toggle, k.textField, k.textArea, k.box, k.window })
        {
            // SUIT on the style itself, not inherited from the skin: Unity finishes GUILayout's layout after OnGUI
            // returns, under the game's skin again, so an inherited font measured word-wrapped labels in the game's
            // font and KeyboardChatterBlocker's one-line labels came out two lines tall.
            if (_regular != null) st.font = _regular;
            st.fontSize = font;
            st.fixedHeight = 0;
        }
        SetText(k.label, Text);
        // One line pitch for every control a mod lays out (ControlH), with no margin above or below: GUILayout keeps the
        // larger of two touching margins, not both, so a margin made stacked buttons 52 pixels apart, a toggle and a
        // button 46 and labels 62 (KeyboardChatterBlocker's rows). A one-line label pads its text out to the pitch;
        // buttons, fields and the toggle's pill draw inset inside it (a negative overflow), so every row is one pitch.
        float pitch = ControlH, gap = Px(2), bgap = Px(4), lineH = Mathf.Ceil(font * 1.2f);
        if (UsesSystemFont)
        {
            k.label.padding = new RectOffset();
            lineH = Mathf.Clamp(Mathf.Ceil(k.label.CalcSize(new GUIContent("Ag한")).y), 1, pitch);
            k.label.alignment = TextAnchor.MiddleLeft;
        }
        k.label.padding = Offsets(0, 0, Mathf.Floor((pitch - lineH) / 2), Mathf.Ceil((pitch - lineH) / 2));
        k.label.margin = Offsets(0, Px(8), 0, 0);
        // IMGUI clips text to the rect inside the padding, one font line high, which cut SUIT's descenders ("g").
        k.label.clipping = TextClipping.Overflow;

        // Buttons and fields: the menu's soft fills, sized by their text rather than ControlH (mods lay out their own rows).
        var button = Soft(Raised, Raised, _rs);
        k.button.normal.background = button.normal.background;
        k.button.hover.background = RoundTex(RaisedHover, RaisedHover, _rs);
        k.button.active.background = RoundTex(Pressed, Pressed, _rs);
        k.button.onNormal.background = k.button.onHover.background = k.button.onActive.background = RoundTex(Chosen, Chosen, _rs);
        k.button.border = button.border;
        k.button.padding = Offsets(Px(12), Px(12), 0, 0);
        k.button.margin = Offsets(0, Px(6), 0, 0);
        k.button.fixedHeight = pitch;
        k.button.overflow = Offsets(0, 0, -bgap, -bgap);
        k.button.alignment = TextAnchor.MiddleCenter;
        // A mod's narrow fixed-width button (BetterCalibration's − and +, Width 30) is narrower than the padding allows:
        // centred text overflows the padding instead of being clipped to a sliver.
        k.button.clipping = TextClipping.Overflow;
        SetText(k.button, Text);
        foreach (var f in new[] { k.textField, k.textArea })
        {
            // Every state: the game skin's active and on* states are a bright outline.
            f.normal.background = f.onNormal.background = RoundTex(Inset, Inset, _rs);
            f.hover.background = f.onHover.background = RoundTex(Inset, Line, _rs);
            f.focused.background = f.onFocused.background = f.active.background = f.onActive.background = RoundTex(Inset, Acc, _rs);
            f.border = button.border;
            f.overflow = new RectOffset();
            f.padding = Offsets(Px(8), Px(8), Px(4), Px(4));
            f.margin = Offsets(0, Px(6), gap, gap);
            SetText(f, Text);
        }
        k.textField.fixedHeight = pitch; k.textField.alignment = TextAnchor.MiddleLeft;
        k.textField.margin = Offsets(0, Px(6), 0, 0); k.textField.overflow = Offsets(0, 0, -gap, -gap);
        k.box.normal.background = RoundTex(Panel, Panel, _rr);
        k.box.border = new RectOffset(_rr, _rr, _rr, _rr);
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
        // One pitch tall, the pill inset to its middle; the text centres on it.
        k.toggle.fixedHeight = pitch;
        k.toggle.overflow = Offsets(0, 0, -Mathf.Floor((pitch - sh) / 2), -Mathf.Ceil((pitch - sh) / 2));
        k.toggle.margin = Offsets(0, Px(8), 0, 0);
        SetText(k.toggle, Text);

        k.horizontalSlider.normal.background = Slider.normal.background;
        k.horizontalSlider.fixedHeight = Slider.fixedHeight;
        k.horizontalSlider.border = new RectOffset();
        // Centred in one pitch like a label beside it, so a row of label, slider and value lines up (was 4 above, 3.5 high).
        k.horizontalSlider.margin = Offsets(0, Px(6), Mathf.Floor((ControlH - Slider.fixedHeight) / 2), Mathf.Ceil((ControlH - Slider.fixedHeight) / 2));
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
        if (UsesSystemFont)
        {
            foreach (var style in new[] { k.label, k.button, k.textField, k.toggle })
                CenterSystemText(style);
            // Keep the full line available for ascenders and descenders in single-line fields.
            k.textField.padding.top = k.textField.padding.bottom = 0;
        }
        return _modSkin = k;
    }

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

    GUIStyle Soft(Color fill, Color line, int r)
    {
        var s = new GUIStyle { border = new RectOffset(r, r, r, r), padding = new RectOffset(), margin = new RectOffset() };
        s.normal.background = RoundTex(fill, line, r);
        return s;
    }

    /// <summary>A 9-slice rounded box, anti-aliased: <paramref name="fill"/> inside a hairline of <paramref name="line"/> (none when the two are equal), corners of radius r.</summary>
    Texture2D RoundTex(Color fill, Color line, int r)
    {
        var key = $"round{fill}{line}{r}";
        if (_cache.TryGetValue(key, out var hit)) return hit;
        int n = 2 * r + 1;
        bool edge = line != fill;
        return _cache[key] = Paint(n, n, (x, y) =>
        {
            float px = x + 0.5f, py = y + 0.5f;
            float cx = Mathf.Clamp(px, r, n - r), cy = Mathf.Clamp(py, r, n - r);
            float d = Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
            float cover = Mathf.Clamp01(r - d + 0.5f), inner = edge ? Mathf.Clamp01(r - _line - d + 0.5f) : 1f;
            var c = Color.Lerp(line, fill, inner);
            c.a *= cover;
            return c;
        });
    }

    /// <summary>A status dot: a d-wide disc of <paramref name="c"/>, or a ring of it.</summary>
    Texture2D Dot(int d, Color c, bool ring)
    {
        float r = d / 2f, w = Mathf.Max(1.5f, Px(1.5f));
        return Paint(d, d, (x, y) =>
        {
            float dist = Mathf.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r));
            float a = Mathf.Clamp01(r - dist + 0.5f);
            if (ring) a -= Mathf.Clamp01(r - w - dist + 0.5f);
            return new Color(c.r, c.g, c.b, a);
        });
    }

    /// <summary>The logo from the embedded copy tools/brand/logo.py writes: size, then deflated RGBA rows, top first.</summary>
    /// <summary>The logo's pixels, RGBA, top row first.</summary>
    internal static (byte[] Rgba, int W, int H)? WordmarkPixels()
    {
        using var res = typeof(MenuStyles).Assembly.GetManifestResourceStream("Celestine.wordmark");
        if (res == null) return null;
        var head = new byte[4];
        if (res.Read(head, 0, 4) != 4) return null;
        int w = head[0] | head[1] << 8, h = head[2] | head[3] << 8;
        return Inflate(res, w * h * 4) is { } px ? (px, w, h) : null;
    }

    /// <summary>The first <paramref name="bytes"/> of a deflated resource; null when it is missing or shorter.</summary>
    internal static byte[]? Pixels(string resource, int bytes)
    {
        using var res = typeof(MenuStyles).Assembly.GetManifestResourceStream(resource);
        return res == null ? null : Inflate(res, bytes);
    }

    static byte[]? Inflate(System.IO.Stream res, int bytes)
    {
        var px = new byte[bytes];
        using var z = new System.IO.Compression.DeflateStream(res, System.IO.Compression.CompressionMode.Decompress);
        for (int n = 0, got; n < px.Length; n += got)
            if ((got = z.Read(px, n, px.Length - n)) == 0) return null;
        return px;
    }

    Texture2D? Wordmark()
    {
        try { return WordmarkPixels() is var (px, w, h) ? Picture(px, 0, w, h) : null; }
        catch { return null; }
    }

    // A w x h picture from RGBA rows, the top one first, that stays smooth drawn smaller.
    Texture2D Picture(byte[] px, int from, int w, int h)
    {
        var c = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int k = from + ((h - 1 - y) * w + x) * 4; // Unity's rows start at the bottom
            c[y * w + x] = new Color32(px[k], px[k + 1], px[k + 2], px[k + 3]);
        }
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
        t.SetPixels32(c); t.Apply(true, true);
        _textures.Add(t);
        return t;
    }

    /// <summary>
    /// The switch: a w x h pill of <paramref name="track"/> with a Text-coloured knob at its right end when on, left when
    /// off; anti-aliased. <paramref name="corner"/> adds a clear column at the right and row at the bottom (the mod
    /// skin's toggle stretches those behind its label).
    /// </summary>
    Texture2D Pill(int w, int h, Color track, bool on, bool corner = false, bool knob = true)
    {
        float r = h / 2f, kr = knob ? r - Mathf.Max(2, Px(2.5f)) : -1f, kx = on ? w - r : r;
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

    // A switch's textures, at one size: the off and on tracks (each with a hover tint) and the knob.
    sealed class Art { public Texture2D Off = null!, OffHover = null!, On = null!, OnHover = null!, Knob = null!; public int KnobD; }
    Art _art = null!, _artHead = null!;
    Art SwitchArt(int sw, int sh)
    {
        int d = 2 * (int)(sh / 2f - Mathf.Max(2, Px(2.5f) * sh / Mathf.Max(10, (int)Px(14))));
        float kr = d / 2f;
        return new Art
        {
            Off = Pill(sw, sh, Line, false, knob: false), OffHover = Pill(sw, sh, Dim, false, knob: false),
            On = Pill(sw, sh, AccFill, true, knob: false), OnHover = Pill(sw, sh, Acc, true, knob: false), KnobD = d,
            Knob = Paint(d, d, (x, y) => { var c = Text; float dx = x + 0.5f - kr, dy = y + 0.5f - kr; c.a = Mathf.Clamp01(kr - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f); return c; }),
        };
    }
    // Per switch (by position): how far on its knob is, 0-1, and the frame it was last drawn.
    readonly Dictionary<int, (float T, int Frame)> _slide = new();

    /// <summary>The on/off switch, laid out in the <see cref="Switch"/> style: a click flips it, and its knob and colour slide over 0.12 s.</summary>
    public bool DrawSwitch(bool on, bool heading = false)
    {
        var r = GUILayoutUtility.GetRect(GUIContent.none, heading ? SwitchHead : Switch);
        var now = GUI.Toggle(r, on, GUIContent.none, GUIStyle.none);
        if (Event.current.type == EventType.Repaint) Slide(r, now, heading ? _artHead : _art);
        return now;
    }

    /// <summary>
    /// A mod's own toggle in the mod skin's style (KeyboardChatterBlocker's Enable Key Limiter): its label where the
    /// style puts it, and the sliding switch where the style's pill would be, at the rect's top left.
    /// </summary>
    public bool DrawModToggle(bool on, GUIContent content, GUIStyle style, GUILayoutOption[]? options)
    {
        var r = GUILayoutUtility.GetRect(content, style, options);
        var now = GUI.Toggle(r, on, content, _bare.GetValue(style, Bare));
        if (Event.current.type == EventType.Repaint) Slide(new Rect(r.x, r.y + Mathf.Floor((r.height - Switch.fixedHeight) / 2), Switch.fixedWidth, Switch.fixedHeight), now, _art);
        return now;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GUIStyle, GUIStyle> _bare = new();
    static GUIStyle Bare(GUIStyle from)
    {
        var s = new GUIStyle(from);
        foreach (var st in new[] { s.normal, s.hover, s.active, s.focused, s.onNormal, s.onHover, s.onActive, s.onFocused }) st.background = null;
        return s;
    }

    /// <summary>A page or mod opened: its switches start where they are, not slide from the last page's at the same spots.</summary>
    public void SnapSwitches() => _slide.Clear();

    // How far the switch at r has come to on, 0..1, eased. At Repaint.
    float Towards(Rect r, bool now)
    {
        // Keyed by where the switch is: a control id shifts when a control appears before it (the Reload button a
        // mod turned off gets). One not drawn last frame starts where it is.
        int key = Mathf.RoundToInt(r.x) * 65536 + Mathf.RoundToInt(r.y);
        float target = now ? 1f : 0f; int frame = Time.frameCount;
        float t = _slide.TryGetValue(key, out var a) && frame - a.Frame <= 1 ? Mathf.MoveTowards(a.T, target, Time.unscaledDeltaTime / 0.12f) : target;
        _slide[key] = (t, frame);
        return t * t * (3f - 2f * t); // smoothstep
    }

    Texture2D? _power;

    /// <summary>A mod's power button, in the accent colour while the mod is on and grey while it is off. True when clicked.</summary>
    public bool DrawPower(bool on)
    {
        var r = GUILayoutUtility.GetRect(GUIContent.none, Power);
        var hit = GUI.Button(r, GUIContent.none, Power);
        if (Event.current.type != EventType.Repaint) return hit;
        Cursors.Hover(r, CursorKind.Hand);
        _power ??= PowerSign((int)Px(16));
        var was = GUI.color;
        GUI.color = was * Color.Lerp(r.Contains(Event.current.mousePosition) ? Text : Dim, Acc, Towards(r, on));
        GUI.DrawTexture(new Rect(Mathf.Round(r.center.x - _power.width / 2f), Mathf.Round(r.center.y - _power.height / 2f), _power.width, _power.height), _power);
        GUI.color = was;
        return hit;
    }

    // The power sign in white, n pixels square: a ring open at the top, and a line down into the gap. Round ends.
    Texture2D PowerSign(int n)
    {
        float w = n * 0.12f, ring = n * 0.4f, mid = n / 2f - n * 0.04f, gap = 38 * Mathf.Deg2Rad;
        var end = new Vector2(Mathf.Sin(gap), Mathf.Cos(gap)) * ring;
        return Paint(n, n, (px, py) =>
        {
            float x = Mathf.Abs(px + 0.5f - n / 2f), y = py + 0.5f - mid; // mirrored, and up is up: Unity's rows start at the bottom
            var toRing = Mathf.Atan2(x, y) < gap ? (new Vector2(x, y) - end).magnitude : Mathf.Abs(Mathf.Sqrt(x * x + y * y) - ring);
            var toLine = new Vector2(x, y - Mathf.Clamp(y, n * 0.04f, n * 0.46f)).magnitude;
            return new Color(1, 1, 1, Mathf.Clamp01(w / 2 - Mathf.Min(toRing, toLine) + 0.5f));
        });
    }

    void Slide(Rect r, bool now, Art art)
    {
        bool hover = r.Contains(Event.current.mousePosition) && GUI.enabled;
        Cursors.Hover(r, CursorKind.Hand);
        float e = Towards(r, now);
        GUI.DrawTexture(r, hover ? art.OffHover : art.Off);
        if (e > 0f)
        {
            var was = GUI.color;
            GUI.color = new Color(was.r, was.g, was.b, was.a * e);
            GUI.DrawTexture(r, hover ? art.OnHover : art.On);
            GUI.color = was;
        }
        float pad = (r.height - art.KnobD) / 2f, x = Mathf.Lerp(r.x + pad, r.xMax - pad - art.KnobD, e);
        GUI.DrawTexture(new Rect(x, r.y + pad, art.KnobD, art.KnobD), art.Knob);
    }

    /// <summary>A slider track: an h-tall, 1-wide texture with a <paramref name="bar"/>-pixel line across its middle.</summary>
    Texture2D Track(int h, int bar)
    {
        int lo = (h - bar) / 2;
        return Paint(1, h, (_, y) => y >= lo && y < lo + bar ? Line : Clear);
    }

    // A left arrow (←) of round-capped strokes, anti-aliased, in a square of side n.
    Texture2D Arrow(int n, Color c)
    {
        float k = n / 20f, half = 0.9f * k, y0 = n / 2f;
        var segs = new[] { (3f * k, y0, 17f * k, y0), (3f * k, y0, 9f * k, y0 + 6f * k), (3f * k, y0, 9f * k, y0 - 6f * k) };
        return Paint(n, n, (x, y) =>
        {
            float px = x + 0.5f, py = y + 0.5f, d = float.MaxValue;
            foreach (var (ax, ay, bx, by) in segs)
            {
                float dx = bx - ax, dy = by - ay, t = Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy));
                d = Mathf.Min(d, Mathf.Sqrt((px - ax - t * dx) * (px - ax - t * dx) + (py - ay - t * dy) * (py - ay - t * dy)));
            }
            return new Color(c.r, c.g, c.b, c.a * Mathf.Clamp01(half + 0.5f - d));
        });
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
