using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;

namespace Celestine;

static class MelonInfoReader
{
    /// <summary>Reads assembly-level Melon attributes with Cecil; the DLL is never loaded. Null if it is not a Melon.</summary>
    public static ModCandidate? Read(string dll)
    {
        using var asm = AssemblyDefinition.ReadAssembly(dll);
        CustomAttribute? Find(string n) => asm.CustomAttributes.FirstOrDefault(a => a.AttributeType.Name == n);
        var info = Find("MelonInfoAttribute");
        if (info == null || info.ConstructorArguments.Count < 4) return null;
        var a = info.ConstructorArguments;
        var name = (string?)a[1].Value;
        string? problem = null;
        if (string.IsNullOrWhiteSpace(name)) { name = System.IO.Path.GetFileNameWithoutExtension(dll); problem = "MelonInfo has no name"; }
        var deps = new List<Dependency>();
        if (Find("MelonAdditionalDependenciesAttribute") is { } d && d.ConstructorArguments.Count > 0
            && d.ConstructorArguments[0].Value is CustomAttributeArgument[] names)
            deps.AddRange(names.Select(n => new Dependency((string)n.Value, VersionRange.Any)));
        int prio = Find("MelonPriorityAttribute") is { } p && p.ConstructorArguments.Count > 0 ? (int)p.ConstructorArguments[0].Value : 0;
        return new ModCandidate(name, name, (string)a[2].Value, (string?)a[3].Value, ModKind.Melon, dll, deps, new List<string>(), prio, problem);
    }
}
