using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class PageStructureTests
{
    static List<PageItem> Load(string name) => PageRecord.Parse(System.IO.File.ReadAllText(
        System.IO.Path.Combine(TestContext.CurrentContext.TestDirectory, "data", "pages", name + ".txt")));

    static PageItem I(PageControl k, string text = "", string value = "", int depth = 0) => new(k, text, value, depth, 0, 0, 0);
    static readonly PageDecision Show = new(PageAct.Show);
    static readonly PageDecision Hide = new(PageAct.Hide);

    [Test]
    public void Jrp_Root_FindsSections()
    {
        var p = PageStructure.Read(Load("jrp-root"));
        Assert.That(p.Fallback, Is.False);
        Assert.That(p.Sections.Select(s => s.Title), Is.EqualTo(new[]
            { "폰트", "전체 색 설정", "상태창", "BPM", "콤보", "판정", "시도 횟수", "에셋 변경", "키뷰어" }));
        Assert.That(p.Sections.Select(s => s.Position), Is.EqualTo(Enumerable.Range(0, 9)));
        Assert.That(p.Sections[3], Is.EqualTo(new Section(3, "BPM", 20, 24, 24, 21, 22)));
        Assert.That(p.Sections[0], Is.EqualTo(new Section(0, "폰트", 6, 11, 11, 7, -1)), "a Button title, no switch");
        // The size slider (3), the empty-arrow 판정 타이밍 범위 row (32..35) and Credits (48) belong to no section.
        foreach (var i in new[] { 3, 33, 34, 48 })
            Assert.That(p.Sections.Any(s => s.Start <= i && i < s.End), Is.False, $"item {i}");
        Assert.That(p.Colors, Is.Empty);
    }

    [Test]
    public void Jrp_Bpm_BodyEndsAtNextTopLevel()
    {
        var p = PageStructure.Read(Load("jrp-bpm"));
        var bpm = p.Sections[3];
        Assert.That(bpm, Is.EqualTo(new Section(3, "BPM", 20, 24, 46, 21, 22)), "body 24..44 plus the top-level Space 45");
        Assert.That(p.Sections[4].Title, Is.EqualTo("콤보"));
        Assert.That(p.Sections[4].Start, Is.EqualTo(46));
        Assert.That(p.Sections, Has.Count.EqualTo(9), "the nested ▶ BPM 색 is not a page section");
    }

    [Test]
    public void At_TweakOn_IsSection_TweakOff_IsNot()
    {
        var p = PageStructure.Read(Load("at-root"));
        Assert.That(p.Fallback, Is.False);
        Assert.That(p.Sections, Is.EqualTo(new[] { new Section(0, "Planet Color", 58, 64, 73, 59, 60) }));
    }

    [Test]
    public void At_EveryTweakOff_IsRowsNotFallback()
    {
        var items = Load("at-off");
        var p = PageStructure.Read(items);
        Assert.That(p.Fallback, Is.False);
        Assert.That(p.Sections, Is.Empty);
        Assert.That(p.StrayArrows, Has.Count.EqualTo(10), "one header row per tweak");
        var d = p.Plan(items, null);
        Assert.That(p.StrayArrows.Select(a => d[a]), Is.All.EqualTo(Hide), "the mod's empty arrows are hidden");
    }

    [Test]
    public void Jrp_ColorRun_Found()
    {
        var p = PageStructure.Read(Load("jrp-color"));
        Assert.That(p.Sections[3].End, Is.EqualTo(104));
        Assert.That(p.Colors, Has.Count.EqualTo(1));
        var c = p.Colors[0];
        Assert.That(c.Sliders, Is.EqualTo(new[] { 62, 68, 74, 80 }));
        Assert.That(c.Boxes, Is.EqualTo(new[] { 63, 69, 75, 81 }));
        Assert.That(c.Hex, Is.EqualTo(57));
        Assert.That(c.Max, Is.EqualTo(1f));
        Assert.That(c.Alpha, Is.True);
    }

    [Test]
    public void At_ColorRuns_Found()
    {
        var p = PageStructure.Read(Load("at-hex"));
        Assert.That(p.Sections, Is.EqualTo(new[] { new Section(0, "Planet Color", 58, 64, 154, 59, 60) }));
        Assert.That(p.Colors, Has.Count.EqualTo(2));
        Assert.That(p.Colors[0].Sliders, Is.EqualTo(new[] { 79, 85, 91, 97 }));
        Assert.That(p.Colors[0].Hex, Is.EqualTo(104));
        Assert.That(p.Colors[1].Sliders, Is.EqualTo(new[] { 116, 122, 128, 134 }));
        Assert.That(p.Colors[1].Hex, Is.EqualTo(141));
        foreach (var c in p.Colors)
        {
            Assert.That(c.Boxes, Is.Empty);
            Assert.That(c.Max, Is.EqualTo(255f));
            Assert.That(c.Alpha, Is.True);
        }
    }

    [TestCase("Hex:", "#12AB34", true, false)]
    [TestCase("Body Hex", "12ab34ff", true, true)]
    [TestCase("Hex", "12AB3", false, false)]
    [TestCase("Name", "#12AB34", false, false)]
    public void LoneHex_IsColorRun(string label, string value, bool found, bool alpha)
    {
        var items = new List<PageItem>
        {
            I(PageControl.BeginHorizontal),
            I(PageControl.Label, label, depth: 1),
            I(PageControl.Space, "", "4", 1),
            I(PageControl.TextField, "", value, 1),
            I(PageControl.EndHorizontal),
        };
        var colors = PageStructure.Read(items).Colors;
        Assert.That(colors, Has.Count.EqualTo(found ? 1 : 0));
        if (!found) return;
        Assert.That(colors[0].Sliders, Is.Empty);
        Assert.That(colors[0].Boxes, Is.Empty);
        Assert.That(colors[0].Hex, Is.EqualTo(3));
        Assert.That(colors[0].Alpha, Is.EqualTo(alpha));
    }

    [Test]
    public void FixedRect_Fallback()
    {
        var items = Load("jrp-root");
        items.Add(I(PageControl.FixedRect));
        var p = PageStructure.Read(items);
        Assert.That(p.Fallback, Is.True);
        Assert.That(p.Plan(items, null), Is.All.EqualTo(Show), "a fallback page is drawn unplanned");
    }

    [Test]
    public void NoSections_Fallback()
    {
        var p = PageStructure.Read(Load("jalib"));
        Assert.That(p.Sections, Is.Empty);
        Assert.That(p.Fallback, Is.True);
        Assert.That(PageStructure.Read(new List<PageItem>()).Fallback, Is.True);
    }

    [Test]
    public void Find_TitleChanged_ReturnsNull()
    {
        var p = PageStructure.Read(Load("jrp-root"));
        Assert.That(p.Find(new PagePath(3, "BPM")), Is.SameAs(p.Sections[3]));
        Assert.That(p.Find(new PagePath(3, "Tempo")), Is.Null, "the language changed");
        Assert.That(p.Find(new PagePath(2, "BPM")), Is.Null, "the position changed");
        Assert.That(p.Find(new PagePath(9, "BPM")), Is.Null);
        Assert.That(p.Find(new PagePath(-1, "BPM")), Is.Null);
    }

    [Test]
    public void Plan_Root_HidesBodies_KeepsHeaders()
    {
        var items = Load("jrp-bpm");
        var d = PageStructure.Read(items).Plan(items, null);
        Assert.That(d, Has.Count.EqualTo(items.Count));
        var closed = new PageDecision(PageAct.ForceBool, "0");
        var arrows = new[] { 7, 12, 17, 21, 47, 51, 59, 63, 67 };
        for (int i = 0; i < items.Count; i++)
        {
            var want = arrows.Contains(i) ? closed
                : i == 55 ? Hide // the empty-text arrow of a header that is not a section
                : i >= 24 && i <= 45 ? Hide
                : Show;
            Assert.That(d[i], Is.EqualTo(want), $"item {i} {items[i].Kind} {items[i].Text}");
        }
    }

    [Test]
    public void Plan_Section_HidesOutside_ForcesArrowOpen()
    {
        var items = Load("jrp-bpm");
        var p = PageStructure.Read(items);
        var d = p.Plan(items, new PagePath(3, "BPM"));
        Assert.That(d, Has.Count.EqualTo(items.Count));
        for (int i = 0; i < items.Count; i++)
        {
            var want = i == 21 ? new PageDecision(PageAct.ForceBool, "1")
                : i >= 20 && i < 46 ? Show
                : Hide;
            Assert.That(d[i], Is.EqualTo(want), $"item {i} {items[i].Kind} {items[i].Text}");
        }
        Assert.That(p.Plan(items, new PagePath(3, "Tempo")), Is.EqualTo(p.Plan(items, null)), "an unknown path plans the root");
    }

    [Test]
    public void EmptyToggle_BeforeLabel_IsTheModsCheckbox_NotAnArrow()
    {
        var items = new List<PageItem>
        {
            I(PageControl.BeginHorizontal),
            I(PageControl.Toggle, "▶", "0", 1),
            I(PageControl.Toggle, "Other", "1", 1),
            I(PageControl.EndHorizontal),
            // [Toggle(enabled, "")][Label "Enable X"], its options indented below while enabled.
            I(PageControl.BeginHorizontal),
            I(PageControl.Toggle, "", "1", 1),
            I(PageControl.Label, "Enable X", depth: 1),
            I(PageControl.EndHorizontal),
            I(PageControl.BeginHorizontal),
            I(PageControl.Space, "", "20", 1),
            I(PageControl.BeginVertical, depth: 1),
            I(PageControl.Toggle, "Option", "0", 2),
            I(PageControl.EndVertical, depth: 1),
            I(PageControl.EndHorizontal),
            // The same while disabled: no body.
            I(PageControl.BeginHorizontal),
            I(PageControl.Toggle, "", "0", 1),
            I(PageControl.Label, "Enable Y", depth: 1),
            I(PageControl.EndHorizontal),
        };
        var p = PageStructure.Read(items);
        Assert.That(p.Sections, Is.EqualTo(new[] { new Section(0, "Other", 0, 4, 4, 1, 2) }));
        Assert.That(p.StrayArrows, Is.Empty);
        var root = p.Plan(items, null);
        Assert.That(root.Select((d, i) => i == 1 ? Show : d), Is.All.EqualTo(Show), "only Other's ▶ is forced");
        Assert.That(p.Plan(items, new PagePath(0, "Other"))[5], Is.EqualTo(Hide), "outside the section page: hidden, its value kept");

        var page = new ModPage();
        var d = page.Decide(items);
        foreach (var i in new[] { 5, 6, 11, 15, 16 })
            Assert.That(d[i], Is.EqualTo(Show), $"item {i}: the mod draws it on the root");
        Assert.That(page.Marks.Any(m => m.Ref is 5 or 15 && m.Kind is not ModPage.MarkKind.RowOpen), Is.False, "no Celestine control in its place");
    }

    [Test]
    public void LoneToggle_WithIndentedBody_IsSection()
    {
        var items = new List<PageItem>
        {
            I(PageControl.Toggle, "Enable X", "1"),
            I(PageControl.BeginHorizontal),
            I(PageControl.Space, "", "20", 1),
            I(PageControl.BeginVertical, depth: 1),
            I(PageControl.Label, "Speed", depth: 2),
            I(PageControl.EndVertical, depth: 1),
            I(PageControl.EndHorizontal),
            I(PageControl.Toggle, "Plain", "0"),
        };
        var p = PageStructure.Read(items);
        Assert.That(p.Sections, Is.EqualTo(new[] { new Section(0, "Enable X", 0, 1, 7, -1, 0) }));
        Assert.That(p.Plan(items, null), Is.EqualTo(new[] { Show, Hide, Hide, Hide, Hide, Hide, Hide, Show }));
    }
}
