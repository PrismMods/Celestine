using System;
using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;

[TestFixture]
public class InventoryTests
{
    [Test]
    public void Scan_FindsMemberRefsAndReflectionStrings()
    {
        var r = Inventory.Scan(new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "Fixtures.UmmMod.dll") });
        Assert.That(r.ReflectedNames, Does.Contain("UnityModManagerNet.UnityModManager/ModEntry::mActive (reflection)"));
        Assert.That(r.Members, Is.SupersetOf(new[]
        {
            "UnityModManagerNet.UnityModManager/ModEntry::OnToggle",
            "UnityModManagerNet.UnityModManager/ModEntry::Logger",
            "UnityModManagerNet.UnityModManager/ModEntry/ModLogger::Log",
            "HarmonyLib.Harmony::.ctor",
            "HarmonyLib.Harmony::Patch",
            "HarmonyLib.HarmonyMethod::.ctor",
        }));
        Assert.That(r.ByMod["Fixtures/Fixtures.UmmMod.dll"], Does.Contain("HarmonyLib.Harmony::Patch"));
    }

    [Test]
    public void Scan_FindsMelonOverridesAndAttributes()
    {
        var r = Inventory.Scan(new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "Fixtures.Melon.dll") });
        Assert.That(r.Attributes, Is.SupersetOf(new[]
        {
            "MelonLoader.MelonInfoAttribute::.ctor (attribute)",
            "MelonLoader.MelonPriorityAttribute::.ctor (attribute)",
        }));
        Assert.That(r.Overrides, Does.Contain("MelonLoader.MelonMod::OnUpdate (override)"));
        Assert.That(Inventory.Markdown(r), Does.Contain("## MelonLoader overrides").And.Contain("## MelonLoader attributes"));
    }

    // Melon subclass with virtuals: OnUpdate (real), Bogus (no such base member), ToString (System.Object's).
    static string BuildMelonSub(string dir, string name, bool localBase)
    {
        var asm = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);
        var m = asm.MainModule;
        TypeReference baseRef;
        if (localBase)
        {
            var b = new TypeDefinition("MelonLoader", "MelonMod", TypeAttributes.Public | TypeAttributes.Class, m.TypeSystem.Object);
            b.Methods.Add(new MethodDefinition("OnUpdate", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, m.TypeSystem.Void));
            m.Types.Add(b);
            baseRef = b;
        }
        else
        {
            var scope = new AssemblyNameReference("MelonLoader", new Version(0, 7));
            m.AssemblyReferences.Add(scope);
            baseRef = new TypeReference("MelonLoader", "MelonMod", m, scope);
        }
        var t = new TypeDefinition("T", "Sub", TypeAttributes.Public | TypeAttributes.Class, baseRef);
        foreach (var n in new[] { "OnUpdate", "Bogus", "ToString" })
        {
            var md = new MethodDefinition(n, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, m.TypeSystem.Void);
            md.Body.GetILProcessor().Emit(OpCodes.Ret);
            t.Methods.Add(md);
        }
        m.Types.Add(t);
        var path = Path.Combine(dir, name + ".dll");
        asm.Write(path);
        return path;
    }

    [Test]
    public void Scan_OverridesSkipObjectMembersAndNonMatchingVirtuals()
    {
        var dir = Path.Combine(Path.GetTempPath(), "inv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var local = Inventory.Scan(new[] { BuildMelonSub(dir, "Local", true) });
            Assert.That(local.Overrides, Is.EquivalentTo(new[] { "MelonLoader.MelonMod::OnUpdate (override)" }));
            // Unresolved base (no MelonLoader.dll): unverifiable virtuals are kept, System.Object's are not.
            var unresolved = Inventory.Scan(new[] { BuildMelonSub(dir, "Unres", false) });
            Assert.That(unresolved.Overrides, Does.Contain("MelonLoader.MelonMod::OnUpdate (override)").And.Not.Contain("MelonLoader.MelonMod::ToString (override)"));
        }
        finally { Directory.Delete(dir, true); }
    }

    // Builds a tiny assembly that references the given (assembly, version, namespace) type's member, returns its path.
    static string Build(string dir, string name, params (string Asm, Version Ver, string Ns, string Type)[] refs)
    {
        var asm = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);
        var m = asm.MainModule;
        var t = new TypeDefinition("T", "C", TypeAttributes.Public | TypeAttributes.Class, m.TypeSystem.Object);
        m.Types.Add(t);
        var meth = new MethodDefinition("M", MethodAttributes.Public | MethodAttributes.Static, m.TypeSystem.Void);
        t.Methods.Add(meth);
        var il = meth.Body.GetILProcessor();
        foreach (var (a, v, ns, ty) in refs)
        {
            var scope = new AssemblyNameReference(a, v);
            m.AssemblyReferences.Add(scope);
            var tr = new TypeReference(ns, ty, m, scope);
            il.Emit(OpCodes.Call, new MethodReference("Go", m.TypeSystem.Void, tr));
        }
        il.Emit(OpCodes.Ret);
        var path = Path.Combine(dir, name + ".dll");
        asm.Write(path);
        return path;
    }

    [Test]
    public void Report_SplitsHarmony1FromHarmony2()
    {
        var dir = Path.Combine(Path.GetTempPath(), "inv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Build(dir, "Mixed",
                ("0Harmony12", new Version(1, 2, 0, 1), "Harmony", "HarmonyInstance"),
                ("0Harmony", new Version(1, 2, 0, 0), "HarmonyLib", "Old"),
                ("0Harmony", new Version(2, 4, 3, 0), "HarmonyLib", "Harmony"));
            var md = Inventory.Markdown(Inventory.Scan(new[] { path }));
            string Section(string title)
            {
                var i = md.IndexOf("## " + title, StringComparison.Ordinal);
                return md.Substring(i, md.IndexOf("\n## ", i + 3, StringComparison.Ordinal) - i);
            }
            var h1 = Section("Harmony 1 (Harmony12) members");
            Assert.That(h1, Does.Contain("Harmony.HarmonyInstance::Go").And.Contain("HarmonyLib.Old::Go"));
            Assert.That(h1, Does.Not.Contain("HarmonyLib.Harmony::Go"));
            var h2 = Section("Harmony members");
            Assert.That(h2, Does.Contain("HarmonyLib.Harmony::Go").And.Not.Contain("Old::Go").And.Not.Contain("HarmonyInstance"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
