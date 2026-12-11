using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Celestine;

/// <summary>What one reload did to each of its mods: the reloaded mod first, then its dependents in load order.</summary>
internal sealed record ReloadOutcome(IReadOnlyList<(string Id, ModState State, string? Error)> Mods);

/// <summary>Whether a mod can be reloaded: <paramref name="Reason"/> is null when it can ("Can't reload: …" otherwise).</summary>
/// <param name="BlockedBy">The dependent that can't follow, when that is the reason; null when the mod's own rule says no.</param>
internal sealed record ReloadAnswer(string? Reason, string? BlockedBy)
{
    internal static ReloadAnswer DependsOn(string name) => new($"Can't reload: {name} depends on it", name);
}

/// <summary>
/// The mods after startup: their menu rows, and an in-place reload of one mod with its dependents
/// (docs/superpowers/specs/2026-12-11-mod-reload-design.md). Nothing runs until Reload is called.
/// </summary>
internal sealed class ModSession
{
    // Per game session: the copies a reload loads are named <Name>.r<N>, and no N comes back.
    static int _reloads;

    static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
    readonly IReadOnlyList<Planned> _plan;
    readonly LoadReport _report;
    readonly GamePaths _paths;
    readonly string? _gameVersion;
    readonly ILog _log;
    readonly SettingsStore _store;
    readonly Lazy<IForeignHost>? _umm, _melon;
    readonly Dictionary<string, LoadedMod> _native = new(Cmp);
    readonly Dictionary<string, IForeignMod> _foreign = new(Cmp);
    readonly List<MenuRow> _rows;
    // Original assembly name -> the newest reloaded copy's name, so a later reload's rewrite binds to it rather than to the launch copy.
    readonly Dictionary<string, string> _names = new(Cmp);

    /// <param name="umm">The factory LoadAll got (Startup passes the same cached host to both), so a reload uses the launch's host.</param>
    public ModSession(IReadOnlyList<Planned> plan, LoadResult loaded, LoadReport report, GamePaths paths, string? gameVersion, ILog log,
        SettingsStore store, Func<IForeignHost>? umm = null, Func<IForeignHost>? melon = null)
    {
        _plan = plan; _report = report; _paths = paths; _gameVersion = gameVersion; _log = log; _store = store;
        _umm = umm == null ? null : new Lazy<IForeignHost>(umm);
        _melon = melon == null ? null : new Lazy<IForeignHost>(melon);
        foreach (var m in loaded.Native) _native.TryAdd(m.Context.Id, m);
        foreach (var f in loaded.Foreign) _foreign.TryAdd(f.Id, f);
        _rows = MenuModel.Build(loaded, report).ToList();
    }

    /// <summary>The menu's rows, one per report entry; a reload replaces its mods' rows in place, so a holder of this list sees them.</summary>
    public IReadOnlyList<MenuRow> Rows => _rows;

    /// <summary>What is loaded now, in load order: what quit saves and unloads.</summary>
    public LoadResult Loaded => new(
        _report.Entries.Select(e => _native.TryGetValue(e.Mod.Id, out var m) ? m : null).OfType<LoadedMod>().ToList(),
        _report.Entries.Select(e => _foreign.TryGetValue(e.Mod.Id, out var f) ? f : null).OfType<IForeignMod>().ToList());

    /// <summary>Null when <paramref name="id"/> can be reloaded; else why not ("Can't reload: …"): its own reason, or the first dependent that can't follow.</summary>
    public string? WhyNotReloadable(string id) => Answer(id).Reason;

    /// <summary><see cref="WhyNotReloadable"/>, saying also whether a dependent is the reason.</summary>
    internal ReloadAnswer Answer(string id)
    {
        if (Find(id) is not { } p) return new("Can't reload: no such mod", null);
        var s = p.SkipReason != null ? ModState.Skipped : StateOf(p.Mod);
        if (s is not (ModState.Loaded or ModState.Failed)) return new("Can't reload: it was " + (s?.ToString().ToLowerInvariant() ?? "not loaded"), null);
        if (KindReason(p.Mod) is { } why) return new(why, null);
        // Only a dependent with a loaded copy can block: one without (failed, or skipped because what it needs failed) has
        // no copy left calling the old one. It still reloads with the mod, and its own start decides.
        foreach (var d in ReloadSet(p).Skip(1))
            if ((_native.ContainsKey(d.Mod.Id) || _foreign.ContainsKey(d.Mod.Id)) && KindReason(d.Mod) != null) return ReloadAnswer.DependsOn(d.Mod.Name);
        return new(null, null);
    }

    /// <summary>The names of the mods a reload of <paramref name="id"/> also reloads (its dependents), in load order.</summary>
    public IReadOnlyList<string> AlsoReloads(string id) =>
        Find(id) is { } p ? ReloadSet(p).Skip(1).Select(d => d.Mod.Name).ToList() : Array.Empty<string>();

    /// <summary>
    /// Reloads <paramref name="id"/> and its dependents from the DLLs on disk now: each is saved and shut down
    /// (dependents first), its patches and routed callbacks undone; then each is loaded fresh under this reload's
    /// names and started as at launch (the mod first). Throws when <see cref="WhyNotReloadable"/> says no.
    /// </summary>
    public ReloadOutcome Reload(string id)
    {
        if (WhyNotReloadable(id) is { } why) throw new InvalidOperationException(why);
        var set = ReloadSet(Find(id)!);
        for (var i = set.Count - 1; i >= 0; i--) Teardown(set[i].Mod);

        // One map for the whole reload: every copy reloaded earlier under its current name, this reload's set under its new one.
        var n = ++_reloads;
        var renames = new Dictionary<string, string>(_names, Cmp);
        foreach (var p in set)
        {
            try { if (Dll(p.Mod) is { } dll) { var name = AssemblyName.GetAssemblyName(dll).Name!; renames[name] = $"{name}.r{n}"; } }
            catch (Exception) { } // an unreadable file fails when its mod starts
        }

        var ids = new HashSet<string>(set.Select(p => p.Mod.Id), Cmp);
        var notLoaded = new Dictionary<string, ModState>(Cmp);
        foreach (var e in _report.Entries)
            if (e.State != ModState.Loaded && !ids.Contains(e.Mod.Id)) notLoaded.TryAdd(e.Mod.Id, e.State);
        var failed = new List<ModCandidate>();
        var results = new List<(string Id, ModState State, string? Error)>();
        foreach (var p in set)
        {
            var m = p.Mod;
            var need = failed.FirstOrDefault(f => m.Requires.Any(d => Cmp.Equals(d.Id, f.Id)));
            var (state, error) = need != null ? (ModState.Failed, $"needs {need.Name}, which failed to reload") : Start(p, renames, notLoaded);
            if (state != ModState.Loaded) failed.Add(m);
            _report.Set(m, state, error);
            results.Add((m.Id, state, error));
        }

        try { _report.WriteAtomically(_paths.ReportPath); } catch (Exception e) { _log.Error("reload: writing " + _paths.ReportPath + " failed", e); }
        var rows = MenuModel.Build(Loaded, _report);
        for (var i = 0; i < _rows.Count && i < rows.Count; i++)
            if (ids.Contains(_rows[i].Id)) _rows[i] = rows[i];
        _log.Info($"Reloaded {id}: " + string.Join(", ", results.Select(r => $"{r.Id} {r.State.ToString().ToLowerInvariant()}")));
        return new ReloadOutcome(results);
    }

    Planned? Find(string id) => _plan.FirstOrDefault(p => Cmp.Equals(p.Mod.Id, id));

    ModState? StateOf(ModCandidate m) => _report.Entries.Where(e => e.Mod.Equals(m)).Select(e => (ModState?)e.State).FirstOrDefault();

    IForeignHost? Host(ModKind k) => k == ModKind.Umm ? _umm?.Value : k == ModKind.Melon ? _melon?.Value : null;

    // The kind's own rule: the host decides for a foreign mod, loaded or failed.
    string? KindReason(ModCandidate m)
    {
        if (m.Kind == ModKind.Native) return null;
        // Dependents without a copy are never asked about (Answer); a UMM mod asking for itself after a reload failed it with
        // "needs …" may make the host if no UMM mod ever reached it: once, and it says no.
        return Host(m.Kind) is { } h ? h.WhyNotReloadable(m.Id, _foreign.TryGetValue(m.Id, out var f) ? f : null)
            : "Can't reload: its loader layer is not available";
    }

    // The mod, then each dependent a reload restarts, in load order. Skipped-at-plan and Unsupported mods can't start, so they stay out.
    List<Planned> ReloadSet(Planned m)
    {
        var live = _plan.Where(p => p.SkipReason == null).ToList();
        var deps = new HashSet<string>(LoadOrder.Dependents(m.Mod.Id, live.Select(p => p.Mod).ToList()), Cmp);
        return new[] { m }.Concat(live.Where(p => deps.Contains(p.Mod.Id) && StateOf(p.Mod) is not (null or ModState.Unsupported))).ToList();
    }

    // The mod's own DLL.
    static string? Dll(ModCandidate m) => m.Kind switch
    {
        ModKind.Native => NativeManifest.ReadEntry(m.Path) is { } e ? Path.Combine(m.Path, e.Assembly) : null,
        ModKind.Umm => UmmInfo.ReadEntry(m.Path) is { } u ? Path.Combine(m.Path, u.AssemblyName) : null,
        ModKind.Melon => m.Path,
        _ => null,
    };

    // Reload spec steps 1-3: save, shut down, undo what Celestine routed. Each step is isolated; none needs the mod's cooperation.
    void Teardown(ModCandidate m)
    {
        Assembly? asm = null;
        if (_native.TryGetValue(m.Id, out var lm))
        {
            _native.Remove(m.Id);
            asm = lm.Instance.GetType().Assembly;
            Try(m, "saving settings", () => lm.Context.SaveSettings());
            if (lm.Enabled && lm.Instance.CanToggle) Try(m, "OnDisable", lm.Instance.OnDisable);
            Try(m, "OnUnload", lm.Instance.OnUnload);
        }
        else if (_foreign.TryGetValue(m.Id, out var f))
        {
            _foreign.Remove(m.Id);
            asm = f.Assembly;
            Try(m, "teardown", () => Host(m.Kind)!.Teardown(f));
        }
        string? dll = null;
        Try(m, "reading its manifest", () => dll = Dll(m));
        var old = dll == null ? null : ModAssemblies.Forget(dll);
        asm ??= old; // a mod that failed half-started: whatever it patched before it failed
        if (asm != null) Try(m, "unpatching", () => PatchOwners.Unpatch(asm));
    }

    void Try(ModCandidate m, string what, Action a)
    {
        try { a(); }
        catch (Exception e) { _log.Error($"{m.Id}: reload: {what} failed", LoadedMod.Unwrap(e)); }
    }

    (ModState, string?) Start(Planned p, IReadOnlyDictionary<string, string> renames, Dictionary<string, ModState> notLoaded)
    {
        var m = p.Mod;
        try
        {
            // Fresh copy first: the launch path's ModAssemblies.Load then returns it for this path.
            ModAssemblies.Register(m.Path, m.Kind);
            if (Dll(m) is { } dll && File.Exists(dll))
            {
                var name = ModAssemblies.LoadFresh(dll, renames).GetName().Name!;
                // Once the copy is loaded it is the newest code, even if its start fails. A failed load keeps the previous
                // pointer (the torn-down copy): its dependents fail with it, and that copy is no staler than the launch one.
                _names[renames.First(r => Cmp.Equals(r.Value, name)).Key] = name;
            }
        }
        catch (Exception e) { return (ModState.Failed, LoadedMod.Unwrap(e).ToString()); }

        var foreign = new List<IForeignMod>();
        var (state, error, native) = NativeLoader.Decide(p, notLoaded, _gameVersion, _log, _store, _umm, _melon, foreign, null);
        if (native != null) _native[m.Id] = native;
        if (foreign.Count > 0) _foreign[m.Id] = foreign[0];
        if (state != ModState.Loaded) _log.Warn($"{m.Id}: {state.ToString().ToLowerInvariant()}: {error}");
        return (state, error);
    }
}
