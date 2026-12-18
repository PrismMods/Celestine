using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mono.Cecil;

namespace Celestine;

/// <summary>
/// Loads mod assemblies of every kind (native, UMM, Melon) from bytes, so their dependencies come back through our
/// AssemblyResolve handler. A UMM mod's first load is its file as it is: Celestine's Harmony for UMM mods has the name
/// they reference, 0Harmony, and <see cref="HookLocation"/> answers Assembly.Location. Rewritten with Cecil, and cached
/// by content, are only a native or Melon mod's 0Harmony reference (to 0HarmonyX, HarmonyX's name here) and, on a
/// reload, the copy's own name and its references to other reloaded mods.
/// Ported from UMMBridge (MIT, (c) 2026 HitMargin), AssemblyInterceptor.
/// </summary>
public static class ModAssemblies
{
    static readonly object Gate = new();
    static List<string> Dirs = new();      // mod folders (native, UMM): where a dependency is looked for
    static List<string> SideDirs = new();  // folders a mod LoadFroms its code out of: searched last, not their subfolders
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
                Dirs = new(); SideDirs = new(); UmmDirs = new(); Kinds = new(StringComparer.Ordinal); ByPath = new(StringComparer.Ordinal);
                Current = new(StringComparer.OrdinalIgnoreCase); OriginalPath = new();
            }
        }
        if (_hooked) return;
        _hooked = true;
        HookLocation();
        InterceptLoadFrom();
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

    /// <summary>
    /// Mods find their assets beside <c>Assembly.Location</c>, which is "" for a byte load. One hook on the runtime's
    /// getter instead of rewriting each caller, so mod code stays as it is in its file.
    /// </summary>
    static void HookLocation()
    {
        try
        {
            // The override that runs: RuntimeAssembly's (or MonoAssembly's), not Assembly's virtual one.
            var getter = typeof(ModAssemblies).Assembly.GetType().GetProperty(nameof(Assembly.Location))!.GetGetMethod();
            getter = getter.DeclaringType!.GetMethod(getter.Name, Type.EmptyTypes)!;
            new Harmony("celestine.location").Patch(getter, prefix: new HarmonyMethod(typeof(ModAssemblies), nameof(PrefixLocation)));
        }
        catch (Exception e) { _log.Error("hooking Assembly.Location: mods that look for files beside their DLL won't find them", e); }
    }

    static bool PrefixLocation(Assembly __instance, ref string __result)
    {
        if (FileOf(__instance) is not { } path) return true;
        __result = path;
        return false;
    }

    /// <summary>The file a mod assembly came from, also while it is still loading; null for any other.</summary>
    static string? FileOf(Assembly a)
    {
        if (OriginalPath.TryGetValue(a, out var o)) return o.Path;
        var l = _loading;
        if (l != null)
        {
            var stem = Path.GetFileNameWithoutExtension(l);
            var n = a.GetName().Name!;
            if (n == stem || n.StartsWith(stem + ".r", StringComparison.Ordinal)) return l;
        }
        return null;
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
            // Always from bytes, even untouched: LoadFrom lets the runtime probe sibling DLLs from disk, past our resolver.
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
            try { NativeLibraries.Map(asm, full); }
            catch (Exception e) { _log.Warn($"{Path.GetFileName(full)} may not find the native libraries beside it: {e.Message}"); }
            var name = asm.GetName().Name!;
            if (renames != null) name = renames.FirstOrDefault(r => r.Value == name).Key ?? name;
            Current[name] = asm;
            return ByPath[full] = asm;
        }
    }

    /// <summary>
    /// Sends <c>Assembly.LoadFrom(string)</c> of a file in a registered UMM mod folder through <see cref="Load"/>, so
    /// it is loaded like the mod's own DLL. JALib's bootstraps load JALib.dll and every JA mod that way (all through
    /// the one-argument overload). Code a native or Melon mod loads from elsewhere (Quartz's bootstrap, out of
    /// UserData/) goes the same way when its 0Harmony reference has to become HarmonyX's; any other file loads as before.
    /// ponytail: LoadFile and Load(byte[]) are not hooked, so such code built against Harmony gets UMM's; hook them when a mod does that.
    /// Ported from UMMBridge (MIT, (c) 2026 HitMargin), AssemblyInterceptor.Prefix_LoadFrom.
    /// </summary>
    static void InterceptLoadFrom()
    {
        try
        {
            new Harmony("celestine.loadfrom").Patch(typeof(Assembly).GetMethod(nameof(Assembly.LoadFrom), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(ModAssemblies), nameof(PrefixLoadFrom)));
        }
        catch (Exception e) { _log.Error("hooking Assembly.LoadFrom: mods that LoadFrom their own DLLs (JALib, Quartz) load them past Celestine", e); }
    }

    static bool PrefixLoadFrom(string assemblyFile, ref Assembly __result)
    {
        try
        {
            if (assemblyFile == null) return true;
            var full = Path.GetFullPath(assemblyFile);
            if (!InModDir(full)) return !LoadForHarmonyX(full, ref __result);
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

    /// <summary>False, for the runtime to load it: nothing to rewrite, or a UMM mod is loading it (0Harmony is right there).</summary>
    static bool LoadForHarmonyX(string full, ref Assembly result)
    {
        lock (Gate)
            if (ByPath.TryGetValue(full, out result!)) return true;
        if (!File.Exists(full) || IsCore(Path.GetFileNameWithoutExtension(full)) || UmmBridge.CalledByUmmMod()) return false;
        if (Rewrite(full, ModKind.Melon) == null) return false;
        Register(full, ModKind.Melon);
        var dir = Path.GetDirectoryName(full)!;
        lock (Gate)
            if (!SideDirs.Contains(dir)) SideDirs.Add(dir); // the runtime's LoadFrom would look for its references there
        result = Load(full);
        return true;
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
            string[] dirs, sideDirs;
            lock (Gate) { dirs = Dirs.ToArray(); sideDirs = SideDirs.ToArray(); }
            // One copy serves every mod, so when mods bundle different versions of a library (Topaz and Sapphire each
            // ship PrismLib.UI) take the newest: the older one lacks what the newer mod needs, and the reverse is rare.
            // Among equal versions the first folder wins, as before.
            string? best = null;
            Version? bestVersion = null;
            foreach (var d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                var path = Path.Combine(d, name + ".dll");
                if (!File.Exists(path))
                    path = Directory.GetFiles(d, name + ".dll", SearchOption.AllDirectories).FirstOrDefault()!;
                if (path == null) continue;
                Version? v = null;
                try { v = AssemblyName.GetAssemblyName(path).Version; } catch (Exception) { } // not .NET: only a last resort
                if (best == null || (v != null && (bestVersion == null || v > bestVersion))) { best = path; bestVersion = v; }
            }
            if (best != null)
            {
                _log.Info($"resolve {name} -> {best}" + (bestVersion != null ? $" ({bestVersion})" : ""));
                return Load(best);
            }
            foreach (var d in sideDirs)
                if (File.Exists(Path.Combine(d, name + ".dll"))) return Assembly.LoadFrom(Path.Combine(d, name + ".dll"));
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
        => n is "0Harmony" or "0HarmonyX" or "UnityModManager" or "MelonLoader" or "Tomlet" or "mscorlib" or "netstandard" or "Celestine.Core"
           || n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("UnityEngine", StringComparison.Ordinal)
           || n.StartsWith("Unity.", StringComparison.Ordinal) || n.StartsWith("Assembly-CSharp", StringComparison.Ordinal)
           || n.StartsWith("Mono.", StringComparison.Ordinal) || n.StartsWith("Microsoft.", StringComparison.Ordinal)
           || n.StartsWith("Newtonsoft.Json", StringComparison.Ordinal);

    /// <summary>The rewritten bytes (from the cache when present), or null when the assembly needs no rewrite or isn't .NET.</summary>
    internal static byte[]? Rewrite(string path, ModKind kind = ModKind.Umm, IReadOnlyDictionary<string, string>? renames = null)
    {
        if (kind == ModKind.Umm && renames == null) return null;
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
                    // Its own MVID too: Harmony 2 finds a patch method by MVID and would find the older copy.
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

            foreach (var r in module.AssemblyReferences.Where(r => kind != ModKind.Umm && r.Name == "0Harmony" && r.Version.Major == 2))
            {
                r.Name = "0HarmonyX";
                changed = true;
            }

            if (!changed) return null;
            using var ms = new MemoryStream();
            asm.Write(ms);
            return ms.ToArray();
        }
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
