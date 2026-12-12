using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Celestine.Tests;

/// <summary>dist/0Harmony.dll, which build.sh makes with tools/HarmonyUmm and copies next to the test exe.</summary>
public class HarmonyUmmTests
{
    static string Output => Path.Combine(TestContext.CurrentContext.TestDirectory, "0Harmony.dll");

    static AssemblyDefinition Read()
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(TestContext.CurrentContext.TestDirectory);
        return AssemblyDefinition.ReadAssembly(Output, new ReaderParameters { AssemblyResolver = resolver });
    }

    [Test]
    public void Output_HasTheNameUmmModsReference()
    {
        using var asm = Read();
        Assert.That(asm.Name.Name, Is.EqualTo("0Harmony"));
        Assert.That(asm.Name.Version, Is.EqualTo(new System.Version(2, 3, 6, 0)));
        Assert.That(asm.MainModule.AssemblyReferences.Select(r => r.Name), Has.Member("Celestine.Core"));
    }

    [TestCase("HarmonyLib.PatchTools", "DetourMethod", "DetourNative")]
    [TestCase("HarmonyLib.AccessTools", "Identifiable", "Identifiable")]
    [TestCase("HarmonyLib.PatchFunctions", "UpdateWrapper", "RouteConflictUpdateWrapper")]
    [TestCase("HarmonyLib.HarmonySharedState", "UpdatePatchInfo", "OnPatchInfoUpdated")]
    [TestCase("HarmonyLib.Harmony", "Patch", "CorrectTarget")]
    public void Output_SitesCallUmmBridge(string type, string site, string hook)
    {
        using var asm = Read();
        var methods = asm.MainModule.GetType(type).Methods.Where(m => m.Name == site).ToList();
        Assert.That(methods, Is.Not.Empty);
        foreach (var m in methods)
        {
            var call = m.Body.Instructions.Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r
                && r.DeclaringType.FullName == "Celestine.UmmBridge");
            var target = (MethodReference)call.Operand;
            Assert.That(target.Name, Is.EqualTo(hook));
            // Resolves against the Celestine.Core.dll next to the test exe: the signature matches the real stub.
            Assert.That(target.Resolve(), Is.Not.Null, $"{site} -> {hook} does not resolve");
        }
    }

    // JALib's reverse-patched two-argument copies of UpdatePatchInfo rely on this exact prologue (see tools/HarmonyUmm).
    [Test]
    public void UpdatePatchInfo_StartsWithShortFormHookCall()
    {
        using var asm = Read();
        var body = asm.MainModule.GetType("HarmonyLib.HarmonySharedState").Methods.Single(m => m.Name == "UpdatePatchInfo").Body.Instructions;
        Assert.That(body.Take(3).Select(i => i.OpCode), Is.EqualTo(new[] { OpCodes.Ldarg_0, OpCodes.Ldarg_2, OpCodes.Call }));
        Assert.That(((MethodReference)body[2].Operand).Name, Is.EqualTo("OnPatchInfoUpdated"));
    }
}
