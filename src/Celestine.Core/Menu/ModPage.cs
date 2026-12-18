using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Celestine;

/// <summary>
/// One mod's page in the menu: which of the mod's controls show (root rows or one section), and Celestine's own
/// controls drawn among them (header rows, switches, titles, chevrons, colour controls). Kept per mod for the session.
/// <para>Frame flow: on each Layout pass the decisions and marks are planned from the previous Layout record
/// (<see cref="Decide"/>) and reused unchanged by the event passes that follow, so every pass lays out the same
/// controls. Celestine's controls are drawn from <see cref="PageSession.BeforeItem"/> at their marks. When one of them
/// changes, it turns the matching mod control's Hide into ForceBool/Override for the rest of that pass only: both skip
/// the mod's draw, so layout stays the same, and the mod sees ordinary input through its own call.</para>
/// </summary>
internal sealed class ModPage
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly PageDecision Show = new(PageAct.Show), Hide = new(PageAct.Hide), Open1 = new(PageAct.ForceBool, "1");

    /// <summary>What Celestine draws before item Index. At one index they run in this order.</summary>
    internal enum MarkKind { RowOpen, Switch, Chevron, Title, Color, Wrap, Pick }
    /// <summary>Ref: the row (RowOpen, into <see cref="Rows"/>), the mod's toggle (Switch), arrow (Chevron) or title (Title), the colour run (Color), the button strip (Wrap, into its indents), the language strip (Pick, into <see cref="Picks"/>).</summary>
    internal readonly record struct Mark(int Index, MarkKind Kind, int Ref);

    /// <summary>
    /// A row Celestine draws around a mod's header, items Start..End. A click opens Section (≥ 0, on the root) or
    /// toggles Arrow (≥ 0, a nested foldout); neither: a plain row. Value: the label drawn at the row's end in Dim, or -1.
    /// </summary>
    /// <summary>Head: a section page's own header, drawn plain (no box, no line), its title before its switch.</summary>
    internal readonly record struct Row(int Start, int End, int Section, int Arrow, int Value, bool Head = false);

    public PagePath? Path { get; private set; }
    internal IReadOnlyList<Mark> Marks => _marks;
    internal IReadOnlyList<Row> Rows => _rows;
    /// <summary>A language strip drawn as one dropdown: the mod's buttons (hidden), their texts without bold tags, the one drawn chosen (-1: none).</summary>
    internal sealed record Pick(int[] Buttons, string[] Options, int Chosen);
    internal IReadOnlyList<Pick> Picks => _picks;
    /// <summary>The last Layout pass's record.</summary>
    public IReadOnlyList<PageItem> Last => _last;

    int _probes; // passes left that open the path's arrows unseen, one per level: each records the next level open
    PageStructure? _structure;
    IReadOnlyList<Section>? _level; // the sections the rows' Section indexes: the root's, or those nested in the open page
    // Button strips (AdofaiTweaks' languages) wrap at the pane's edge: each control's rect from the last Repaint, in the
    // pane's coordinates, and per strip the indent its new lines start at (under its first button).
    readonly Dictionary<int, Rect> _rects = new();
    readonly HashSet<int> _measure = new();
    internal IReadOnlyCollection<int> Measured => _measure;
    readonly List<float> _indents = new();
    float _paneRight, _gap;
    bool _rootPlan;
    bool _flat; // the page has one section, opened as its top page
    IReadOnlyList<PageItem> _last = Array.Empty<PageItem>(), _planned = Array.Empty<PageItem>();
    PageDecision[]? _plan;
    PageDecision[] _live = Array.Empty<PageDecision>();
    readonly List<Mark> _marks = new();
    readonly List<Row> _rows = new();
    readonly List<Pick> _picks = new();
    /// <summary>How long motion takes (Celestine Client's animation speed), in seconds; 0: none.</summary>
    public float MotionSeconds { get; set; }
    // A foldout just toggled: what the page draws after its row fades in (ModPage.Motion), from when it was forced.
    int _foldArrow = -1;
    float _foldAt;
    Color _keepColor;
    bool _faded;
    int _press = -1; // a language strip's button picked in its dropdown: pressed on the next pass that reaches it (not a Layout)
    readonly Action<int> _before, _after;
    float _scrollH; // the mod's first scroll view's height, from the last Repaint
    int _toggle = -1; // a nested foldout's arrow whose row was clicked: forced over on the next pass that reaches it
    string[]? _crumbs;
    // Celestine's hex text per colour run (keyed by its first control), and the colour it last saw in the record.
    readonly Dictionary<int, (string Text, Color Seen)> _hex = new();

    // Per pass.
    MenuStyles? _s;
    EventType _type;
    int _cursor, _row = -1, _rowStart, _rowDepth, _hover = -1, _hoverNext = -1;

    // Celestine's own drawing threw from a hook callback (a Celestine bug, not the mod's): reported once through
    // _failed, and from the next Layout (_degraded, so a frame's passes agree) the page draws as the mod draws it.
    readonly Action<Exception>? _failed;
    bool _broken, _degraded;

    /// <param name="loose">The mod's nested toggles already seen off with their rows (kept across launches); grows as the page learns more.</param>
    /// <param name="learned">Called when <paramref name="loose"/> or <paramref name="gated"/> grew, to keep them.</param>
    /// <param name="gated">The mod's nested toggles already seen off with nothing after them (<see cref="PageStructure.Gated"/>).</param>
    /// <param name="owns">The mod's nested toggles already seen on with a page of settings (<see cref="PageStructure.Owns"/>).</param>
    public ModPage(Action<Exception>? failed = null, HashSet<string>? loose = null, Action? learned = null, HashSet<string>? gated = null, HashSet<string>? owns = null)
    {
        _before = Before; _after = After; _failed = failed; _learned = learned;
        _loose = loose ?? new(); _gated = gated ?? new(); _owns = owns ?? new(); _seen = Learnt;
    }

    public void Open(PagePath? p)
    {
        Path = p;
        _probes = p?.Depth ?? 0;
        _s?.SnapSwitches();
        _hex.Clear(); _rects.Clear();
        _hover = -1; _toggle = -1; _scrollH = 0;
    }

    /// <summary>Opens the level crumb <paramref name="k"/> of <see cref="Crumbs"/> names (0: the mod's root).</summary>
    public void OpenCrumb(int k)
    {
        int depth = k + (_flat ? 1 : 0);
        var q = Path;
        while (q != null && q.Depth > depth) q = q.Parent;
        Open(depth == 0 ? null : q);
    }

    // Nothing but Spaces outside section s: the page is that section.
    static bool Alone(IReadOnlyList<PageItem> items, Section s)
    {
        for (int i = 0; i < items.Count; i++)
            if ((i < s.Start || i >= s.End) && items[i].Kind != PageControl.Space) return false;
        return true;
    }

    /// <summary>The path bar: the mod's name, then the open sections' titles. A list is built only when the path changes.</summary>
    public IReadOnlyList<string> Crumbs(string modName)
    {
        var p = _structure?.Fallback != true && !_degraded ? Path : null;
        int skip = _flat ? 1 : 0; // a lone section is the top page: not a crumb of its own
        int n = 1 + Math.Max(0, (p?.Depth ?? 0) - skip);
        bool same = _crumbs != null && _crumbs.Length == n && _crumbs[0] == modName;
        for (var q = p; same && q != null && q.Depth > skip; q = q.Parent) same = _crumbs![q.Depth - skip] == q.Title;
        if (!same)
        {
            _crumbs = new string[n];
            _crumbs[0] = modName;
            for (var q = p; q != null && q.Depth > skip; q = q.Parent) _crumbs[q.Depth - skip] = q.Title;
        }
        return _crumbs!;
    }


    // ---- planning (pure) ----

    /// <summary>
    /// One decision per item of <paramref name="last"/>, and the marks. The first call after <see cref="Open"/> with a
    /// section is the probe: its arrow open, everything else hidden, so the mod draws the opened body unseen and the next
    /// record holds it. A path whose section is gone opens the root.
    /// </summary>
    readonly HashSet<string> _loose, _gated;
    readonly Action? _learned;
    int _seen;
    bool _rehearse; // input came since the last Layout: the next records the mod's page before planning it
    HashSet<string> _owns = new();
    int Learnt => _loose.Count + _gated.Count + _owns.Count;

    internal IReadOnlyList<PageDecision> Decide(IReadOnlyList<PageItem> last)
    {
        _marks.Clear(); _rows.Clear(); _picks.Clear(); _level = null;
        var st = _structure = PageStructure.Read(last);
        // What nested toggles were seen doing while off, kept across launches.
        st.Loose = _loose; st.Gated = _gated; st.Owns = _owns;
        try { return Plan(last, st); }
        finally { if (Learnt != _seen) { _seen = Learnt; _learned?.Invoke(); } }
    }

    PageDecision[] Plan(IReadOnlyList<PageItem> last, PageStructure st)
    {
        // A page of one section (KeyLimiter's 키 제한) opens it: its settings are the top page.
        _flat = !st.Fallback && st.Sections.Count == 1 && st.StrayArrows.Count == 0 && Alone(last, st.Sections[0]);
        if (_flat && Path == null) Open(new PagePath(st.Sections[0].Position, st.Sections[0].Title));
        var chain = st.Fallback ? Array.Empty<Section>() : st.Chain(Path);
        var probe = _probes > 0 && chain.Count > 0;
        _probes = probe ? _probes - 1 : 0;
        // A level gone (or never recorded open, after the probes): the deepest page still there. A fallback page keeps
        // the path for when it reads again.
        if (!st.Fallback && !probe) while (Path != null && Path.Depth > chain.Count) Path = Path.Parent;
        var sec = !st.Fallback && Path != null && chain.Count == Path.Depth ? chain[chain.Count - 1] : null;
        _rootPlan = Path == null;
        var d = (PageDecision[])st.Plan(last, Path); // a fresh array, ours to change
        foreach (var i in st.Lifted) if (d[i].Act == PageAct.Show) d[i] = Hide;
        // A page with no sections (KeyboardChatterBlocker) still wraps its button strips.
        if (st.Fallback) { Strips(last, d); return d; }
        if (probe)
        {
            Array.Fill(d, Hide);
            foreach (var x in chain) if (PageStructure.IsGlyph(last, x.Arrow)) d[x.Arrow] = Open1;
            return d;
        }

        _level = sec == null ? st.Sections : st.Inside(sec);
        if (sec != null) AddRow(last, d, sec.Start, -1, -1, true);
        // A nested toggle opens a page only while it has settings (JRP draws them only while it is on).
        for (int k = 0; k < _level.Count; k++) AddRow(last, d, _level[k].Start, sec == null || st.HasBody(_level[k]) ? k : -1, -1);
        // Headers that open nothing (JRP's 판정 타이밍 범위, AdofaiTweaks' tweaks while off): plain rows in the list.
        if (sec == null) foreach (var a in st.StrayArrows)
        {
            int b = a - 1;
            while (b > 0 && last[b].Kind == PageControl.Space) b--;
            if (last[b].Kind == PageControl.BeginHorizontal) AddRow(last, d, b, -1, -1);
        }
        if (sec != null)
        {
            // Foldouts on a page (JRP's 진행도 색): Celestine's chevron row in place of the mod's arrow, which is hidden and
            // so keeps its own state.
            for (int i = sec.HeaderEnd; i < sec.End; i++)
            {
                if (last[i].Kind != PageControl.BeginHorizontal || d[i].Act != PageAct.Show) continue;
                PageStructure.Header(last, i, PageStructure.Close(last, i) + 1, out var arrow, out _, out _);
                if (arrow < 0 || last[arrow].Text.Length == 0 || d[arrow].Act != PageAct.Show) continue;
                d[arrow] = Hide;
                _marks.Add(new Mark(arrow, MarkKind.Chevron, arrow));
                AddRow(last, d, i, -1, arrow);
            }
        }

        // Which runs show is read before any is hidden: side-by-side colours share their rows (AdofaiTweaks' key viewer),
        // so hiding the first would hide the second's sliders too.
        var shownRuns = Enumerable.Range(0, st.Colors.Count).Where(r => d[First(st.Colors[r])].Act == PageAct.Show).ToList();
        foreach (var r in shownRuns) _marks.Add(new Mark(HideRun(st.Colors[r], last, d), MarkKind.Color, r));
        Strips(last, d);
        _marks.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Kind.CompareTo(b.Kind));
        return d;
    }

    /// <summary>
    /// A shown horizontal group of only Labels, Spaces and three or more Buttons (AdofaiTweaks' languages, JRP's 절대 정확도
    /// 표시 방식) is a strip: its children are measured on Repaint, and once they are, a Wrap mark before each button that
    /// would pass the pane's edge ends the line and starts the next under the first button.
    /// </summary>
    void Strips(IReadOnlyList<PageItem> items, PageDecision[] d)
    {
        _measure.Clear(); _indents.Clear();
        var rowStarts = new HashSet<int>(_rows.Select(r => r.Start));
        for (int b = 0; b < items.Count; b++)
        {
            if (items[b].Kind != PageControl.BeginHorizontal || d[b].Act != PageAct.Show || rowStarts.Contains(b)) continue;
            int end = PageStructure.Close(items, b), child = items[b].Depth + 1;
            var shown = new List<int>();
            bool strip = true;
            for (int i = b + 1; i < end && strip; i++)
            {
                if (items[i].Depth != child || d[i].Act != PageAct.Show) continue;
                if (items[i].Kind == PageControl.BeginVertical && EmptyGroup(items, i) is var ve and > 0) { i = ve; continue; } // AdofaiTweaks' spacer
                strip = items[i].Kind is PageControl.Button or PageControl.Label or PageControl.Space;
                if (items[i].Kind != PageControl.Space) shown.Add(i);
            }
            var buttons = shown.Where(i => items[i].Kind == PageControl.Button).ToArray();
            if (!strip) continue;
            var labels = shown.Where(i => items[i].Kind == PageControl.Label).ToArray();
            // What wraps: three or more buttons, or, in a row of none, three or more labels (AdofaiTweaks' 등록된 키들).
            var units = buttons.Length >= 3 ? buttons : buttons.Length == 0 && labels.Length >= 3 ? labels : null;
            if (buttons.Length >= 2)
            {
                var texts = buttons.Select(i => Plain(items[i].Text)).ToArray();
                var label = shown.Where(i => items[i].Kind == PageControl.Label).Select(i => items[i].Text).FirstOrDefault();
                if (IsLanguagePicker(label, texts))
                {
                    foreach (var i in buttons) d[i] = Hide;
                    _marks.Add(new Mark(buttons[0], MarkKind.Pick, _picks.Count));
                    _picks.Add(new Pick(buttons, texts, Array.FindIndex(buttons, i => items[i].Value == "1" || items[i].Text.Contains("<b>"))));
                    continue;
                }
            }
            if (units == null) continue;
            foreach (var i in shown) _measure.Add(i);
            if (_paneRight <= 0 || !shown.All(_rects.ContainsKey)) continue;
            float start = _rects[units[0]].xMin, between = _rects[units[1]].xMin - _rects[units[0]].xMax;
            var breaks = Breaks(start, units.Select(i => _rects[i].width).ToArray(), between > 0 ? between : _gap, _paneRight);
            if (breaks.Count == 0) continue;
            foreach (var k in breaks) _marks.Add(new Mark(units[k], MarkKind.Wrap, _indents.Count));
            // Under the first unit: from the group's left, which is the first control's less the spaces before it.
            float lead = 0;
            for (int i = b + 1; i < shown[0]; i++)
                if (items[i].Depth == child && items[i].Kind == PageControl.Space && float.TryParse(items[i].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)) lead += w;
            _indents.Add(start - _rects[shown[0]].xMin + lead);
        }
    }

    // A vertical group holding only spaces: its end, or -1.
    static int EmptyGroup(IReadOnlyList<PageItem> items, int begin)
    {
        int end = PageStructure.Close(items, begin);
        for (int i = begin + 1; i < end; i++) if (items[i].Kind != PageControl.Space) return -1;
        return end;
    }

    /// <summary>
    /// A page that just opened, <paramref name="elapsed"/> seconds in: its opacity and its offset, easing out from
    /// <paramref name="distance"/> on the side it comes from (<paramref name="dir"/> 1: deeper, from the right; -1: back,
    /// from the left). A <paramref name="duration"/> of 0 is no motion.
    /// </summary>
    internal static (float Alpha, float Dx) Motion(float elapsed, float duration, int dir, float distance)
    {
        var t = duration <= 0 ? 1f : Mathf.Clamp01(elapsed / duration);
        var k = 1f - (1f - t) * (1f - t) * (1f - t);
        return (k, dir * distance * (1f - k));
    }

    static string Plain(string t) => t.Replace("<b>", "").Replace("</b>", "").Trim();

    // A label naming a language setting, in the languages mods are written in; matched as a word (CJK: anywhere).
    static readonly string[] LanguageWords =
        { "language", "lang", "언어", "言語", "语言", "語言", "idioma", "langue", "sprache", "язык", "мова", "ngôn ngữ", "język", "lingua", "dil", "taal", "ภาษา" };
    // Languages by their own names, as language buttons show them.
    static readonly HashSet<string> Endonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "English", "한국어", "日本語", "中文", "简体中文", "繁體中文", "繁体中文", "中文（简体）", "中文（繁體）", "中文(简体)", "中文(繁體)",
        "Русский", "Українська", "Polski", "Français", "Español", "Deutsch", "Tiếng Việt", "Português", "Português (Brasil)",
        "Italiano", "Türkçe", "ไทย", "Bahasa Indonesia", "Čeština", "Nederlands", "Magyar", "Svenska", "Suomi", "Dansk", "Norsk",
        "Română", "Ελληνικά", "العربية", "Filipino", "Bahasa Melayu",
    };

    /// <summary>
    /// A strip of buttons that picks a language: two or more buttons, and a label that names a language setting
    /// (BetterCalibration's 언어, AdofaiTweaks' Language:, JRP's 시간 텍스트 언어), or at least half the buttons, two or more,
    /// named as languages name themselves (English, 한국어, …).
    /// </summary>
    internal static bool IsLanguagePicker(string? label, IReadOnlyList<string> buttons)
    {
        if (buttons.Count < 2) return false;
        var l = " " + (label ?? "").Trim().TrimEnd(':', '：').Trim().ToLowerInvariant() + " ";
        if (LanguageWords.Any(w => w[0] > 0x2E80 ? l.Contains(w) : l.Contains(" " + w + " "))) return true;
        int named = buttons.Count(b => Endonyms.Contains(Plain(b).TrimEnd(new[] { '*' }).Trim()));
        return named >= 2 && named * 2 >= buttons.Count;
    }

    // UnityEngine.SystemLanguage (ADOFAI's RDString.language) to the names language buttons give it.
    static readonly Dictionary<int, string[]> GameNames = new()
    {
        [10] = new[] { "English" }, [23] = new[] { "한국어" }, [22] = new[] { "日本語" },
        [40] = new[] { "简体中文", "中文（简体）", "中文(简体)", "中文" }, [6] = new[] { "简体中文", "中文（简体）", "中文(简体)", "中文" },
        [41] = new[] { "繁體中文", "繁体中文", "中文（繁體）", "中文(繁體)" },
        [30] = new[] { "Русский" }, [38] = new[] { "Українська" }, [27] = new[] { "Polski" }, [14] = new[] { "Français" },
        [34] = new[] { "Español" }, [15] = new[] { "Deutsch" }, [39] = new[] { "Tiếng Việt" }, [28] = new[] { "Português", "Português (Brasil)" },
        [21] = new[] { "Italiano" }, [37] = new[] { "Türkçe" }, [36] = new[] { "ไทย" }, [20] = new[] { "Bahasa Indonesia" },
        [7] = new[] { "Čeština" }, [9] = new[] { "Nederlands" }, [18] = new[] { "Magyar" }, [35] = new[] { "Svenska" },
        [13] = new[] { "Suomi" }, [8] = new[] { "Dansk" }, [26] = new[] { "Norsk" }, [29] = new[] { "Română" },
        [16] = new[] { "Ελληνικά" }, [1] = new[] { "العربية" },
    };

    static string Bare(string option) => Plain(option).TrimEnd(new[] { '*' }).Trim();

    /// <summary>The option of a language strip that names ADOFAI's language (<paramref name="systemLanguage"/>, a SystemLanguage), or -1.</summary>
    internal static int GameOption(IReadOnlyList<string> options, int systemLanguage)
    {
        if (!GameNames.TryGetValue(systemLanguage, out var names)) return -1;
        foreach (var n in names)
            for (int i = 0; i < options.Count; i++)
                if (string.Equals(Bare(options[i]), n, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>An option that names a language (not BetterCalibration's 기본값, which follows the game already).</summary>
    internal static bool IsLanguageName(string option) => Endonyms.Contains(Bare(option));

    /// <summary>Presses option <paramref name="option"/> of language strip <paramref name="pick"/> on the next Layout pass, as a pick in its dropdown does.</summary>
    internal void Press(int pick, int option) => _press = _picks[pick].Buttons[option];

    /// <summary>Which buttons start a new line: laid out from <paramref name="start"/>, <paramref name="gap"/> apart, each line ending by <paramref name="right"/>. The first never does.</summary>
    internal static List<int> Breaks(float start, IReadOnlyList<float> widths, float gap, float right)
    {
        var r = new List<int>();
        float x = start;
        for (int k = 0; k < widths.Count; k++)
        {
            if (k > 0 && x + widths[k] > right) { r.Add(k); x = start; }
            x += widths[k] + gap;
        }
        return r;
    }

    /// <summary>
    /// A header's row: Celestine's row group around it, the header's Spaces hidden (JRP indents 전체 색 설정 by one), its
    /// title drawn by Celestine in the Name style (a Toggle title as Celestine's switch).
    /// <para>ponytail: after a Toggle title the header's Labels are a description and dropped (AdofaiTweaks' "- Sets the
    /// colour…"); after a Button or Label title one Label is a value, moved to the row's end (JRP's 폰트 … 기본), and
    /// several stay where the mod put them. A heuristic on two mods' shapes.</para>
    /// </summary>
    void AddRow(IReadOnlyList<PageItem> items, PageDecision[] d, int start, int section, int arrow, bool head = false)
    {
        _marks.Add(new Mark(start, MarkKind.RowOpen, _rows.Count));
        int end = start, value = -1;
        if (items[start].Kind == PageControl.Toggle) Title(items, d, start, section); // a bare toggle header
        else
        {
            end = PageStructure.Close(items, start);
            PageStructure.Header(items, start, end + 1, out var arr, out _, out var title);
            int child = items[start].Depth + 1, t = -1;
            for (int i = start + 1; i < end; i++)
            {
                var c = items[i];
                if (c.Depth != child || i == arr || d[i].Act != PageAct.Show) continue;
                if (c.Kind == PageControl.Space) d[i] = Hide;
                else if (t < 0 && c.Text == title && c.Kind is PageControl.Toggle or PageControl.Label or PageControl.Button) t = i;
            }
            if (t >= 0)
            {
                bool description = items[t].Kind == PageControl.Toggle;
                int labels = 0;
                for (int i = t + 1; i < end; i++)
                {
                    if (items[i].Depth != child || items[i].Kind != PageControl.Label || d[i].Act != PageAct.Show) continue;
                    if (description) d[i] = Hide;
                    else { labels++; value = i; }
                }
                if (labels == 1) d[value] = Hide;
                else value = -1;
                Title(items, d, t, section);
            }
        }
        _rows.Add(new Row(start, end, section, arrow, value, head));
    }

    // A Button title stays the mod's own control on a row that opens no page (a section page's header, a chevron row),
    // so its action still works (M16); on a root row, whose click opens the page, Celestine draws the title.
    void Title(IReadOnlyList<PageItem> items, PageDecision[] d, int t, int section)
    {
        if (d[t].Act != PageAct.Show || items[t].Kind == PageControl.Button && section < 0) return;
        d[t] = Hide;
        _marks.Add(new Mark(t, items[t].Kind == PageControl.Toggle ? MarkKind.Switch : MarkKind.Title, t));
    }

    // Rows stack like the mod list's: each draws its top line, and the last before anything else shown draws a bottom one.
    static int First(ColorRun run) => run.Sliders.Length > 0 ? run.Sliders[0] : run.Hex;

    /// <summary>Hides every row of the run (its labels, sliders, boxes, value labels, the hex field and its label); returns the first row's Begin.</summary>
    static int HideRun(ColorRun run, IReadOnlyList<PageItem> items, PageDecision[] d)
    {
        int first = int.MaxValue;
        void HideRow(int control)
        {
            int depth = items[control].Depth - 1, b = control;
            for (int j = control - 1; j >= 0; j--)
                if (items[j].Depth == depth) { if (items[j].Kind == PageControl.BeginHorizontal) b = j; break; }
            int e = b == control ? control : PageStructure.Close(items, b);
            for (int k = b; k <= e; k++) d[k] = Hide;
            first = Math.Min(first, b);
        }
        foreach (var s in run.Sliders) HideRow(s);
        if (run.Hex >= 0) HideRow(run.Hex);
        if (run.Title >= 0) HideRow(run.Title); // side-by-side titles: each goes over its own colour instead
        return first;
    }

    /// <summary>The run's colour as the record holds it: the sliders (Value / Max), or the hex text of a lone hex field.</summary>
    internal static Color Current(ColorRun run, IReadOnlyList<PageItem> items)
    {
        if (run.Sliders.Length == 0)
            return run.Hex >= 0 ? ColorControl.ParseHex(items[run.Hex].Value, run.Alpha) ?? Color.white : Color.white;
        var c = Color.white;
        for (int i = 0; i < run.Sliders.Length; i++)
            c[i] = float.TryParse(items[run.Sliders[i]].Value, NumberStyles.Float, Inv, out var v) && run.Max > 0 ? v / run.Max : 0f;
        return c;
    }

    /// <summary>
    /// The run's decisions for a pass in which the user worked Celestine's colour control (Review Focus 3): every row
    /// hidden, so each control hands the mod its own incoming value, except
    /// <list type="bullet">
    /// <item>the slider of <paramref name="changed"/> (0 R … 3 A), which gets <paramref name="now"/>'s channel scaled to Max;</item>
    /// <item>the hex field, which gets the typed colour in the mod's own format ('#', case, 6 or 8 digits) only when
    ///   <paramref name="hexTyped"/> and the text parses; a lone hex field (no sliders) also gets a channel change;</item>
    /// <item>the A slider, when 8 typed digits meet a 6-digit mod field.</item>
    /// </list>
    /// Outside the run's rows: Show.
    /// </summary>
    internal static IReadOnlyList<PageDecision> ColorWriteBack(ColorRun run, IReadOnlyList<PageItem> items, Color now, int changed, bool hexTyped, string hexText)
    {
        var d = new PageDecision[items.Count];
        Array.Fill(d, Show);
        HideRun(run, items, d);
        if (changed >= 0 && changed < run.Sliders.Length)
            d[run.Sliders[changed]] = new PageDecision(PageAct.Override, (now[changed] * run.Max).ToString("R", Inv));
        var typed = hexTyped && ColorControl.ParseHex(hexText, true) != null;
        if (run.Hex >= 0 && (typed || run.Sliders.Length == 0 && changed >= 0))
        {
            var mod = items[run.Hex].Value.Trim();
            var digits8 = mod.Length == 0 ? run.Alpha : mod.TrimStart(new[] { '#' }).Length == 8;
            d[run.Hex] = new PageDecision(PageAct.Override, ColorControl.Hex(now, digits8, mod.StartsWith("#", StringComparison.Ordinal), !ColorControl.HasLower(mod)));
            // A 6-digit mod field can't carry typed alpha (JRP: Hex FFFFFF beside an A slider): the A slider takes it.
            if (!digits8 && run.Sliders.Length == 4 && hexText.Trim().TrimStart(new[] { '#' }).Length == 8)
                d[run.Sliders[3]] = new PageDecision(PageAct.Override, (now.a * run.Max).ToString("R", Inv));
        }
        return d;
    }

    // ---- drawing ----

    /// <summary>
    /// Draws the mod's page through <paramref name="drawCustom"/>. Celestine's groups always close here, also when the mod
    /// throws. <paramref name="paneFree"/>: the pane's empty height under its content at the last Repaint (negative:
    /// the content is taller; 0 if not known).
    /// </summary>
    /// <param name="paneRight">The pane's content right edge, in the coordinates its controls are laid out in (0: not known, no wrapping).</param>
    /// <summary>The page draws exactly as the mod draws it: Celestine broke on it, or it has no sections and nothing of Celestine's in it.</summary>
    internal bool DrawsAsMod => _degraded || _structure!.Fallback && _measure.Count == 0 && _picks.Count == 0;

    public void Draw(MenuStyles s, Action drawCustom, float paneFree = 0, float paneRight = 0)
    {
        var type = Event.current.type; // controls Use() the event, so read it first
        var session = PageSession.Current;
        if (type == EventType.Layout) { _paneRight = paneRight; _gap = s.Px(6); }
        PageHooks.ListButton = s.ListButton;
        PageHooks.Styles = s;
        // After input the mod's page may have changed shape (a switch turned on shows its settings): planned from the
        // last frame's record, everything after the change would hide for a frame, a flicker. So the mod's draw runs
        // once first with every control hidden, only recorded, and this frame is planned from what it draws now.
        if (type == EventType.Layout && _rehearse && _last.Count > 0 && !_broken)
        {
            _rehearse = false;
            session.Begin(Array.Empty<PageItem>(), Array.Empty<PageDecision>());
            try { drawCustom(); }
            finally { var record = session.End(); if (record.Count > 0) _last = record; }
        }
        if (type is EventType.MouseDown or EventType.MouseUp or EventType.KeyDown) _rehearse = true;
        if (type == EventType.Layout)
        {
            _planned = _last;
            _degraded = _broken;
            _plan = _last.Count == 0 ? null : (PageDecision[])Decide(_last);
            if (_plan == null) _marks.Clear();
        }

        _s = s; _type = type; _cursor = 0; _row = -1;
        _keepColor = GUI.color; _faded = false;
        if (type == EventType.Repaint) _hoverNext = -1;
        if (_plan == null) session.Begin(Array.Empty<PageItem>(), Array.Empty<PageDecision>()); // nothing recorded yet: draw nothing, record all
        else if (DrawsAsMod) session.Begin(null, null);
        else
        {
            if (_live.Length != _plan.Length) _live = new PageDecision[_plan.Length];
            Array.Copy(_plan, _live, _plan.Length);
            session.Begin(_planned, _live);
            if (_marks.Count > 0 || _measure.Count > 0) { session.BeforeItem = _before; session.AfterItem = _after; }
            // A section page gives a fixed-height scroll view (JRP's 150-pixel font list) the pane's empty height: the
            // next frame's page then fills the pane exactly, and the target holds there.
            if (!_rootPlan && _scrollH > 0) session.ScrollTarget = _scrollH + paneFree;
        }
        session.ScrollHeight = 0; // a Repaint that draws no scroll view leaves 0: nothing to grow
        try { drawCustom(); }
        finally
        {
            session.BeforeItem = null; session.AfterItem = null;
            if (type == EventType.Repaint) _scrollH = session.ScrollHeight;
            var record = session.End();
            CloseRow(); // a row the mod's draw never reached the end of
            if (type == EventType.Layout) _last = record;
            if (type == EventType.Repaint) _hover = _hoverNext;
            if (_faded) GUI.color = _keepColor;
        }
    }

    void Before(int i)
    {
        // Off the plan, the indices no longer name the controls they were planned for: draw nothing more this pass.
        if (PageSession.Current.Mismatch) return;
        try
        {
            while (_cursor < _marks.Count && _marks[_cursor].Index <= i)
            {
                var m = _marks[_cursor++];
                if (m.Index < i) continue;
                switch (m.Kind)
                {
                    case MarkKind.RowOpen: OpenRow(m.Ref, i); break;
                    case MarkKind.Switch: Switch(m.Ref); break;
                    case MarkKind.Chevron: Chevron(m.Ref); break;
                    // A section page's heading says nothing the path bar doesn't (BetterCalibration › 보정 노래 설정, then 보정
                    // 노래 설정 again): its title goes. A heading switch keeps its label (Switch), as it names what it turns on.
                    case MarkKind.Title when !(_row >= 0 && _rows[_row].Head): GUILayout.Label(_planned[m.Ref].Text, _s!.Name, GUILayout.ExpandWidth(false), GUILayout.Height(_s.ControlH)); break;
                    case MarkKind.Color: DrawColor(m.Ref); break;
                    case MarkKind.Pick: DrawPick(m.Ref); break;
                    case MarkKind.Wrap: GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); GUILayout.Space(_indents[m.Ref]); break;
                }
            }
        }
        catch (Exception e) when (e is not ExitGUIException) { Broke(e); }
    }

    // Kept out of the mod's draw: an exception thrown through it would count as the mod's failure (and a mod's own
    // catch could swallow it).
    void Broke(Exception e)
    {
        if (_broken) return;
        _broken = true;
        _failed?.Invoke(e);
    }

    // The row closes right after the header's own item(s): its group's End, or a bare header toggle. Nothing the mod
    // draws between items (FlexibleSpace, Box, a scroll view) can land inside it. Also off the plan: the session still
    // counts the mod's groups.
    void After(int i)
    {
        if (_type == EventType.Repaint && _measure.Contains(i)) _rects[i] = GUILayoutUtility.GetLastRect();
        try { if (_row >= 0 && i >= _rowStart && PageSession.Current.Depth == _rowDepth) CloseRow(); }
        catch (Exception e) when (e is not ExitGUIException) { Broke(e); }
    }

    bool Opens(Row x) => x.Section >= 0;

    void OpenRow(int r, int start)
    {
        if (_row >= 0) CloseRow();
        _row = r; _rowStart = start; _rowDepth = PageSession.Current.Depth; // before the header's Begin is counted
        var x = _rows[r];
        GUILayout.BeginHorizontal(x.Head ? _s!.SectionHead : !Opens(x) && x.Arrow < 0 ? _s!.SectionPlain : x.Start == _hover ? _s!.SectionRowHover : _s!.SectionRow);
    }

    /// <summary>
    /// Ends the row group after its value and, on the root, its ›; then the click (one no control inside took) that opens
    /// the section or toggles the foldout, and the bottom hairline.
    /// </summary>
    void CloseRow()
    {
        if (_row < 0) return;
        var x = _rows[_row];
        _row = -1;
        var s = _s!;
        var opens = Opens(x);
        if (opens || x.Value >= 0) GUILayout.FlexibleSpace();
        if (x.Value >= 0) GUILayout.Label(_planned[x.Value].Text, s.Value, GUILayout.ExpandWidth(false));
        if (opens) GUILayout.Label("›", s.Chevron, GUILayout.ExpandWidth(false), GUILayout.Height(s.ControlH));
        GUILayout.EndHorizontal();
        if (x.Arrow >= 0 && x.Arrow == _foldArrow)
        {
            var (a, _) = Motion(Time.unscaledTime - _foldAt, MotionSeconds, 1, 0);
            if (a >= 1) _foldArrow = -1;
            else { _faded = true; GUI.color = new Color(_keepColor.r, _keepColor.g, _keepColor.b, _keepColor.a * a); }
        }
        if ((opens || x.Arrow >= 0) && _type != EventType.Layout)
        {
            var r = GUILayoutUtility.GetLastRect();
            var e = Event.current;
            if (r.Contains(e.mousePosition))
            {
                if (_type == EventType.Repaint) { _hoverNext = x.Start; Cursors.Want(CursorKind.Hand); }
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    if (!opens) _toggle = x.Arrow;
                    else if (_level is { } lv && x.Section < lv.Count) Open(new PagePath(lv[x.Section].Position, lv[x.Section].Title, Path));
                    e.Use();
                }
            }
        }
    }

    // The header's on/off toggle as Celestine's switch, its text as the row's title. The value is the mod's incoming
    // one, not the plan's (last Layout's), so the switch doesn't blink back for a frame after a click.
    void Switch(int t)
    {
        var s = _s!;
        var it = PageSession.Current.Incoming(t);
        var on = it.Value == "1";
        bool head = _row >= 0 && _rows[_row].Head;
        // A group of its own: in the row's group the row's top padding would stand in for the switch's top margin,
        // which centres it on the title, and the switch would sit high.
        GUILayout.BeginHorizontal();
        if (head && it.Text.Length > 0) { GUILayout.Label(it.Text, s.PaneTitle, GUILayout.ExpandWidth(false), GUILayout.Height(s.ControlH)); GUILayout.Space(s.Px(12)); }
        var now = s.DrawSwitch(on, heading: head);
        if (!head && it.Text.Length > 0) GUILayout.Label(it.Text, s.Name, GUILayout.ExpandWidth(false), GUILayout.Height(s.ControlH));
        GUILayout.EndHorizontal();
        if (now != on) _live[t] = new PageDecision(PageAct.ForceBool, now ? "1" : "0");
    }

    // The glyph only: its row takes the click (CloseRow), which lands here on the next pass, before the mod's arrow.
    void Chevron(int arrow)
    {
        var open = PageSession.Current.Incoming(arrow).Value == "1";
        if (_toggle == arrow)
        {
            _toggle = -1;
            _live[arrow] = new PageDecision(PageAct.ForceBool, open ? "0" : "1");
            _foldArrow = arrow; _foldAt = Time.unscaledTime;
        }
        GUILayout.Label(open ? "▾" : "▸", _s!.Fold);
    }

    // The language strip's dropdown. A pick presses the mod's own button on the next Layout pass, as if clicked: the mod
    // does what it does on that click. On a Layout, so a page the mod redraws in another shape (AdofaiTweaks' does) has
    // that shape in the Layout and the Repaint alike; pressed between them, the Repaint had a control the Layout hadn't.
    void DrawPick(int k)
    {
        var p = _picks[k];
        if (_press >= 0 && _type == EventType.Layout && Array.IndexOf(p.Buttons, _press) >= 0)
        {
            _live[_press] = new PageDecision(PageAct.ForceBool, "1");
            _press = -1;
        }
        Dropdown.Draw(_s!, (this, p.Buttons[0]), p.Options, p.Chosen, i => _press = p.Buttons[i]);
    }

    void DrawColor(int r)
    {
        var run = _structure!.Colors[r];
        var c = Current(run, _planned);
        var key = First(run);
        var mod = run.Hex >= 0 ? _planned[run.Hex].Value : "#";
        // The text follows the record only when the colour there changed to one the text doesn't already say (the
        // mod's Reset), so typing and the stale record of the pass right after a change keep it.
        if (!_hex.TryGetValue(key, out var h))
            h = (ColorControl.Hex(c, run.Alpha, mod.StartsWith("#", StringComparison.Ordinal), !ColorControl.HasLower(mod)), c);
        else if (h.Seen != c)
        {
            var same = ColorControl.ParseHex(h.Text, run.Alpha) is { } p && ColorControl.Hex(p, run.Alpha, false, true) == ColorControl.Hex(c, run.Alpha, false, true);
            h = (same ? h.Text : ColorControl.Hex(c, run.Alpha, h.Text.StartsWith("#", StringComparison.Ordinal), !ColorControl.HasLower(h.Text)), c);
        }
        var text = h.Text;
        if (run.Title >= 0) GUILayout.Label(_planned[run.Title].Text.Trim().TrimEnd(new[] { ':' }).Trim(), _s!.Name, GUILayout.Height(_s.ControlH));
        GUILayout.BeginHorizontal();
        var (now, changed, typed) = ColorControl.Draw(_s!, c, run.Alpha, ref text);
        GUILayout.EndHorizontal();
        _hex[key] = (text, h.Seen);
        if (changed < 0 && !typed) return;
        var w = ColorWriteBack(run, _planned, now, changed, typed, text);
        foreach (var i in run.Sliders) _live[i] = w[i];
        if (run.Hex >= 0) _live[run.Hex] = w[run.Hex];
    }
}
