using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Celestine.Tests;

// Reload basis: Mono binds a reference to the first loaded assembly with that simple name (version ignored,
// AssemblyResolve never fires), so each reload generation needs a distinct name (<Name>.r<N>) and rewritten references.
[NonParallelizable]
public class ReloadSpikeTests
{
    static byte[] Bytes(AssemblyDefinition a)
    {
        var ms = new MemoryStream();
        a.Write(ms);
        return ms.ToArray();
    }

    // Fixtures.Target renamed to 'name' (nothing else in the domain has it); constant 'one' is the value One() returns.
    static AssemblyDefinition Target(string name, int one)
    {
        var path = new Uri(typeof(Fixtures.Target).Assembly.CodeBase).LocalPath;
        var a = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(path)));
        a.Name.Name = name;
        a.MainModule.Name = name + ".dll";
        if (one == 2) a.MainModule.GetType("Fixtures.Target").Methods.Single(m => m.Name == "One")
            .Body.Instructions.Single(i => i.OpCode == OpCodes.Ldc_I4_1).OpCode = OpCodes.Ldc_I4_2;
        return a;
    }

    // "SpikeDep" with Dep.Call() => Target.One() and Dep.TypeOf() => typeof(Target), referencing 'target' by its current name.
    static byte[] Dependent(AssemblyDefinition target)
    {
        using var d = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("SpikeDep", new Version(1, 0)), "SpikeDep", ModuleKind.Dll);
        var m = d.MainModule;
        var t = new TypeDefinition("N", "Dep", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed, m.TypeSystem.Object);
        var tt = target.MainModule.GetType("Fixtures.Target");
        var call = new MethodDefinition("Call", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.TypeSystem.Int32);
        var il = call.Body.GetILProcessor();
        il.Emit(OpCodes.Call, m.ImportReference(tt.Methods.Single(x => x.Name == "One")));
        il.Emit(OpCodes.Ret);
        var typeOf = new MethodDefinition("TypeOf", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.ImportReference(typeof(Type)));
        il = typeOf.Body.GetILProcessor();
        il.Emit(OpCodes.Ldtoken, m.ImportReference(tt));
        il.Emit(OpCodes.Call, m.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle")));
        il.Emit(OpCodes.Ret);
        t.Methods.Add(call);
        t.Methods.Add(typeOf);
        m.Types.Add(t);
        return Bytes(d);
    }

    static object Call(Assembly d, string method) => d.GetType("N.Dep")!.GetMethod(method)!.Invoke(null, null)!;

    // Loads A1 + D1, then A2 (named a2Name) + D2 (reference to a2Name); returns D1, D2 results and A2.
    static (int d1, int d2, int d1Again, bool d2SeesA2, int resolveCalls) Reload(string a1Name, string a2Name)
    {
        var a1Def = Target(a1Name, 1);
        var a2Def = Target(a2Name, 2);
        var a1 = Assembly.Load(Bytes(a1Def));
        var current = a1;
        var calls = 0;
        ResolveEventHandler h = (_, e) => { calls++; return current; };
        AppDomain.CurrentDomain.AssemblyResolve += h;
        try
        {
            var d1 = Assembly.Load(Dependent(a1Def));
            var r1 = (int)Call(d1, "Call");
            var a2 = Assembly.Load(Bytes(a2Def));
            current = a2;
            var d2 = Assembly.Load(Dependent(a2Def));
            var r2 = (int)Call(d2, "Call");
            return (r1, r2, (int)Call(d1, "Call"), (Type)Call(d2, "TypeOf") == a2.GetType("Fixtures.Target"), calls);
        }
        finally { AppDomain.CurrentDomain.AssemblyResolve -= h; }
    }

    [Test]
    public void SameNameCopy_IsNotRebound()
    {
        var r = Reload("SpikeTarget", "SpikeTarget");
        Assert.That(r.d1, Is.EqualTo(1));
        Assert.That(r.d2, Is.EqualTo(1), "Mono binds D2 to the first same-name copy");
        Assert.That(r.d2SeesA2, Is.False);
        Assert.That(r.resolveCalls, Is.EqualTo(0), "AssemblyResolve never fires for a loaded name");
    }

    [Test]
    public void RenamedCopy_IsBoundByFreshDependent()
    {
        var r = Reload("SpikeTargetB", "SpikeTargetB.r2");
        Assert.That(r.d1, Is.EqualTo(1));
        Assert.That(r.d2, Is.EqualTo(2));
        Assert.That(r.d1Again, Is.EqualTo(1));
        Assert.That(r.d2SeesA2, Is.True, "type identity holds between D2 and A2");
    }
}
