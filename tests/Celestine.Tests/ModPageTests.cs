using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public class ModPageTests
{
    static List<PageItem> Load(string name) => PageRecord.Parse(System.IO.File.ReadAllText(
        System.IO.Path.Combine(TestContext.CurrentContext.TestDirectory, "data", "pages", name + ".txt")));

    static readonly PageDecision Show = new(PageAct.Show);
    static readonly PageDecision Hide = new(PageAct.Hide);
    static PageDecision Force(string v) => new(PageAct.ForceBool, v);
    static PageDecision Override(string v) => new(PageAct.Override, v);

    [Test]
    public void Root_EveryAtTweakOff_IsOneRowPerTweak()
    {
        var page = new ModPage();
        var items = Load("at-off");
        page.Decide(items);
        Assert.That(page.Rows, Has.Count.EqualTo(10));
        Assert.That(page.Rows.All(r => r.Section < 0 && r.Arrow < 0), "plain rows: no section opens");
        Assert.That(page.Crumbs("AdofaiTweaks"), Is.EqualTo(new[] { "AdofaiTweaks" }));
    }

    [TestCase("<b>초록 판정</b>", true, false, false, true)]   // JALib enum button
    [TestCase("하얀 판정", true, false, false, false)]
    [TestCase("English", false, true, false, true)]           // AT's bold copy
    [TestCase("한국어", false, false, true, true)]            // AT's chosen CJK language: NanumGothic-Bold
    [TestCase("日本語", false, false, false, false)]           // AT's other CJK languages: NanumGothic-Regular
    [TestCase("Español", false, false, false, false)]        // AT's plain copy
    [TestCase("Reset", true, true, false, false)]              // the skin button itself, even bold
    public void ChosenButton_Detected(string text, bool skinButton, bool bold, bool boldFont, bool chosen)
        => Assert.That(PageHooks.Chosen(text, skinButton, bold, boldFont), Is.EqualTo(chosen));

    [TestCase("언어", new[] { "<b>기본값</b>", "한국어", "English", "日本語", "Tiếng Việt" }, true)] // BetterCalibration
    [TestCase("Language:", new[] { "English", "한국어", "Español", "Polski" }, true)]           // AdofaiTweaks
    [TestCase("시간 텍스트 언어", new[] { "한국어", "<b>English</b>" }, true)]                     // JRP: two will do
    [TestCase(null, new[] { "English", "한국어", "简体中文*" }, true)]                              // no label: the names say it
    [TestCase("키뷰어 스타일", new[] { "Key4", "Key8", "<b>Key16</b>" }, false)]
    [TestCase(null, new[] { "English", "Reset", "Save" }, false)]
    [TestCase("Language", new[] { "Reset" }, false)]                                             // one button is no choice
    public void LanguagePicker_Detected(string? label, string[] buttons, bool picker)
        => Assert.That(ModPage.IsLanguagePicker(label, buttons), Is.EqualTo(picker));

    // AdofaiTweaks' Language: strip becomes one dropdown: its label stays the mod's, its buttons go, the dropdown before the first.
    [Test]
    public void LanguageStrip_OneDropdown()
    {
        var items = Load("at-root");
        items[5] = items[5] with { Value = "1" }; // 한국어 drawn chosen
        var page = new ModPage();
        var d = page.Decide(items);
        Assert.That(page.Marks, Does.Contain(new ModPage.Mark(4, ModPage.MarkKind.Pick, 0)));
        Assert.That(page.Picks[0].Buttons, Is.EqualTo(Enumerable.Range(4, 10)));
        Assert.That(page.Picks[0].Chosen, Is.EqualTo(1));
        Assert.That(page.Picks[0].Options[2], Is.EqualTo("Español"));
        Assert.That(Enumerable.Range(4, 10).Select(i => d[i]), Is.All.EqualTo(Hide));
        Assert.That(d[3], Is.EqualTo(Show), "Language:");
        Assert.That(page.Marks.Any(m => m.Kind == ModPage.MarkKind.Wrap), Is.False);
    }

    // ADOFAI's language (a UnityEngine.SystemLanguage) to the option a language strip names it by.
    [TestCase(23, 1)]  // Korean: 한국어
    [TestCase(40, 2)]  // ChineseSimplified: 中文（简体）
    [TestCase(6, 2)]   // Chinese
    [TestCase(10, 0)]  // English
    [TestCase(22, 4)]  // Japanese: 日本語
    [TestCase(29, -1)] // Romanian: not offered
    public void GameOption_NamesTheGameLanguage(int game, int option)
        => Assert.That(ModPage.GameOption(new[] { "English", "한국어", "中文（简体）", "Русский", "日本語" }, game), Is.EqualTo(option));

    [Test]
    public void GameOption_BetterCalibrationAndKcb()
    {
        Assert.That(ModPage.GameOption(new[] { "기본값", "한국어", "English", "日本語", "Tiếng Việt" }, 39), Is.EqualTo(4));
        Assert.That(ModPage.GameOption(new[] { "한국어", "简体中文", "English", "Tiếng Việt" }, 40), Is.EqualTo(1));
        Assert.That(ModPage.IsLanguageName("기본값"), Is.False, "a default that follows the game already");
        Assert.That(ModPage.IsLanguageName("简体中文*"), Is.True);
    }

    // KeyboardChatterBlocker's page has no sections: it still gets its Language dropdown, so Celestine's marks still draw.
    [Test]
    public void LanguageStrip_OnAPageWithoutSections()
    {
        var items = PageRecord.Parse(string.Join("\n",
            "BeginHorizontal\t\t\t0\t0\t0\t0", "Label\tLanguage\t\t1\t0\t0\t0", "Button\t한국어\t1\t1\t0\t0\t0",
            "Button\t简体中文\t\t1\t0\t0\t0", "Button\tEnglish\t\t1\t0\t0\t0", "EndHorizontal\t\t\t0\t0\t0\t0",
            "BeginHorizontal\t\t\t0\t0\t0\t0", "Label\t채터 임계값 (ms)\t\t1\t0\t0\t0", "TextField\t\t100\t1\t0\t0\t0", "EndHorizontal\t\t\t0\t0\t0\t0"));
        var page = new ModPage();
        page.Decide(items);
        Assert.That(page.Picks.Single().Chosen, Is.EqualTo(0));
        Assert.That(page.DrawsAsMod, Is.False);
    }

    // AdofaiTweaks' 등록된 키들 row: labels between spaces, after an empty vertical group. Its labels are measured, so the
    // row wraps at the pane's edge as a button strip does.
    [Test]
    public void LabelRow_IsMeasuredToWrap()
    {
        var items = PageRecord.Parse(string.Join("\n",
            "Label\t등록된 키들:\t\t0\t0\t0\t0", "BeginHorizontal\t\t\t0\t0\t0\t0", "Space\t\t20\t1\t0\t0\t0",
            "BeginVertical\t\t\t1\t0\t0\t0", "Space\t\t8\t2\t0\t0\t0", "EndVertical\t\t\t1\t0\t0\t0",
            "Label\t43(Tab)\t\t1\t0\t0\t0", "Space\t\t8\t1\t0\t0\t0", "Label\t20(Q)\t\t1\t0\t0\t0",
            "Space\t\t8\t1\t0\t0\t0", "Label\t26(W)\t\t1\t0\t0\t0", "EndHorizontal\t\t\t0\t0\t0\t0"));
        var page = new ModPage();
        page.Decide(items);
        Assert.That(page.Measured, Is.SupersetOf(new[] { 6, 8, 10 }));
        Assert.That(page.DrawsAsMod, Is.False);
    }

    // A page that opens slides in from the side it lies on (12 px) while it fades in, easing out; 0 ms: no motion at all.
    [Test]
    public void PageMotion_SlidesAndFades_ZeroIsOff()
    {
        Assert.That(ModPage.Motion(0f, 0.15f, 1, 12f), Is.EqualTo((0f, 12f)));
        Assert.That(ModPage.Motion(0f, 0.15f, -1, 12f), Is.EqualTo((0f, -12f)), "back: from the left");
        var (a, dx) = ModPage.Motion(0.075f, 0.15f, 1, 12f);
        Assert.That(a, Is.EqualTo(0.875f).Within(1e-4), "eased out: most of the way at half the time");
        Assert.That(dx, Is.EqualTo(1.5f).Within(1e-4));
        Assert.That(ModPage.Motion(0.2f, 0.15f, 1, 12f), Is.EqualTo((1f, 0f)));
        Assert.That(ModPage.Motion(0f, 0f, 1, 12f), Is.EqualTo((1f, 0f)));
    }

    /// <summary>A section page after its probe frame.</summary>
    static IReadOnlyList<PageDecision> Page(ModPage page, List<PageItem> items, PagePath p)
    {
        page.Open(p);
        page.Decide(items);
        return page.Decide(items);
    }

    [Test]
    public void Open_FirstFrameIsProbe_ThenPlan()
    {
        var items = Load("jrp-root");
        var page = new ModPage();
        // Celestine draws the header toggles' switches (판정 타이밍 범위's too, 34), the 폰트 and 전체 색 설정 titles (8, 14)
        // and 폰트's value (9); 전체 색 설정's Space(15) goes (13).
        var drawn = new[] { 8, 9, 13, 14, 18, 22, 26, 30, 34, 38, 42, 46 };
        Assert.That(page.Decide(items), Is.EqualTo(PageStructure.Read(items).Plan(items, null).Select((d, i) => drawn.Contains(i) ? Hide : d)),
            "the root needs no probe");

        page.Open(new PagePath(3, "BPM"));
        var probe = page.Decide(items);
        for (int i = 0; i < items.Count; i++)
            Assert.That(probe[i], Is.EqualTo(i == 21 ? Force("1") : Hide), $"probe item {i}");
        Assert.That(page.Path, Is.EqualTo(new PagePath(3, "BPM")));

        var d = page.Decide(items);
        for (int i = 0; i < items.Count; i++)
        {
            var want = i == 21 ? Force("1") : i == 22 ? Hide : i >= 20 && i < 24 ? Show : Hide;
            Assert.That(d[i], Is.EqualTo(want), $"item {i} {items[i].Kind} {items[i].Text}");
        }
    }

    [Test]
    public void Path_SectionGone_FallsBackToRoot()
    {
        var items = Load("jrp-bpm");
        var page = new ModPage();
        Page(page, items, new PagePath(3, "BPM"));
        Assert.That(page.Path, Is.EqualTo(new PagePath(3, "BPM")));

        // The language changed: no section matches the path any more.
        var renamed = items.Select((it, i) => i == 22 ? it with { Text = "Tempo" } : it).ToList();
        var d = page.Decide(renamed);
        Assert.That(page.Path, Is.Null);
        Assert.That(d[21], Is.EqualTo(Force("1")), "root: a foldout beside a switch that is on is held open, hidden");
        Assert.That(d[30], Is.EqualTo(Hide), "root: bodies hidden");
        Assert.That(page.Crumbs("JRP"), Is.EqualTo(new[] { "JRP" }));

        var other = new ModPage();
        other.Open(new PagePath(0, "Nope"));
        Assert.That(other.Decide(items)[0], Is.EqualTo(Show), "an unknown path opens the root at once, no probe");
        Assert.That(other.Path, Is.Null);
    }

    [Test]
    public void Crumbs_RootAndSection()
    {
        var page = new ModPage();
        Assert.That(page.Crumbs("JRP"), Is.EqualTo(new[] { "JRP" }));
        page.Open(new PagePath(3, "BPM"));
        Assert.That(page.Crumbs("JRP"), Is.EqualTo(new[] { "JRP", "BPM" }));
        Assert.That(page.Crumbs("JRP"), Is.SameAs(page.Crumbs("JRP")), "no new list per frame");
        page.Open(null);
        Assert.That(page.Crumbs("JRP"), Is.EqualTo(new[] { "JRP" }));

        // A fallback page has no sections to show in the path.
        page.Open(new PagePath(0, "패치 로그 출력"));
        var jalib = Load("jalib");
        Assert.That(page.Decide(jalib), Is.All.EqualTo(Show));
        Assert.That(page.Crumbs("JALib"), Is.EqualTo(new[] { "JALib" }));
    }

    [Test]
    public void Root_TitleToggle_DropsDescription_ButtonTitle_MovesValue()
    {
        var at = Load("at-root");
        var page = new ModPage();
        var d = page.Decide(at);
        Assert.That(d[60], Is.EqualTo(Hide), "Planet Color's switch is drawn by Celestine");
        Assert.That(d[61], Is.EqualTo(Hide)); Assert.That(d[62], Is.EqualTo(Hide));
        Assert.That(d[17], Is.EqualTo(Hide), "an off tweak's empty arrow");
        Assert.That(d[18], Is.EqualTo(Hide), "an off tweak's toggle: Celestine's switch in a plain row");
        Assert.That(d[19], Is.EqualTo(Hide)); Assert.That(d[20], Is.EqualTo(Hide));
        Assert.That(d[3], Is.EqualTo(Show), "Language: (its buttons are a dropdown now)");
        Assert.That(page.Marks, Does.Contain(new ModPage.Mark(18, ModPage.MarkKind.Switch, 18)));
        Assert.That(page.Rows.Single(r => r.Start == 16), Is.EqualTo(new ModPage.Row(16, 21, -1, -1, -1, false)), "a plain row: no click");
        Assert.That(page.Rows.Single(r => r.Start == 58).Section, Is.EqualTo(0), "Planet Color opens its page");

        var jrp = Load("jrp-root");
        var jp = new ModPage();
        var j = jp.Decide(jrp);
        Assert.That(j[8], Is.EqualTo(Hide), "폰트 button: Celestine's title");
        Assert.That(j[9], Is.EqualTo(Hide), "its 기본 label: the row's value");
        Assert.That(jp.Rows.Single(r => r.Start == 6).Value, Is.EqualTo(9));
        Assert.That(j[13], Is.EqualTo(Hide), "전체 색 설정's indent");
        Assert.That(jp.Marks, Is.SupersetOf(new[] { new ModPage.Mark(8, ModPage.MarkKind.Title, 8), new ModPage.Mark(14, ModPage.MarkKind.Title, 14) }));
    }

    [Test]
    public void SectionPage_ButtonTitle_StaysTheModsButton()
    {
        var jrp = Load("jrp-root");
        var page = new ModPage();
        var d = Page(page, jrp, new PagePath(0, "폰트"));
        Assert.That(d[8], Is.EqualTo(Show), "폰트: the mod's own button, so its action works (M16)");
        Assert.That(page.Marks.Any(m => m.Kind == ModPage.MarkKind.Title), Is.False);
        Assert.That(d[9], Is.EqualTo(Hide), "its 기본 label is still the row's value");
    }

    [Test]
    public void CelestineError_InACallback_IsReportedOnce_NotThrownIntoTheMod()
    {
        var errors = new List<System.Exception>();
        var page = new ModPage(errors.Add);
        page.Decide(Load("jrp-root"));
        // Off Unity, the row's own drawing fails (no styles, no IMGUI): a stand-in for a Celestine bug.
        var before = typeof(ModPage).GetMethod("Before", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.DoesNotThrow(() => before.Invoke(page, new object[] { page.Marks[0].Index }));
        Assert.DoesNotThrow(() => before.Invoke(page, new object[] { page.Marks[1].Index }));
        Assert.That(errors, Has.Count.EqualTo(1));
    }

    [Test]
    public void SectionPage_HeaderDropsDescription()
    {
        var at = Load("at-root");
        var page = new ModPage();
        var d = Page(page, at, new PagePath(0, "Planet Color"));
        Assert.That(d[61], Is.EqualTo(Hide)); Assert.That(d[62], Is.EqualTo(Hide));
        Assert.That(page.Rows.First(), Is.EqualTo(new ModPage.Row(58, 63, -1, -1, -1, true)), "not clickable on its own page: a plain header");
        // Its body's toggles are rows with switches; off, with no settings drawn, they open nothing.
        Assert.That(page.Rows.Skip(1).Select(r => (r.Start, r.Section)), Is.EqualTo(new[] { (67, -1), (68, -1), (69, -1) }));
        Assert.That(page.Marks, Does.Contain(new ModPage.Mark(67, ModPage.MarkKind.Switch, 67)));
    }

    [Test]
    public void SectionPage_NestedArrowsAndColorRunHidden()
    {
        var items = Load("jrp-color");
        var page = new ModPage();
        var d = Page(page, items, new PagePath(3, "BPM"));
        foreach (var arrow in new[] { 33, 42, 89 }) Assert.That(d[arrow], Is.EqualTo(Hide), $"nested arrow {arrow} becomes a chevron");
        for (int i = 54; i <= 82; i++) Assert.That(d[i], Is.EqualTo(Hide), $"colour row item {i}");
        foreach (var i in new[] { 49, 51, 83, 84, 96, 98 }) Assert.That(d[i], Is.EqualTo(Show), $"item {i}");
        Assert.That(page.Marks, Is.SupersetOf(new[]
        {
            new ModPage.Mark(20, ModPage.MarkKind.RowOpen, 0), new ModPage.Mark(22, ModPage.MarkKind.Switch, 22),
            new ModPage.Mark(32, ModPage.MarkKind.RowOpen, 1), new ModPage.Mark(33, ModPage.MarkKind.Chevron, 33),
            new ModPage.Mark(54, ModPage.MarkKind.Color, 0),
        }));
        Assert.That(page.Marks.Select(m => m.Index), Is.Ordered);
        Assert.That(page.Rows.Where(r => r.Arrow >= 0).Select(r => (r.Start, r.Arrow)), Is.EqualTo(new[] { (32, 33), (41, 42), (88, 89) }),
            "nested foldouts: rows that toggle their arrow");
        Assert.That(d[34], Is.EqualTo(Show), "BPM 색: the mod's own Button title on a chevron row (M16)"); Assert.That(d[35], Is.EqualTo(Show), "색상 초기화 stays");
    }

    // JRP's 키 제한 키 자동 설정 is on at first sight, its 키뷰어 스타일 rows after it: only seeing it off shows they are
    // the page's own. What a page learns is handed back to be kept, and a page given it starts from it (the next launch).
    [Test]
    public void LooseToggle_Learned_KeptForTheNextPage()
    {
        var kv = Load("jrp-keyviewer");
        int t = kv.FindIndex(x => x.Text.StartsWith("키 제한"));
        var off = kv.ToList(); off[t] = off[t] with { Value = "0" };
        var sec = PageStructure.Read(kv).Sections.First(x => x.Title == "키뷰어");
        var path = new PagePath(sec.Position, sec.Title);
        var kept = new HashSet<string>();
        int learned = 0;
        var page = new ModPage(null, kept, () => learned++);
        page.Open(path);
        for (int pass = 0; pass < 3; pass++) page.Decide(off);
        Assert.That(kept, Does.Contain("키 제한 키 자동 설정"));
        Assert.That(learned, Is.EqualTo(1), "once, when it grew; not on every pass");

        var next = new ModPage(null, kept);
        next.Open(path);
        for (int pass = 0; pass < 3; pass++) next.Decide(kv);
        Assert.That(next.Rows.Single(r => r.Start == t).Section, Is.LessThan(0), "on, it opens no page");
    }

    // JRP's 진행도 표시 on at first sight: its settings stay as the mod lays them out. Seen off, they are gone: they are
    // its settings, and from then on (kept) it opens a page of them.
    [Test]
    public void GatedToggle_Learned_ThenOpensAPage()
    {
        var items = Load("jrp-status-nested");
        var status = new PagePath(2, "상태창");
        var gated = new HashSet<string>();
        int learned = 0;
        var page = new ModPage(null, null, () => learned++, gated);
        page.Open(status);
        for (int pass = 0; pass < 3; pass++) page.Decide(items);
        Assert.That(page.Rows.Single(r => r.Start == 23).Section, Is.LessThan(0), "first sight: no page");

        var off = items.Take(24).Concat(items.Skip(93)).ToList();
        off[23] = off[23] with { Value = "0" };
        page.Decide(off);
        Assert.That(gated, Does.Contain("진행도 표시"));
        Assert.That(learned, Is.GreaterThan(0));
        page.Decide(items);
        Assert.That(page.Rows.Single(r => r.Start == 23).Section, Is.EqualTo(0), "on again: a page");
    }

    // Seen on with its settings page, 진행도 표시 keeps opening a page while off (kept): the page holds its switch, and its
    // settings once it is on.
    [Test]
    public void OwnedSettings_PageStaysWhileOff()
    {
        var items = Load("jrp-status-nested");
        var off = items.Take(24).Concat(items.Skip(93)).ToList();
        off[23] = off[23] with { Value = "0" };
        var gated = new HashSet<string> { "진행도 표시" };
        var owns = new HashSet<string>();
        int learned = 0;
        var page = new ModPage(null, null, () => learned++, gated, owns);
        page.Open(new PagePath(2, "상태창"));
        page.Decide(items);
        Assert.That(owns, Does.Contain("진행도 표시"));
        Assert.That(learned, Is.GreaterThan(0));
        page.Decide(off);
        Assert.That(page.Rows.Single(r => r.Start == 23).Section, Is.EqualTo(0), "off: still a page");

        var next = new ModPage(null, null, null, gated, owns);
        next.Open(new PagePath(2, "상태창"));
        next.Decide(off); next.Decide(off); // the first pass resolves the open page
        Assert.That(next.Rows.Single(r => r.Start == 23).Section, Is.EqualTo(0), "next launch, off from the start");
    }

    [Test]
    public void NestedPage_ToggleWithSettings()
    {
        var items = Load("jrp-status-nested");
        // Learned: each toggle was seen off with nothing after it.
        var page = new ModPage(null, null, null, new HashSet<string>(items.Where(x => x.Kind == PageControl.Toggle).Select(x => x.Text)));
        var status = new PagePath(2, "상태창");
        page.Open(status);
        page.Decide(items);
        var d = page.Decide(items);
        Assert.That(page.Path, Is.EqualTo(status));
        // 진행도 표시, 절대 정확도 표시, 진행도바 표시 have pages of settings (they are on); 노래 시간 표시's and 노래가 없을 때…'s
        // one row stays under them (노래 시간 색's foldout a row of its own, last); the rest are plain switches.
        Assert.That(page.Rows.Where(r => r.Start > 18).Select(r => (r.Start, r.Section)), Is.EqualTo(new[]
            { (23, 0), (93, -1), (94, 2), (114, -1), (115, -1), (121, -1), (122, -1), (129, -1), (130, -1), (131, -1), (132, 10), (116, -1) }));
        for (int i = 24; i <= 92; i++) Assert.That(d[i], Is.EqualTo(Hide), $"진행도 표시's settings, item {i}");
        Assert.That(page.Marks, Does.Contain(new ModPage.Mark(23, ModPage.MarkKind.Switch, 23)));

        var progress = new PagePath(0, "진행도 표시", status);
        page.Open(progress);
        for (int pass = 0; pass < 2; pass++) page.Decide(items);
        d = page.Decide(items);
        Assert.That(page.Path, Is.EqualTo(progress));
        Assert.That(d[17], Is.EqualTo(Force("1")), "상태창 held open");
        foreach (var i in new[] { 20, 22, PageStructure.Close(items, 22), PageStructure.Close(items, 20) })
            Assert.That(d[i], Is.EqualTo(Show), $"상태창's groups, item {i}");
        for (int i = 93; i <= 147; i++) Assert.That(d[i], Is.EqualTo(Hide), $"the other toggles, item {i}");
        Assert.That(d[88], Is.EqualTo(Show), "진행도 소숫점 단위");
        Assert.That(page.Rows.Select(r => (r.Start, r.Section, r.Arrow)).Take(2), Is.EqualTo(new[] { (23, -1, -1), (24, -1, 25) }),
            "the toggle's row, then 진행도 색 as an inline chevron");
        Assert.That(page.Crumbs("JipperResourcePack"), Is.EqualTo(new[] { "JipperResourcePack", "상태창", "진행도 표시" }));
        page.OpenCrumb(1);
        Assert.That(page.Path, Is.EqualTo(progress.Parent), "a middle crumb opens its level");
    }

    [Test]
    public void NestedPage_Gone_OpensTheDeepestLeft()
    {
        var items = Load("jrp-status-nested");
        var page = new ModPage();
        page.Open(new PagePath(0, "Nope", new PagePath(2, "상태창")));
        for (int pass = 0; pass < 3; pass++) page.Decide(items);
        Assert.That(page.Path, Is.EqualTo(new PagePath(2, "상태창")));
    }

    [TestCase(new float[] { 50, 50, 50 }, 200f, new int[0])]
    [TestCase(new float[] { 50, 50, 50 }, 150f, new[] { 2 })]       // 10 + 50 + 5 + 50 + 5 = 120; + 50 passes 150
    [TestCase(new float[] { 300, 50, 50 }, 200f, new[] { 1 })]      // a first button wider than the pane stays put
    [TestCase(new float[] { 50, 50, 50, 50, 50 }, 130f, new[] { 2, 4 })]
    public void Breaks_WrapBeforeTheEdge(float[] widths, float right, int[] want)
        => Assert.That(ModPage.Breaks(10, widths, 5, right), Is.EqualTo(want));

    [Test]
    public void Root_RowMarks_OpenAtEachHeader()
    {
        var items = Load("jrp-root");
        var page = new ModPage();
        page.Decide(items);
        // Rows close after their header's End (AfterItem), not at the next item.
        Assert.That(page.Marks.Where(m => m.Kind == ModPage.MarkKind.RowOpen).Select(m => m.Index),
            Is.EqualTo(new[] { 6, 11, 16, 20, 24, 28, 32, 36, 40, 44 }), "판정 타이밍 범위 (32) opens nothing but is a row too");
    }

    [Test]
    public void ColorWriteBack_OneChannel_OthersAndHexUnchanged()
    {
        var items = Load("jrp-color");
        var run = PageStructure.Read(items).Colors[0];
        var d = ModPage.ColorWriteBack(run, items, new Color(1, 0.5f, 1, 1), 1, false, "FFFFFF");
        Assert.That(d, Has.Count.EqualTo(items.Count));
        Assert.That(d[68], Is.EqualTo(Override("0.5")), "G, scaled to Max 1");
        // Hide hands the mod its own incoming value.
        foreach (var i in new[] { 62, 74, 80, 63, 69, 75, 81, 57, 55, 60 }) Assert.That(d[i], Is.EqualTo(Hide), $"item {i}");
        foreach (var i in new[] { 49, 51, 52, 83, 84 }) Assert.That(d[i], Is.EqualTo(Show), $"item {i}");

        var at = Load("at-hex");
        var atRun = PageStructure.Read(at).Colors[1];
        var a = ModPage.ColorWriteBack(atRun, at, new Color(1, 0, 0.5f, 1), 2, false, "#FF0080FF");
        Assert.That(a[128], Is.EqualTo(Override("127.5")), "B, scaled to Max 255");
        foreach (var i in new[] { 116, 122, 134, 141, 115, 118, 139 }) Assert.That(a[i], Is.EqualTo(Hide), $"item {i}");
        Assert.That(a[110], Is.EqualTo(Show), "the Tail: label stays");
        Assert.That(a[79], Is.EqualTo(Show), "the other run is untouched");
    }

    [Test]
    public void ColorWriteBack_HexTyped_OnlyHexOverridden()
    {
        var items = Load("jrp-color");
        var run = PageStructure.Read(items).Colors[0];
        // JRP's field is "FFFFFF": no '#', upper case, 6 digits.
        var d = ModPage.ColorWriteBack(run, items, new Color(0, 1, 0, 1), -1, true, "#00ff00");
        Assert.That(d[57], Is.EqualTo(Override("00FF00")));
        foreach (var i in run.Sliders.Concat(run.Boxes)) Assert.That(d[i], Is.EqualTo(Hide), $"item {i}");

        var partial = ModPage.ColorWriteBack(run, items, Color.white, -1, true, "00ff");
        Assert.That(partial[57], Is.EqualTo(Hide), "partial text is not sent");

        var at = Load("at-hex");
        var atRun = PageStructure.Read(at).Colors[0];
        var a = ModPage.ColorWriteBack(atRun, at, new Color(0, 1, 0, 128 / 255f), -1, true, "00ff0080");
        Assert.That(a[104], Is.EqualTo(Override("#00FF0080")), "AT keeps its '#' and 8 digits");
        foreach (var i in atRun.Sliders) Assert.That(a[i], Is.EqualTo(Hide));

        // A slider move never writes the hex field when the mod has sliders.
        var s = ModPage.ColorWriteBack(atRun, at, new Color(0, 0, 0, 1), 0, false, "#000000FF");
        Assert.That(s[104], Is.EqualTo(Hide));
    }

    [Test]
    public void ColorWriteBack_JrpHexTyped8Digits_AlsoWritesAlphaSlider()
    {
        var items = Load("jrp-color");
        var run = PageStructure.Read(items).Colors[0];
        var d = ModPage.ColorWriteBack(run, items, new Color(0, 1, 0, 128 / 255f), -1, true, "#00ff0080");
        Assert.That(d[57], Is.EqualTo(Override("00FF00")), "JRP's field stays 6 digits");
        Assert.That(d[80], Is.EqualTo(Override((128 / 255f).ToString("R", System.Globalization.CultureInfo.InvariantCulture))), "A, scaled to Max 1");
        foreach (var i in new[] { 62, 68, 74 }) Assert.That(d[i], Is.EqualTo(Hide), $"item {i}");

        var six = ModPage.ColorWriteBack(run, items, new Color(0, 1, 0, 1), -1, true, "00ff00");
        Assert.That(six[80], Is.EqualTo(Hide), "6 typed digits leave alpha alone");
    }

    [Test]
    public void ColorWriteBack_LoneHex_SliderWritesHex()
    {
        var items = new List<PageItem>
        {
            new(PageControl.BeginHorizontal, "", "", 0, 0, 0, 0),
            new(PageControl.Label, "Hex:", "", 1, 0, 0, 0),
            new(PageControl.TextField, "", "#ff0000", 1, 0, 0, 0),
            new(PageControl.EndHorizontal, "", "", 0, 0, 0, 0),
        };
        var run = PageStructure.Read(items).Colors[0];
        Assert.That(ModPage.Current(run, items), Is.EqualTo(new Color(1, 0, 0, 1)));
        var d = ModPage.ColorWriteBack(run, items, new Color(1, 0, 1, 1), 2, false, "#ff00ff");
        Assert.That(d, Is.EqualTo(new[] { Hide, Hide, Override("#ff00ff"), Hide }));
    }

    [Test]
    public void Current_FromSliders()
    {
        var at = Load("at-hex");
        Assert.That(ModPage.Current(PageStructure.Read(at).Colors[0], at), Is.EqualTo(new Color(1, 0, 0, 1)));
    }
}
