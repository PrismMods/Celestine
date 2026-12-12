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
    public void SideBySideColours_AreTwoRuns_WithTheirTitles()
    {
        // AdofaiTweaks' key viewer: the pressed and released keys' outline colours in one block, a row per channel.
        var items = new List<PageItem>
        {
            I(PageControl.BeginHorizontal), I(PageControl.Label, "누른 키의 테두리 색상:", depth: 1), I(PageControl.Space, "", "8", 1),
            I(PageControl.Label, "뗀 키의 테두리 색상:", depth: 1), I(PageControl.EndHorizontal),
            I(PageControl.BeginHorizontal), I(PageControl.Space, "", "20", 1), I(PageControl.BeginVertical, depth: 1),
        };
        void Channel(string ch, float a, float b)
        {
            items.Add(I(PageControl.BeginHorizontal, depth: 2));
            items.Add(I(PageControl.Label, ch + ":", depth: 3)); items.Add(new PageItem(PageControl.Slider, "", a.ToString(), 3, 0, 0, 255)); items.Add(I(PageControl.Label, a.ToString(), depth: 3));
            items.Add(I(PageControl.Label, ch + ":", depth: 3)); items.Add(new PageItem(PageControl.Slider, "", b.ToString(), 3, 0, 0, 255)); items.Add(I(PageControl.Label, b.ToString(), depth: 3));
            items.Add(I(PageControl.EndHorizontal, depth: 2));
        }
        Channel("R", 255, 0); Channel("G", 255, 0); Channel("B", 255, 0); Channel("A", 255, 255);
        items.Add(I(PageControl.BeginHorizontal, depth: 2));
        items.Add(I(PageControl.Label, "Hex:", depth: 3)); items.Add(I(PageControl.TextField, "", "FFFFFFFF", 3));
        items.Add(I(PageControl.Label, "Hex:", depth: 3)); items.Add(I(PageControl.TextField, "", "000000FF", 3));
        items.Add(I(PageControl.EndHorizontal, depth: 2));
        items.Add(I(PageControl.EndVertical, depth: 1)); items.Add(I(PageControl.EndHorizontal));

        var colors = PageStructure.Read(items).Colors;
        Assert.That(colors.Select(c => c.Sliders), Is.EqualTo(new[] { new[] { 10, 18, 26, 34 }, new[] { 13, 21, 29, 37 } }));
        Assert.That(colors.Select(c => c.Title), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(colors.Select(c => c.Hex), Is.EqualTo(new[] { 42, 44 }));
        Assert.That(colors.Select(c => ModPage.Current(c, items)), Is.EqualTo(new[] { UnityEngine.Color.white, UnityEngine.Color.black }));
        // A section after, so the page is laid out by Celestine rather than drawn as the mod draws it.
        items.AddRange(new[] { I(PageControl.Toggle, "Keys", "1"), I(PageControl.BeginHorizontal), I(PageControl.Space, "", "20", 1), I(PageControl.BeginVertical, depth: 1),
            I(PageControl.Label, "a", depth: 2), I(PageControl.Label, "b", depth: 2), I(PageControl.EndVertical, depth: 1), I(PageControl.EndHorizontal) });
        var page = new ModPage();
        page.Decide(items);
        Assert.That(page.Marks.Where(m => m.Kind == ModPage.MarkKind.Color).Select(m => m.Ref), Is.EqualTo(new[] { 0, 1 }), "both colours drawn, not just the first");
    }

    [Test]
    public void ToggleAloneInAGroup_IsANestedToggle()
    {
        // AdofaiTweaks' 이펙트 비활성화: its first toggle sits in a group of its own, the rest straight in the body.
        var items = new List<PageItem>
        {
            I(PageControl.BeginHorizontal), I(PageControl.Toggle, "◢", "1", 1), I(PageControl.Toggle, "이펙트 비활성화", "1", 1),
            I(PageControl.Label, "-", depth: 1), I(PageControl.EndHorizontal),
            I(PageControl.BeginHorizontal), I(PageControl.Space, "", "24", 1), I(PageControl.BeginVertical, depth: 1),
            I(PageControl.BeginHorizontal, depth: 2), I(PageControl.Toggle, "VFX 필터 끄기", "1", 3), I(PageControl.Button, "제외 필터들 (0)", depth: 3),
            I(PageControl.EndHorizontal, depth: 2),
            I(PageControl.Toggle, "블룸 끄기", "0", 2), I(PageControl.Toggle, "화면 흔들림 끄기", "0", 2),
            I(PageControl.BeginHorizontal, depth: 2), I(PageControl.Label, "타일의 개수:", depth: 3), I(PageControl.Slider, "", "30", 3), I(PageControl.EndHorizontal, depth: 2),
            I(PageControl.EndVertical, depth: 1), I(PageControl.EndHorizontal),
        };
        var p = PageStructure.Read(items);
        var inside = p.Inside(p.Sections[0]);
        Assert.That(inside.Select(x => x.Title), Is.EqualTo(new[] { "VFX 필터 끄기", "블룸 끄기", "화면 흔들림 끄기" }));
        Assert.That(inside[0], Is.EqualTo(new Section(0, "VFX 필터 끄기", 8, 12, 12, -1, 9)), "the group, its button included, is the header");
        Assert.That(inside[1], Is.EqualTo(new Section(1, "블룸 끄기", 12, 13, 13, -1, 12)));
        Assert.That(inside[2], Is.EqualTo(new Section(2, "화면 흔들림 끄기", 13, 14, 14, -1, 13)), "off: the slider after it is not its settings");
        Assert.That(inside.Select(p.HasBody), Is.All.False);

        // BetterCalibration's 보정 노래 설정: 최소 보정값 on, its field in its row, then a row of its own.
        var bc = new List<PageItem>
        {
            I(PageControl.BeginHorizontal), I(PageControl.Toggle, "◢", "1", 1), I(PageControl.Label, "보정 노래 설정", depth: 1), I(PageControl.EndHorizontal),
            I(PageControl.BeginHorizontal), I(PageControl.Space, "", "24", 1), I(PageControl.BeginVertical, depth: 1),
            I(PageControl.BeginHorizontal, depth: 2), I(PageControl.Toggle, "최소 보정값", "1", 3), I(PageControl.TextField, "", "0", 3), I(PageControl.EndHorizontal, depth: 2),
            I(PageControl.BeginHorizontal, depth: 2), I(PageControl.Label, "보정 노래 반복횟수", depth: 3), I(PageControl.TextField, "", "0", 3), I(PageControl.EndHorizontal, depth: 2),
            I(PageControl.EndVertical, depth: 1), I(PageControl.EndHorizontal),
        };
        var q = PageStructure.Read(bc);
        var min = q.Inside(q.Sections[0]).Single();
        Assert.That((min.Start, min.HeaderEnd, min.End), Is.EqualTo((7, 11, 11)), "its row only, so no page");
    }

    [Test]
    public void Jrp_Status_NestedSections()
    {
        var items = Load("jrp-status-nested");
        var p = PageStructure.Read(items);
        var status = p.Find(new PagePath(2, "상태창"))!;
        Assert.That(p.Inside(status).Select(p.HasBody), Is.All.False, "first sight: no toggle seen off yet, so none owns what follows");
        // As after each was seen off with nothing after it.
        p = PageStructure.Read(items);
        p.Gated = new HashSet<string>(items.Where(x => x.Kind == PageControl.Toggle).Select(x => x.Text));
        var inside = p.Inside(status);
        Assert.That(inside.Select(x => x.Title), Is.EqualTo(new[] { "진행도 표시", "정확도 표시", "절대 정확도 표시", "절대 점수 표시",
            "노래 시간 표시", "맵 시간 표시", "노래가 없을 때 맵 시간으로 변경", "체크포인트 표시", "최고 기록 표시", "입력 타이밍 표시", "진행도바 표시" }));
        Assert.That(inside.Select(x => (x.Start, x.End)).Take(3), Is.EqualTo(new[] { (23, 93), (93, 94), (94, 114) }));
        Assert.That(inside[inside.Count - 1].End, Is.EqualTo(148));
        Assert.That(inside.Select(p.HasBody), Is.EqualTo(new[] { true, false, true, false, false, false, false, false, false, false, true }),
            "노래 시간 표시's and 노래가 없을 때's one row of settings stays under them: no page");
        Assert.That(p.Inside(inside[0]), Is.Empty, "a toggle's settings hold no pages: 진행도 색 unfolds in place");
        Assert.That(p.Chain(new PagePath(2, "절대 정확도 표시", new PagePath(2, "상태창"))), Has.Count.EqualTo(2));
        Assert.That(p.Chain(new PagePath(0, "진행도 표시", new PagePath(2, "Other"))), Is.Empty, "the parent is gone");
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
            var want = arrows.Contains(i) ? (items[i + 1].Value == "1" ? new PageDecision(PageAct.ForceBool, "1") : closed) // held open beside a switch that is on
                : i == 55 ? new PageDecision(PageAct.ForceBool, "1") // a non-section header's empty checkbox, its switch on: held open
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
                : i == 25 ? new PageDecision(PageAct.Hide) // the body's indent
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
    public void OneSectionPage_OpensIt_AsTheTopPage()
    {
        // KeyLimiter: 키 제한 and its settings, nothing else.
        var items = new List<PageItem>
        {
            I(PageControl.Toggle, "키 제한", "1"), I(PageControl.BeginHorizontal), I(PageControl.Space, "", "24", 1),
            I(PageControl.BeginVertical, depth: 1), I(PageControl.Label, "사용 가능한 키:", depth: 2), I(PageControl.Label, "초과 시 액션", depth: 2),
            I(PageControl.EndVertical, depth: 1),
            I(PageControl.EndHorizontal), I(PageControl.Space, "", "12"),
        };
        var page = new ModPage();
        page.Decide(items);
        Assert.That(page.Path, Is.EqualTo(new PagePath(0, "키 제한")));
        Assert.That(page.Crumbs("KeyLimiter"), Is.EqualTo(new[] { "KeyLimiter" }), "no crumb, no back button");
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
            I(PageControl.Label, "Size", depth: 2),
            I(PageControl.EndVertical, depth: 1),
            I(PageControl.EndHorizontal),
            I(PageControl.Toggle, "Plain", "0"),
        };
        var p = PageStructure.Read(items);
        Assert.That(p.Sections, Is.EqualTo(new[] { new Section(0, "Enable X", 0, 1, 8, -1, 0) }));
        Assert.That(p.Plan(items, null), Is.EqualTo(new[] { Show, Hide, Hide, Hide, Hide, Hide, Hide, Hide, Show }));

        items.RemoveAt(5); // one row of settings: no section, the row stays under the toggle
        Assert.That(PageStructure.Read(items).Sections, Is.Empty);

        // BetterCalibration's [empty checkbox][소수점 입력 오프셋], on, with its one row: no section either.
        var bc = new List<PageItem>
        {
            I(PageControl.BeginHorizontal), I(PageControl.Toggle, "", "0", 1), I(PageControl.Toggle, "소수점 입력 오프셋", "1", 1), I(PageControl.EndHorizontal),
            I(PageControl.BeginHorizontal), I(PageControl.Space, "", "24", 1), I(PageControl.BeginVertical, depth: 1),
            I(PageControl.BeginHorizontal, depth: 2), I(PageControl.Label, "입력 오프셋", depth: 3), I(PageControl.TextField, "", "72", 3), I(PageControl.EndHorizontal, depth: 2),
            I(PageControl.EndVertical, depth: 1), I(PageControl.EndHorizontal),
        };
        Assert.That(PageStructure.Read(bc).Sections, Is.Empty);
        var bp = PageStructure.Read(bc);
        Assert.That(bp.Plan(bc, null)[1], Is.EqualTo(new PageDecision(PageAct.ForceBool, "1")), "JALib draws the row only while its checkbox is open");
        Assert.That(bp.Lifted, Is.EqualTo(new[] { 5 }), "its indent goes: the row is the switch's sibling");

        // JALib's 보정 팝업: held open, it draws an empty block. Nothing to open, so no chevron.
        var popup = new List<PageItem>
        {
            I(PageControl.BeginHorizontal), I(PageControl.Toggle, "", "1", 1), I(PageControl.Toggle, "보정 팝업", "1", 1), I(PageControl.EndHorizontal),
            I(PageControl.BeginHorizontal), I(PageControl.Space, "", "24", 1), I(PageControl.BeginVertical, depth: 1),
            I(PageControl.EndVertical, depth: 1), I(PageControl.EndHorizontal),
        };
        Assert.That(PageStructure.Read(popup).Sections, Is.Empty);

        // JRP's 키뷰어: Total, Kps 표시 holds its 크기 row, up to the gap; the 키 변경 foldouts after are the page's own.
        var kv = Load("jrp-keyviewer");
        var ks = PageStructure.Read(kv);
        var inner = ks.Inside(ks.Sections.First(x => x.Title == "키뷰어"));
        var kps = inner.First(x => x.Title.StartsWith("Total"));
        Assert.That(ks.HasBody(kps), Is.False, "one row: under the switch, no page");
        Assert.That(ks.HasBody(inner.First(x => x.Title.StartsWith("키 제한"))), Is.False, "first sight: the mod's own layout");

        // Seen off with its rows, they are the page's own, on too.
        int t = kv.FindIndex(x => x.Text.StartsWith("키 제한"));
        var offRec = kv.ToList(); offRec[t] = offRec[t] with { Value = "0" };
        var loose = new HashSet<string>();
        var os = PageStructure.Read(offRec); os.Loose = loose;
        os.Inside(os.Sections.First(x => x.Title == "키뷰어"));
        var on = PageStructure.Read(kv); on.Loose = loose;
        Assert.That(on.HasBody(on.Inside(on.Sections.First(x => x.Title == "키뷰어")).First(x => x.Title.StartsWith("키 제한"))), Is.False);
    }
}
