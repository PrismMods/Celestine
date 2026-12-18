using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Celestine;

/// <summary>A top-level section of a mod page. Indices into the record: Start..HeaderEnd is the header, HeaderEnd..End the body (both end-exclusive). Arrow/Toggle are -1 if absent.</summary>
internal sealed record Section(int Position, string Title, int Start, int HeaderEnd, int End, int Arrow, int Toggle);

/// <summary>A mod's colour editor: R, G, B (and A) slider indices, their number boxes, the hex field (-1 if none). Max is the sliders' range top (1 or 255; 0 with no sliders).</summary>
internal sealed record ColorRun(int[] Sliders, int[] Boxes, int Hex, float Max, bool Alpha, int Title = -1);

/// <summary>
/// A section's identity: its position among its siblings plus its title, both of which must match, under its parent
/// section (null: a top-level section). JRP's 상태창 › 진행도 표시 is two deep.
/// </summary>
internal sealed record PagePath(int Position, string Title, PagePath? Parent = null)
{
    public int Depth => Parent == null ? 1 : Parent.Depth + 1;
}

/// <summary>Sections, colour runs and fallback read from a page record, and the per-item plan for a page. Pure.</summary>
internal sealed class PageStructure
{
    static readonly string[] ArrowGlyphs = { "▶", "◢", "▼", "►", "▸", "▾" };
    static readonly Regex HexValue = new("^#?[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$");
    static readonly PageDecision Show = new(PageAct.Show), Hide = new(PageAct.Hide),
        Closed = new(PageAct.ForceBool, "0"), Open = new(PageAct.ForceBool, "1");

    public bool Fallback { get; }
    public IReadOnlyList<Section> Sections { get; }
    public IReadOnlyList<ColorRun> Colors { get; }
    /// <summary>Arrows of top-level headers that are not sections: hidden on the root but never forced.</summary>
    public IReadOnlyList<int> StrayArrows { get; }

    /// <summary>The indent Spaces of one-row settings, dropped so the row sits level with its toggle.</summary>
    public IReadOnlyList<int> Lifted { get; private init; } = Array.Empty<int>();

    readonly IReadOnlyList<PageItem> _items;

    PageStructure(IReadOnlyList<PageItem> items, bool fallback, List<Section> sections, List<ColorRun> colors, List<int> strayArrows)
    {
        _items = items; Fallback = fallback; Sections = sections; Colors = colors; StrayArrows = strayArrows;
    }

    public static PageStructure Read(IReadOnlyList<PageItem> items)
    {
        var stray = new List<int>();
        bool fixedRect = false;
        foreach (var it in items) fixedRect |= it.Kind == PageControl.FixedRect;
        var lifted = new List<int>();
        var sections = Level(items, 0, items.Count, stray, lifted);
        // Header rows without sections (AdofaiTweaks with every tweak off) still make a root of rows; only a page
        // with neither (JALib) is drawn as the mod draws it.
        return new PageStructure(items, fixedRect || sections.Count == 0 && stray.Count == 0, sections, ReadColors(items), stray) { Lifted = lifted };
    }

    /// <summary>The sections among items <paramref name="from"/>..<paramref name="to"/>, one level of one group, walked a unit at a time: a whole group, or a single item.</summary>
    static List<Section> Level(IReadOnlyList<PageItem> items, int from, int to, List<int> stray, List<int>? lifted = null)
    {
        var sections = new List<Section>();
        for (int i = from; i < to;)
        {
            var it = items[i];
            int next = IsBegin(it.Kind) ? Close(items, i) + 1 : i + 1;
            int arrow = -1, toggle = -1;
            string? title = null;
            if (it.Kind == PageControl.BeginHorizontal) Header(items, i, next, out arrow, out toggle, out title);
            else if (it.Kind == PageControl.Toggle && it.Text.Length > 0) { toggle = i; title = it.Text; }

            int bodyEnd = title != null && next < to && IsBody(items, next, it.Depth) ? Close(items, next) + 1 : next;
            // A toggle's settings of one row are no page of their own: the row is the toggle's sibling, the mod's indent
            // and the gap after dropped (BetterCalibration's 소수점 입력 오프셋, beside its ▶, and the decimal 입력 오프셋 it
            // swaps in). None at all are none (JALib's empty block for 보정 팝업, held open). A foldout without a switch
            // (보정 노래 설정) still opens a page.
            bool small = bodyEnd > next && (arrow < 0 || items[arrow].Text.Length == 0 || toggle >= 0) && OneRow(items, next + 3, Close(items, next + 2));
            if (small)
            {
                lifted?.Add(next + 1);
                if (bodyEnd < to && items[bodyEnd].Kind == PageControl.Space && items[bodyEnd].Depth == it.Depth) lifted?.Add(bodyEnd);
            }
            bool body = bodyEnd > next && !small;
            // A glyph arrow is a section even when collapsed (its switch's, held open on the root, shows what it holds next
            // pass); an empty-text arrow or a bare toggle needs a body.
            bool section = title != null && (body || !small && arrow >= 0 && items[arrow].Text.Length > 0);
            if (!section)
            {
                if (arrow >= 0) stray.Add(arrow);
                i = next;
                continue;
            }
            int end = bodyEnd;
            if (body && end < to && items[end].Kind == PageControl.Space && items[end].Depth == it.Depth) end++;
            sections.Add(new Section(sections.Count, title!, i, next, end, arrow, toggle));
            i = end;
        }
        return sections;
    }

    /// <summary>
    /// The sections nested in <paramref name="s"/>'s body: each bare titled Toggle in it (JRP's 상태창 › 진행도 표시), with
    /// what follows it up to the next as its settings, drawn by the mod only while it is on. Every such toggle is one,
    /// settings or not, so a position holds while others are switched. Foldouts (진행도 색) are not: they unfold in place.
    /// A horizontal group that starts with such a toggle is one too, the group its header and all it has (AdofaiTweaks'
    /// VFX 필터 끄기 with its 비활성화 제외 필터들 button; BetterCalibration's 최소 보정값 and its field: no page of one
    /// field, nor 보정 노래 반복횟수 below it taken in). What follows a toggle that is off is not its settings either
    /// (AdofaiTweaks' tile-count slider after 화면 흔들림 끄기): it stays on the page.
    /// </summary>
    /// <summary>Titles of nested toggles whose rows were seen while they were off: not their settings. ModPage keeps one set across records.</summary>
    public HashSet<string> Loose { get; set; } = new();
    /// <summary>
    /// Titles of nested toggles seen off with nothing after them: what follows them while on is their settings, a page.
    /// A toggle not seen off yet has none: a record alone can't tell its settings (JRP's 진행도 표시) from the page's own
    /// rows after it (JRP's 키 제한 키 자동 설정 and the 키뷰어 스타일 rows), so they stay as the mod lays them out.
    /// </summary>
    public HashSet<string> Gated { get; set; } = new();
    /// <summary>Titles of nested toggles seen on with a page of settings: while off, they open a page still (the switch alone).</summary>
    public HashSet<string> Owns { get; set; } = new();

    bool HasRows(int from, int to)
    {
        for (int i = from; i < to; i++) if (_items[i].Kind != PageControl.Space) return true;
        return false;
    }

    public IReadOnlyList<Section> Inside(Section s)
    {
        int b = s.HeaderEnd;
        if (b >= s.End || !IsBody(_items, b, _items[s.Start].Depth)) return Array.Empty<Section>();
        var r = new List<Section>();
        int to = Close(_items, b + 2), start = -1, toggle = -1, header = -1, gap = -1;
        void Add(int end)
        {
            if (start < 0) return;
            // Rows a toggle that is off still has are drawn whatever it is: the page's own, then and once it is on too
            // (JRP's 키 제한 키 자동 설정 and the 키뷰어 스타일 rows under it).
            bool off = _items[toggle].Value == "0";
            var title = _items[toggle].Text;
            if (off) (HasRows(header, end) ? Loose : Gated).Add(title);
            if (off || !Gated.Contains(title) || Loose.Contains(title) || toggle != start || OneRow(_items, header, end)) end = header;
            else if (HasRows(header, end)) Owns.Add(title);
            r.Add(new Section(r.Count, _items[toggle].Text, start, header, end, -1, toggle));
        }
        bool Titled(int i) => i < _items.Count && _items[i].Kind == PageControl.Toggle && !IsArrowText(_items[i].Text);
        for (int i = b + 3; i < to;)
        {
            var it = _items[i];
            if (Titled(i)) { Add(i); start = toggle = i; header = i + 1; gap = -1; }
            else if (start >= 0 && gap < 0 && it.Kind == PageControl.Space && it.Depth == _items[toggle].Depth && float.TryParse(it.Value, out var g) && g > 0) gap = i;
            else if (it.Kind == PageControl.BeginHorizontal && FirstChild(i) is var f && Titled(f))
            {
                Add(i); start = i; toggle = f; header = Close(_items, i) + 1;
            }
            i = IsBegin(it.Kind) ? Close(_items, i) + 1 : i + 1;
        }
        // The last toggle's settings end at the mod's gap: what follows is the page's own (JRP's Total, Kps 표시 holds its
        // 크기, not the 키 변경 foldouts after). Between toggles a gap parts settings (진행도 표시's) and stays in.
        Add(gap >= 0 ? gap : to);
        return r;
    }

    // A group's first child that is not a Space.
    int FirstChild(int begin)
    {
        int i = begin + 1;
        while (i < _items.Count && _items[i].Kind == PageControl.Space && _items[i].Depth == _items[begin].Depth + 1) i++;
        return i;
    }

    /// <summary>A section with settings to open: anything but Spaces after its header.</summary>
    public bool HasBody(Section s) => HasRows(s.HeaderEnd, s.End) || s.Toggle >= 0 && _items[s.Toggle].Value == "0" && Owns.Contains(_items[s.Toggle].Text);

    /// <summary>The sections <paramref name="p"/> names, top-level first: as far as they resolve (shorter than <see cref="PagePath.Depth"/> when a level is gone or not recorded open).</summary>
    public IReadOnlyList<Section> Chain(PagePath? p)
    {
        if (p == null) return Array.Empty<Section>();
        var up = Chain(p.Parent);
        if (up.Count < p.Depth - 1) return up;
        var level = up.Count == 0 ? Sections : Inside(up[up.Count - 1]);
        if (p.Position < 0 || p.Position >= level.Count || level[p.Position].Title != p.Title) return up;
        return up.Append(level[p.Position]).ToList();
    }

    public Section? Find(PagePath p) => Chain(p) is var c && c.Count == p.Depth ? c[c.Count - 1] : null;

    /// <summary>
    /// One decision per item. Root (null or unknown path): glyph arrows closed, bodies hidden. Section page: its glyph
    /// arrow open, everything outside it hidden but the groups of the sections it is nested in, whose arrows are
    /// forced open; the sections nested in it closed like the root's. Empty-text arrows are hidden.
    /// </summary>
    public IReadOnlyList<PageDecision> Plan(IReadOnlyList<PageItem> items, PagePath? path)
    {
        var d = new PageDecision[items.Count];
        Array.Fill(d, Show);
        if (Fallback) return d;
        var chain = Chain(path);
        if (path == null || chain.Count < path.Depth) { List(items, d, Sections, StrayArrows); return d; }

        var s = chain[chain.Count - 1];
        for (int i = 0; i < d.Length; i++) if (i < s.Start || i >= s.End) d[i] = Hide;
        for (int k = 0; k < chain.Count - 1; k++)
        {
            var a = chain[k];
            if (IsGlyph(items, a.Arrow)) d[a.Arrow] = Open;
            int b = a.HeaderEnd;
            if (!IsBody(items, b, items[a.Start].Depth)) continue; // its body: BeginHorizontal, Space (the indent, left hidden), the group around s
            foreach (var g in new[] { b, Close(items, b), b + 2, Close(items, b + 2) }) d[g] = Show;
        }
        if (s.Arrow >= 0 && s.Arrow < d.Length) d[s.Arrow] = IsGlyph(items, s.Arrow) ? Open : Hide;
        if (IsBody(items, s.HeaderEnd, items[s.Start].Depth)) d[s.HeaderEnd + 1] = Hide; // the body's indent: the header is no row to hang under
        List(items, d, Inside(s), Array.Empty<int>());
        return d;
    }

    // A list of sections as rows: glyph arrows closed, bodies and empty arrows hidden.
    static void List(IReadOnlyList<PageItem> items, PageDecision[] d, IReadOnlyList<Section> sections, IReadOnlyList<int> stray)
    {
        // A header's arrow or checkbox that opens nothing here is held open, hidden, while its switch is on: JALib draws a
        // feature's settings only while it is (BetterCalibration's 소수점 입력 오프셋 hid its 입력 오프셋 row), and its one
        // row shows under the switch. Off, a glyph arrow is closed (or 소수점 입력 오프셋 kept its decimal row under the
        // whole one); an empty checkbox (AdofaiTweaks' tweaks) stays as the mod has it.
        foreach (var a in stray) if (a < d.Length) d[a] = SwitchOn(items, a) ? Open : IsGlyph(items, a) ? Closed : Hide;
        foreach (var x in sections)
        {
            for (int i = x.HeaderEnd; i < x.End && i < d.Length; i++) d[i] = Hide;
            // A foldout beside a switch that is on is held open, hidden like its body, so the record shows what it holds
            // (one row: no section, see Level). A foldout alone stays closed.
            if (x.Arrow >= 0 && x.Arrow < d.Length) d[x.Arrow] = !IsGlyph(items, x.Arrow) ? Hide : x.Toggle >= 0 && items[x.Toggle].Value == "1" ? Open : Closed;
        }
    }

    // The titled toggle after arrow a in its group is on.
    static bool SwitchOn(IReadOnlyList<PageItem> items, int a)
    {
        for (int j = a + 1; j < items.Count && items[j].Depth >= items[a].Depth; j++)
            if (items[j].Depth == items[a].Depth && items[j].Kind == PageControl.Toggle && items[j].Text.Length > 0) return items[j].Value == "1";
        return false;
    }

    static bool IsBegin(PageControl k) => k is PageControl.BeginHorizontal or PageControl.BeginVertical;

    /// <summary>Index of the End matching the Begin at <paramref name="b"/>; the last item if the record ends with it still open.</summary>
    internal static int Close(IReadOnlyList<PageItem> items, int b)
    {
        int depth = items[b].Depth;
        for (int i = b + 1; i < items.Count; i++)
            if (items[i].Depth == depth && items[i].Kind is PageControl.EndHorizontal or PageControl.EndVertical) return i;
        return items.Count - 1;
    }

    /// <summary>
    /// A header group: its first non-Space child is an arrow Toggle (glyph or empty text), followed by a titled Toggle,
    /// Label or Button. An empty-text arrow counts only before a Toggle title (AdofaiTweaks, JRP's 판정 타이밍 범위): before
    /// a Label or Button it is the mod's own checkbox (<c>[Toggle ""][Label "Enable X"]</c>), not a header.
    /// </summary>
    internal static void Header(IReadOnlyList<PageItem> items, int b, int end, out int arrow, out int toggle, out string? title)
    {
        arrow = -1; toggle = -1; title = null;
        int child = items[b].Depth + 1, t = -1;
        for (int i = b + 1; i < end; i++)
        {
            var c = items[i];
            if (c.Depth != child || c.Kind == PageControl.Space) continue;
            if (arrow < 0)
            {
                if (c.Kind != PageControl.Toggle || !IsArrowText(c.Text)) return;
                arrow = i;
                continue;
            }
            if (c.Kind == PageControl.Toggle && toggle < 0) toggle = i;
            if (t < 0 && c.Text.Length > 0 && c.Kind is PageControl.Toggle or PageControl.Label or PageControl.Button) t = i;
        }
        if (t < 0 || items[arrow].Text.Length == 0 && items[t].Kind != PageControl.Toggle) { arrow = -1; toggle = -1; }
        else title = items[t].Text;
    }

    /// <summary>A glyph arrow; only these are forced open or closed. An empty-text one is hidden (it keeps the mod's state).</summary>
    internal static bool IsGlyph(IReadOnlyList<PageItem> items, int arrow) => arrow >= 0 && arrow < items.Count && items[arrow].Text.Length > 0;

    internal static bool IsArrowText(string t) => t.Length == 0 || Array.IndexOf(ArrowGlyphs, t) >= 0;

    /// <summary>An indented body: a BeginHorizontal at <paramref name="depth"/> whose first child is Space(n &gt; 0) followed by a group.</summary>
    /// <summary>Items <paramref name="from"/>..<paramref name="to"/>, Spaces aside, are at most one control or one row of them (a horizontal group with no group inside).</summary>
    internal static bool OneRow(IReadOnlyList<PageItem> items, int from, int to)
    {
        int units = 0;
        for (int i = from; i < to;)
        {
            var k = items[i].Kind;
            int next = IsBegin(k) ? Close(items, i) + 1 : i + 1;
            if (k != PageControl.Space)
            {
                if (++units > 1) return false;
                if (IsBegin(k) && (k != PageControl.BeginHorizontal || Enumerable.Range(i + 1, next - i - 2).Any(j => IsBegin(items[j].Kind)))) return false;
            }
            i = next;
        }
        return true;
    }

    static bool IsBody(IReadOnlyList<PageItem> items, int i, int depth) =>
        i + 2 < items.Count && items[i].Kind == PageControl.BeginHorizontal && items[i].Depth == depth
        && items[i + 1].Kind == PageControl.Space && items[i + 1].Depth == depth + 1
        && float.TryParse(items[i + 1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) && px > 0
        && IsBegin(items[i + 2].Kind) && items[i + 2].Depth == depth + 1;

    // One colour channel of a row: a horizontal group led by an R/G/B/A label holding one slider (Ch = the channel), or by
    // a "…Hex" label holding a text field (Ch = 'H'). A row may hold several, side by side, each led by its own label
    // (AdofaiTweaks' key viewer: "R: ─── 255   R: ─── 255", the pressed and released keys' colours): Col counts them.
    // Next is the first non-Space index after the group, so rows that follow each other have Next == the next one's Begin.
    readonly record struct Row(int Begin, int Next, char Ch, int Slider, int Box, int Field, int Col, int Cols);

    static List<ColorRun> ReadColors(IReadOnlyList<PageItem> items)
    {
        var rows = new List<Row>();
        for (int i = 0; i < items.Count; i++)
            if (items[i].Kind == PageControl.BeginHorizontal) rows.AddRange(ReadRow(items, i));

        int At(int begin, int col, char ch) => rows.FindIndex(x => x.Begin == begin && x.Col == col && x.Ch == ch);
        var found = new List<(int At, int Col, ColorRun Run)>();
        var used = new bool[rows.Count];
        for (int k = 0; k < rows.Count; k++)
        {
            if (rows[k].Ch != 'R') continue;
            int col = rows[k].Col;
            var chain = new List<int> { k };
            foreach (var ch in "GB")
                if (At(rows[chain[chain.Count - 1]].Next, col, ch) is var j and >= 0) chain.Add(j);
            if (chain.Count < 3) continue;
            if (At(rows[chain[2]].Next, col, 'A') is var a and >= 0) chain.Add(a);
            float max = items[rows[k].Slider].Max;
            if (max != 1 && max != 255 || !chain.TrueForAll(j => items[rows[j].Slider].Min == 0 && items[rows[j].Slider].Max == max)) continue;

            int hex = rows.FindIndex(x => x.Ch == 'H' && x.Col == col && x.Next == rows[k].Begin);
            if (hex < 0) hex = At(rows[chain[chain.Count - 1]].Next, col, 'H');
            if (hex >= 0) used[hex] = true;
            var boxes = chain.Where(j => rows[j].Box >= 0).Select(j => rows[j].Box).ToArray();
            int title = rows[k].Cols > 1 ? Title(items, Math.Min(rows[k].Begin, hex >= 0 ? rows[hex].Begin : int.MaxValue), rows[k].Cols, col) : -1;
            found.Add((rows[k].Begin, col, new ColorRun(chain.Select(j => rows[j].Slider).ToArray(), boxes, hex >= 0 ? rows[hex].Field : -1, max, chain.Count == 4, title)));
        }
        for (int k = 0; k < rows.Count; k++)
        {
            if (used[k] || rows[k].Ch != 'H') continue;
            var v = items[rows[k].Field].Value;
            if (!HexValue.IsMatch(v)) continue;
            found.Add((rows[k].Begin, rows[k].Col, new ColorRun(Array.Empty<int>(), Array.Empty<int>(), rows[k].Field, 0, v.TrimStart(new[] { '#' }).Length == 8)));
        }
        return found.OrderBy(f => f.At).ThenBy(f => f.Col).Select(f => f.Run).ToList();
    }

    // Side-by-side colours' titles: the row of labels just before them, one per column ("누른 키의 테두리 색상:",
    // "뗀 키의 테두리 색상:"), across any groups that open between; -1 if there is none.
    static int Title(IReadOnlyList<PageItem> items, int begin, int cols, int col)
    {
        for (int j = begin - 1; j >= 0 && begin - j < 8; j--)
        {
            var k = items[j].Kind;
            if (k == PageControl.Space || IsBegin(k)) continue;
            if (k != PageControl.EndHorizontal) return -1;
            int b = j - 1;
            while (b >= 0 && !(items[b].Kind == PageControl.BeginHorizontal && items[b].Depth == items[j].Depth)) b--;
            if (b < 0) return -1;
            var labels = Enumerable.Range(b + 1, j - b - 1).Where(i => items[i].Depth == items[b].Depth + 1 && items[i].Kind != PageControl.Space).ToList();
            return labels.Count == cols && labels.TrueForAll(i => items[i].Kind == PageControl.Label) ? labels[col] : -1;
        }
        return -1;
    }

    static bool Channel(string text, out char ch)
    {
        var name = text.Trim().TrimEnd(new[] { ':' }).Trim();
        ch = name.Length == 1 && "RGBA".IndexOf(char.ToUpperInvariant(name[0])) >= 0 ? char.ToUpperInvariant(name[0])
            : name.EndsWith("Hex", StringComparison.OrdinalIgnoreCase) ? 'H' : '\0';
        return ch != '\0';
    }

    // The row's channels, one per label that names one; none unless every part of it is one.
    static IEnumerable<Row> ReadRow(IReadOnlyList<PageItem> items, int b)
    {
        int end = Close(items, b), child = items[b].Depth + 1;
        var parts = new List<(int Label, char Ch, int Slider, int Sliders, int Box)>();
        for (int i = b + 1; i < end; i++)
        {
            var c = items[i];
            if (c.Depth != child || c.Kind == PageControl.Space) continue;
            if (c.Kind == PageControl.Label && (parts.Count == 0 || Channel(c.Text, out _)))
            {
                Channel(c.Text, out var ch);
                parts.Add((i, ch, -1, 0, -1));
            }
            else if (parts.Count == 0) return Array.Empty<Row>();
            else if (c.Kind == PageControl.Slider) { var p = parts[^1]; parts[^1] = p with { Slider = i, Sliders = p.Sliders + 1 }; }
            else if (c.Kind == PageControl.TextField && parts[^1].Box < 0) parts[^1] = parts[^1] with { Box = i };
        }
        int next = end + 1;
        while (next < items.Count && items[next].Kind == PageControl.Space) next++;
        var rows = new List<Row>();
        foreach (var p in parts)
        {
            if (p.Ch is 'R' or 'G' or 'B' or 'A' && p.Sliders == 1) rows.Add(new Row(b, next, p.Ch, p.Slider, p.Box, -1, rows.Count, parts.Count));
            else if (p.Ch == 'H' && p.Sliders == 0 && p.Box >= 0) rows.Add(new Row(b, next, 'H', -1, -1, p.Box, rows.Count, parts.Count));
            else return Array.Empty<Row>();
        }
        return rows;
    }
}
