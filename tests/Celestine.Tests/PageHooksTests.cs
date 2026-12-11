using System.Linq;
using System.Reflection;
using HarmonyLib;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

// PageHooks.Install can't run off Unity: compiling the patched Space reaches GUILayoutUtility's native static
// constructor. So the controls' prefixes are patched one by one, and every decision skips the original IMGUI method.
public class PageHooksTests
{
    static int _changed;
    static bool CountChanged() { _changed++; return false; } // GUI.changed is native: count instead
    [TestCase(1.00933123f, 0.5f, 2f, 1.01f)]
    [TestCase(127.6f, 0f, 255f, 128f)]
    [TestCase(0.123456f, 0f, 1f, 0.01f * 12)]
    [TestCase(1234f, 0f, 10000f, 1200f)]
    [TestCase(2.004f, 0.5f, 2f, 2f)]
    [TestCase(0.3f, 0.5f, 0.5f, 0.3f)]
    public void Snap_RoundsToAHundredthOfTheRange(float v, float min, float max, float want)
        => Assert.That(PageHooks.Snap(v, min, max), Is.EqualTo(want).Within(1e-5f));

    [Test]
    public void SkippedControls_ReturnPlannedValues_AndAreRecorded()
    {
        var h = new Harmony("celestine.tests.page-hooks");
        var Hide = new PageDecision(PageAct.Hide);
        try
        {
            var none = new GUILayoutOption[0];
            foreach (var m in typeof(GUILayout).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Label"))
                h.Patch(m, prefix: new HarmonyMethod(typeof(PageHooks), "Label"), finalizer: new HarmonyMethod(typeof(PageHooks), "Done"));
            h.Patch(AccessTools.DeclaredMethod(typeof(GUILayout), "DoToggle", new[] { typeof(bool), typeof(GUIContent), typeof(GUIStyle), typeof(GUILayoutOption[]) }), prefix: new HarmonyMethod(typeof(PageHooks), "Toggle"), finalizer: new HarmonyMethod(typeof(PageHooks), "Done"));
            h.Patch(AccessTools.DeclaredMethod(typeof(GUILayout), "DoButton", new[] { typeof(GUIContent), typeof(GUIStyle), typeof(GUILayoutOption[]) }), prefix: new HarmonyMethod(typeof(PageHooks), "Button"));
            h.Patch(AccessTools.DeclaredMethod(typeof(GUILayout), "DoHorizontalSlider", new[] { typeof(float), typeof(float), typeof(float), typeof(GUIStyle), typeof(GUIStyle), typeof(GUILayoutOption[]) }), prefix: new HarmonyMethod(typeof(PageHooks), "Slider"));
            h.Patch(AccessTools.DeclaredMethod(typeof(GUILayout), "DoTextField", new[] { typeof(string), typeof(int), typeof(bool), typeof(GUIStyle), typeof(GUILayoutOption[]) }), prefix: new HarmonyMethod(typeof(PageHooks), "TextField"));
            var s = PageSession.Current;
            s.Begin(null, new[] { new PageDecision(PageAct.Hide), new PageDecision(PageAct.Hide), new PageDecision(PageAct.ForceBool, "0"), new PageDecision(PageAct.Override, "0.25"), new PageDecision(PageAct.Override, "new"),
                Hide, Hide, Hide, Hide, Hide });
            GUILayout.Label(new GUIContent("Hex"), (GUIStyle)null!, none);
            GUILayout.Label("Plain", (GUIStyle)null!, none);
            h.Patch(AccessTools.Method(typeof(PageHooks), "Changed"), prefix: new HarmonyMethod(typeof(PageHooksTests), nameof(CountChanged)));
            _changed = 0;
            Assert.That(GUILayout.Toggle(true, new GUIContent("a"), (GUIStyle)null!, none), Is.False);
            Assert.That(_changed, Is.EqualTo(1), "a forced value the mod didn't have: GUI.changed, as the control would set it");
            Assert.That(GUILayout.HorizontalSlider(0.5f, 0, 1, null, null, none), Is.EqualTo(0.25f));
            Assert.That(GUILayout.TextField("old", (GUIStyle)null!, none), Is.EqualTo("new"));
            Assert.That(_changed, Is.EqualTo(3));
            // Hide returns the incoming value.
            Assert.That(GUILayout.Toggle(true, new GUIContent("b"), (GUIStyle)null!, none), Is.True);
            Assert.That(GUILayout.Toggle(false, new GUIContent("c"), (GUIStyle)null!, none), Is.False);
            Assert.That(GUILayout.Button(new GUIContent("Reset"), (GUIStyle)null!, none), Is.False);
            Assert.That(GUILayout.TextField("kept", (GUIStyle)null!, none), Is.EqualTo("kept"));
            Assert.That(GUILayout.HorizontalSlider(0.75f, 0, 1, null, null, none), Is.EqualTo(0.75f));
            Assert.That(_changed, Is.EqualTo(3), "hidden controls change nothing");
            Assert.That(PageRecord.Format(s.End()), Is.EqualTo("Label\tHex\t\t0\t0\t0\t0\nLabel\tPlain\t\t0\t0\t0\t0\nToggle\ta\t1\t0\t0\t0\t0\nSlider\t\t0.5\t0\t0\t0\t1\nTextField\t\told\t0\t0\t0\t0\n"
                + "Toggle\tb\t1\t0\t0\t0\t0\nToggle\tc\t0\t0\t0\t0\t0\nButton\tReset\t\t0\t0\t0\t0\nTextField\t\tkept\t0\t0\t0\t0\nSlider\t\t0.75\t0\t0\t0\t1\n"));
        }
        finally { PageSession.Current.End(); h.UnpatchSelf(); }
    }

    [Test]
    public void Taller_RaisesOnlyAFixedHeightBelowTheRoom_InACopy()
    {
        var mod = new[] { GUILayout.Width(80), GUILayout.Height(150) };
        var t = PageHooks.Taller(mod, 400)!;
        Assert.That(t, Is.Not.SameAs(mod));
        Assert.That(t[0], Is.SameAs(mod[0]));
        Assert.That(PageHooks.Taller(new[] { t[1] }, 300)![0], Is.SameAs(t[1]), "already 400: kept");
        Assert.That(mod[1], Is.Not.SameAs(t[1]), "the mod's own array is untouched");
        var noHeight = new[] { GUILayout.MinHeight(10), GUILayout.Width(5) };
        Assert.That(PageHooks.Taller(noHeight, 400), Is.SameAs(noHeight));
        Assert.That(PageHooks.Taller(null, 400), Is.Null);
    }
}
