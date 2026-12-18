using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

namespace Celestine.Tests;

public class ModAssembliesTests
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
        ModAssemblies.Init(_cache, Log = new ListLog());
        ModAssemblies.Register(_mod, ModKind.Umm);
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
    string Plain(string name, string? dir = null, Version? version = null)
    {
        var p = Path.Combine(dir ?? _mod, name + ".dll");
        using var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, version ?? new Version(1, 0)), name, ModuleKind.Dll);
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

    // A mod that compares its loaded code with its file (AWC Submission Helper) must find them equal, and Cecil
    // renumbers tokens in every method it writes back, so a first load never goes through it.
    [Test]
    public void Umm_LoadsItsFileUnmodified()
    {
        var p = CopyFixture();
        var runs = ModAssemblies.PatchRuns;
        var asm = ModAssemblies.Load(p);
        Assert.That(ModAssemblies.Rewrite(p), Is.Null);
        Assert.That(ModAssemblies.PatchRuns, Is.EqualTo(runs), "not even read with Cecil");
        Assert.That(asm.GetReferencedAssemblies().Select(r => r.Name), Does.Contain("0Harmony").And.Not.Contain("0HarmonyX").And.Not.Contain("Celestine.Core"));

        using var file = AssemblyDefinition.ReadAssembly(p);
        Assert.That(asm.ManifestModule.ModuleVersionId, Is.EqualTo(file.MainModule.Mvid));
        var raw = File.ReadAllBytes(p);
        var compared = 0;
        foreach (var m in file.MainModule.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
        {
            var il = asm.ManifestModule.ResolveMethod(m.MetadataToken.ToInt32())!.GetMethodBody()!.GetILAsByteArray()!;
            Assert.That(il, Is.EqualTo(RawIl(raw, m.RVA)), m.FullName);
            compared++;
        }
        Assert.That(compared, Is.GreaterThan(20));
    }

    // The IL bytes at an RVA, straight from the file (ECMA-335 II.25.4: tiny or fat method header).
    static byte[] RawIl(byte[] pe, int rva)
    {
        int nt = BitConverter.ToInt32(pe, 0x3c), sections = nt + 24 + BitConverter.ToUInt16(pe, nt + 20);
        for (int i = 0; i < BitConverter.ToUInt16(pe, nt + 6); i++)
        {
            int s = sections + i * 40, va = BitConverter.ToInt32(pe, s + 12);
            if (rva < va || rva >= va + BitConverter.ToInt32(pe, s + 16)) continue;
            int at = rva - va + BitConverter.ToInt32(pe, s + 20);
            bool tiny = (pe[at] & 3) == 2;
            return pe.Skip(tiny ? at + 1 : at + 12).Take(tiny ? pe[at] >> 2 : BitConverter.ToInt32(pe, at + 4)).ToArray();
        }
        throw new ArgumentException("no section holds RVA " + rva);
    }

    [Test]
    public void Umm_BindsToCelestinesUmmHarmony()
    {
        var asm = ModAssemblies.Load(CopyFixture());
        var field = asm.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
            .SelectMany(m => m.GetMethodBody()?.LocalVariables.Select(v => v.LocalType) ?? Type.EmptyTypes).First(t => t.Namespace == "HarmonyLib");
        Assert.That(field.Assembly.GetReferencedAssemblies().Select(r => r.Name), Does.Contain("Celestine.Core"), "the build tools/HarmonyUmm makes, not HarmonyX");
    }

    [Test]
    public void Rewrite_UntouchedAssemblyKeepsOriginalLocationAndIsNotCached()
    {
        var p = Plain("Untouched");
        ModAssemblies.Register(_mod, ModKind.Native);
        Assert.That(ModAssemblies.Rewrite(p, ModKind.Native), Is.Null);
        var asm = ModAssemblies.Load(p);
        Assert.That(asm.Location, Is.EqualTo(Path.GetFullPath(p)));
        Assert.That(Directory.GetFiles(_cache).Select(Path.GetFileName), Has.All.EndsWith(".none"), "only the marker, never the assembly");
    }

    [Test]
    public void Location_IsTheModFile()
    {
        var p = CopyFixture();
        var asm = ModAssemblies.Load(p);
        Assert.That(asm.Location, Is.EqualTo(p), "loaded from bytes, but not seen as such");
        var where = (string)asm.GetType("Fixtures.UmmMod.Entry")!.GetMethod("WhereAmI")!.Invoke(null, null)!;
        Assert.That(Path.GetDirectoryName(where), Is.EqualTo(_mod));
        Assert.That(typeof(string).Assembly.Location, Does.EndWith("mscorlib.dll"), "the runtime's own are untouched");
    }

    // Topaz 1.3.6 (folder Bismuth) shipped PrismLib.UI 0.3.10 and Sapphire 1.0.0-a12 needs the 1.0.1 it ships itself.
    [Test]
    public void Resolve_TakesTheNewestCopyAModBundles()
    {
        var first = Path.Combine(_root, "Mods", "Bismuth");
        var second = Path.Combine(_root, "Mods", "Sapphire");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        ModAssemblies.Register(first, ModKind.Umm);
        ModAssemblies.Register(second, ModKind.Umm);
        Plain("SharedLibOld", first, new Version(0, 3, 10, 0));
        var newer = Plain("SharedLibOld", second, new Version(1, 0, 1, 0));
        var asm = ModAssemblies.Resolve("SharedLibOld");
        Assert.That(asm?.GetName().Version, Is.EqualTo(new Version(1, 0, 1, 0)));
        Assert.That(Log.Lines, Has.Some.Contains(newer));
    }

    [Test]
    public void Resolve_KeepsTheFirstFolderAmongEqualVersions()
    {
        var first = Path.Combine(_root, "Mods", "A");
        var second = Path.Combine(_root, "Mods", "B");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        ModAssemblies.Register(first, ModKind.Umm);
        ModAssemblies.Register(second, ModKind.Umm);
        var p = Plain("SharedLibSame", first);
        Plain("SharedLibSame", second);
        ModAssemblies.Resolve("SharedLibSame");
        Assert.That(Log.Lines, Has.Some.Contains(p));
    }

    [Test]
    public void Resolve_SiblingTwice_ReturnsSameAssembly()
    {
        var p = Plain("SiblingDep");
        var first = ModAssemblies.Resolve("SiblingDep");
        Assert.That(first, Is.Not.Null);
        Assert.That(ModAssemblies.Resolve("SiblingDep"), Is.SameAs(first));
        Assert.That(ModAssemblies.Load(p), Is.SameAs(first));
        Assert.That(ModAssemblies.Resolve("System.Core"), Is.SameAs(AppDomain.CurrentDomain.GetAssemblies().First(x => x.GetName().Name == "System.Core")));
        Assert.That(ModAssemblies.Resolve("NotThere"), Is.Null);
    }

    [Test]
    public void SiblingReferencingHarmony_IsUnmodifiedToo()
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

        var mainAsm = ModAssemblies.Load(mainPath);
        var type = (Type)mainAsm.GetType("N.M")!.GetMethod("Get")!.Invoke(null, null)!;
        var refs = type.Assembly.GetReferencedAssemblies().Select(r => r.Name).ToList();
        Assert.That(refs, Does.Contain("0Harmony").And.Not.Contain("0HarmonyX"));
        Assert.That(ModAssemblies.Resolve("Sib"), Is.SameAs(type.Assembly));
    }

    [Test]
    public void Untouched_SecondLoadSkipsCecil()
    {
        var p = Plain("Quiet");
        var runs = ModAssemblies.PatchRuns;
        Assert.That(ModAssemblies.Rewrite(p, ModKind.Melon), Is.Null);
        Assert.That(ModAssemblies.PatchRuns, Is.EqualTo(runs + 1));
        Assert.That(Directory.GetFiles(_cache).Single(), Does.EndWith(".none"));
        Assert.That(ModAssemblies.Rewrite(p, ModKind.Melon), Is.Null);
        Assert.That(ModAssemblies.PatchRuns, Is.EqualTo(runs + 1));
    }

    [Test]
    public void CacheHit_DoesNotRewriteAgain()
    {
        var p = Write(ProbeDef("Cached", harmony: true), Path.Combine(_mod, "Cached.dll"));
        var runs = ModAssemblies.PatchRuns;
        Assert.That(ModAssemblies.Rewrite(p, ModKind.Melon), Is.Not.Null);
        Assert.That(ModAssemblies.PatchRuns, Is.EqualTo(runs + 1));
        var cached = Directory.GetFiles(_cache).Single();
        File.SetLastWriteTimeUtc(cached, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = File.GetLastWriteTimeUtc(cached);
        Assert.That(ModAssemblies.Rewrite(p, ModKind.Melon), Is.Not.Null);
        Assert.That(ModAssemblies.PatchRuns, Is.EqualTo(runs + 1), "second load must not rewrite");
        Assert.That(File.GetLastWriteTimeUtc(cached), Is.EqualTo(before));
        Assert.That(Directory.GetFiles(_cache), Has.Length.EqualTo(1));
    }

    // Probe(name): N.T.Where() returns typeof(T).Assembly.Location; N.T.One() returns 'one'. Optionally references Harmony 2.
    static AssemblyDefinition ProbeDef(string name, int one = 1, bool harmony = false)
    {
        var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);
        var m = a.MainModule;
        var t = new TypeDefinition("N", "T", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed, m.TypeSystem.Object);
        var where = new MethodDefinition("Where", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.TypeSystem.String);
        var il = where.Body.GetILProcessor();
        il.Emit(OpCodes.Ldtoken, t);
        il.Emit(OpCodes.Call, m.ImportReference(typeof(Type).GetMethod("GetTypeFromHandle")));
        il.Emit(OpCodes.Callvirt, m.ImportReference(typeof(Type).GetMethod("get_Assembly")));
        il.Emit(OpCodes.Callvirt, m.ImportReference(typeof(Assembly).GetMethod("get_Location")));
        il.Emit(OpCodes.Ret);
        var o = new MethodDefinition("One", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.TypeSystem.Int32);
        il = o.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4, one);
        il.Emit(OpCodes.Ret);
        t.Methods.Add(where);
        t.Methods.Add(o);
        m.Types.Add(t);
        if (harmony) m.AssemblyReferences.Add(new AssemblyNameReference("0Harmony", new Version(2, 4, 3, 0)));
        return a;
    }

    // A "Dep.Call()" assembly that returns Target.One() of the given probe.
    static AssemblyDefinition DepDef(string name, AssemblyDefinition target)
    {
        var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);
        var m = a.MainModule;
        var t = new TypeDefinition("N", "Dep", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed, m.TypeSystem.Object);
        var call = new MethodDefinition("Call", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, m.TypeSystem.Int32);
        var il = call.Body.GetILProcessor();
        il.Emit(OpCodes.Call, m.ImportReference(target.MainModule.GetType("N.T").Methods.Single(x => x.Name == "One")));
        il.Emit(OpCodes.Ret);
        t.Methods.Add(call);
        m.Types.Add(t);
        return a;
    }

    static string Write(AssemblyDefinition a, string path)
    {
        a.Write(path);
        a.Dispose();
        return path;
    }

    static object Invoke(Assembly a, string type, string method) => a.GetType(type, true)!.GetMethod(method)!.Invoke(null, null)!;

    [Test]
    public void Native_ByteLoaded_LocationIsModFile()
    {
        var p = Write(ProbeDef("NatLoc"), Path.Combine(_mod, "NatLoc.dll"));
        ModAssemblies.Register(_mod, ModKind.Native);
        var asm = ModAssemblies.Load(p);
        Assert.That(Invoke(asm, "N.T", "Where"), Is.EqualTo(p));
        Assert.That(ModAssemblies.IsMod(asm), Is.False, "UmmBridge routes UMM mods' patches only");
    }

    [Test]
    public void Melon_ByteLoaded_LocationIsDll()
    {
        var p = Write(ProbeDef("MelLoc"), Path.Combine(_root, "Mods", "MelLoc.dll"));
        ModAssemblies.Register(p, ModKind.Melon);
        var asm = ModAssemblies.Load(p);
        Assert.That(Invoke(asm, "N.T", "Where"), Is.EqualTo(p));
    }

    // Melon and native mods are built against HarmonyX under its own name, which UMM's Harmony has here.
    [TestCase(ModKind.Melon)]
    [TestCase(ModKind.Native)]
    public void MelonAndNative_HarmonyReference_GoesToHarmonyX(ModKind kind)
    {
        var p = Write(ProbeDef("Hx" + kind, harmony: true), Path.Combine(_root, "Mods", "Hx" + kind + ".dll"));
        ModAssemblies.Register(p, kind);
        using var a = Read(ModAssemblies.Rewrite(p, kind)!);
        var names = a.MainModule.AssemblyReferences.Select(r => r.Name).ToList();
        Assert.That(names, Does.Contain("0HarmonyX").And.Not.Contain("0Harmony"));
    }

    // Quartz's Melon is a bootstrap that LoadFroms its real code out of UserData: that code is built against 0Harmony
    // too, and must get HarmonyX like the bootstrap, not UMM's Harmony.
    [Test]
    public void LoadFrom_OutsideModFolders_GoesToHarmonyX()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "UserData", "Boot")).FullName;
        var sib = ProbeDef("BootSib", 7);
        var depDef = DepDef("BootReal", sib);
        depDef.MainModule.AssemblyReferences.Add(new AssemblyNameReference("0Harmony", new Version(2, 3, 6, 0)));
        Write(sib, Path.Combine(dir, "BootSib.dll"));
        var real = Write(depDef, Path.Combine(dir, "BootReal.dll"));

        var asm = Assembly.LoadFrom(real);
        Assert.That(asm.GetReferencedAssemblies().Select(r => r.Name), Does.Contain("0HarmonyX").And.Not.Contain("0Harmony"));
        Assert.That(asm.Location, Is.EqualTo(real));
        Assert.That(ModAssemblies.IsMod(asm), Is.False, "UmmBridge routes UMM mods' patches only");
        Assert.That(Assembly.LoadFrom(real), Is.SameAs(asm), "one identity");
        Assert.That(Invoke(asm, "N.Dep", "Call"), Is.EqualTo(7), "its sibling is found, as for a runtime LoadFrom");
    }

    [Test]
    public void LoadFrom_ByUmmMod_OutsideModFolders_IsUnmodified()
    {
        var boot = ModAssemblies.Load(CopyFixture()).GetType("Fixtures.UmmMod.Bootstrap")!.GetMethod("LoadSibling")!;
        var dir = Directory.CreateDirectory(Path.Combine(_root, "Elsewhere")).FullName;
        var p = Write(ProbeDef("UmmElsewhere", harmony: true), Path.Combine(dir, "UmmElsewhere.dll"));
        var asm = (Assembly)boot.Invoke(null, new object[] { p })!;
        Assert.That(asm.GetReferencedAssemblies().Select(r => r.Name), Does.Contain("0Harmony").And.Not.Contain("0HarmonyX"));
    }

    [Test]
    public void LoadFresh_ReturnsNewCopy_ResolveReturnsNewest()
    {
        var p = Write(ProbeDef("Fresh"), Path.Combine(_mod, "Fresh.dll"));
        ModAssemblies.Register(_mod, ModKind.Native);
        var first = ModAssemblies.Load(p);
        Assert.That(first.GetName().Name, Is.EqualTo("Fresh"), "the first load keeps the real name");
        var second = ModAssemblies.LoadFresh(p, new Dictionary<string, string> { ["Fresh"] = "Fresh.r2" });
        Assert.That(second, Is.Not.SameAs(first));
        Assert.That(second.GetName().Name, Is.EqualTo("Fresh.r2"));
        Assert.That(second.ManifestModule.ModuleVersionId, Is.Not.EqualTo(first.ManifestModule.ModuleVersionId), "UMM's Harmony tells copies apart by MVID");
        Assert.That(ModAssemblies.Resolve("Fresh"), Is.SameAs(second));
        Assert.That(second.Location, Is.EqualTo(p));
        Assert.That(Invoke(second, "N.T", "Where"), Is.EqualTo(p));
    }

    [Test]
    public void LoadFresh_RenamesCopy_AndRewritesReferences()
    {
        ModAssemblies.Register(_mod, ModKind.Native);
        var m1 = ProbeDef("RenM", 1);
        var dep = Write(DepDef("RenDep", m1), Path.Combine(_mod, "RenDep.dll"));
        var m = Write(m1, Path.Combine(_mod, "RenM.dll"));
        ModAssemblies.Load(m);
        var d1 = ModAssemblies.Load(dep);
        Assert.That(Invoke(d1, "N.Dep", "Call"), Is.EqualTo(1));

        var m2 = ProbeDef("RenM", 2);
        Write(m2, m);
        var map = new Dictionary<string, string> { ["RenM"] = "RenM.r2", ["RenDep"] = "RenDep.r2" };
        var mFresh = ModAssemblies.LoadFresh(m, map);
        var dFresh = ModAssemblies.LoadFresh(dep, map);
        Assert.That(Invoke(dFresh, "N.Dep", "Call"), Is.EqualTo(2), "the dependent runs the reloaded code");
        Assert.That(Invoke(d1, "N.Dep", "Call"), Is.EqualTo(1), "the old generation is untouched");
        Assert.That(dFresh.GetReferencedAssemblies().Select(r => r.Name), Does.Contain("RenM.r2"));
        Assert.That(Invoke(mFresh, "N.T", "One"), Is.EqualTo(2));
    }

    // Without its own name in the map the copy keeps the loaded name, and Mono hands back the stale assembly.
    [Test]
    public void LoadFresh_MapWithoutOwnName_Throws()
    {
        var p = Write(ProbeDef("NoSelf"), Path.Combine(_mod, "NoSelf.dll"));
        ModAssemblies.Register(_mod, ModKind.Native);
        ModAssemblies.Load(p);
        Assert.That(() => ModAssemblies.LoadFresh(p, new Dictionary<string, string> { ["Other"] = "Other.r2" }),
            Throws.ArgumentException.With.Message.Contains("NoSelf"));
    }

    [Test]
    public void LoadFresh_ChangedBytes_NewCacheEntry()
    {
        var p = Path.Combine(_mod, "Keyed.dll");
        Write(ProbeDef("Keyed", 1), p);
        var r2 = new Dictionary<string, string> { ["Keyed"] = "Keyed.r2" };
        ModAssemblies.Rewrite(p, ModKind.Native, r2);
        Assert.That(Directory.GetFiles(_cache), Has.Length.EqualTo(1));
        ModAssemblies.Rewrite(p, ModKind.Native, r2);
        Assert.That(Directory.GetFiles(_cache), Has.Length.EqualTo(1), "same bytes, same map: a hit");
        ModAssemblies.Rewrite(p, ModKind.Native, new Dictionary<string, string> { ["Keyed"] = "Keyed.r3" });
        Assert.That(Directory.GetFiles(_cache), Has.Length.EqualTo(2), "another map: another entry");
        Write(ProbeDef("Keyed", 2), p);
        ModAssemblies.Rewrite(p, ModKind.Native, r2);
        Assert.That(Directory.GetFiles(_cache), Has.Length.EqualTo(3), "changed bytes: another entry");
    }
}
