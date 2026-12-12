using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Mono.Cecil;

namespace Celestine;

/// <summary>
/// Reads the [JAPatch] targets out of UMM mods' DLLs, every file on its own pool thread. Only Cecil: no Unity, no
/// Harmony and no loaded types, so <see cref="Startup"/> starts it while ADOFAI itself still starts.
/// </summary>
internal static class JALibClaims
{
    /// <summary>One [JAPatch(Type or string class, string method, …)]: the class holding it, and what it names.</summary>
    internal sealed record Claim(string Patch, object? Target, string Method);

    static readonly ConcurrentDictionary<string, Task<List<Claim>>> Ahead = new(StringComparer.Ordinal);

    /// <summary>Reads every UMM mod in <paramref name="modsDir"/> ahead of <see cref="Of"/>, which takes the results.</summary>
    internal static void ReadAhead(string modsDir)
    {
        if (!Directory.Exists(modsDir)) return;
        // As CelestineHost registers them.
        var dirs = Directory.GetDirectories(modsDir).Where(d => File.Exists(Path.Combine(d, "Info.json"))).Select(Path.GetFullPath).ToArray();
        foreach (var file in Files(dirs)) Ahead[file] = Task.Run(() => Read(file, dirs));
    }

    /// <summary>The claims of every DLL in the mod folders, one task per file; a file's failure is its task's.</summary>
    internal static List<(string File, Task<List<Claim>> Claims)> Of(string[] dirs)
        => Files(dirs).Select(f => (f, Ahead.TryRemove(f, out var t) ? t : Task.Run(() => Read(f, dirs)))).ToList();

    static List<string> Files(string[] dirs) => dirs.Where(Directory.Exists).SelectMany(d =>
    {
        try { return Directory.GetFiles(d, "*.dll", SearchOption.AllDirectories); }
        catch { return Array.Empty<string>(); }
    }).Distinct().ToList();

    static List<Claim> Read(string file, string[] dirs)
    {
        var claims = new List<Claim>();
        // Decoding [JAPatch] resolves JALib for its PatchType enum; ahead of loading, no mod folder is registered yet.
        using var resolver = ModAssemblies.CecilResolver(file);
        foreach (var d in dirs) resolver.AddSearchDirectory(d);
        // Whole, from memory: the file is then in the system's cache when the mod loads.
        using var asm = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(file)), new ReaderParameters { AssemblyResolver = resolver });
        if (asm.Name.Name != "JALib" && asm.MainModule.AssemblyReferences.All(r => r.Name != "JALib")) return claims;

        foreach (var type in asm.MainModule.GetTypes())
        foreach (var method in type.Methods)
        foreach (var attr in method.CustomAttributes)
        {
            if (attr.AttributeType.FullName != "JALib.Core.Patch.JAPatchAttribute") continue;
            var args = attr.ConstructorArguments;
            if (args.Count < 2 || args[1].Value is not string name) continue;
            claims.Add(new Claim(type.FullName.Replace('/', '+'), args[0].Value, name));
        }
        return claims;
    }
}
