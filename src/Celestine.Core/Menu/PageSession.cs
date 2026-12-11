using System;
using System.Collections.Generic;
using System.Globalization;

namespace Celestine;

internal enum PageAct { Show, Hide, ForceBool, Override }

internal readonly record struct PageDecision(PageAct Act, string Value = "");

/// <summary>
/// One mod-GUI frame: records every control drawn and applies decisions planned from the previous frame.
/// Pure; the hooks feed it. An item that differs from the plan hides itself and the rest of the frame.
/// </summary>
internal sealed class PageSession
{
    public static readonly PageSession Current = new();

    internal PageSession() { }

    /// <summary>
    /// Called with the item's index while active, after it is recorded and before its decision is read (so a change to
    /// the decision list there applies to it). The session is inactive during the call, so IMGUI drawn there
    /// (Celestine's own rows) is neither recorded nor decided.
    /// </summary>
    public Action<int>? BeforeItem { get; set; }
    public bool Active { get; private set; }
    /// <summary>The innermost open group was hidden. The hooks then skip the layout calls they don't record (FlexibleSpace, Box, scroll views).</summary>
    public bool InHiddenGroup => Active && _groups.Count > 0 && _groups[^1].Hidden;
    /// <summary>This frame left the plan: every item from there on is hidden.</summary>
    public bool Mismatch => _mismatch;
    /// <summary>Called by the hooks once a recorded item's IMGUI call has run (or been skipped), with its index; inactive like <see cref="BeforeItem"/>.</summary>
    public Action<int>? AfterItem { get; set; }
    /// <summary>The number of groups open in the mod's draw.</summary>
    public int Depth => _groups.Count;
    /// <summary>The innermost open group is a horizontal one.</summary>
    public bool InRow => _groups.Count > 0 && _groups[_groups.Count - 1].Horizontal;
    /// <summary>The mod's scroll views open now, and its outermost ones begun this pass (the hooks count both).</summary>
    public int Scrolls { get; set; }
    public int ScrollViews { get; set; }
    /// <summary>
    /// The height the mod's first outermost scroll view grows to if its own fixed Height is less (0: none; set by
    /// <see cref="ModPage"/> on a section page), and that view's height as this Repaint drew it (the hooks measure it).
    /// </summary>
    public float ScrollTarget { get; set; }
    public float ScrollHeight { get; set; }

    readonly List<PageItem> _items = new();
    // Open groups: whether horizontal, the Space pixels drawn in it so far, and whether its Begin was hidden.
    readonly List<(bool Horizontal, float Space, bool Hidden)> _groups = new();
    IReadOnlyList<PageItem>? _planned;
    IReadOnlyList<PageDecision>? _decisions;
    bool _mismatch;

    /// <summary>Item <paramref name="i"/> as the mod drew it this pass (recorded before <see cref="BeforeItem"/> runs for it): its current value, where the plan's is the last Layout's.</summary>
    public PageItem Incoming(int i) => _items[i];

    public void Begin(IReadOnlyList<PageItem>? planned, IReadOnlyList<PageDecision>? decisions)
    {
        _items.Clear(); _groups.Clear();
        _planned = planned; _decisions = decisions; _mismatch = false;
        Scrolls = 0; ScrollViews = 0; ScrollTarget = 0;
        Active = true;
    }

    public PageDecision Next(PageItem incoming)
    {
        if (!Active) return new PageDecision(PageAct.Show);
        int index = _items.Count;
        bool isEnd = incoming.Kind is PageControl.EndHorizontal or PageControl.EndVertical;
        bool isBegin = incoming.Kind is PageControl.BeginHorizontal or PageControl.BeginVertical;

        (bool Horizontal, float Space, bool Hidden)? closing = null;
        if (isEnd && _groups.Count > 0)
        {
            closing = _groups[^1];
            _groups.RemoveAt(_groups.Count - 1);
        }

        float indent = 0;
        foreach (var g in _groups) if (g.Horizontal) indent += g.Space;
        _items.Add(incoming with { Depth = _groups.Count, Indent = indent });

        // ponytail: an item past the end of a non-null plan counts as a mismatch too.
        if (_planned != null && (index >= _planned.Count || _planned[index].Kind != incoming.Kind || !SameText(_planned[index], incoming)))
            _mismatch = true;

        // Before the decision is read, so the callback may still change this item's decision for this pass.
        if (BeforeItem != null)
        {
            Active = false;
            try { BeforeItem(index); }
            finally { Active = true; }
        }

        PageDecision d;
        if (closing is { } c) d = new PageDecision(c.Hidden ? PageAct.Hide : PageAct.Show);
        else if (_mismatch) d = new PageDecision(PageAct.Hide);
        else d = _decisions != null && index < _decisions.Count ? _decisions[index] : new PageDecision(PageAct.Show);
        // Inside a hidden group everything hides: a shown control there would lay out in the enclosing group.
        if (d.Act == PageAct.Show && InHiddenGroup) d = new PageDecision(PageAct.Hide);

        // Any act but Show skips the original Begin, so its End must be skipped too.
        if (isBegin) _groups.Add((incoming.Kind == PageControl.BeginHorizontal, 0f, d.Act != PageAct.Show));
        else if (incoming.Kind == PageControl.Space && _groups.Count > 0 && _groups[^1].Horizontal && float.TryParse(incoming.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var px))
        {
            var top = _groups[^1];
            _groups[^1] = (top.Horizontal, top.Space + px, top.Hidden);
        }

        return d;
    }

    /// <summary>The hooks' postfix for every recorded control: runs <see cref="AfterItem"/> for the item just drawn.</summary>
    public void After()
    {
        if (!Active || AfterItem == null || _items.Count == 0) return;
        Active = false;
        try { AfterItem(_items.Count - 1); }
        finally { Active = true; }
    }

    // An arrow's text follows its state (▶/◢, empty while an AdofaiTweaks tweak is off): any two arrow texts match. A
    // label's text may change from frame to frame (JRP's live previews, a value beside a slider being dragged); no
    // decision depends on it.
    static bool SameText(PageItem planned, PageItem incoming) =>
        planned.Text == incoming.Text || incoming.Kind == PageControl.Label
        || incoming.Kind == PageControl.Toggle && PageStructure.IsArrowText(planned.Text) && PageStructure.IsArrowText(incoming.Text);

    public IReadOnlyList<PageItem> End()
    {
        var r = Active ? _items.ToArray() : Array.Empty<PageItem>();
        _items.Clear(); _groups.Clear();
        Active = false;
        return r;
    }
}
