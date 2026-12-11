using System;
using System.Collections.Generic;
using System.Globalization;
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
    internal enum MarkKind { RowOpen, Switch, Chevron, Title, Color }
    /// <summary>Ref: the row (RowOpen, into <see cref="Rows"/>), the mod's toggle (Switch), arrow (Chevron) or title (Title), the colour run (Color).</summary>
    internal readonly record struct Mark(int Index, MarkKind Kind, int Ref);

    /// <summary>
    /// A row Celestine draws around a mod's header, items Start..End. A click opens Section (≥ 0, on the root) or
    /// toggles Arrow (≥ 0, a nested foldout); neither: a plain row. Value: the label drawn at the row's end in Dim, or -1.
    /// Bottom: something shown follows, so the row draws the bottom hairline the next row's top would otherwise give.
    /// </summary>
    internal readonly record struct Row(int Start, int End, int Section, int Arrow, int Value, bool Bottom);

    public PagePath? Path { get; private set; }
    internal IReadOnlyList<Mark> Marks => _marks;
    internal IReadOnlyList<Row> Rows => _rows;
    /// <summary>The last Layout pass's record.</summary>
    public IReadOnlyList<PageItem> Last => _last;

    bool _probe;
    PageStructure? _structure;
    bool _rootPlan;
    IReadOnlyList<PageItem> _last = Array.Empty<PageItem>(), _planned = Array.Empty<PageItem>();
    PageDecision[]? _plan;
    PageDecision[] _live = Array.Empty<PageDecision>();
    readonly List<Mark> _marks = new();
    readonly List<Row> _rows = new();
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

    public ModPage(Action<Exception>? failed = null) { _before = Before; _after = After; _failed = failed; }

    public void Open(PagePath? p)
    {
        Path = p;
        _probe = p != null;
        _hex.Clear();
        _hover = -1; _toggle = -1; _scrollH = 0;
    }

    /// <summary>The path bar: the mod's name, then the open section's title. A list is built only when the path changes.</summary>
    public IReadOnlyList<string> Crumbs(string modName)
    {
        var title = _structure?.Fallback != true && !_degraded && Path is { } p ? p.Title : null;
        if (_crumbs == null || _crumbs[0] != modName || (_crumbs.Length > 1 ? _crumbs[1] : null) != title)
            _crumbs = title == null ? new[] { modName } : new[] { modName, title };
        return _crumbs;
    }

    // ---- planning (pure) ----

    /// <summary>
    /// One decision per item of <paramref name="last"/>, and the marks. The first call after <see cref="Open"/> with a
    /// section is the probe: its arrow open, everything else hidden, so the mod draws the opened body unseen and the next
    /// record holds it. A path whose section is gone opens the root.
    /// </summary>
    internal IReadOnlyList<PageDecision> Decide(IReadOnlyList<PageItem> last)
    {
        _marks.Clear(); _rows.Clear();
        var st = _structure = PageStructure.Read(last);
        var sec = !st.Fallback && Path is { } p ? st.Find(p) : null;
        if (!st.Fallback && sec == null) Path = null; // a fallback page keeps the path for when it reads again
        _rootPlan = sec == null;
        var d = (PageDecision[])st.Plan(last, Path); // a fresh array, ours to change
        var probe = _probe;
        _probe = false;
        if (st.Fallback) return d;
        if (sec != null && probe)
        {
            Array.Fill(d, Hide);
            if (PageStructure.IsGlyph(last, sec.Arrow)) d[sec.Arrow] = Open1;
            return d;
        }

        if (sec == null)
        {
            for (int k = 0; k < st.Sections.Count; k++) AddRow(last, d, st.Sections[k].Start, k, -1);
            // Headers that open nothing (JRP's 판정 타이밍 범위, AdofaiTweaks' tweaks while off): plain rows in the list.
            foreach (var a in st.StrayArrows)
            {
                int b = a - 1;
                while (b > 0 && last[b].Kind == PageControl.Space) b--;
                if (last[b].Kind == PageControl.BeginHorizontal) AddRow(last, d, b, -1, -1);
            }
        }
        else
        {
            AddRow(last, d, sec.Start, -1, -1);
            // Deeper arrows: Celestine's chevron row in place of the mod's arrow, which is hidden and so keeps its own state.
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

        for (int r = 0; r < st.Colors.Count; r++)
        {
            var run = st.Colors[r];
            if (d[First(run)].Act != PageAct.Show) continue;
            _marks.Add(new Mark(HideRun(run, last, d), MarkKind.Color, r));
        }
        Bottoms(last, d);
        _marks.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Kind.CompareTo(b.Kind));
        return d;
    }

    /// <summary>
    /// A header's row: Celestine's row group around it, the header's Spaces hidden (JRP indents 전체 색 설정 by one), its
    /// title drawn by Celestine in the Name style (a Toggle title as Celestine's switch).
    /// <para>ponytail: after a Toggle title the header's Labels are a description and dropped (AdofaiTweaks' "- Sets the
    /// colour…"); after a Button or Label title one Label is a value, moved to the row's end (JRP's 폰트 … 기본), and
    /// several stay where the mod put them. A heuristic on two mods' shapes.</para>
    /// </summary>
    void AddRow(IReadOnlyList<PageItem> items, PageDecision[] d, int start, int section, int arrow)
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
        _rows.Add(new Row(start, end, section, arrow, value, false));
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
    void Bottoms(IReadOnlyList<PageItem> items, PageDecision[] d)
    {
        for (int r = 0; r < _rows.Count; r++)
        {
            var x = _rows[r];
            int next = items.Count;
            foreach (var o in _rows) if (o.Start > x.End && o.Start < next) next = o.Start;
            bool shown = next == items.Count;
            for (int j = x.End + 1; !shown && j < next; j++)
                shown = d[j].Act == PageAct.Show && items[j].Kind is not (PageControl.BeginHorizontal or PageControl.BeginVertical or PageControl.EndHorizontal or PageControl.EndVertical);
            foreach (var m in _marks) shown |= m.Kind == MarkKind.Color && m.Index > x.End && m.Index < next;
            if (shown) _rows[r] = x with { Bottom = true };
        }
    }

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
            var digits8 = mod.Length == 0 ? run.Alpha : mod.TrimStart('#').Length == 8;
            d[run.Hex] = new PageDecision(PageAct.Override, ColorControl.Hex(now, digits8, mod.StartsWith("#", StringComparison.Ordinal), !ColorControl.HasLower(mod)));
            // A 6-digit mod field can't carry typed alpha (JRP: Hex FFFFFF beside an A slider): the A slider takes it.
            if (!digits8 && run.Sliders.Length == 4 && hexText.Trim().TrimStart('#').Length == 8)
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
    public void Draw(MenuStyles s, Action drawCustom, float paneFree = 0)
    {
        var type = Event.current.type; // controls Use() the event, so read it first
        var session = PageSession.Current;
        if (type == EventType.Layout)
        {
            _planned = _last;
            _degraded = _broken;
            _plan = _last.Count == 0 ? null : (PageDecision[])Decide(_last);
            if (_plan == null) _marks.Clear();
        }

        _s = s; _type = type; _cursor = 0; _row = -1;
        if (type == EventType.Repaint) _hoverNext = -1;
        if (_plan == null) session.Begin(Array.Empty<PageItem>(), Array.Empty<PageDecision>()); // nothing recorded yet: draw nothing, record all
        else if (_structure!.Fallback || _degraded) session.Begin(null, null);
        else
        {
            if (_live.Length != _plan.Length) _live = new PageDecision[_plan.Length];
            Array.Copy(_plan, _live, _plan.Length);
            session.Begin(_planned, _live);
            if (_marks.Count > 0) { session.BeforeItem = _before; session.AfterItem = _after; }
            // A section page gives a fixed-height scroll view (JRP's 150-pixel font list) the pane's empty height: the
            // next frame's page then fills the pane exactly, and the target holds there.
            if (!_rootPlan && _scrollH > 0) session.ScrollTarget = _scrollH + paneFree;
        }
        session.ScrollHeight = 0; // a Repaint that draws no scroll view leaves 0: nothing to grow
        PageHooks.ListButton = s.ListButton;
        PageHooks.Styles = s;
        try { drawCustom(); }
        finally
        {
            session.BeforeItem = null; session.AfterItem = null;
            if (type == EventType.Repaint) _scrollH = session.ScrollHeight;
            var record = session.End();
            CloseRow(); // a row the mod's draw never reached the end of
            if (type == EventType.Layout) _last = record;
            if (type == EventType.Repaint) _hover = _hoverNext;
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
                    case MarkKind.Title: GUILayout.Label(_planned[m.Ref].Text, _s!.Name, GUILayout.ExpandWidth(false), GUILayout.Height(_s.ControlH)); break;
                    case MarkKind.Color: DrawColor(m.Ref); break;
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
        try { if (_row >= 0 && i >= _rowStart && PageSession.Current.Depth == _rowDepth) CloseRow(); }
        catch (Exception e) when (e is not ExitGUIException) { Broke(e); }
    }

    bool Opens(Row x) => _rootPlan && x.Section >= 0;

    void OpenRow(int r, int start)
    {
        if (_row >= 0) CloseRow();
        _row = r; _rowStart = start; _rowDepth = PageSession.Current.Depth; // before the header's Begin is counted
        var x = _rows[r];
        GUILayout.BeginHorizontal((Opens(x) || x.Arrow >= 0) && x.Start == _hover ? _s!.SectionRowHover : _s!.SectionRow);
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
        if ((opens || x.Arrow >= 0) && _type != EventType.Layout)
        {
            var r = GUILayoutUtility.GetLastRect();
            var e = Event.current;
            if (r.Contains(e.mousePosition))
            {
                if (_type == EventType.Repaint) _hoverNext = x.Start;
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    if (!opens) _toggle = x.Arrow;
                    else if (_structure is { } st && x.Section < st.Sections.Count) Open(new PagePath(st.Sections[x.Section].Position, st.Sections[x.Section].Title));
                    e.Use();
                }
            }
        }
        if (x.Bottom) GUILayout.Label(GUIContent.none, s.RowEnd);
    }

    // The header's on/off toggle as Celestine's switch, its text as the row's title. The value is the mod's incoming
    // one, not the plan's (last Layout's), so the switch doesn't blink back for a frame after a click.
    void Switch(int t)
    {
        var s = _s!;
        var it = PageSession.Current.Incoming(t);
        var on = it.Value == "1";
        var now = GUILayout.Toggle(on, GUIContent.none, s.Switch);
        if (it.Text.Length > 0) GUILayout.Label(it.Text, s.Name, GUILayout.ExpandWidth(false), GUILayout.Height(s.ControlH));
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
        }
        GUILayout.Label(open ? "▾" : "▸", _s!.Fold);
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
