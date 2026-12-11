using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Celestine;

public sealed class LoadedMod
{
    public Mod Instance { get; }
    public ModContext Context { get; }
    public bool Enabled { get; private set; } = true;

    internal LoadedMod(Mod instance, ModContext ctx) { Instance = instance; Context = ctx; }

    public void Disable()
    {
        if (!Instance.CanToggle) return;
        try { Instance.OnDisable(); }
        catch (Exception e) { Context.Log.Error($"{Context.Id}: OnDisable failed", Unwrap(e)); }
        Context.Harmony.UnpatchSelf();
        Enabled = false;
    }

    public void Enable()
    {
        if (!Instance.CanToggle) return;
        try { Instance.OnEnable(); Enabled = true; }
        catch (Exception e)
        {
            Context.Log.Error($"{Context.Id}: OnEnable failed", Unwrap(e));
            Context.Harmony.UnpatchSelf();
            Enabled = false;
        }
    }

    internal static Exception Unwrap(Exception e) => e is TargetInvocationException { InnerException: { } i } ? i : e;
}

public static class NativeLoader
{
    /// <summary>Calls OnUnload on each mod in reverse load order; a throwing mod is logged and does not stop the rest.</summary>
    internal static void UnloadAll(IReadOnlyList<LoadedMod> loaded, ILog log)
    {
        for (var i = loaded.Count - 1; i >= 0; i--)
        {
            try { loaded[i].Instance.OnUnload(); }
            catch (Exception e) { log.Error($"{loaded[i].Context.Id}: OnUnload failed", LoadedMod.Unwrap(e)); }
        }
    }

    /// <param name="store">The store mods save settings through; Startup passes the one its menu uses. Null: a new one on <see cref="GamePaths.SettingsDir"/>.</param>
    public static IReadOnlyList<LoadedMod> LoadAll(IReadOnlyList<Planned> plan, GamePaths paths, string? gameVersion, LoadReport report, ILog log, SettingsStore? store = null)
    {
        // Before any HarmonyLib type: its static constructor installs detours.
        Patching.Init(log);

        // The game-version check is advisory: an odd game version fails open.
        if (gameVersion != null && !VersionRange.IsValidVersion(gameVersion))
        {
            log.Warn($"game version '{gameVersion}' is unreadable; skipping gameVersion checks");
            gameVersion = null;
        }

        var settings = store ?? new SettingsStore(paths.SettingsDir, log);
        var loaded = new List<LoadedMod>();
        var notLoaded = new Dictionary<string, ModState>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plan)
        {
            var m = p.Mod;
            var (state, error, mod) = Decide(p, notLoaded, gameVersion, log, settings);
            if (mod != null) loaded.Add(mod);
            else notLoaded.TryAdd(m.Id, state);
            report.Add(m, state, error);
            if (state == ModState.Loaded) log.Info($"Loaded {m.Id} {m.Version}");
            else log.Warn($"{m.Id}: {state.ToString().ToLowerInvariant()}: {error}");
        }
        return loaded;
    }

    static (ModState, string?, LoadedMod?) Decide(Planned p, Dictionary<string, ModState> notLoaded, string? gameVersion, ILog log, SettingsStore settings)
    {
        var m = p.Mod;
        if (p.SkipReason != null) return (ModState.Skipped, p.SkipReason, null);
        if (m.Kind == ModKind.Umm) return (ModState.Unsupported, "needs the UMM layer (phase 2)", null);
        if (m.Kind == ModKind.Melon) return (ModState.Unsupported, "needs the ML layer (phase 3)", null);
        foreach (var d in m.Requires)
            if (notLoaded.TryGetValue(d.Id, out var s))
                return (ModState.Skipped, $"needs {d.Id}, which {(s == ModState.Failed ? "failed" : "was skipped")}", null);

        ModContext? ctx = null;
        try
        {
            var entry = NativeManifest.ReadEntry(m.Path);
            if (entry == null) return (ModState.Failed, "mod.json has no entry", null);

            if (gameVersion != null && entry.GameVersion != null)
            {
                VersionRange range;
                try { range = VersionRange.Parse(entry.GameVersion); }
                catch (FormatException) { return (ModState.Skipped, $"unreadable gameVersion '{entry.GameVersion}'", null); }
                if (!range.Satisfies(gameVersion)) return (ModState.Skipped, $"needs game {range}, found {gameVersion}", null);
            }

            var dll = Path.Combine(m.Path, entry.Assembly);
            if (!File.Exists(dll)) return (ModState.Failed, $"assembly {entry.Assembly} not found in {m.Path}", null);
            var type = Assembly.LoadFrom(dll).GetType(entry.Type, false);
            if (type == null) return (ModState.Failed, $"type {entry.Type} not found in {entry.Assembly}", null);
            if (!typeof(Mod).IsAssignableFrom(type)) return (ModState.Failed, $"type {entry.Type} does not derive from Celestine.Mod", null);

            ctx = new ModContext(m.Id, m.Path, log is FileLog fl ? fl.For(m.Id) : log, settings);
            var mod = (Mod)Activator.CreateInstance(type)!;
            mod.OnLoad(ctx);
            return (ModState.Loaded, null, new LoadedMod(mod, ctx));
        }
        catch (Exception e)
        {
            e = LoadedMod.Unwrap(e);
            try { ctx?.Harmony.UnpatchSelf(); } catch (Exception u) { log.Error($"{m.Id}: could not undo patches", u); }
            return (ModState.Failed, e.ToString(), null);
        }
    }
}
