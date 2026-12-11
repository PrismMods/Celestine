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
/// Fixtures.UmmMod loaded rewritten through ModAssemblies, its Harmony 2.3.6 calls going through 0Harmony_UMM and
/// UmmBridge, side by side with HarmonyX patches made here: one runtime per method entry.
/// </summary>
public class UmmHarmonyTests
{
    const string Umm = "celestine.tests.umm", Hx = "celestine.tests.hx";
    static Type _patches = null!;
    string _root = "";

    [OneTimeSetUp]
    public void LoadFixture()
    {
        _root = Path.Combine(Path.GetTempPath(), "umm-harmony " + Guid.NewGuid().ToString("N"));
        var mod = Path.Combine(_root, "Mods", "Fixture");
        Directory.CreateDirectory(mod);
        var dll = Path.Combine(mod, "Fixtures.UmmMod.dll");
        File.Copy(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.UmmMod.dll"), dll);
        ModAssemblies.Init(Path.Combine(_root, "Cache"), new ListLog());
        _patches = ModAssemblies.Load(dll).GetType("Fixtures.UmmMod.Patches", true)!;
    }

    [OneTimeTearDown]
    public void DeleteRoot() => Directory.Delete(_root, true);

    [TearDown]
    public void UnpatchBoth()
    {
        Call("Remove", Umm);
        new Harmony(Hx).UnpatchSelf();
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

    // A [JAPatch] target found by the JALib scan is claimed natively: UMM patches on it stay in 0Harmony_UMM's own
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

    // 0Harmony_UMM builds a claimed method's replacement itself, so a patch it refuses fails inside Patch: the mod sees
    // Harmony's exception, and nothing is left behind on either side.
    [Test]
    public void FailingPatch_ThrowsOutOfPatch_AndLeavesNothingApplied()
    {
        Assert.That(UmmBridge.ClaimNative(M("BadPatched")), Is.True);
        Assert.That(() => Call("BadPrefix", Umm, M("BadPatched")), Throws.Exception.With.Message.Contains("\"nosuch\" not found"));
        Assert.That(UmmTargets.BadPatched(), Is.EqualTo("base"));
        Assert.That(Harmony.GetPatchInfo(M("BadPatched")), Is.Null, "nothing on HarmonyX");
        Assert.That(Call("Owners", M("BadPatched")), Is.Empty, "nothing in 0Harmony_UMM's registry");
    }

    [Test]
    public void ClassProcessor_UnannotatedClass_IsSkippedLikeUmmHarmony()
        => Assert.That(Call("ProcessUnannotated", Umm), Is.Null);

    [Test]
    public void NullOriginal_ThrowsLikeHarmony()
        => Assert.That(() => Call("Prefix", Umm, null!), Throws.TypeOf<NullReferenceException>().With.Message.EqualTo("Null method for " + Umm));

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
