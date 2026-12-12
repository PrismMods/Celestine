using System.Diagnostics;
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

/// <summary>What loaded: native mods and, through the UMM and ML layers, foreign ones; each in load order.</summary>
public sealed record LoadResult(IReadOnlyList<LoadedMod> Native, IReadOnlyList<IForeignMod> Foreign);

/// <summary>What became of one planned mod at launch, and how long it took.</summary>
public sealed record ModOutcome(ModCandidate Mod, ModState State, string? Error, double Seconds);

public static class NativeLoader
{
    /// <summary>Quit-time save of every UMM and ML mod (before <see cref="UnloadAll(LoadResult, ILog)"/>), each isolated.</summary>
    internal static void SaveAll(LoadResult loaded, ILog log)
    {
        foreach (var f in loaded.Foreign)
        {
            try { f.SaveOnQuit(); }
            catch (Exception e) { log.Error($"{f.Id}: OnSaveGUI failed", LoadedMod.Unwrap(e)); }
        }
    }

    /// <summary>Unloads UMM and ML mods, then native ones, each in reverse load order; a throwing mod is logged and does not stop the rest.</summary>
    internal static void UnloadAll(LoadResult loaded, ILog log)
    {
        for (var i = loaded.Foreign.Count - 1; i >= 0; i--)
        {
            try { loaded.Foreign[i].Unload(); }
            catch (Exception e) { log.Error($"{loaded.Foreign[i].Id}: OnUnload failed", LoadedMod.Unwrap(e)); }
        }
        UnloadAll(loaded.Native, log);
    }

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
    /// <param name="umm">Makes the UMM layer; called once, at the first UMM mod, so a launch without UMM mods loads none of it. Null: UMM mods are unsupported.</param>
    /// <param name="melon">Makes the ML layer, likewise at the first ML mod. Null: ML mods are unsupported.</param>
    /// <param name="off">Ids switched off: skipped in their load-order place as <see cref="ModState.Off"/>.</param>
    public static LoadResult LoadAll(IReadOnlyList<Planned> plan, GamePaths paths, string? gameVersion, LoadReport report, ILog log, SettingsStore? store = null,
        Func<IForeignHost>? umm = null, Func<IForeignHost>? melon = null, ISet<string>? off = null)
    {
        var loaded = new List<LoadedMod>();
        var foreign = new List<IForeignMod>();
        foreach (var _ in LoadEach(plan, paths, gameVersion, report, log, store, umm, melon, loaded, foreign, off)) { }
        return new LoadResult(loaded, foreign);
    }

    /// <summary>
    /// LoadAll one mod at a time: each step starts the next planned mod and yields what became of it, so the loading
    /// screen draws between mods. Nothing runs before the first step. <paramref name="loaded"/> and
    /// <paramref name="foreign"/> fill as it goes.
    /// </summary>
    internal static IEnumerable<ModOutcome> LoadEach(IReadOnlyList<Planned> plan, GamePaths paths, string? gameVersion, LoadReport report, ILog log,
        SettingsStore? store, Func<IForeignHost>? umm, Func<IForeignHost>? melon, List<LoadedMod> loaded, List<IForeignMod> foreign, ISet<string>? off)
    {
        // Before any HarmonyLib type: its static constructor installs detours.
        Patching.Init(log);
        ModAssemblies.Init(Path.Combine(paths.LoaderDir, "Cache"), log);

        // The game-version check is advisory: an odd game version fails open.
        if (gameVersion != null && !VersionRange.IsValidVersion(gameVersion))
        {
            log.Warn($"game version '{gameVersion}' is unreadable; skipping gameVersion checks");
            gameVersion = null;
        }

        var settings = store ?? new SettingsStore(paths.SettingsDir, log);
        // Lazy caches a throwing factory's exception too: one attempt per launch.
        var ummHost = umm == null ? null : new Lazy<IForeignHost>(umm);
        var mlHost = melon == null ? null : new Lazy<IForeignHost>(melon);
        var notLoaded = new Dictionary<string, ModState>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in plan)
        {
            var m = p.Mod;
            var clock = Stopwatch.StartNew();
            // A caught failure leaves the guard normally: only a game death leaves the file behind.
            ModState state; string? error; LoadedMod? mod;
            using (CrashGuard.Enter(paths, m.Id)) (state, error, mod) = Decide(p, notLoaded, gameVersion, log, settings, ummHost, mlHost, foreign, off);
            if (mod != null) loaded.Add(mod);
            if (state != ModState.Loaded) notLoaded.TryAdd(m.Id, state);
            report.Add(m, state, error);
            if (state == ModState.Loaded) log.Info($"Loaded {m.Id} {m.Version}");
            else if (state == ModState.Off) log.Info($"{m.Id}: off");
            else log.Warn($"{m.Id}: {state.ToString().ToLowerInvariant()}: {error}");
            yield return new ModOutcome(m, state, error, clock.Elapsed.TotalSeconds);
        }
    }

    /// <summary>Mods that can't work under Celestine, by id: never started, and the player is told (<see cref="Diagnosis.Incompatible"/>).</summary>
    internal static readonly IReadOnlyDictionary<string, string> Incompatible = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // Checks UMM's, Harmony's and Doorstop's files against the official ones; Celestine has its own and doesn't hide it.
        ["AWCSubmissionHelper"] = "doesn't work with Celestine: it only accepts official UnityModManager",
    };

    /// <summary>Starts one planned mod as at launch (a reload starts its mods through here too); a foreign one is added to <paramref name="foreign"/>.</summary>
    internal static (ModState, string?, LoadedMod?) Decide(Planned p, Dictionary<string, ModState> notLoaded, string? gameVersion, ILog log, SettingsStore settings,
        Lazy<IForeignHost>? umm, Lazy<IForeignHost>? melon, List<IForeignMod> foreign, ISet<string>? off)
    {
        var m = p.Mod;
        if (p.SkipReason != null) return (ModState.Skipped, p.SkipReason, null);
        if (off != null && off.Contains(m.Id)) return (ModState.Off, null, null);
        if (Incompatible.TryGetValue(m.Id, out var why)) return (ModState.Unsupported, why, null);
        foreach (var d in m.Requires)
            if (notLoaded.TryGetValue(d.Id, out var s))
                return (ModState.Skipped, $"needs {d.Id}, which {(s == ModState.Failed ? "failed" : s == ModState.Off ? "is off" : "was skipped")}", null);
        if (m.Kind == ModKind.Umm) return LoadForeign(m, gameVersion, umm, "UMM", foreign);
        if (m.Kind == ModKind.Melon) return LoadForeign(m, gameVersion, melon, "ML", foreign);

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
            ModAssemblies.Register(m.Path, ModKind.Native);
            var type = ModAssemblies.Load(dll).GetType(entry.Type, false);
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

    static (ModState, string?, LoadedMod?) LoadForeign(ModCandidate m, string? gameVersion, Lazy<IForeignHost>? host, string layer, List<IForeignMod> foreign)
    {
        if (host == null) return (ModState.Unsupported, $"the {layer} layer is not available", null);
        try
        {
            var (state, error, mod) = host.Value.Load(m, gameVersion);
            if (mod != null) foreign.Add(mod);
            return (state, error, null);
        }
        catch (Exception e) { return (ModState.Failed, $"{layer} layer: " + LoadedMod.Unwrap(e), null); }
    }
}
