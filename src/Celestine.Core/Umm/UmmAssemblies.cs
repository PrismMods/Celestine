using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Celestine;

/// <summary>
/// Loads UMM mod assemblies. Each one is rewritten with Cecil when it needs it (its Harmony 2 reference renamed to
/// 0Harmony_UMM, Harmony.Patch routed through UmmBridge, Assembly.Location through <see cref="Location"/>), cached by
/// content, and loaded from bytes so its dependencies come back through our AssemblyResolve handler.
/// Ported from UMMBridge (MIT, (c) 2026 HitMargin), AssemblyInterceptor.
/// </summary>
public static class UmmAssemblies
{
    static readonly object Gate = new();
    static List<string> Dirs = new();
    static Dictionary<string, Assembly> ByPath = new(StringComparer.Ordinal);
    static ConditionalWeakTable<Assembly, string> OriginalPath = new();
    [ThreadStatic] static string? _loading; // static constructors can run before OriginalPath is filled
    static string _cacheDir = "";
    static ILog _log = new NullLog();
    static bool _hooked;
    internal static int PatchRuns; // Cecil reads; tests assert cache hits don't add to it

    internal static void Init(string cacheDir, ILog log)
    {
        _cacheDir = cacheDir;
        _log = log;
        lock (Gate) { Dirs = new(); ByPath = new(StringComparer.Ordinal); OriginalPath = new(); }
        if (_hooked) return;
        _hooked = true;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => Resolve(new AssemblyName(e.Name).Name!);
    }

    internal static ILog Log => _log;

    /// <summary>True for an assembly <see cref="Load"/> loaded: a UMM mod's (UmmBridge routes its patches).</summary>
    internal static bool IsMod(Assembly a) => OriginalPath.TryGetValue(a, out _);

    internal static string[] ModDirs()
    {
        lock (Gate) return Dirs.ToArray();
    }

    internal static void Register(string modDir)
    {
        var full = Path.GetFullPath(modDir);
        lock (Gate) if (!Dirs.Contains(full)) Dirs.Add(full);
    }

    /// <summary>Target of rewritten <c>Assembly.get_Location</c> calls: the mod's file on disk, not "" for a byte load.</summary>
    public static string Location(Assembly a)
    {
        if (OriginalPath.TryGetValue(a, out var p)) return p;
        var l = _loading;
        if (l != null && a.GetName().Name == Path.GetFileNameWithoutExtension(l)) return l;
        return a.Location;
    }

    internal static Assembly Load(string path)
    {
        var full = Path.GetFullPath(path);
        lock (Gate)
        {
            if (ByPath.TryGetValue(full, out var done)) return done;
            Register(Path.GetDirectoryName(full)!);
            var bytes = Rewrite(full);
            // Always from bytes, even untouched: LoadFrom lets the runtime probe sibling DLLs from disk, unrewritten.
            var outer = _loading;
            _loading = full;
            Assembly asm;
            try
            {
                asm = Assembly.Load(bytes ?? File.ReadAllBytes(full));
                // Another path may already have given the runtime this assembly: its first path stays.
                if (!OriginalPath.TryGetValue(asm, out _)) OriginalPath.Add(asm, full);
            }
            finally { _loading = outer; }
            return ByPath[full] = asm;
        }
    }

    static bool _loadFromHooked;

    /// <summary>
    /// Sends <c>Assembly.LoadFrom(string)</c> of a file in a registered UMM mod folder through <see cref="Load"/>, so
    /// it is rewritten like the mod's own DLL. JALib's bootstraps load JALib.dll and every JA mod that way (all through
    /// the one-argument overload). Celestine's own mods, outside those folders, load as before.
    /// Ported from UMMBridge (MIT, (c) 2026 HitMargin), AssemblyInterceptor.Prefix_LoadFrom.
    /// </summary>
    internal static void InterceptLoadFrom()
    {
        if (_loadFromHooked) return;
        try
        {
            new Harmony("celestine.umm.loadfrom").Patch(typeof(Assembly).GetMethod(nameof(Assembly.LoadFrom), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(UmmAssemblies), nameof(PrefixLoadFrom)));
            _loadFromHooked = true;
        }
        catch (Exception e) { _log.Error("hooking Assembly.LoadFrom: mods that LoadFrom their own DLLs (JALib) load them unrewritten", e); }
    }

    static bool PrefixLoadFrom(string assemblyFile, ref Assembly __result)
    {
        try
        {
            if (assemblyFile == null || !InModDir(Path.GetFullPath(assemblyFile))) return true;
            var name = AssemblyName.GetAssemblyName(assemblyFile).Name!;
            // A runtime or game assembly shipped beside a mod, or one some other loader already has, keeps one identity.
            if (IsCore(name)) return true;
            var live = Loaded(name);
            if (live != null && !IsMod(live)) return true;
            __result = live ?? Load(assemblyFile);
            return false;
        }
        catch (Exception e)
        {
            _log.Warn($"LoadFrom {Path.GetFileName(assemblyFile)}: {e.Message}; leaving it to the runtime");
            return true;
        }
    }

    static bool InModDir(string full)
    {
        lock (Gate)
            return Dirs.Any(d => full.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    internal static Assembly? Resolve(string name)
    {
        try
        {
            if (IsCore(name)) return Loaded(name);
            var loaded = Loaded(name); // a second copy would fork the type identities
            if (loaded != null) return loaded;
            string[] dirs;
            lock (Gate) dirs = Dirs.ToArray();
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                var path = Path.Combine(d, name + ".dll");
                if (!File.Exists(path))
                    path = Directory.GetFiles(d, name + ".dll", SearchOption.AllDirectories).FirstOrDefault()!;
                if (path == null) continue;
                _log.Info($"resolve {name} -> {path}");
                return Load(path);
            }
        }
        catch (Exception e) { _log.Error("resolving " + name, e); }
        return null;
    }

    static Assembly? Loaded(string name)
        => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));

    // The loader's and the game's own assemblies: a copy in a mod folder must never become a second identity.
    static bool IsCore(string n)
        => n is "0Harmony" or "0Harmony_UMM" or "UnityModManager" or "mscorlib" or "netstandard" or "Celestine.Core"
           || n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("UnityEngine", StringComparison.Ordinal)
           || n.StartsWith("Unity.", StringComparison.Ordinal) || n.StartsWith("Assembly-CSharp", StringComparison.Ordinal)
           || n.StartsWith("Mono.", StringComparison.Ordinal) || n.StartsWith("Microsoft.", StringComparison.Ordinal)
           || n.StartsWith("Newtonsoft.Json", StringComparison.Ordinal);

    /// <summary>The rewritten bytes (from the cache when present), or null when the assembly needs no rewrite or isn't .NET.</summary>
    internal static byte[]? Rewrite(string path)
    {
        byte[] input;
        try { input = File.ReadAllBytes(path); }
        catch (Exception e) { _log.Warn($"cannot read {path}: {e.Message}"); return null; }

        var cached = RewriteCache.PathFor(_cacheDir, RewriteCache.Key(input, LoaderInfo.Version));
        if (File.Exists(cached))
        {
            try { return File.ReadAllBytes(cached); } catch (Exception e) { _log.Warn($"cache read failed, rewriting: {e.Message}"); }
        }

        var none = cached + ".none"; // marker: this content needs no rewrite
        if (File.Exists(none)) return null;

        var output = Patch(path, input);
        if (output == null)
        {
            try { RewriteCache.Store(none, Array.Empty<byte>()); } catch (Exception e) { _log.Warn($"cache write failed: {e.Message}"); }
            return null;
        }
        try { RewriteCache.Store(cached, output); } catch (Exception e) { _log.Warn($"cache write failed: {e.Message}"); }
        _log.Info("rewrote " + Path.GetFileName(path));
        return output;
    }

    static byte[]? Patch(string path, byte[] input)
    {
        PatchRuns++;
        using var resolver = CecilResolver(path);
        AssemblyDefinition asm;
        try { asm = AssemblyDefinition.ReadAssembly(new MemoryStream(input), new ReaderParameters { AssemblyResolver = resolver }); }
        catch { _log.Warn("not a .NET assembly: " + Path.GetFileName(path)); return null; }

        using (asm)
        {
            var module = asm.MainModule;
            bool changed = false;
            foreach (var r in module.AssemblyReferences.Where(r => r.Name == "0Harmony" && r.Version.Major == 2))
            {
                r.Name = "0Harmony_UMM";
                r.PublicKeyToken = Array.Empty<byte>(); // the renamed copy is unsigned
                changed = true;
            }

            MethodReference? proxy = null, location = null;
            foreach (var m in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
                foreach (var i in m.Body.Instructions)
                {
                    if (i.OpCode != OpCodes.Call && i.OpCode != OpCodes.Callvirt || i.Operand is not MethodReference mr) continue;
                    if (mr.Name == "Patch" && mr.DeclaringType.FullName == "HarmonyLib.Harmony" && mr.Parameters.Count == 5
                        && mr.DeclaringType.Scope is AssemblyNameReference { Name: "0Harmony_UMM" })
                    {
                        proxy ??= ProxyPatchRef(module, mr);
                        i.OpCode = OpCodes.Call; i.Operand = proxy; changed = true;
                    }
                    else if (mr.Name == "get_Location" && mr.DeclaringType.FullName == "System.Reflection.Assembly" && !mr.HasParameters)
                    {
                        location ??= LocationRef(module, mr);
                        i.OpCode = OpCodes.Call; i.Operand = location; changed = true;
                    }
                }

            if (!changed) return null;
            using var ms = new MemoryStream();
            asm.Write(ms);
            return ms.ToArray();
        }
    }

    // Built by hand from the types the mod already references, so no netstandard reference sneaks into a net4 mod.
    static MethodReference ProxyPatchRef(ModuleDefinition module, MethodReference patch)
    {
        var obj = module.TypeSystem.Object;
        var m = new MethodReference("ProxyPatch", patch.ReturnType, BridgeType(module, typeof(UmmBridge)));
        m.Parameters.Add(new ParameterDefinition(obj));
        m.Parameters.Add(new ParameterDefinition(patch.Parameters[0].ParameterType));
        for (int i = 0; i < 4; i++) m.Parameters.Add(new ParameterDefinition(obj));
        return m;
    }

    static MethodReference LocationRef(ModuleDefinition module, MethodReference getLocation)
    {
        var m = new MethodReference("Location", getLocation.ReturnType, BridgeType(module, typeof(UmmAssemblies)));
        m.Parameters.Add(new ParameterDefinition(getLocation.DeclaringType));
        return m;
    }

    static TypeReference BridgeType(ModuleDefinition module, Type t)
    {
        var core = typeof(UmmAssemblies).Assembly.GetName();
        var scope = module.AssemblyReferences.FirstOrDefault(r => r.Name == core.Name);
        if (scope == null) module.AssemblyReferences.Add(scope = new AssemblyNameReference(core.Name, core.Version));
        return new TypeReference(t.Namespace, t.Name, module, scope);
    }

    /// <summary>A Cecil resolver for a mod-owned file: its folder, the mod folders, then copies the runtime already loaded.</summary>
    internal static DefaultAssemblyResolver CecilResolver(string path)
    {
        var resolver = new ModCecilResolver();
        foreach (var d in SearchDirs(path)) resolver.AddSearchDirectory(d);
        return resolver;
    }

    // Cecil resolves lazily while writing (e.g. the type behind a const field), and a module read from a stream knows no folder.
    static IEnumerable<string> SearchDirs(string path)
    {
        var own = Path.GetDirectoryName(path)!;
        var dirs = new List<string> { own };
        try { dirs.AddRange(Directory.GetDirectories(own)); } catch { }
        lock (Gate) dirs.AddRange(Dirs);
        try { dirs.Add(Path.GetDirectoryName(typeof(object).Assembly.Location)!); } catch { }
        return dirs.Where(Directory.Exists).Distinct();
    }

    sealed class ModCecilResolver : DefaultAssemblyResolver
    {
        public override AssemblyDefinition Resolve(AssemblyNameReference name)
            => Resolve(name, new ReaderParameters { AssemblyResolver = this });

        public override AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
        {
            // 0Harmony_UMM exists only as a rename of 0Harmony, so look for the original.
            if (name.Name == "0Harmony_UMM") name = new AssemblyNameReference("0Harmony", name.Version);
            var p = new ReaderParameters { AssemblyResolver = this, ReadingMode = ReadingMode.Deferred };
            try { return base.Resolve(name, p); }
            catch (AssemblyResolutionException) { }

            // Last chance: a copy the runtime already loaded (UnityModManager, game assemblies).
            var loaded = Loaded(name.Name);
            if (loaded != null && !string.IsNullOrEmpty(loaded.Location))
            {
                try { return AssemblyDefinition.ReadAssembly(loaded.Location, p); } catch { }
            }
            throw new AssemblyResolutionException(name);
        }
    }
}
