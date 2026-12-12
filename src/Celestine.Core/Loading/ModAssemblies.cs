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
/// Loads mod assemblies of every kind (native, UMM, Melon). Each one is rewritten with Cecil when it needs it (always
/// Assembly.Location through <see cref="Location"/>; for UMM also its Harmony 2 reference renamed to 0Harmony_UMM and
/// Harmony.Patch routed through UmmBridge; on a reload its own name and references renamed), cached by content, and
/// loaded from bytes so its dependencies come back through our AssemblyResolve handler.
/// Ported from UMMBridge (MIT, (c) 2026 HitMargin), AssemblyInterceptor.
/// </summary>
public static class ModAssemblies
{
    static readonly object Gate = new();
    static List<string> Dirs = new();      // mod folders (native, UMM): where a dependency is looked for
    static List<string> UmmDirs = new();   // the UMM ones, whose LoadFrom is intercepted
    static Dictionary<string, ModKind> Kinds = new(StringComparer.Ordinal); // registered folder or Melon dll -> kind
    static Dictionary<string, Assembly> ByPath = new(StringComparer.Ordinal);
    static Dictionary<string, Assembly> Current = new(StringComparer.OrdinalIgnoreCase); // original simple name -> newest copy
    static ConditionalWeakTable<Assembly, Origin> OriginalPath = new();
    sealed record Origin(string Path, ModKind Kind);
    [ThreadStatic] static string? _loading; // static constructors can run before OriginalPath is filled
    static string _cacheDir = "";
    static ILog _log = new NullLog();
    static bool _hooked;
    internal static int PatchRuns; // Cecil reads; tests assert cache hits don't add to it

    /// <summary>Same cache dir again (NativeLoader, then the UMM layer) keeps what is registered and loaded.</summary>
    internal static void Init(string cacheDir, ILog log)
    {
        _log = log;
        if (_cacheDir != cacheDir)
        {
            _cacheDir = cacheDir;
            lock (Gate)
            {
                Dirs = new(); UmmDirs = new(); Kinds = new(StringComparer.Ordinal); ByPath = new(StringComparer.Ordinal);
                Current = new(StringComparer.OrdinalIgnoreCase); OriginalPath = new();
            }
        }
        if (_hooked) return;
        _hooked = true;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => Resolve(new AssemblyName(e.Name).Name!);
    }

    internal static ILog Log => _log;

    /// <summary>True for a UMM mod's assembly (UmmBridge routes its patches); native and Melon mods patch HarmonyX directly.</summary>
    internal static bool IsMod(Assembly a) => OriginalPath.TryGetValue(a, out var o) && o.Kind == ModKind.Umm;

    internal static string[] ModDirs()
    {
        lock (Gate) return UmmDirs.ToArray();
    }

    /// <summary>A mod folder (native, UMM) or a Melon's .dll.</summary>
    internal static void Register(string path, ModKind kind)
    {
        var full = Path.GetFullPath(path);
        lock (Gate)
        {
            Kinds[full] = kind;
            if (kind == ModKind.Melon) return; // its folder is the shared Mods/: never a dependency search root
            if (!Dirs.Contains(full)) Dirs.Add(full);
            if (kind == ModKind.Umm && !UmmDirs.Contains(full)) UmmDirs.Add(full);
        }
    }

    // A registered file, else the kind of the registered folder holding it; an unregistered one is a UMM sibling (as before).
    static ModKind KindOf(string full)
    {
        lock (Gate)
        {
            if (Kinds.TryGetValue(full, out var k)) return k;
            var best = Kinds.Where(e => full.StartsWith(e.Key + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .OrderByDescending(e => e.Key.Length).Select(e => (ModKind?)e.Value).FirstOrDefault();
            if (best != null) return best.Value;
        }
        Register(Path.GetDirectoryName(full)!, ModKind.Umm);
        return ModKind.Umm;
    }

    /// <summary>The file a mod assembly was loaded from (a reload copy has its own entry, same file); null for the game's and the runtime's.</summary>
    internal static string? OriginOf(Assembly a) => OriginalPath.TryGetValue(a, out var o) ? o.Path : null;

    /// <summary>Target of rewritten <c>Assembly.get_Location</c> calls: the mod's file on disk, not "" for a byte load.</summary>
    public static string Location(Assembly a)
    {
        if (OriginalPath.TryGetValue(a, out var o)) return o.Path;
        var l = _loading;
        if (l != null)
        {
            var stem = Path.GetFileNameWithoutExtension(l);
            var n = a.GetName().Name!;
            if (n == stem || n.StartsWith(stem + ".r", StringComparison.Ordinal)) return l;
        }
        return a.Location;
    }

    internal static Assembly Load(string path)
    {
        var full = Path.GetFullPath(path);
        lock (Gate) if (ByPath.TryGetValue(full, out var done)) return done;
        return LoadCore(full, null);
    }

    /// <summary>
    /// A new <see cref="Assembly"/> from the file as it is now. Mono binds a reference to the first loaded assembly of
    /// that simple name, so the copy takes its entry of <paramref name="renames"/> (<c>&lt;Name&gt;.r&lt;N&gt;</c>) and every
    /// reference named in the map is rewritten to it. Name lookups for the original name return this copy afterwards.
    /// </summary>
    internal static Assembly LoadFresh(string path, IReadOnlyDictionary<string, string> renames)
    {
        var full = Path.GetFullPath(path);
        var own = AssemblyName.GetAssemblyName(full).Name!;
        if (!renames.ContainsKey(own)) throw new ArgumentException($"the rename map has no entry for {own}, so the stale copy would come back", nameof(renames));
        return LoadCore(full, renames);
    }

    /// <summary>Drops the copy loaded from <paramref name="path"/> from the name and path maps (a reload's teardown); returns it, or null.</summary>
    internal static Assembly? Forget(string path)
    {
        var full = Path.GetFullPath(path);
        lock (Gate)
        {
            if (!ByPath.TryGetValue(full, out var a)) return null;
            ByPath.Remove(full);
            foreach (var k in Current.Where(c => c.Value == a).Select(c => c.Key).ToList()) Current.Remove(k);
            return a;
        }
    }

    static Assembly LoadCore(string full, IReadOnlyDictionary<string, string>? renames)
    {
        lock (Gate)
        {
            if (renames == null && ByPath.TryGetValue(full, out var done)) return done;
            var kind = KindOf(full);
            var bytes = Rewrite(full, kind, renames);
            // Always from bytes, even untouched: LoadFrom lets the runtime probe sibling DLLs from disk, unrewritten.
            var outer = _loading;
            _loading = full;
            Assembly asm;
            try
            {
                asm = Assembly.Load(bytes ?? File.ReadAllBytes(full));
                // Another path may already have given the runtime this assembly: its first path stays.
                if (!OriginalPath.TryGetValue(asm, out _)) OriginalPath.Add(asm, new Origin(full, kind));
            }
            finally { _loading = outer; }
            var name = asm.GetName().Name!;
            if (renames != null) name = renames.FirstOrDefault(r => r.Value == name).Key ?? name;
            Current[name] = asm;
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
                prefix: new HarmonyMethod(typeof(ModAssemblies), nameof(PrefixLoadFrom)));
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
            return UmmDirs.Any(d => full.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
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
    {
        lock (Gate) if (Current.TryGetValue(name, out var c)) return c;
        return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
    }

    // The loader's and the game's own assemblies: a copy in a mod folder must never become a second identity.
    static bool IsCore(string n)
        => n is "0Harmony" or "0Harmony_UMM" or "UnityModManager" or "MelonLoader" or "Tomlet" or "mscorlib" or "netstandard" or "Celestine.Core"
           || n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("UnityEngine", StringComparison.Ordinal)
           || n.StartsWith("Unity.", StringComparison.Ordinal) || n.StartsWith("Assembly-CSharp", StringComparison.Ordinal)
           || n.StartsWith("Mono.", StringComparison.Ordinal) || n.StartsWith("Microsoft.", StringComparison.Ordinal)
           || n.StartsWith("Newtonsoft.Json", StringComparison.Ordinal);

    /// <summary>The rewritten bytes (from the cache when present), or null when the assembly needs no rewrite or isn't .NET.</summary>
    internal static byte[]? Rewrite(string path, ModKind kind = ModKind.Umm, IReadOnlyDictionary<string, string>? renames = null)
    {
        byte[] input;
        try { input = File.ReadAllBytes(path); }
        catch (Exception e) { _log.Warn($"cannot read {path}: {e.Message}"); return null; }

        var cached = RewriteCache.PathFor(_cacheDir, RewriteCache.Key(input, LoaderInfo.Version, kind, renames));
        if (File.Exists(cached))
        {
            try { return File.ReadAllBytes(cached); } catch (Exception e) { _log.Warn($"cache read failed, rewriting: {e.Message}"); }
        }

        var none = cached + ".none"; // marker: this content needs no rewrite
        if (File.Exists(none)) return null;

        var output = Patch(path, input, kind, renames);
        if (output == null)
        {
            try { RewriteCache.Store(none, Array.Empty<byte>()); } catch (Exception e) { _log.Warn($"cache write failed: {e.Message}"); }
            return null;
        }
        try { RewriteCache.Store(cached, output); } catch (Exception e) { _log.Warn($"cache write failed: {e.Message}"); }
        _log.Info("rewrote " + Path.GetFileName(path));
        return output;
    }

    static byte[]? Patch(string path, byte[] input, ModKind kind, IReadOnlyDictionary<string, string>? renames)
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
            if (renames != null)
            {
                if (renames.TryGetValue(asm.Name.Name, out var self))
                {
                    asm.Name.Name = self;
                    module.Name = self + ".dll";
                    // Its own MVID too: Harmony 2 (0Harmony_UMM) finds a patch method by MVID and would find the older copy.
                    module.Mvid = Guid.NewGuid();
                    changed = true;
                }
                foreach (var r in module.AssemblyReferences)
                    if (renames.TryGetValue(r.Name, out var to))
                    {
                        r.Name = to;
                        r.PublicKeyToken = Array.Empty<byte>(); // the renamed copy is unsigned
                        changed = true;
                    }
            }

            foreach (var r in module.AssemblyReferences.Where(r => kind == ModKind.Umm && r.Name == "0Harmony" && r.Version.Major == 2))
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
                    if (kind == ModKind.Umm && mr.Name == "Patch" && mr.DeclaringType.FullName == "HarmonyLib.Harmony" && mr.Parameters.Count == 5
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
        var m = new MethodReference("Location", getLocation.ReturnType, BridgeType(module, typeof(ModAssemblies)));
        m.Parameters.Add(new ParameterDefinition(getLocation.DeclaringType));
        return m;
    }

    static TypeReference BridgeType(ModuleDefinition module, Type t)
    {
        var core = typeof(ModAssemblies).Assembly.GetName();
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
