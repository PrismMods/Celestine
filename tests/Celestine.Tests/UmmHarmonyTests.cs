using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fixtures;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using NUnit.Framework;

namespace Celestine.Tests;

/// <summary>
/// Fixtures.UmmMod loaded through ModAssemblies, its Harmony 2.3.6 calls going through 0Harmony and
/// UmmBridge, side by side with HarmonyX patches made here: one runtime per method entry.
/// </summary>
public class UmmHarmonyTests
{
    const string Umm = "celestine.tests.umm", Hx = "celestine.tests.hx";
    static Type _patches = null!;
    static readonly ListLog Log = new();
    string _root = "";

    [OneTimeSetUp]
    public void LoadFixture()
    {
        _root = Path.Combine(Path.GetTempPath(), "umm-harmony " + Guid.NewGuid().ToString("N"));
        var mod = Path.Combine(_root, "Mods", "Fixture");
        Directory.CreateDirectory(mod);
        var dll = Path.Combine(mod, "Fixtures.UmmMod.dll");
        File.Copy(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.UmmMod.dll"), dll);
        ModAssemblies.Init(Path.Combine(_root, "Cache"), Log);
        _patches = ModAssemblies.Load(dll).GetType("Fixtures.UmmMod.Patches", true)!;
    }

    [OneTimeTearDown]
    public void DeleteRoot() => Directory.Delete(_root, true);

    [TearDown]
    public void UnpatchBoth()
    {
        _hxThrows = 0;
        _hxRuns = 0;
        _throwOnRun = 0;
        Call("Remove", Umm);
        ForgetHandoffs();
        new Harmony(Hx).UnpatchSelf();
        new Harmony(JALibBody.Owner).UnpatchSelf();
        Assert.That(Harmony.GetAllPatchedMethods().Where(JALibBody.IsApplied).Select(UmmBridge.Describe), Is.Empty, "a JALib body outlived its test");
    }

    static object BridgeField(string name) => typeof(UmmBridge).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    /// <summary>
    /// Test-only: drops this class's targets from the handed-off set and their native detours, so unpatching
    /// <see cref="JALibBody.Owner"/> sticks (the hook puts a handed-off method's body back).
    /// </summary>
    static void ForgetHandoffs()
    {
        var detours = (System.Collections.IDictionary)BridgeField("NativeDetours");
        var handed = (System.Collections.Generic.HashSet<MethodBase>)BridgeField("HandedOff");
        lock (detours)
        {
            handed.RemoveWhere(m => m.DeclaringType == typeof(UmmTargets));
            foreach (var m in detours.Keys.Cast<MethodBase>().Where(m => m.DeclaringType == typeof(UmmTargets)).ToArray())
            {
                ((ValueTuple<MonoMod.RuntimeDetour.NativeDetour, MethodBase>)detours[m]!).Item1.Dispose();
                detours.Remove(m);
            }
        }
    }

    static object? Call(string name, params object[] args)
    {
        try { return _patches.GetMethod(name)!.Invoke(null, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    static MethodInfo M(string name) => typeof(UmmTargets).GetMethod(name)!;

    static void HxPostfix(ref string __result) => __result += "+hx";

    static void PatchHx(string target) => new Harmony(Hx).Patch(M(target), postfix: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(HxPostfix)));

    [Test]
    public void UmmPrefixAndHarmonyXPostfix_Stack()
    {
        Call("Prefix", Umm, M("Stacked"));
        PatchHx("Stacked");
        Assert.That(UmmTargets.Stacked(), Is.EqualTo("umm+hx"));
    }

    [Test]
    public void UnpatchUmm_LeavesHarmonyXPatch()
    {
        Call("Prefix", Umm, M("UmmUnpatched"));
        PatchHx("UmmUnpatched");
        Call("Remove", Umm);
        Assert.That(UmmTargets.UmmUnpatched(), Is.EqualTo("base+hx"));
    }

    [Test]
    public void UnpatchHarmonyX_LeavesUmmPatch()
    {
        PatchHx("HxUnpatched");
        Call("Prefix", Umm, M("HxUnpatched"));
        Assert.That(UmmTargets.HxUnpatched(), Is.EqualTo("umm+hx"));
        new Harmony(Hx).UnpatchSelf();
        Assert.That(UmmTargets.HxUnpatched(), Is.EqualTo("umm"));
    }

    [Test]
    public void UmmTranspiler_RunsThroughBridge()
    {
        PatchHx("Transpiled");
        Call("Transpile", Umm, M("Transpiled"));
        Assert.That(UmmTargets.Transpiled(), Is.EqualTo("transpiled+hx"));
        // Mirrored onto HarmonyX as a bridged wrapper, under the mod's own id.
        Assert.That(Harmony.GetPatchInfo(M("Transpiled"))!.Transpilers.Select(p => p.owner), Is.EqualTo(new[] { Umm }));
    }

    [Test]
    public void HarmonyBeforeAcrossRuntimes_Respected()
    {
        // HarmonyX's postfix is there first; the UMM one says [HarmonyBefore(Hx)].
        PatchHx("Ordered");
        Call("PostfixBeforeHx", Umm, M("Ordered"));
        Assert.That(UmmTargets.Ordered(), Is.EqualTo("base+umm+hx"));
    }

    [Test]
    public void GetPatchInfo_OnUmmSide_ListsUmmOwners()
    {
        Call("Prefix", Umm, M("Listed"));
        PatchHx("Listed");
        Assert.That(Call("Owners", M("Listed")), Is.EqualTo(new[] { Umm }));
        Assert.That(Harmony.GetPatchInfo(M("Listed"))!.Owners, Is.EquivalentTo(new[] { Umm, Hx }));
    }

    static void HxManipulator(ILContext il) { }

    // An ILManipulator alone still puts a HarmonyX detour on the entry: it must not be claimed for a native one.
    [Test]
    public void HarmonyXILManipulatorOnly_EntryNotClaimedNatively()
    {
        new Harmony(Hx).CreateProcessor(M("ILManipulated")).AddILManipulator(new HarmonyMethod(typeof(UmmHarmonyTests), nameof(HxManipulator))).Patch();
        Assert.That(UmmBridge.ClaimNative(M("ILManipulated")), Is.False);
    }

    // A [JAPatch] target found by the JALib scan is claimed natively: UMM patches on it stay in 0Harmony's own
    // table, detoured through UmmBridge.DetourNative on Celestine's MonoMod.
    [Test]
    public void JALibClaimedMethod_UmmPatchDetoursNatively()
    {
        var dir = Path.Combine(_root, "Mods", "JALib");
        Directory.CreateDirectory(dir);
        WriteJALibStandIn(Path.Combine(dir, "JALib.dll"), typeof(UmmTargets), "Claimed");
        ModAssemblies.Register(dir, ModKind.Umm);
        UmmBridge.ClaimJALibPatchTargets();

        Call("Prefix", Umm, M("Claimed"));
        Assert.That(UmmTargets.Claimed(), Is.EqualTo("umm"));
        Assert.That(Harmony.GetPatchInfo(M("Claimed")), Is.Null, "nothing on HarmonyX");
        Call("Remove", Umm);
        Assert.That(UmmTargets.Claimed(), Is.EqualTo("base"));
    }

    [Test]
    public void ClaimTargets_AreFoundByFullNameThenShortName()
    {
        var types = new UmmBridge.LoadedTypes();
        Assert.That(types.Find("Celestine.UmmBridge"), Is.EqualTo(typeof(UmmBridge)));
        Assert.That(types.Find("Celestine.UmmBridge+LoadedTypes"), Is.EqualTo(typeof(UmmBridge.LoadedTypes)), "nested");
        Assert.That(types.Find("UmmBridge"), Is.EqualTo(typeof(UmmBridge)), "short name");
        Assert.That(types.Find("System.Collections.Generic.List`1"), Is.EqualTo(typeof(System.Collections.Generic.List<>)));
        Assert.That(new[] { "NoSuchClass", "", "Celestine.UmmBridge[]", "Celestine.UmmBridge, Celestine.Core" }.Select(types.Find), Is.All.Null);
        Assert.That(UmmBridge.ResolveClaimType("Celestine.UmmBridge, Celestine.Core", types), Is.EqualTo(typeof(UmmBridge)));

        // A namespaced miss (a mod that isn't installed) never lists every short name: that took 0.9 s per miss in game.
        var fresh = new UmmBridge.LoadedTypes();
        Assert.That(fresh.Find("AdofaiTweaks.Utils.SkyHookUtils"), Is.Null);
        Assert.That(typeof(UmmBridge.LoadedTypes).GetField("_short", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fresh), Is.Null);
    }

    // Read while the game starts, before any mod folder is registered: the same claims, and each read is used once.
    [Test]
    public void JALibClaims_ReadAhead_AreWhatTheScanTakes()
    {
        var mods = Path.Combine(_root, "Mods");
        var dir = Path.Combine(mods, "AheadJALib");
        Directory.CreateDirectory(dir);
        var dll = Path.Combine(dir, "JALib.dll");
        File.WriteAllText(Path.Combine(dir, "Info.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "native.dll"), "not .NET");
        WriteJALibStandIn(dll, typeof(UmmTargets), "Claimed");
        JALibClaims.ReadAhead(mods);

        var ahead = JALibClaims.Of(new[] { dir });
        Assert.That(ahead.Select(c => Path.GetFileName(c.File)), Is.EquivalentTo(new[] { "JALib.dll", "native.dll" }));
        var claim = ahead.Single(c => c.File == dll).Claims.GetAwaiter().GetResult().Single();
        Assert.That((claim.Patch, ((TypeReference)claim.Target!).FullName.Replace('/', '+'), claim.Method),
            Is.EqualTo(("Mod.Patches", typeof(UmmTargets).FullName, "Claimed")));
        Assert.That(() => ahead.Single(c => c.File != dll).Claims.GetAwaiter().GetResult(), Throws.TypeOf<BadImageFormatException>());

        WriteJALibStandIn(dll, typeof(UmmTargets), "Listed");
        Assert.That(JALibClaims.Of(new[] { dir }).Single(c => c.File == dll).Claims.GetAwaiter().GetResult().Single().Method,
            Is.EqualTo("Listed"), "read again, not the old result");
    }

    // 0Harmony builds a claimed method's replacement itself, so a patch it refuses fails inside Patch: the mod sees
    // Harmony's exception, and nothing is left behind on either side.
    [Test]
    public void FailingPatch_ThrowsOutOfPatch_AndLeavesNothingApplied()
    {
        Assert.That(UmmBridge.ClaimNative(M("BadPatched")), Is.True);
        Assert.That(() => Call("BadPrefix", Umm, M("BadPatched")), Throws.Exception.With.Message.Contains("\"nosuch\" not found"));
        Assert.That(UmmTargets.BadPatched(), Is.EqualTo("base"));
        Assert.That(Harmony.GetPatchInfo(M("BadPatched")), Is.Null, "nothing on HarmonyX");
        Assert.That(Call("Owners", M("BadPatched")), Is.Empty, "nothing in 0Harmony's registry");
    }

    [Test]
    public void ClassProcessor_UnannotatedClass_IsSkippedLikeUmmHarmony()
        => Assert.That(Call("ProcessUnannotated", Umm), Is.Null);

    [Test]
    public void NullOriginal_ThrowsLikeHarmony()
        => Assert.That(() => Call("Prefix", Umm, null!), Throws.TypeOf<NullReferenceException>().With.Message.EqualTo("Null method for " + Umm));

    // ── Gap 1: JALib's native detour onto a method HarmonyX already owns is handed to HarmonyX as the body ──
    // Handed-off state lives for the test process, so each test has its own target.

    static MethodInfo Ja(string name) => typeof(UmmHarmonyTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
    static string JaA() => "ja";
    static string JaB() => "jb";
    static int _jaInt;
    static ref int JaByRef() => ref _jaInt;
    static void Nothing() { }

    [Test]
    public void HxFirst_ThenNativeDetour_BothRun()
    {
        PatchHx("HandoffHxFirst");
        UmmBridge.DetourNative(M("HandoffHxFirst"), Ja("JaA"));
        Assert.That(UmmTargets.HandoffHxFirst(), Is.EqualTo("ja+hx"));
        Assert.That(Log.Lines.Count(l => l.Contains("handed") && l.Contains("HandoffHxFirst")), Is.EqualTo(1));
    }

    [Test]
    public void HandedOff_SecondDetour_SwapsSlotOnly()
    {
        PatchHx("HandoffSwapped");
        UmmBridge.DetourNative(M("HandoffSwapped"), Ja("JaA"));
        UmmBridge.DetourNative(M("HandoffSwapped"), Ja("JaB"));
        Assert.That(UmmTargets.HandoffSwapped(), Is.EqualTo("jb+hx"));
        Assert.That(Harmony.GetPatchInfo(M("HandoffSwapped"))!.Transpilers.Count(p => p.owner == JALibBody.Owner), Is.EqualTo(1));
    }

    [Test]
    public void HandedOff_RoutedUmmPrefix_NotMirrored()
    {
        Call("Prefix", Umm, M("HandoffRoutedPrefix"));
        PatchHx("HandoffRoutedPrefix");
        UmmBridge.DetourNative(M("HandoffRoutedPrefix"), Ja("JaA"));
        Assert.That(Harmony.GetPatchInfo(M("HandoffRoutedPrefix"))!.Prefixes.Where(p => p.owner == Umm), Is.Empty);
        Call("Remove", Umm);
        Call("Prefix", Umm, M("HandoffRoutedPrefix")); // 0Harmony rebuilds into the slot
        Assert.That(UmmTargets.HandoffRoutedPrefix(), Is.EqualTo("umm+hx"));
        Assert.That(Harmony.GetPatchInfo(M("HandoffRoutedPrefix"))!.Prefixes.Where(p => p.owner == Umm), Is.Empty, "still not mirrored");
    }

    [Test]
    public void HandedOff_UmmRemoved_HxStillRuns()
    {
        Call("Prefix", Umm, M("HandoffUmmGone"));
        PatchHx("HandoffUmmGone");
        UmmBridge.DetourNative(M("HandoffUmmGone"), Ja("JaA"));
        Assert.That(UmmBridge.IsHandedOff(M("HandoffUmmGone")), Is.True, "a refused handoff would also give base+hx");
        Assert.That(UmmTargets.HandoffUmmGone(), Is.EqualTo("ja+hx"));
        Call("Remove", Umm);
        Assert.That(UmmTargets.HandoffUmmGone(), Is.EqualTo("base+hx"));
    }

    static int _hxThrows;

    static System.Collections.Generic.IEnumerable<CodeInstruction> HxThrowOnce(System.Collections.Generic.IEnumerable<CodeInstruction> code)
    {
        if (_hxThrows > 0) { _hxThrows--; throw new InvalidOperationException("hx transpiler failed"); }
        return code;
    }

    // HarmonyX can't rebuild with the body: the detour is refused as before, nothing half-applied.
    [Test]
    public void HandOffFails_RefusedAndNothingLeftBehind()
    {
        PatchHx("HandoffApplyFails");
        new Harmony(Hx).Patch(M("HandoffApplyFails"), transpiler: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(HxThrowOnce)));
        _hxThrows = 1;
        UmmBridge.DetourNative(M("HandoffApplyFails"), Ja("JaA"));
        Assert.That(_hxThrows, Is.Zero, "the handoff's rebuild reached the throwing transpiler");
        Assert.That(UmmBridge.IsHandedOff(M("HandoffApplyFails")), Is.False);
        Assert.That(JALibBody.IsApplied(M("HandoffApplyFails")), Is.False, "body transpiler left in HarmonyX's record");
        Assert.That(UmmTargets.HandoffApplyFails(), Is.EqualTo("base+hx"));
    }

    // ── Gap 2 and after handoff: HarmonyX's wrapper update (hooked) hands a natively detoured method over ──

    /// <summary>The "other mod" in conflict reports: Diagnosis maps it to its own id, apart from the JALib side.</summary>
    static class HxMod
    {
        internal static System.Collections.Generic.IEnumerable<CodeInstruction> Noop(System.Collections.Generic.IEnumerable<CodeInstruction> code) => code;
        internal static System.Collections.Generic.IEnumerable<CodeInstruction> Throw(System.Collections.Generic.IEnumerable<CodeInstruction> code) => throw new InvalidOperationException("hx transpiler failed");
    }

    /// <summary>A second "other mod", named "hx2".</summary>
    static class HxMod2
    {
        internal static System.Collections.Generic.IEnumerable<CodeInstruction> Noop(System.Collections.Generic.IEnumerable<CodeInstruction> code) => code;
    }

    static HarmonyMethod HxModPatch(string name) => new(typeof(HxMod), name);

    static string? ModOfType(string n) => n == typeof(HxMod).FullName ? "hx" : n == typeof(HxMod2).FullName ? "hx2" : n == typeof(UmmHarmonyTests).FullName ? "ja" : null;

    /// <summary>A Diagnosis that names HxMod's patches "hx" and this class's (JaA, the JALib side) "ja".</summary>
    static Diagnosis ConflictTarget(Func<string, string?>? modOfType = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "umm-diag " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return new Diagnosis(new GamePaths(dir), new ListLog(), modOfType ?? ModOfType, (_, _) => Array.Empty<string>(), () => null);
    }

    static ModProblem[] Conflicts(Diagnosis d, string mod) => d.ProblemsOf(mod).Where(p => p.Kind == ProblemKind.Conflict).ToArray();

    [Test]
    public void NativeFirst_HxPrefix_BothRun()
    {
        UmmBridge.ClaimNative(M("HandoffNative"));
        UmmBridge.DetourNative(M("HandoffNative"), Ja("JaA"));
        PatchHx("HandoffNative");
        Assert.That(UmmTargets.HandoffNative(), Is.EqualTo("ja+hx"));
        Assert.That(Harmony.GetPatchInfo(M("HandoffNative"))!.Transpilers.Count(p => p.owner == JALibBody.Owner), Is.EqualTo(1));
        Assert.That(Log.Lines.Count(l => l.Contains("handed") && l.Contains("HandoffNative")), Is.EqualTo(1));
    }

    [Test]
    public void ClaimedNotDetoured_HxThenNative_NoRecursion()
    {
        UmmBridge.ClaimNative(M("HandoffClaimed"));
        PatchHx("HandoffClaimed");
        UmmBridge.DetourNative(M("HandoffClaimed"), Ja("JaA"));
        Assert.That(UmmTargets.HandoffClaimed(), Is.EqualTo("ja+hx"));
    }

    [Test]
    public void FailingHxPatch_DuringHandoff_RollsBack()
    {
        var d = ConflictTarget();
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            UmmBridge.ClaimNative(M("HandoffRollback"));
            UmmBridge.DetourNative(M("HandoffRollback"), Ja("JaA"));
            Assert.That(() => new Harmony(Hx).Patch(M("HandoffRollback"), transpiler: HxModPatch(nameof(HxMod.Throw))), Throws.Exception);
            Assert.That(UmmTargets.HandoffRollback(), Is.EqualTo("ja"));
            Assert.That(UmmBridge.IsHandedOff(M("HandoffRollback")), Is.False);
            Assert.That(JALibBody.IsApplied(M("HandoffRollback")), Is.False, "body transpiler left in HarmonyX's record");
            d.Pump();
            Assert.That(Conflicts(d, "ja"), Has.Length.EqualTo(1));
            Assert.That(Conflicts(d, "hx"), Has.Length.EqualTo(1));
        }
        finally { ModErrors.Target = before; }
    }

    // Unpatch(original, All, "*") rather than UnpatchAll(): UnpatchAll with no id would strip every other test's and
    // fixture's patches in this process; both rebuild the method through the same hooked wrapper update.
    [Test]
    public void UnpatchAll_OnHandedOff_BodyComesBack()
    {
        PatchHx("HandoffUnpatchAll");
        UmmBridge.DetourNative(M("HandoffUnpatchAll"), Ja("JaA"));
        new Harmony("x").Unpatch(M("HandoffUnpatchAll"), HarmonyPatchType.All, "*");
        Assert.That(UmmTargets.HandoffUnpatchAll(), Is.EqualTo("ja"));
    }

    [Test]
    public void HxTranspiler_OnHandedOff_ReportedOnce()
    {
        var d = ConflictTarget();
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            UmmBridge.ClaimNative(M("HandoffTranspiled"));
            UmmBridge.DetourNative(M("HandoffTranspiled"), Ja("JaA"));
            var hx = new Harmony(Hx);
            hx.Patch(M("HandoffTranspiled"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            hx.Unpatch(M("HandoffTranspiled"), AccessTools.Method(typeof(HxMod), nameof(HxMod.Noop)));
            hx.Patch(M("HandoffTranspiled"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            Assert.That(UmmTargets.HandoffTranspiled(), Is.EqualTo("ja"));
            d.Pump();
            Assert.That(Conflicts(d, "ja").Select(p => p.Count), Is.EqualTo(new[] { 1 }));
            Assert.That(Conflicts(d, "hx").Select(p => p.Count), Is.EqualTo(new[] { 1 }));
            Assert.That(Log.Lines.Count(l => l.Contains("is not active") && l.Contains("HandoffTranspiled")), Is.EqualTo(1));
        }
        finally { ModErrors.Target = before; }
    }

    // Gap 1 with routed UMM mirrors (a prefix, then a bridged transpiler) and a HarmonyX transpiler: only the
    // HarmonyX one clashes; the mirrors leave at handoff and are not reported on the way out.
    [Test]
    public void HandOff_WithRoutedMirrors_ReportsOnlyRealClash()
    {
        var d = ConflictTarget();
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            new Harmony(Hx).Patch(M("HandoffMixed"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            Call("Prefix", Umm, M("HandoffMixed"));
            Call("Transpile", Umm, M("HandoffMixed"));
            UmmBridge.DetourNative(M("HandoffMixed"), Ja("JaA"));
            Assert.That(UmmTargets.HandoffMixed(), Is.EqualTo("ja"));
            d.Pump();
            Assert.That(Conflicts(d, "ja").Select(p => p.Count), Is.EqualTo(new[] { 1 }));
            Assert.That(Conflicts(d, "hx").Select(p => p.Count), Is.EqualTo(new[] { 1 }));
            Assert.That(Conflicts(d, "Celestine.UmmTranspilers"), Is.Empty);
            Assert.That(Log.Lines.Count(l => l.Contains("is not active") && l.Contains("HandoffMixed")), Is.EqualTo(1));
        }
        finally { ModErrors.Target = before; }
    }

    // Methods only one side touches behave as today: a HarmonyX patch elsewhere hands nothing off.
    [Test]
    public void Claimed_Detoured_HxPatchesOtherMethod_NoHandoff()
    {
        UmmBridge.ClaimNative(M("HandoffOnlyJa"));
        UmmBridge.DetourNative(M("HandoffOnlyJa"), Ja("JaA"));
        PatchHx("HandoffOnlyHx");
        Assert.That(UmmBridge.IsHandedOff(M("HandoffOnlyJa")), Is.False);
        Assert.That(UmmTargets.HandoffOnlyJa(), Is.EqualTo("ja"));
        Assert.That(UmmTargets.HandoffOnlyHx(), Is.EqualTo("base+hx"));
        Assert.That(Log.Lines.Any(l => l.Contains("handed") && l.Contains("HandoffOnly")), Is.False);
    }

    // 0Harmony's replacements are DynamicMethods (no declaring type) and this one has no [JAPatch] claim: the
    // clash still names a mod on both sides.
    [Test]
    public void Clash_JALibSideUnresolved_ConflictNamesJALib()
    {
        var d = ConflictTarget();
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            var dm = new System.Reflection.Emit.DynamicMethod("JaDyn", typeof(string), Type.EmptyTypes, typeof(UmmHarmonyTests).Module, true);
            var il = dm.GetILGenerator();
            il.Emit(System.Reflection.Emit.OpCodes.Ldstr, "dyn");
            il.Emit(System.Reflection.Emit.OpCodes.Ret);
            new Harmony(Hx).Patch(M("HandoffUnresolved"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            UmmBridge.DetourNative(M("HandoffUnresolved"), dm);
            Assert.That(UmmBridge.IsHandedOff(M("HandoffUnresolved")), Is.True);
            Assert.That(UmmTargets.HandoffUnresolved(), Is.EqualTo("dyn"));
            d.Pump();
            Assert.That(Conflicts(d, "JALib").Select(p => p.Count), Is.EqualTo(new[] { 1 }));
            Assert.That(Conflicts(d, "hx").Select(p => p.Detail), Is.EqualTo(new[] { "UmmTargets.HandoffUnresolved" }));
        }
        finally { ModErrors.Target = before; }
    }

    // The HarmonyX side's type belongs to no mod: it is named after its assembly.
    [Test]
    public void Clash_HxSideUnresolved_ConflictNamesItsAssembly()
    {
        var d = ConflictTarget(n => n == typeof(UmmHarmonyTests).FullName ? "ja" : null);
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            new Harmony(Hx).Patch(M("HandoffHxUnresolved"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            UmmBridge.DetourNative(M("HandoffHxUnresolved"), Ja("JaA"));
            d.Pump();
            var asm = typeof(HxMod).Assembly.GetName().Name;
            Assert.That(Conflicts(d, "ja").Single().Candidates, Is.EqualTo(new[] { "ja", asm }));
            Assert.That(Conflicts(d, asm).Single().Detail, Is.EqualTo("UmmTargets.HandoffHxUnresolved"));
        }
        finally { ModErrors.Target = before; }
    }

    // The clash is reported inside HarmonyX's lock; naming the mods walks every mod assembly and fills an unlocked
    // cache, so that waits for Pump on the main thread.
    [Test]
    public void Clash_ModIdsResolvedOnlyInPump()
    {
        var pumping = false;
        int outside = 0, inside = 0;
        var d = ConflictTarget(n => { if (pumping) inside++; else outside++; return ModOfType(n); });
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            new Harmony(Hx).Patch(M("HandoffResolvedInPump"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            UmmBridge.DetourNative(M("HandoffResolvedInPump"), Ja("JaA"));
            Assert.That(outside, Is.Zero, "mod lookup ran on the patching thread");
            pumping = true;
            d.Pump();
            pumping = false;
            Assert.That(inside, Is.GreaterThan(0));
            Assert.That(Conflicts(d, "ja"), Has.Length.EqualTo(1));
            Assert.That(Conflicts(d, "hx"), Has.Length.EqualTo(1));
        }
        finally { ModErrors.Target = before; }
    }

    // Without HarmonyX's internal PatchInfo.AddTranspilers (a HarmonyX update), only the handoff is lost: an unpatch
    // of a handed-off method still goes through.
    [Test]
    public void AddTranspilersMissing_UnpatchOnHandedOff_StillUnpatches()
    {
        PatchHx("HandoffNoAddTranspilers");
        UmmBridge.DetourNative(M("HandoffNoAddTranspilers"), Ja("JaA"));
        Assert.That(UmmBridge.IsHandedOff(M("HandoffNoAddTranspilers")), Is.True);
        var field = typeof(JALibBody).GetField("AddTranspilers", BindingFlags.NonPublic | BindingFlags.Static)!;
        var saved = field.GetValue(null);
        field.SetValue(null, null);
        try
        {
            Assert.That(() => new Harmony("x").Unpatch(M("HandoffNoAddTranspilers"), HarmonyPatchType.All, "*"), Throws.Nothing);
            Assert.That(Log.Lines.Any(l => l.Contains("could not put JALib's body back") && l.Contains("HandoffNoAddTranspilers")), Is.True);
        }
        finally { field.SetValue(null, saved); }
    }

    // The hook releases a claim under the NativeDetours lock: a DetourNative already past AllowNativeDetour must see
    // that and hand off instead of writing over HarmonyX. The test holds that lock (reentrant for the HarmonyX patch
    // on this thread) while the detouring thread waits on it.
    [Test]
    public void ClaimReleased_WhileDetourWaits_HandsOff()
    {
        UmmBridge.ClaimNative(M("HandoffRace"));
        var gate = typeof(UmmBridge).GetField("NativeDetours", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Exception? failed = null;
        var detour = new System.Threading.Thread(() =>
        {
            try { UmmBridge.DetourNative(M("HandoffRace"), Ja("JaA")); }
            catch (Exception e) { failed = e; }
        });
        lock (gate)
        {
            detour.Start();
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while ((detour.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0 && waited.ElapsedMilliseconds < 5000)
                System.Threading.Thread.Yield();
            Assert.That(detour.ThreadState & System.Threading.ThreadState.WaitSleepJoin, Is.Not.EqualTo((System.Threading.ThreadState)0), "the detour never waited on the lock");
            Assert.That(UmmBridge.IsNativeOwned(M("HandoffRace")), Is.True, "still claimed while the detour waits");
            PatchHx("HandoffRace");
            Assert.That(UmmBridge.IsNativeOwned(M("HandoffRace")), Is.False, "the hook released the claim");
            Assert.That(UmmBridge.IsHandedOff(M("HandoffRace")), Is.False, "nothing to hand off yet: no native detour");
        }
        Assert.That(detour.Join(5000), Is.True);
        Assert.That(failed, Is.Null);
        Assert.That(((System.Collections.IDictionary)BridgeField("NativeDetours")).Contains(M("HandoffRace")), Is.False, "no native detour was written over HarmonyX");
        Assert.That(UmmBridge.IsHandedOff(M("HandoffRace")), Is.True, "the waiting detour re-decided and handed off (gap 1)");
        Assert.That(UmmTargets.HandoffRace(), Is.EqualTo("ja+hx"));
    }

    // A handoff refused at a HarmonyX update (by-ref return) is one warning, not one per update; HarmonyX's patch then
    // owns the entry.
    [Test]
    public void NativeByRef_HxUpdates_RefusalWarnedOnce()
    {
        var m = M("HandoffByRef");
        UmmBridge.ClaimNative(m);
        UmmBridge.DetourNative(m, Ja("JaByRef"));
        new Harmony(Hx).Patch(m, prefix: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(Nothing)));
        new Harmony(Hx).Unpatch(m, HarmonyPatchType.Prefix, Hx);
        new Harmony(Hx).Patch(m, prefix: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(Nothing)));
        Assert.That(UmmBridge.IsHandedOff(m), Is.False);
        Assert.That(Warnings("HandoffByRef\""), Has.Length.EqualTo(1));
    }

    /// <summary>Warnings naming <paramref name="part"/> (traces too only with CELESTINE_UMM_VERBOSE=1, so they're left out).</summary>
    static string[] Warnings(string part) => Log.Lines.Where(l => l.StartsWith("WARN ") && l.Contains(part)).ToArray();

    // A JALib detour on a routed method that can't be handed off (by-ref return) is lost: that is warned, not traced.
    [Test]
    public void RoutedByRef_NativeDetour_RefusalWarned()
    {
        var m = M("HandoffByRefRouted");
        Call("Transpile", Umm, m);
        UmmBridge.DetourNative(m, Ja("JaByRef"));
        Assert.That(Warnings("HandoffByRefRouted").Where(l => l.Contains("NOT applied")).ToArray(), Has.Length.EqualTo(1));
    }

    // Gap 2 refused (by-ref return), then JALib detours again: the entry is HarmonyX's now, so that is gap 1, refused
    // the same way and warned; no native detour is written over HarmonyX's.
    [Test]
    public void NativeRefused_LaterDetour_RefusedAsGap1()
    {
        var m = M("HandoffByRefLater");
        UmmBridge.ClaimNative(m);
        UmmBridge.DetourNative(m, Ja("JaByRef"));
        new Harmony(Hx).Patch(m, prefix: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(Nothing)));
        UmmBridge.DetourNative(m, Ja("JaByRef"));
        Assert.That(Warnings("HandoffByRefLater").Select(l => l.Contains("can't hand over") ? "gap 2" : l.Contains("NOT applied") ? "gap 1" : l),
            Is.EqualTo(new[] { "gap 2", "gap 1" }));
        Assert.That(((System.Collections.IDictionary)BridgeField("NativeDetours")).Contains(m), Is.False);
        Assert.That(UmmBridge.IsNativeOwned(m), Is.False);
        Assert.That(UmmBridge.IsHandedOff(m), Is.False);
    }

    // Without the wrapper-update hook (it failed to install), gap 1 still hands off, and HandOff itself reports the
    // HarmonyX rewrite already there.
    [Test]
    public void HookMissing_Gap1_StillReportsClash()
    {
        var d = ConflictTarget();
        var before = ModErrors.Target;
        ModErrors.Target = d;
        var hook = (MonoMod.RuntimeDetour.Hook)((Lazy<MonoMod.RuntimeDetour.Hook?>)typeof(JALibBody).GetField("UpdateWrapperHook", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Value!;
        hook.Undo();
        try
        {
            new Harmony(Hx).Patch(M("HandoffNoHook"), transpiler: HxModPatch(nameof(HxMod.Noop)));
            UmmBridge.DetourNative(M("HandoffNoHook"), Ja("JaA"));
            Assert.That(UmmTargets.HandoffNoHook(), Is.EqualTo("ja"));
            d.Pump();
            Assert.That(Conflicts(d, "hx"), Has.Length.EqualTo(1));
        }
        finally
        {
            hook.Apply();
            ModErrors.Target = before;
        }
    }

    // Gap 2 with HarmonyX's AddTranspilers gone: refused, and the slot is left as it was (none).
    [Test]
    public void NativeHandOff_AddToFails_LeavesNoSlot()
    {
        var m = M("HandoffNoAddNative");
        UmmBridge.ClaimNative(m);
        UmmBridge.DetourNative(m, Ja("JaA"));
        var field = typeof(JALibBody).GetField("AddTranspilers", BindingFlags.NonPublic | BindingFlags.Static)!;
        var saved = field.GetValue(null);
        field.SetValue(null, null);
        try { PatchHx("HandoffNoAddNative"); }
        finally { field.SetValue(null, saved); }
        Assert.That(JALibBody.ReplacementOf(m), Is.Null);
        Assert.That(UmmTargets.HandoffNoAddNative(), Is.EqualTo("base+hx"));
    }

    // After a rollback HarmonyX keeps the failing patch in its record, so every later update fails the same way: each
    // is retried (JALib's detour stays), but only a patch new since the last rollback is reported, and it is the one blamed.
    [Test]
    public void Rollback_LaterUpdates_ReportOnlyTheNewPatch()
    {
        var d = ConflictTarget();
        var before = ModErrors.Target;
        ModErrors.Target = d;
        try
        {
            var m = M("HandoffRetry");
            UmmBridge.ClaimNative(m);
            UmmBridge.DetourNative(m, Ja("JaA"));
            var hx = new Harmony(Hx);
            Assert.That(() => hx.Patch(m, transpiler: HxModPatch(nameof(HxMod.Throw))), Throws.Exception);
            Assert.That(() => hx.Unpatch(m, AccessTools.Method(typeof(HxMod), nameof(HxMod.Noop))), Throws.Exception, "HxMod.Throw is still in the record");
            Assert.That(() => hx.Patch(m, transpiler: new HarmonyMethod(typeof(HxMod2), nameof(HxMod2.Noop))), Throws.Exception);
            Assert.That(UmmTargets.HandoffRetry(), Is.EqualTo("ja"));
            Assert.That(UmmBridge.IsHandedOff(m), Is.False);
            d.Pump();
            Assert.That(Conflicts(d, "hx").Select(p => p.Count), Is.EqualTo(new[] { 1 }));
            Assert.That(Conflicts(d, "hx2"), Has.Length.EqualTo(1), "the newest patch is blamed");
            Assert.That(Log.Lines.Count(l => l.Contains("NOT applied") && l.Contains("HandoffRetry")), Is.EqualTo(2));
        }
        finally { ModErrors.Target = before; }
    }

    // The rollback's re-detour throws: HarmonyX's error is what the patcher sees, both are logged, and the method is
    // left neither handed off nor carrying the body.
    [Test]
    public void Rollback_RedetourThrows_KeepsBothErrors()
    {
        var m = M("HandoffRedetour");
        UmmBridge.ClaimNative(m);
        UmmBridge.DetourNative(m, Ja("JaA"));
        // A replacement that binds to the slot (compiled at first call) but can't be compiled: the native detour onto it throws.
        var type = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("JaBad"), System.Reflection.Emit.AssemblyBuilderAccess.Run)
            .DefineDynamicModule("JaBad").DefineType("JaBad", System.Reflection.TypeAttributes.Public | System.Reflection.TypeAttributes.Abstract | System.Reflection.TypeAttributes.Sealed);
        type.DefineMethod("Bad", System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static, typeof(string), Type.EmptyTypes).GetILGenerator().Emit(System.Reflection.Emit.OpCodes.Ret);
        var bad = type.CreateTypeInfo()!.GetMethod("Bad")!;
        var detours = (System.Collections.IDictionary)BridgeField("NativeDetours");
        lock (detours) detours[m] = (((ValueTuple<MonoMod.RuntimeDetour.NativeDetour, MethodBase>)detours[m]!).Item1, (MethodBase)bad);

        var e = Assert.Catch(() => new Harmony(Hx).Patch(m, transpiler: HxModPatch(nameof(HxMod.Throw))));
        Assert.That(e!.ToString(), Does.Contain("hx transpiler failed"), "the patcher sees HarmonyX's error");
        Assert.That(UmmBridge.IsHandedOff(m), Is.False);
        Assert.That(JALibBody.IsApplied(m), Is.False);
        Assert.That(Log.Lines.Any(l => l.Contains("HandoffRedetour") && l.Contains("hx transpiler failed") && l.Contains("could not be restored")), Is.True,
            string.Join("\n", Log.Lines.Where(l => l.Contains("HandoffRedetour"))));
    }

    static int _hxRuns, _throwOnRun;
    static readonly System.Collections.Generic.List<bool> HandedOffAtRun = new();

    /// <summary>Records whether its method counts as handed off at each rebuild; throws on run <see cref="_throwOnRun"/>.</summary>
    static System.Collections.Generic.IEnumerable<CodeInstruction> HxProbe(System.Collections.Generic.IEnumerable<CodeInstruction> code, MethodBase original)
    {
        HandedOffAtRun.Add(UmmBridge.IsHandedOff(original));
        if (++_hxRuns == _throwOnRun) throw new InvalidOperationException("hx probe failed");
        return code;
    }

    // Gap 1 with a routed UMM prefix: the mirror's unpatch fails. The body is on, so the method is handed off, the
    // mirror is no longer tracked, and the failure is a warning, not an exception out of JALib's detour.
    [Test]
    public void HandOff_MirrorUnpatchThrows_HandedOffAndWarned()
    {
        var m = M("HandoffMirrorFails");
        Call("Prefix", Umm, m);
        new Harmony(Hx).Patch(m, transpiler: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(HxProbe)));
        _hxRuns = 0;
        _throwOnRun = 2; // 1: the body's rebuild, 2: the mirror's unpatch
        Assert.That(() => UmmBridge.DetourNative(m, Ja("JaA")), Throws.Nothing);
        Assert.That(_hxRuns, Is.EqualTo(2));
        Assert.That(UmmBridge.IsHandedOff(m), Is.True);
        Assert.That(JALibBody.IsApplied(m), Is.True);
        Assert.That(((System.Collections.IDictionary)BridgeField("Routed")).Contains(m), Is.False, "the mirror is no longer tracked");
        Assert.That(Log.Lines.Count(l => l.Contains("HandoffMirrorFails") && l.Contains("hx probe failed")), Is.EqualTo(1));
    }

    // Gap 1: from the body's rebuild on, HarmonyX updates of the method see it handed off (the hook puts the body back
    // and reports clashes), the mirror's unpatch included.
    [Test]
    public void HandOff_InProgress_HookSeesHandedOff()
    {
        var m = M("HandoffInProgress");
        Call("Prefix", Umm, m);
        new Harmony(Hx).Patch(m, transpiler: new HarmonyMethod(typeof(UmmHarmonyTests), nameof(HxProbe)));
        HandedOffAtRun.Clear();
        UmmBridge.DetourNative(m, Ja("JaA"));
        Assert.That(HandedOffAtRun, Is.EqualTo(new[] { true, true }), "body's rebuild, mirror's unpatch");
    }

    // Reload teardown on a handed-off method: 0Harmony's rebuild without the mod's patch lands in the slot.
    [Test]
    public void UnpatchDeclaredIn_OnHandedOff_RebuildsSlot()
    {
        var m = M("HandoffDeclared");
        PatchHx("HandoffDeclared");
        UmmBridge.DetourNative(m, Ja("JaA"));
        Call("Prefix", Umm, m);
        Assert.That(UmmTargets.HandoffDeclared(), Is.EqualTo("umm+hx"));
        Assert.That(UmmBridge.UnpatchDeclaredIn(_patches.Assembly), Is.GreaterThan(0));
        Assert.That(UmmTargets.HandoffDeclared(), Is.EqualTo("base+hx"));
        Assert.That(UmmBridge.IsHandedOff(m), Is.True);
        Assert.That(JALibBody.IsApplied(m), Is.True);
    }

    // An assembly named JALib with one method marked [JALib.Core.Patch.JAPatch(typeof(target), method)].
    internal static void WriteJALibStandIn(string path, Type target, string method)
    {
        using var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("JALib", new Version(1, 0)), "JALib", ModuleKind.Dll);
        var m = a.MainModule;
        var typeRef = m.ImportReference(typeof(Type));
        var attr = new TypeDefinition("JALib.Core.Patch", "JAPatchAttribute", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, m.ImportReference(typeof(Attribute)));
        var ctor = new MethodDefinition(".ctor", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.HideBySig
            | Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName, m.TypeSystem.Void);
        ctor.Parameters.Add(new ParameterDefinition(typeRef));
        ctor.Parameters.Add(new ParameterDefinition(m.TypeSystem.String));
        ctor.Body.GetILProcessor().Emit(OpCodes.Ret);
        attr.Methods.Add(ctor);
        m.Types.Add(attr);

        var patches = new TypeDefinition("Mod", "Patches", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, m.TypeSystem.Object);
        var prefix = new MethodDefinition("Prefix", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.TypeSystem.Void);
        prefix.Body.GetILProcessor().Emit(OpCodes.Ret);
        var japatch = new CustomAttribute(ctor);
        japatch.ConstructorArguments.Add(new CustomAttributeArgument(typeRef, m.ImportReference(target)));
        japatch.ConstructorArguments.Add(new CustomAttributeArgument(m.TypeSystem.String, method));
        prefix.CustomAttributes.Add(japatch);
        patches.Methods.Add(prefix);
        m.Types.Add(patches);
        a.Write(path);
    }
}
