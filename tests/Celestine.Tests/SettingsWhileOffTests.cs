using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;

namespace Celestine.Tests;

public class SettingsWhileOffTests
{
    /// <summary>JALib's Feature.OnGUI0 in miniature: arrow, switch, change check, gate.</summary>
    public sealed class FakeFeature
    {
        public bool Enabled { get; set; }
        public bool SwitchTo, ThrowsOff;
        public readonly List<string> Drawn = new();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void Draw()
        {
            Drawn.Add(Enabled ? "arrow" : "no arrow");
            var e = Switch(Enabled);
            if (e != Enabled) Enabled = e;
            if (!Enabled) return;
            if (ThrowsOff && !Enabled_) throw new System.ArgumentOutOfRangeException("index");
            Drawn.Add("body");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool Switch(bool v) => SwitchTo;

        bool Enabled_ => SwitchTo; // what turning it on would have set up
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> code) => SettingsWhileOff.Rewrite(code.ToList(), "Enabled");

    [Test]
    public void OffFeature_ShowsArrowAndBody_SwitchStillRules()
    {
        var h = new Harmony("celestine.tests.settings-while-off");
        try
        {
            h.Patch(AccessTools.DeclaredMethod(typeof(FakeFeature), nameof(FakeFeature.Draw)), transpiler: new HarmonyMethod(typeof(SettingsWhileOffTests), nameof(Rewrite)));
            var f = new FakeFeature { Enabled = false, SwitchTo = false };
            f.Draw();
            Assert.That(f.Drawn, Is.EqualTo(new[] { "arrow", "body" }));
            Assert.That(f.Enabled, Is.False, "the switch, not the patch, decides");
            f.SwitchTo = true; f.Draw();
            Assert.That(f.Enabled, Is.True);
        }
        finally { h.UnpatchSelf(); }
    }

    [Test]
    public void OffSettingsThatThrow_EndThePassQuietly_ThenStayHiddenWhileOff()
    {
        var h = new Harmony("celestine.tests.settings-while-off-throws");
        try
        {
            h.Patch(AccessTools.DeclaredMethod(typeof(FakeFeature), nameof(FakeFeature.Draw)),
                transpiler: new HarmonyMethod(typeof(SettingsWhileOffTests), nameof(Rewrite)),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(SettingsWhileOff), "Finalizer")));
            var abort = SettingsWhileOff.Abort;
            SettingsWhileOff.Abort = () => new System.OperationCanceledException();
            var f = new FakeFeature { ThrowsOff = true };
            Assert.Throws<System.OperationCanceledException>(f.Draw, "ExitGUIException in game");
            f.Drawn.Clear(); f.Draw();
            Assert.That(f.Drawn, Is.EqualTo(new[] { "arrow" }), "off: no body now");
            f.SwitchTo = true; f.Drawn.Clear(); f.Draw();
            Assert.That(f.Drawn, Is.EqualTo(new[] { "arrow", "body" }), "on: the body as ever");
            SettingsWhileOff.Abort = abort;
        }
        finally { h.UnpatchSelf(); }
    }
}
