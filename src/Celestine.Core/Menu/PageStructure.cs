using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Celestine;

/// <summary>A top-level section of a mod page. Indices into the record: Start..HeaderEnd is the header, HeaderEnd..End the body (both end-exclusive). Arrow/Toggle are -1 if absent.</summary>
internal sealed record Section(int Position, string Title, int Start, int HeaderEnd, int End, int Arrow, int Toggle);

/// <summary>A mod's colour editor: R, G, B (and A) slider indices, their number boxes, the hex field (-1 if none). Max is the sliders' range top (1 or 255; 0 with no sliders).</summary>
internal sealed record ColorRun(int[] Sliders, int[] Boxes, int Hex, float Max, bool Alpha);

/// <summary>A section's identity: its position among the page's sections plus its title. Both must match.</summary>
internal readonly record struct PagePath(int Position, string Title);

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

    PageStructure(bool fallback, List<Section> sections, List<ColorRun> colors, List<int> strayArrows)
    {
        Fallback = fallback; Sections = sections; Colors = colors; StrayArrows = strayArrows;
    }

    public static PageStructure Read(IReadOnlyList<PageItem> items)
    {
        var sections = new List<Section>();
        var stray = new List<int>();
        bool fixedRect = false;
        foreach (var it in items) fixedRect |= it.Kind == PageControl.FixedRect;

        // Walk the top level (Depth 0) one unit at a time: a whole group, or a single item.
        for (int i = 0; i < items.Count;)
        {
            var it = items[i];
            int next = IsBegin(it.Kind) ? Close(items, i) + 1 : i + 1;
            int arrow = -1, toggle = -1;
            string? title = null;
            if (it.Kind == PageControl.BeginHorizontal) Header(items, i, next, out arrow, out toggle, out title);
            else if (it.Kind == PageControl.Toggle && it.Text.Length > 0) { toggle = i; title = it.Text; }

            int bodyEnd = title != null && IsBody(items, next) ? Close(items, next) + 1 : next;
            bool body = bodyEnd > next;
            // A glyph arrow is a section even when collapsed; an empty-text arrow or a bare toggle needs a body.
            bool section = title != null && (body || arrow >= 0 && items[arrow].Text.Length > 0);
            if (!section)
            {
                if (arrow >= 0) stray.Add(arrow);
                i = next;
                continue;
            }
            int end = bodyEnd;
            if (body && end < items.Count && items[end].Kind == PageControl.Space && items[end].Depth == 0) end++;
            sections.Add(new Section(sections.Count, title!, i, next, end, arrow, toggle));
            i = end;
        }

        // Header rows without sections (AdofaiTweaks with every tweak off) still make a root of rows; only a page
        // with neither (JALib) is drawn as the mod draws it.
        return new PageStructure(fixedRect || sections.Count == 0 && stray.Count == 0, sections, ReadColors(items), stray);
    }

    public Section? Find(PagePath p) =>
        p.Position >= 0 && p.Position < Sections.Count && Sections[p.Position].Title == p.Title ? Sections[p.Position] : null;

    /// <summary>One decision per item. Root (null or unknown path): glyph arrows closed, bodies hidden. Section page: its glyph arrow open, everything outside it hidden. Empty-text arrows are hidden.</summary>
    public IReadOnlyList<PageDecision> Plan(IReadOnlyList<PageItem> items, PagePath? path)
    {
        var d = new PageDecision[items.Count];
        Array.Fill(d, Show);
        if (Fallback) return d;
        var s = path is { } p ? Find(p) : null;
        if (s == null)
        {
            foreach (var a in StrayArrows) if (a < d.Length) d[a] = Hide;
            for (int k = 0; k < Sections.Count; k++)
            {
                var x = Sections[k];
                for (int i = x.HeaderEnd; i < x.End && i < d.Length; i++) d[i] = Hide;
                if (x.Arrow >= 0 && x.Arrow < d.Length) d[x.Arrow] = IsGlyph(items, x.Arrow) ? Closed : Hide;
            }
        }
        else
        {
            for (int i = 0; i < d.Length; i++) if (i < s.Start || i >= s.End) d[i] = Hide;
            if (s.Arrow >= 0 && s.Arrow < d.Length) d[s.Arrow] = IsGlyph(items, s.Arrow) ? Open : Hide;
        }
        return d;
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

    /// <summary>An indented body: a top-level BeginHorizontal whose first child is Space(n &gt; 0) followed by a group.</summary>
    static bool IsBody(IReadOnlyList<PageItem> items, int i) =>
        i + 2 < items.Count && items[i].Kind == PageControl.BeginHorizontal && items[i].Depth == 0
        && items[i + 1].Kind == PageControl.Space && items[i + 1].Depth == 1
        && float.TryParse(items[i + 1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) && px > 0
        && IsBegin(items[i + 2].Kind) && items[i + 2].Depth == 1;

    // A horizontal group led by an R/G/B/A label holding one slider (Ch = the channel), or by a "…Hex" label holding a text field (Ch = 'H').
    // Next is the first non-Space index after the group, so rows that follow each other have rows[k].Next == rows[k + 1].Begin.
    readonly record struct Row(int Begin, int Next, char Ch, int Slider, int Box, int Field);

    static List<ColorRun> ReadColors(IReadOnlyList<PageItem> items)
    {
        var rows = new List<Row>();
        for (int i = 0; i < items.Count; i++)
            if (items[i].Kind == PageControl.BeginHorizontal && ReadRow(items, i) is { } r) rows.Add(r);

        var found = new List<(int At, ColorRun Run)>();
        var used = new bool[rows.Count];
        bool Follows(int k, char ch) => k + 1 < rows.Count && rows[k + 1].Ch == ch && rows[k].Next == rows[k + 1].Begin;
        for (int k = 0; k < rows.Count; k++)
        {
            if (rows[k].Ch != 'R' || !Follows(k, 'G') || !Follows(k + 1, 'B')) continue;
            int n = Follows(k + 2, 'A') ? 4 : 3;
            float max = items[rows[k].Slider].Max;
            if (max != 1 && max != 255) continue;
            bool range = true;
            for (int j = k; j < k + n; j++) range &= items[rows[j].Slider].Min == 0 && items[rows[j].Slider].Max == max;
            if (!range) continue;

            int hex = k > 0 && rows[k - 1].Ch == 'H' && rows[k - 1].Next == rows[k].Begin ? k - 1
                : Follows(k + n - 1, 'H') ? k + n : -1;
            var sliders = new int[n];
            var boxes = new List<int>();
            for (int j = 0; j < n; j++)
            {
                sliders[j] = rows[k + j].Slider;
                if (rows[k + j].Box >= 0) boxes.Add(rows[k + j].Box);
            }
            if (hex >= 0) used[hex] = true;
            found.Add((rows[k].Begin, new ColorRun(sliders, boxes.ToArray(), hex >= 0 ? rows[hex].Field : -1, max, n == 4)));
            k += n - 1;
        }
        for (int k = 0; k < rows.Count; k++)
        {
            if (used[k] || rows[k].Ch != 'H') continue;
            var v = items[rows[k].Field].Value;
            if (!HexValue.IsMatch(v)) continue;
            found.Add((rows[k].Begin, new ColorRun(Array.Empty<int>(), Array.Empty<int>(), rows[k].Field, 0, v.TrimStart('#').Length == 8)));
        }
        found.Sort((a, b) => a.At.CompareTo(b.At));
        return found.ConvertAll(f => f.Run);
    }

    static Row? ReadRow(IReadOnlyList<PageItem> items, int b)
    {
        int end = Close(items, b), child = items[b].Depth + 1;
        int label = -1, slider = -1, sliders = 0, box = -1;
        for (int i = b + 1; i < end; i++)
        {
            var c = items[i];
            if (c.Depth != child || c.Kind == PageControl.Space) continue;
            if (label < 0)
            {
                if (c.Kind != PageControl.Label) return null;
                label = i;
            }
            else if (c.Kind == PageControl.Slider) { slider = i; sliders++; }
            else if (c.Kind == PageControl.TextField && box < 0) box = i;
        }
        if (label < 0) return null;
        int next = end + 1;
        while (next < items.Count && items[next].Kind == PageControl.Space) next++;
        var name = items[label].Text.Trim().TrimEnd(':').Trim();
        if (sliders == 1 && name.Length == 1 && "RGBA".IndexOf(char.ToUpperInvariant(name[0])) >= 0)
            return new Row(b, next, char.ToUpperInvariant(name[0]), slider, box, -1);
        if (sliders == 0 && box >= 0 && name.EndsWith("Hex", StringComparison.OrdinalIgnoreCase))
            return new Row(b, next, 'H', -1, -1, box);
        return null;
    }
}
