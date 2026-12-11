using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class PageSessionTests
{
    static PageItem I(PageControl k, string text = "", string value = "") => new(k, text, value, 0, 0, 0, 0);
    static PageItem T(string text) => I(PageControl.Toggle, text, "1");
    static readonly PageDecision Hide = new(PageAct.Hide);
    static readonly PageDecision Show = new(PageAct.Show);

    [Test]
    public void Record_FormatParse_RoundTrips()
    {
        var items = new List<PageItem>
        {
            new(PageControl.Label, "a\tb\nc\\d", "", 0, 0, 0, 0),
            new(PageControl.Slider, "Vol", "0.5", 2, 12.5f, 0, 1),
            new(PageControl.TextField, "Name", "x\ty", 1, 0, 0, 0),
        };
        Assert.That(PageRecord.Parse(PageRecord.Format(items)), Is.EqualTo(items));
    }

    [TestCase("jrp-root"), TestCase("jrp-bpm"), TestCase("jrp-color"),
     TestCase("at-root"), TestCase("at-hex"), TestCase("jalib")]
    public void Fixture_ParsesAndRoundTrips(string name)
    {
        var path = System.IO.Path.Combine(TestContext.CurrentContext.TestDirectory, "data", "pages", name + ".txt");
        var text = System.IO.File.ReadAllText(path);
        var items = PageRecord.Parse(text);
        Assert.That(items, Is.Not.Empty);
        Assert.That(items.Count, Is.EqualTo(text.Split('\n').Count(l => l.Length > 0)), "a malformed line was dropped");
        Assert.That(PageRecord.Parse(PageRecord.Format(items)), Is.EqualTo(items));
    }

    [Test]
    public void Inactive_ShowsAndRecordsNothing()
    {
        var s = new PageSession();
        Assert.That(s.Active, Is.False);
        Assert.That(s.Next(T("a")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.End(), Is.Empty);
    }

    [Test]
    public void NoPlan_ShowsAll()
    {
        var s = new PageSession();
        s.Begin(null, null);
        Assert.That(s.Next(T("a")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Next(T("b")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.End().Count, Is.EqualTo(2));
        Assert.That(s.Active, Is.False);
    }

    [Test]
    public void Decisions_AppliedByIndex()
    {
        var s = new PageSession();
        s.Begin(new[] { T("a"), T("b"), T("c") }, new[] { Show, Hide, new PageDecision(PageAct.ForceBool, "0") });
        Assert.That(s.Next(T("a")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Next(T("b")).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.Next(T("c")), Is.EqualTo(new PageDecision(PageAct.ForceBool, "0")));
    }

    [Test]
    public void Mismatch_HidesRestOfFrame()
    {
        var s = new PageSession();
        s.Begin(new[] { T("a"), T("b"), T("c") }, null);
        Assert.That(s.Next(T("a")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Next(T("X")).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.Next(T("c")).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.End().Select(i => i.Text), Is.EqualTo(new[] { "a", "X", "c" }));
    }

    [Test]
    public void BeforeItem_CalledWithIndex_OnlyWhenActive()
    {
        var s = new PageSession();
        var seen = new List<int>();
        s.BeforeItem = seen.Add;
        s.Next(T("x"));
        Assert.That(seen, Is.Empty);
        s.Begin(null, null);
        s.Next(T("a")); s.Next(T("b"));
        Assert.That(seen, Is.EqualTo(new[] { 0, 1 }));
    }

    [Test]
    public void Incoming_InBeforeItem_IsThisPassValue_NotThePlans()
    {
        var s = new PageSession();
        string? seen = null;
        s.BeforeItem = i => seen = s.Incoming(i).Value;
        s.Begin(new[] { I(PageControl.Toggle, "a", "0") }, new[] { Show });
        s.Next(I(PageControl.Toggle, "a", "1"));
        Assert.That(seen, Is.EqualTo("1"), "the mod's value this pass (the plan says 0)");
        s.End();
    }

    [Test]
    public void BeforeItem_DrawsUnrecorded()
    {
        var s = new PageSession();
        var plan = new[] { Hide, Show, Hide };
        s.Begin(null, plan);
        s.Next(I(PageControl.BeginHorizontal));
        // Celestine's own controls drawn in the callback: not recorded, not decided, not inside the hidden group.
        s.BeforeItem = _ =>
        {
            Assert.That(s.Active, Is.False);
            Assert.That(s.InHiddenGroup, Is.False);
            Assert.That(s.Next(T("ours")).Act, Is.EqualTo(PageAct.Show));
        };
        s.Next(T("a"));
        Assert.That(s.Active, Is.True);
        // A decision changed in the callback applies to the item it was called for.
        s.BeforeItem = i => plan[i] = new PageDecision(PageAct.ForceBool, "1");
        Assert.That(s.Next(T("b")), Is.EqualTo(new PageDecision(PageAct.ForceBool, "1")));
        Assert.That(s.End().Select(i => i.Text), Is.EqualTo(new[] { "", "a", "b" }));
    }

    [Test]
    public void BeforeItem_Throws_SessionStaysActive()
    {
        var s = new PageSession();
        s.Begin(null, null);
        s.BeforeItem = _ => throw new System.InvalidOperationException("draw failed");
        Assert.Throws<System.InvalidOperationException>(() => s.Next(T("a")));
        Assert.That(s.Active, Is.True);
        s.AfterItem = _ => throw new System.InvalidOperationException("draw failed");
        Assert.Throws<System.InvalidOperationException>(() => s.After());
        Assert.That(s.Active, Is.True);
        s.End();
    }

    [Test]
    public void AfterItem_CalledWithLastIndex_Inactive_DepthCountsGroups()
    {
        var s = new PageSession();
        var seen = new List<(int, bool, int)>();
        s.AfterItem = i => seen.Add((i, s.Active, s.Depth));
        s.After();
        s.Begin(null, null);
        s.Next(I(PageControl.BeginHorizontal)); s.After();
        s.Next(T("a")); s.After();
        s.Next(I(PageControl.EndHorizontal)); s.After();
        s.End();
        Assert.That(seen, Is.EqualTo(new[] { (0, false, 1), (1, false, 1), (2, false, 0) }));
    }

    [Test]
    public void ArrowTextChange_IsNoMismatch()
    {
        var s = new PageSession();
        s.Begin(new[] { T("▶"), T("BPM"), T(""), T("x") }, null);
        Assert.That(s.Next(T("◢")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Next(T("BPM")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Next(T("▾")).Act, Is.EqualTo(PageAct.Show), "an empty arrow (AdofaiTweaks, tweak off) turned to a glyph");
        Assert.That(s.Mismatch, Is.False);
        Assert.That(s.Next(T("y")).Act, Is.EqualTo(PageAct.Hide), "other texts still mismatch");
        s.End();

        s.Begin(new[] { I(PageControl.Button, "▶") }, null);
        s.Next(I(PageControl.Button, "◢"));
        Assert.That(s.Mismatch, Is.True, "only Toggles are arrows");
        s.End();
    }

    // JRP's 전체 색 설정 previews ("Progress: 60.9% -> 60.9%", colours that cycle) change every frame; a mismatch hid the
    // rest of the page in the passes where one had, so the page flickered.
    [Test]
    public void LabelTextChange_IsNoMismatch()
    {
        var s = new PageSession();
        s.Begin(new[] { I(PageControl.Label, "Progress: 60.9%"), I(PageControl.Button, "적용") }, null);
        Assert.That(s.Next(I(PageControl.Label, "Progress: 61.0%")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Next(I(PageControl.Button, "적용")).Act, Is.EqualTo(PageAct.Show));
        Assert.That(s.Mismatch, Is.False);
        s.End();

        s.Begin(new[] { I(PageControl.Label, "a") }, null);
        s.Next(I(PageControl.Button, "a"));
        Assert.That(s.Mismatch, Is.True, "a different control still mismatches");
        s.End();
    }

    [Test]
    public void HiddenBegin_HidesMatchingEnd()
    {
        var s = new PageSession();
        s.Begin(null, new[] { Hide });
        Assert.That(s.Next(I(PageControl.BeginHorizontal)).Act, Is.EqualTo(PageAct.Hide));
        s.Next(T("a"));
        Assert.That(s.Next(I(PageControl.EndHorizontal)).Act, Is.EqualTo(PageAct.Hide));
    }

    [Test]
    public void ShownBegin_KeepsMatchingEnd_EvenIfPlanHides()
    {
        var s = new PageSession();
        s.Begin(null, new[] { Show, Show, Hide });
        s.Next(I(PageControl.BeginVertical));
        s.Next(T("a"));
        Assert.That(s.Next(I(PageControl.EndVertical)).Act, Is.EqualTo(PageAct.Show));
    }

    [Test]
    public void HiddenGroup_HidesEverythingInside_AndSaysSo()
    {
        var s = new PageSession();
        s.Begin(null, new[] { Hide, Show, Show, Show, Show, Show });
        s.Next(I(PageControl.BeginVertical));
        Assert.That(s.InHiddenGroup, Is.True);
        Assert.That(s.Next(T("a")).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.Next(I(PageControl.BeginHorizontal)).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.Next(I(PageControl.EndHorizontal)).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.Next(I(PageControl.EndVertical)).Act, Is.EqualTo(PageAct.Hide));
        Assert.That(s.InHiddenGroup, Is.False);
        Assert.That(s.Next(T("b")).Act, Is.EqualTo(PageAct.Show));
    }

    [Test]
    public void ForcedBegin_HidesMatchingEnd()
    {
        var s = new PageSession();
        s.Begin(null, new[] { new PageDecision(PageAct.ForceBool, "1") });
        s.Next(I(PageControl.BeginHorizontal));
        Assert.That(s.Next(I(PageControl.EndHorizontal)).Act, Is.EqualTo(PageAct.Hide));
    }

    [Test]
    public void DepthAndIndent_Tracked()
    {
        var s = new PageSession();
        s.Begin(null, null);
        s.Next(I(PageControl.BeginHorizontal));
        s.Next(I(PageControl.Space, "", "24"));
        s.Next(T("a"));
        s.Next(I(PageControl.EndHorizontal));
        s.Next(T("b"));
        var r = s.End();
        Assert.That(r[2].Depth, Is.EqualTo(1));
        Assert.That(r[2].Indent, Is.EqualTo(24f));
        Assert.That(r[4].Depth, Is.EqualTo(0));
        Assert.That(r[4].Indent, Is.EqualTo(0f));
    }
}
