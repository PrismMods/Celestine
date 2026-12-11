using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

public sealed class InventoryResult
{
    public SortedSet<string> Members { get; } = new SortedSet<string>(StringComparer.Ordinal);
    public SortedSet<string> ReflectedNames { get; } = new SortedSet<string>(StringComparer.Ordinal);
    public Dictionary<string, SortedSet<string>> ByMod { get; } = new Dictionary<string, SortedSet<string>>();
    public SortedSet<string> Overrides { get; } = new SortedSet<string>(StringComparer.Ordinal);
    public SortedSet<string> Attributes { get; } = new SortedSet<string>(StringComparer.Ordinal);
    /// <summary>Type full name -> scope assembly name (UnityModManager, 0Harmony, ...), for sectioning the report.</summary>
    public Dictionary<string, string> ScopeOf { get; } = new Dictionary<string, string>();
}

/// <summary>Lists the UMM/MelonLoader/Harmony members mods reference, read with Cecil only (nothing is loaded).</summary>
public static class Inventory
{
    static readonly string[] Scopes = { "UnityModManager", "MelonLoader", "0Harmony", "0Harmony12", "Harmony12" };
    static readonly HashSet<string> ReflectionCalls = new HashSet<string>
    {
        "GetField", "GetMethod", "GetProperty", "Field", "Method", "Property", "GetValue", "SetValue", "Invoke", "InvokeUnsafe",
    };

    public static InventoryResult Scan(IEnumerable<string> dllPaths, IEnumerable<string>? resolveDirs = null)
    {
        var result = new InventoryResult();
        var resolver = new DefaultAssemblyResolver();
        foreach (var d in resolveDirs ?? new string[0]) if (Directory.Exists(d)) resolver.AddSearchDirectory(d);
        foreach (var path in dllPaths)
        {
            var mod = Path.Combine(Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) ?? "", Path.GetFileName(path));
            var found = new SortedSet<string>(StringComparer.Ordinal);
            try
            {
                using var asm = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = resolver });
                AddMelonAttrs(asm, found);
                foreach (var type in asm.MainModule.GetTypes()) { ScanType(type, found, result); ScanMelon(type, found); }
            }
            catch (BadImageFormatException) { continue; } // native or mixed-mode DLL, nothing to read
            result.ByMod[mod] = found;
            foreach (var line in found)
                (line.EndsWith(" (reflection)") ? result.ReflectedNames : line.EndsWith(" (override)") ? result.Overrides
                    : line.EndsWith(" (attribute)") ? result.Attributes : result.Members).Add(line);
        }
        return result;
    }

    static void ScanType(TypeDefinition type, SortedSet<string> found, InventoryResult r)
    {
        AddAttrs(type, found, r);
        foreach (var f in type.Fields) AddAttrs(f, found, r);
        foreach (var p in type.Properties) AddAttrs(p, found, r);
        foreach (var m in type.Methods)
        {
            AddAttrs(m, found, r);
            foreach (var p in m.Parameters) AddAttrs(p, found, r);
            if (!m.HasBody) continue;
            var il = m.Body.Instructions;
            for (var i = 0; i < il.Count; i++)
            {
                var ins = il[i];
                if (ins.Operand is MemberReference mr && !(ins.Operand is TypeReference) && Line(mr, r) is { } line) found.Add(line);
                if (ins.OpCode.Code == Code.Ldstr) Reflection(m, i, found, r);
            }
        }
    }

    // Matched by namespace, not assembly: mods reference MelonLoader.dll, but test fixtures define their own stubs.
    static bool IsMelon(TypeReference? t) => t != null && Elem(t).FullName.StartsWith("MelonLoader.", StringComparison.Ordinal);

    static void AddMelonAttrs(ICustomAttributeProvider p, SortedSet<string> found)
    {
        if (!p.HasCustomAttributes) return;
        foreach (var a in p.CustomAttributes)
            if (IsMelon(a.Constructor.DeclaringType)) found.Add(a.Constructor.DeclaringType.FullName + "::" + a.Constructor.Name + " (attribute)");
    }

    // A virtual, non-newslot method in a type derived from a MelonLoader type overrides a MelonLoader member.
    static void ScanMelon(TypeDefinition type, SortedSet<string> found)
    {
        AddMelonAttrs(type, found);
        foreach (var f in type.Fields) AddMelonAttrs(f, found);
        foreach (var p in type.Properties) AddMelonAttrs(p, found);
        foreach (var m in type.Methods) AddMelonAttrs(m, found);
        TypeReference? b = type.BaseType;
        for (var depth = 0; b != null && !IsMelon(b) && depth < 32; depth++)
            try { b = b.Resolve()?.BaseType; } catch (AssemblyResolutionException) { return; }
        if (b == null) return;
        TypeDefinition? def = null;
        try { def = b.Resolve(); } catch (AssemblyResolutionException) { }
        foreach (var m in type.Methods)
        {
            if (!m.IsVirtual || m.IsNewSlot || ObjectVirtuals.Contains(m.Name)) continue;
            // ponytail: if the base isn't resolvable (no MelonLoader.dll in --resolve dirs) any other virtual is accepted unverified.
            if (def != null && !def.Methods.Concat(Chain(def)).Any(x => x.IsVirtual && x.Name == m.Name)) continue;
            found.Add(Elem(b).FullName + "::" + m.Name + " (override)");
        }
    }

    static readonly HashSet<string> ObjectVirtuals = new HashSet<string> { "ToString", "Equals", "GetHashCode", "Finalize" };

    static IEnumerable<MethodDefinition> Chain(TypeDefinition d)
    {
        for (var t = d; t?.BaseType != null; )
        {
            try { t = t.BaseType.Resolve(); } catch (AssemblyResolutionException) { yield break; }
            if (t == null) yield break;
            foreach (var m in t.Methods) yield return m;
        }
    }

    static void AddAttrs(ICustomAttributeProvider p, SortedSet<string> found, InventoryResult r)
    {
        if (!p.HasCustomAttributes) return;
        foreach (var a in p.CustomAttributes)
        {
            if (Line(a.Constructor, r) is { } line) found.Add(line);
            // [HarmonyPatch(typeof(ModEntry), "Load")]
            try
            {
                var args = a.ConstructorArguments;
                var owner = args.Select(x => x.Value as TypeReference).FirstOrDefault(t => Tracked(t));
                if (owner == null) continue;
                r.ScopeOf[TypeName(owner)] = ScopeKey(owner);
                foreach (var n in args.Select(x => x.Value as string).Where(n => n != null))
                    found.Add(TypeName(owner) + "::" + n + " (reflection)");
            }
            catch (AssemblyResolutionException) { } // enum argument from an assembly we don't have; not a reflection pattern we need
        }
    }

    static TypeReference Elem(TypeReference t) => t is TypeSpecification s ? Elem(s.ElementType) : t;

    static bool Tracked(TypeReference? t)
    {
        if (t == null) return false;
        var scope = Elem(t).Scope;
        return scope != null && Array.IndexOf(Scopes, scope.Name) >= 0;
    }

    // Harmony 1 is the assembly 0Harmony12 (UMM's bundled 1.2.0.1), or a 0Harmony of major version 1, or any type in namespace "Harmony" (v2 uses HarmonyLib).
    static string ScopeKey(TypeReference t)
    {
        var e = Elem(t);
        var top = e;
        while (top.DeclaringType != null) top = top.DeclaringType;
        if (e.Scope.Name == "0Harmony12" || e.Scope.Name == "Harmony12" || top.Namespace == "Harmony"
            || (e.Scope is AssemblyNameReference a && a.Name == "0Harmony" && a.Version.Major == 1)) return "Harmony12";
        return e.Scope.Name;
    }

    static string TypeName(TypeReference t) => Elem(t).FullName;

    static string? Line(MemberReference m, InventoryResult r)
    {
        if (!(m.DeclaringType is { } d) || !Tracked(d)) return null;
        r.ScopeOf[TypeName(d)] = ScopeKey(d);
        return TypeName(d) + "::" + m.Name;
    }

    // ldarg.N / ldloc.N carry no operand in Cecil, so resolve them by index.
    static TypeReference? StackType(Instruction i, MethodDefinition m)
    {
        var c = i.OpCode.Code;
        if (c >= Code.Ldarg_0 && c <= Code.Ldarg_3)
        {
            var n = c - Code.Ldarg_0 - (m.HasThis ? 1 : 0);
            return n >= 0 && n < m.Parameters.Count ? m.Parameters[n].ParameterType : null;
        }
        if (c >= Code.Ldloc_0 && c <= Code.Ldloc_3) return c - Code.Ldloc_0 < m.Body.Variables.Count ? m.Body.Variables[c - Code.Ldloc_0].VariableType : null;
        return Operand(i);
    }

    static TypeReference? Operand(Instruction i) => i.Operand switch
    {
        MethodReference m when i.OpCode.Code == Code.Newobj => m.DeclaringType,
        MethodReference m => m.ReturnType,
        FieldReference f => f.FieldType,
        ParameterDefinition p => p.ParameterType,
        VariableDefinition v => v.VariableType,
        _ => null,
    };

    // ldstr "name" ... call GetField/...; the owner type is the nearest preceding ldtoken of a tracked type, else the callee's own type.
    static void Reflection(MethodDefinition m, int at, SortedSet<string> found, InventoryResult r)
    {
        var il = m.Body.Instructions;
        var name = (string)il[at].Operand;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_<>]*$")) return; // log messages etc.
        for (var j = at + 1; j < il.Count && j <= at + 6; j++)
        {
            if (!(il[j].Operand is MethodReference call) || !ReflectionCalls.Contains(call.Name)) continue;
            string? owner = null;
            for (var k = j - 1; k >= 0 && k >= at - 6 && owner == null; k--)
                if (il[k].OpCode.Code == Code.Ldtoken && il[k].Operand is TypeReference t && Tracked(t)) { owner = TypeName(t); r.ScopeOf[owner] = ScopeKey(t); }
            // Receiver pushed just before the name, e.g. SimpleReflect.SetValue(modEntry, "mActive", v) or ldarg entry; ldstr "OnSessionStart".
            if (owner == null && at > 0 && StackType(il[at - 1], m) is { } rt && Tracked(rt)) { owner = TypeName(rt); r.ScopeOf[owner] = ScopeKey(rt); }
            if (owner == null && Tracked(call.DeclaringType)) // e.g. AccessTools.Field(someVariable, "x"); only in By mod: mostly game types reached through AccessTools
            {
                owner = "unknown type";
                r.ScopeOf[owner] = "unknown";
            }
            if (owner != null) found.Add(owner + "::" + name + " (reflection)");
            return;
        }
    }

    public static string Markdown(InventoryResult r)
    {
        var sb = new StringBuilder("# UMM inventory\n\nGenerated by `mono Inventory.exe <dir>...` (tools/Inventory). Lines are `Type::member`; reflection lines end in ` (reflection)`.\n");
        void Block(string title, IEnumerable<string> lines)
        {
            sb.Append("\n## ").Append(title).Append("\n\n```\n");
            foreach (var l in lines) sb.Append(l).Append('\n');
            sb.Append("```\n");
        }
        string Of(string line) => r.ScopeOf.TryGetValue(line.Substring(0, line.IndexOf("::", StringComparison.Ordinal)), out var s) ? s : "";
        Block("UMM members", r.Members.Where(l => Of(l) == "UnityModManager"));
        Block("UMM reflection", r.ReflectedNames.Where(l => Of(l) == "UnityModManager"));
        Block("Harmony members", r.Members.Where(l => Of(l) == "0Harmony"));
        Block("Harmony 1 (Harmony12) members", r.Members.Where(l => Of(l) == "Harmony12"));
        Block("MelonLoader members", r.Members.Where(l => Of(l) == "MelonLoader"));
        Block("MelonLoader overrides", r.Overrides);
        Block("MelonLoader attributes", r.Attributes);
        sb.Append("\n## By mod\n");
        foreach (var kv in r.ByMod.OrderBy(k => k.Key, StringComparer.Ordinal))
            sb.Append("\n### ").Append(kv.Key).Append("\n\n").Append(kv.Value.Count == 0 ? "(none)\n" : "```\n" + string.Join("\n", kv.Value) + "\n```\n");
        return sb.ToString();
    }
}

static class Cli
{
    static readonly string[] Skip = { "LiteDB", "System.", "IndexRange", "DnsClient", "Mono.Cecil", "0Harmony", "Newtonsoft", "UnityModManager.dll" };

    const string GameMelon = "/Users/preluminance/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice/MelonLoader/net35";

    // Usage: Inventory.exe [--resolve <dir>]... <dir>...   (MelonLoader.dll is looked up in the game's MelonLoader/net35 by default)
    static int Main(string[] argv)
    {
        var resolve = new List<string> { GameMelon };
        var args = new List<string>();
        for (var i = 0; i < argv.Length; i++)
            if (argv[i] == "--resolve" && i + 1 < argv.Length) resolve.Add(argv[++i]); else args.Add(argv[i]);
        var dlls = args.SelectMany(d => Directory.GetFiles(d, "*.dll", SearchOption.AllDirectories))
            .Where(p => !Skip.Any(s => Path.GetFileName(p).StartsWith(s, StringComparison.OrdinalIgnoreCase))).OrderBy(p => p, StringComparer.Ordinal).ToList();
        Console.Out.Write(Inventory.Markdown(Inventory.Scan(dlls, resolve)));
        return 0;
    }
}
