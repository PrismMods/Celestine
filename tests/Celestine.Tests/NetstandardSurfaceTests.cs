using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using NUnit.Framework;

namespace Celestine.Tests;

// ADOFAI 1.8.0 runs Unity 2019.3, whose Mono has only the .NET Standard 2.0 surface: a call to a 2.1-only member
// (string.Split(char), Enum.Parse<T>) throws MissingMethodException there. The netstandard facade Celestine ships
// (celestine/legacy) forwards Queue<T> and Stack<T> to mscorlib, but that Mono keeps them in System.dll.
[TestFixture]
public class NetstandardSurfaceTests
{
    [TestCase("Celestine.Core")]
    [TestCase("UnityModManager")]
    [TestCase("MelonLoader")]
    public void Uses_only_what_Unity_2019_has(string name)
    {
        var nuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var ns20 = Path.Combine(nuget, "netstandard.library", "2.0.3", "build", "netstandard2.0", "ref", "netstandard.dll");
        if (!File.Exists(ns20)) Assert.Ignore("needs NETStandard.Library 2.0.3 in " + nuget);

        var resolver = new OnlyNetstandard20(ns20);
        var module = ModuleDefinition.ReadModule(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name + ".dll"),
            new ReaderParameters { AssemblyResolver = resolver });
        bool FromNetstandard(MemberReference m)
        {
            var t = m as TypeReference ?? m.DeclaringType;
            while (t is TypeSpecification s) t = s.ElementType;
            while (t?.DeclaringType != null) t = t.DeclaringType;
            return t?.Scope.Name == "netstandard";
        }
        bool Resolves(MemberReference m) => m switch
        {
            TypeReference t => t.Resolve() != null,
            MethodReference r => r.Resolve() != null,
            FieldReference f => f.Resolve() != null,
            _ => true,
        };
        var bad = module.GetTypeReferences().Cast<MemberReference>().Concat(module.GetMemberReferences())
            .Where(FromNetstandard)
            .Where(m => !BeyondNetstandard20.Any(m.FullName.Contains))
            .Where(m => !Resolves(m) || (m as TypeReference ?? m.DeclaringType).FullName is var n
                && (n.StartsWith("System.Collections.Generic.Queue`1") || n.StartsWith("System.Collections.Generic.Stack`1")))
            .Select(m => m.FullName).Distinct().OrderBy(n => n).ToList();
        Assert.That(bad, Is.Empty, "not on Unity 2019's Mono (ADOFAI 1.8.0)");
    }

    // Not in .NET Standard 2.0, but 1.8.0's mscorlib has them (checked 2026-12-16).
    static readonly string[] BeyondNetstandard20 =
    [
        "System.Reflection.Emit.", "::TryAdd(", "System.Array::Fill(", "::Deconstruct(", "System.Runtime.CompilerServices.IsReadOnlyAttribute",
    ];

    sealed class OnlyNetstandard20(string path) : IAssemblyResolver
    {
        readonly AssemblyDefinition _ns = AssemblyDefinition.ReadAssembly(path);
        public AssemblyDefinition? Resolve(AssemblyNameReference name) => name.Name == "netstandard" ? _ns : null;
        public AssemblyDefinition? Resolve(AssemblyNameReference name, ReaderParameters parameters) => Resolve(name);
        public void Dispose() => _ns.Dispose();
    }
}
