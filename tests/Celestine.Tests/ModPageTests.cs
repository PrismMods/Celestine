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
        Assert.That(d[21], Is.EqualTo(Force("0")), "root: arrows closed");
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
        Assert.That(d[4], Is.EqualTo(Show), "Language buttons");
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
        Assert.That(d[67], Is.EqualTo(Show), "the body");
        Assert.That(page.Rows, Is.EqualTo(new[] { new ModPage.Row(58, 63, -1, -1, -1, true) }), "not clickable on its own page; its body follows");
    }

    [Test]
    public void Rows_LastOfARunDrawsTheBottomLine()
    {
        var jrp = Load("jrp-root");
        var page = new ModPage();
        page.Decide(jrp);
        Assert.That(page.Rows.Where(r => r.Bottom).Select(r => r.Start), Is.EqualTo(new[] { 44 }), "only 키뷰어, before 크레딧");
        var at = Load("at-root");
        page.Decide(at);
        Assert.That(page.Rows.Where(r => r.Bottom).Select(r => r.Start), Is.EqualTo(new[] { 79 }), "a hidden body and its Space between rows count as nothing");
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
