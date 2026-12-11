using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Celestine.Tests;

public class UmmAssembliesTests
{
    ListLog Log = null!;
    string _root = "", _mod = "", _cache = "";
    static string Fixture => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Fixtures.UmmMod.dll");

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "umm " + Guid.NewGuid().ToString("N"));
        _mod = Path.Combine(_root, "Mods", "Fixture");
        _cache = Path.Combine(_root, "Cache");
        Directory.CreateDirectory(_mod);
        UmmAssemblies.Init(_cache, Log = new ListLog());
        UmmAssemblies.Register(_mod);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    string CopyFixture()
    {
        var p = Path.Combine(_mod, "Fixtures.UmmMod.dll");
        File.Copy(Fixture, p);
        return p;
    }

    // A minimal assembly that references neither Harmony nor get_Location.
    string Plain(string name)
    {
        var p = Path.Combine(_mod, name + ".dll");
        using var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);
        a.MainModule.Types.Add(new TypeDefinition("N", "T", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, a.MainModule.TypeSystem.Object));
        a.Write(p);
        return p;
    }

    static AssemblyDefinition Read(byte[] b) => AssemblyDefinition.ReadAssembly(new MemoryStream(b));

    [Test]
    public void Key_ChangesWithBytesAndVersion()
    {
        var a = RewriteCache.Key(new byte[] { 1, 2 }, new Version(1, 0, 0, 0));
        Assert.That(a, Does.Match("^[0-9a-f]{64}"));
        Assert.That(a, Does.EndWith("-1.0.0.0-r" + RewriteCache.RewriteSchema), "a rewrite change invalidates old entries without a version bump");
        Assert.That(RewriteCache.Key(new byte[] { 1, 2 }, new Version(1, 0, 0, 0)), Is.EqualTo(a));
        Assert.That(RewriteCache.Key(new byte[] { 1, 3 }, new Version(1, 0, 0, 0)), Is.Not.EqualTo(a));
        Assert.That(RewriteCache.Key(new byte[] { 1, 2 }, new Version(1, 0, 1, 0)), Is.Not.EqualTo(a));
    }

    [Test]
    public void Rewrite_RenamesHarmonyReference()
    {
        using var a = Read(UmmAssemblies.Rewrite(CopyFixture())!);
        var names = a.MainModule.AssemblyReferences.Select(r => r.Name).ToList();
        Assert.That(names, Does.Contain("0Harmony_UMM"));
        Assert.That(names, Does.Not.Contain("0Harmony"));
    }

    [Test]
    public void Rewrite_RedirectsPatchCalls()
    {
        using var a = Read(UmmAssemblies.Rewrite(CopyFixture())!);
        var calls = a.MainModule.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>().ToList();
        Assert.That(calls.Any(c => c.DeclaringType.FullName == "HarmonyLib.Harmony" && c.Name == "Patch"), Is.False);
        Assert.That(calls.Any(c => c.DeclaringType.FullName == "Celestine.UmmBridge" && c.Name == "ProxyPatch"), Is.True);
        Assert.That(calls.Any(c => c.DeclaringType.FullName == "System.Reflection.Assembly" && c.Name == "get_Location"), Is.False);
    }

    [Test]
    public void Rewrite_UntouchedAssemblyKeepsOriginalLocationAndIsNotCached()
    {
        var p = Plain("Untouched");
        Assert.That(UmmAssemblies.Rewrite(p), Is.Null);
        var asm = UmmAssemblies.Load(p);
        Assert.That(UmmAssemblies.Location(asm), Is.EqualTo(Path.GetFullPath(p)));
        Assert.That(Directory.GetFiles(_cache).Select(Path.GetFileName), Has.All.EndsWith(".none"), "only the marker, never the assembly");
    }

    [Test]
    public void Location_ReturnsModFolderForCachedAssembly()
    {
        var p = CopyFixture();
        var asm = UmmAssemblies.Load(p);
        Assert.That(asm.Location, Is.Empty, "loaded from bytes");
        var where = (string)asm.GetType("Fixtures.UmmMod.Entry")!.GetMethod("WhereAmI")!.Invoke(null, null)!;
        Assert.That(Path.GetDirectoryName(where), Is.EqualTo(_mod));
        Assert.That(UmmAssemblies.Location(asm), Is.EqualTo(p));
    }

    [Test]
    public void Resolve_SiblingTwice_ReturnsSameAssembly()
    {
        var p = Plain("SiblingDep");
        var first = UmmAssemblies.Resolve("SiblingDep");
        Assert.That(first, Is.Not.Null);
        Assert.That(UmmAssemblies.Resolve("SiblingDep"), Is.SameAs(first));
        Assert.That(UmmAssemblies.Load(p), Is.SameAs(first));
        Assert.That(UmmAssemblies.Resolve("System.Core"), Is.SameAs(AppDomain.CurrentDomain.GetAssemblies().First(x => x.GetName().Name == "System.Core")));
        Assert.That(UmmAssemblies.Resolve("NotThere"), Is.Null);
    }

    [Test]
    public void UntouchedMain_SiblingReferencingHarmony_IsRewritten()
    {
        var sibPath = Path.Combine(_mod, "Sib.dll");
        using var sib = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Sib", new Version(1, 0)), "Sib", ModuleKind.Dll);
        var st = new TypeDefinition("N", "S", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, sib.MainModule.TypeSystem.Object);
        sib.MainModule.Types.Add(st);
        sib.MainModule.AssemblyReferences.Add(new AssemblyNameReference("0Harmony", new Version(2, 4, 3, 0)));
        sib.Write(sibPath);

        var mainPath = Path.Combine(_mod, "Main.dll");
        using (var main = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Main", new Version(1, 0)), "Main", ModuleKind.Dll))
        {
            var m = main.MainModule;
            var t = new TypeDefinition("N", "M", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed, m.TypeSystem.Object);
            var get = new MethodDefinition("Get", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.ImportReference(typeof(Type)));
            var il = get.Body.GetILProcessor();
            il.Emit(OpCodes.Ldtoken, m.ImportReference(st));
            il.Emit(OpCodes.Call, m.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle")));
            il.Emit(OpCodes.Ret);
            t.Methods.Add(get);
            m.Types.Add(t);
            main.Write(mainPath);
        }

        var mainAsm = UmmAssemblies.Load(mainPath);
        var type = (Type)mainAsm.GetType("N.M")!.GetMethod("Get")!.Invoke(null, null)!;
        var refs = type.Assembly.GetReferencedAssemblies().Select(r => r.Name).ToList();
        Assert.That(refs, Does.Contain("0Harmony_UMM"));
        Assert.That(refs, Does.Not.Contain("0Harmony"));
        Assert.That(UmmAssemblies.Resolve("Sib"), Is.SameAs(type.Assembly));
    }

    [Test]
    public void Untouched_SecondLoadSkipsCecil()
    {
        var p = Plain("Quiet");
        var runs = UmmAssemblies.PatchRuns;
        Assert.That(UmmAssemblies.Rewrite(p), Is.Null);
        Assert.That(UmmAssemblies.PatchRuns, Is.EqualTo(runs + 1));
        Assert.That(Directory.GetFiles(_cache).Single(), Does.EndWith(".none"));
        Assert.That(UmmAssemblies.Rewrite(p), Is.Null);
        Assert.That(UmmAssemblies.PatchRuns, Is.EqualTo(runs + 1));
    }

    [Test]
    public void CacheHit_DoesNotRewriteAgain()
    {
        var p = CopyFixture();
        var runs = UmmAssemblies.PatchRuns;
        Assert.That(UmmAssemblies.Rewrite(p), Is.Not.Null);
        Assert.That(UmmAssemblies.PatchRuns, Is.EqualTo(runs + 1));
        var cached = Directory.GetFiles(_cache).Single();
        File.SetLastWriteTimeUtc(cached, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = File.GetLastWriteTimeUtc(cached);
        Assert.That(UmmAssemblies.Rewrite(p), Is.Not.Null);
        Assert.That(UmmAssemblies.PatchRuns, Is.EqualTo(runs + 1), "second load must not rewrite");
        Assert.That(File.GetLastWriteTimeUtc(cached), Is.EqualTo(before));
        Assert.That(Directory.GetFiles(_cache), Has.Length.EqualTo(1));
    }
}
