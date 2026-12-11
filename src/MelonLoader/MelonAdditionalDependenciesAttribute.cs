using System;

namespace MelonLoader;

/// <summary>Read by Celestine's discovery (with Cecil) for load order; defined so reflection over a Melon's attributes works.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public class MelonAdditionalDependenciesAttribute : Attribute
{
    public MelonAdditionalDependenciesAttribute(params string[] assemblyNames) => AssemblyNames = assemblyNames;

    public string[] AssemblyNames { get; internal set; }
}
