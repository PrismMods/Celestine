using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Celestine;

/// <summary>Which mod a stack frame's type belongs to, and which mods patched its method: the two lookups <see cref="Triage.Culprits"/> takes.</summary>
sealed class ModLookup(Func<IReadOnlyList<ModCandidate>> mods)
{
    readonly Dictionary<string, string?> _types = new(StringComparer.Ordinal);

    /// <summary>The mod whose assembly (any loaded copy, reload copies included) declares the type; null for the game's and the runtime's. Cached per name until <see cref="Invalidate"/>.</summary>
    public string? ModOfType(string typeFullName)
    {
        if (_types.TryGetValue(typeFullName, out var cached)) return cached;
        var ids = new HashSet<string>();
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (ModAssemblies.OriginOf(a) == null) continue;
            Type? t;
            try { t = a.GetType(typeFullName, false); } catch { continue; } // an unresolvable reference in some other mod
            if (t != null && ModOf(a) is { } id) ids.Add(id);
        }
        // Two mods declaring the same name can't be told apart: say nothing rather than blame the wrong one.
        return _types[typeFullName] = ids.Count == 1 ? ids.Single() : null;
    }

    /// <summary>Forgets what was found: call when a mod is switched on or reloaded, since a cached miss or id may no longer hold.</summary>
    internal void Invalidate() => _types.Clear();

    /// <summary>Ids of the mods with a patch on <paramref name="type"/>.<paramref name="method"/>, transpiler owners first, distinct. HarmonyX and 0Harmony_UMM both asked.</summary>
    public IReadOnlyList<string> OwnersOf(string type, string method)
    {
        var owners = new List<(bool Transpiler, Assembly? Asm)>();
        foreach (var original in Harmony.GetAllPatchedMethods().ToArray())
        {
            if (original.Name != method || original.DeclaringType?.FullName != type || Harmony.GetPatchInfo(original) is not { } info) continue;
            foreach (var (p, transpiler) in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers).Select(p => (p, false))
                         .Concat(info.Transpilers.Concat(info.ILManipulators).Select(p => (p, true))))
                owners.Add((transpiler, p.PatchMethod.DeclaringType?.Assembly));
        }
        foreach (var (list, m) in UmmBridge.UmmPatchesOf(type, method)) owners.Add((list == "Transpilers", m.DeclaringType?.Assembly));
        return owners.OrderByDescending(o => o.Transpiler).Select(o => o.Asm == null ? null : ModOf(o.Asm)).OfType<string>().Distinct().ToList();
    }

    // The candidate whose file the assembly came from: a Melon's .dll, or a file inside a native/UMM mod folder.
    string? ModOf(Assembly a)
    {
        if (ModAssemblies.OriginOf(a) is not { } file) return null;
        return mods().FirstOrDefault(c => c.Kind == ModKind.Melon
            ? string.Equals(c.Path, file, StringComparison.OrdinalIgnoreCase)
            : file.StartsWith(c.Path.TrimEnd('/', '\\') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))?.Id;
    }
}
