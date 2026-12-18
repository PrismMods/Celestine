using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

namespace Celestine;

/// <summary>What one reload did to each of its mods: the reloaded mod first, then its dependents in load order.</summary>
internal sealed record ReloadOutcome(IReadOnlyList<(string Id, ModState State, string? Error)> Mods);

/// <summary>Whether a mod can be reloaded: <paramref name="Reason"/> is null when it can ("Can't reload: …" otherwise).</summary>
/// <param name="BlockedBy">The dependent that can't follow, when that is the reason; null when the mod's own rule says no.</param>
internal sealed record ReloadAnswer(string? Reason, string? BlockedBy)
{
    internal static ReloadAnswer DependsOn(string name) => new($"Can't reload: {name} depends on it", name);
}

/// <summary>What switching a mod changes: the other mods it takes along (names, load order), and whether all of it applies now (else at the next launch).</summary>
internal sealed record SwitchPreview(IReadOnlyList<string> Also, bool Live);

/// <summary>
/// The mods after startup: their menu rows, switching mods on and off (docs/superpowers/specs/2026-12-12-runtime-mods-design.md), and an in-place reload of one mod with its dependents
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
    // The off list as switched this session; ids no mod has stay in it.
    readonly HashSet<string> _off;
    // The off list's write time when OutsideSwitches last read it.
    DateTime? _offSeen;
    // For WriteSwitches, once a second: the hosts' answers, which may read a DLL each time; kept until a mod starts or unloads.
    readonly Dictionary<string, bool> _startable = new(Cmp);
    readonly Dictionary<string, string?> _kindReasons = new(Cmp);
    bool _memo; // WriteSwitches is asking: use and fill the two above
    // A mod can register its toggle after launch, so check live flags even on idle polls.
    readonly List<(bool On, bool Running, bool Toggle)> _switchState = new();
    bool SwitchStateChanged()
    {
        if (_switchState.Count != _plan.Count) return true;
        for (int i = 0; i < _plan.Count; i++)
        {
            var id = _plan[i].Mod.Id;
            if (_switchState[i] != (IsOn(id), Running(id), OwnToggle(id))) return true;
        }
        return false;
    }

    string? _switches; // what switches.json holds

    /// <param name="umm">The factory LoadAll got (Startup passes the same cached host to both), so a reload uses the launch's host.</param>
    public ModSession(IReadOnlyList<Planned> plan, LoadResult loaded, LoadReport report, GamePaths paths, string? gameVersion, ILog log,
        SettingsStore store, Func<IForeignHost>? umm = null, Func<IForeignHost>? melon = null, ISet<string>? off = null)
    {
        _off = new HashSet<string>(off ?? Enumerable.Empty<string>(), Cmp);
        _plan = plan; _report = report; _paths = paths; _gameVersion = gameVersion; _log = log; _store = store;
        _umm = umm == null ? null : new Lazy<IForeignHost>(umm);
        _melon = melon == null ? null : new Lazy<IForeignHost>(melon);
        foreach (var m in loaded.Native) _native.TryAdd(m.Context.Id, m);
        foreach (var f in loaded.Foreign) _foreign.TryAdd(f.Id, f);
        _rows = MenuModel.Build(loaded, report, _off.Contains).ToList();
    }

    /// <summary>
    /// Raised for each mod about to start fresh or be unloaded, so what was learned about its old run (diagnosis) can go.
    /// Not for a switch that waits for the restart or only flips a mod's own toggle: the same copy keeps running.
    /// </summary>
    internal event Action<string>? Restarted;

    void Restart(string id)
    {
        try { Restarted?.Invoke(id); } catch (Exception e) { _log.Error($"{id}: restart handler failed", e); }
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
            if (HasCopy(d.Mod.Id) && KindReason(d.Mod) != null) return ReloadAnswer.DependsOn(d.Mod.Name);
        return new(null, null);
    }

    /// <summary>The names of the mods a reload of <paramref name="id"/> also reloads (its dependents), in load order.</summary>
    public IReadOnlyList<string> AlsoReloads(string id) =>
        Find(id) is { } p ? ReloadSet(p).Skip(1).Select(d => d.Mod.Name).ToList() : Array.Empty<string>();

    /// <summary>Whether <paramref name="id"/> is on: not in the off list.</summary>
    public bool IsOn(string id) => !_off.Contains(id);

    /// <summary>
    /// The mods whose switch waits for the restart (names, load order): loaded but running other than switched, or off
    /// at launch and switched on since. Computed, so flipping one back clears it.
    /// </summary>
    public IReadOnlyList<string> NeedsRestart => _report.Entries
        .Where(e => e.State == ModState.Loaded ? Running(e.Mod.Id) != IsOn(e.Mod.Id) : e.State == ModState.Off && IsOn(e.Mod.Id))
        .Select(e => e.Mod.Name).ToList();

    /// <summary>
    /// The switches an outside edit of the off list asks for (Celestine Client, while the game runs), in load order; none
    /// when the file hasn't changed since the last call, or can't be read. Ids no mod has follow the file without a switch.
    /// </summary>
    public IReadOnlyList<(string Id, bool On)> OutsideSwitches()
    {
        var none = Array.Empty<(string, bool)>();
        var path = _paths.OffListPath;
        try
        {
            if (!File.Exists(path)) return none;
            var t = File.GetLastWriteTimeUtc(path);
            if (t == _offSeen) return none;
            _offSeen = t;
        }
        catch (Exception) { return none; }
        if (OffList.TryRead(path, _log) is not { } want) return none;
        _off.RemoveWhere(id => Find(id) == null && !want.Contains(id));
        foreach (var id in want) if (Find(id) == null) _off.Add(id);
        return _plan.Where(p => want.Contains(p.Mod.Id) == IsOn(p.Mod.Id)).Select(p => (p.Mod.Id, !want.Contains(p.Mod.Id))).ToList();
    }

    /// <summary>
    /// Writes switches.json when what it says has changed or it is gone: per mod, whether it is on, and whether flipping its switch now
    /// applies live (<see cref="Preview"/>). Celestine Client switches only those through the off list.
    /// </summary>
    public void WriteSwitches()
    {
        if (_switches != null && !SwitchStateChanged() && File.Exists(_paths.SwitchesPath)) return;
        string json;
        _memo = true;
        try
        {
            json = JsonConvert.SerializeObject(new
            {
                mods = _plan.Select(p => new { id = p.Mod.Id, on = IsOn(p.Mod.Id), live = Preview(p.Mod.Id, !IsOn(p.Mod.Id)).Live }).ToList(),
            }, Formatting.Indented);
        }
        finally { _memo = false; }
        _switchState.Clear();
        foreach (var p in _plan)
        {
            var id = p.Mod.Id;
            _switchState.Add((IsOn(id), Running(id), OwnToggle(id)));
        }
        // Also when it went missing: Celestine Client reads it to know what switches live.
        if (json == _switches && File.Exists(_paths.SwitchesPath)) return;
        try { AtomicFile.WriteAllText(_paths.SwitchesPath, json); _switches = json; }
        catch (Exception e) { _switches = null; _log.Error("writing " + _paths.SwitchesPath + " failed", e); }
    }

    /// <summary>What <see cref="Switch"/> would change; changes nothing.</summary>
    public SwitchPreview Preview(string id, bool on) => Group(id, on).Preview;

    /// <summary>
    /// Switches <paramref name="id"/> and the mods it takes along (off: its dependents that are on; on: its required
    /// mods that are off) and writes the off list. Live when every mod in the group can; otherwise everything waits for
    /// the restart (<see cref="NeedsRestart"/>). A mod that fails to start live ends Failed; nothing throws.
    /// </summary>
    public SwitchPreview Switch(string id, bool on)
    {
        var (group, unload, preview) = Group(id, on);
        foreach (var p in group)
            if (on) _off.Remove(p.Mod.Id); else _off.Add(p.Mod.Id);
        try { OffList.Write(_paths.OffListPath, _off); }
        catch (Exception e) { _log.Error("switch: writing " + _paths.OffListPath + " failed", e); }

        if (preview.Live && on)
        {
            foreach (var p in group) if (HasCopy(p.Mod.Id) && !Running(p.Mod.Id)) SetEnabled(p.Mod, true);
            if (group.Where(p => StateOf(p.Mod) == ModState.Off).ToList() is { Count: > 0 } start)
            {
                StartSet(start);
                // UMM brings back the Enabled a copy had at its unload: one toggled off before it was unloaded starts inactive.
                foreach (var p in start) if (HasCopy(p.Mod.Id) && !Running(p.Mod.Id) && OwnToggle(p.Mod.Id)) SetEnabled(p.Mod, true);
            }
        }
        else if (preview.Live)
        {
            // Dependents first, as at quit.
            foreach (var p in _plan.Where(p => unload.Contains(p.Mod.Id) || group.Contains(p)).Reverse())
            {
                if (unload.Contains(p.Mod.Id)) { Restart(p.Mod.Id); Teardown(p.Mod); _report.Set(p.Mod, ModState.Off, null); }
                else if (Running(p.Mod.Id)) SetEnabled(p.Mod, false);
            }
            Refresh(unload);
        }
        _log.Info($"Switched {id} {(on ? "on" : "off")}" + (preview.Also.Count > 0 ? " with " + string.Join(", ", preview.Also) : "")
            + (preview.Live ? "" : "; applies at the next launch"));
        return preview;
    }

    // The mods a switch changes (load order), the ones it unloads (off only), and whether all of it can apply live.
    (List<Planned> Group, HashSet<string> Unload, SwitchPreview Preview) Group(string id, bool on)
    {
        var unload = new HashSet<string>(Cmp);
        if (Find(id) == null) return (new(), unload, new(Array.Empty<string>(), true));
        var mods = _plan.Select(p => p.Mod).ToList();
        var others = new HashSet<string>(on ? LoadOrder.Requirements(id, mods).Where(r => !IsOn(r) || Find(r) is { } q && StateOf(q.Mod) == ModState.Off)
            : LoadOrder.Dependents(id, mods).Where(IsOn), Cmp);
        var group = _plan.Where(p => Cmp.Equals(p.Mod.Id, id) || others.Contains(p.Mod.Id)).ToList();
        var also = group.Where(p => !Cmp.Equals(p.Mod.Id, id)).Select(p => p.Mod.Name).ToList();
        if (on) return (group, unload, new(also, group.All(p => CanTurnOn(p.Mod))));

        // Off: a running mod without its own toggle unloads, and every copy that calls into it (a dependent switched
        // off but still running, or disabled through its toggle) unloads with it, so none is left calling an old copy.
        foreach (var p in group) if (Running(p.Mod.Id) && !OwnToggle(p.Mod.Id)) unload.Add(p.Mod.Id);
        foreach (var u in unload.ToList())
            foreach (var d in LoadOrder.Dependents(u, mods)) if (HasCopy(d)) unload.Add(d);
        return (group, unload, new(also, unload.All(u => KindReason(Find(u)!.Mod) == null)));
    }

    // Nothing to do (failed, skipped, unsupported, running) never blocks.
    bool CanTurnOn(ModCandidate m)
    {
        if (HasCopy(m.Id)) return Running(m.Id) || OwnToggle(m.Id);
        if (StateOf(m) != ModState.Off || m.Kind == ModKind.Native) return true;
        if (_memo && _startable.TryGetValue(m.Id, out var known)) return known;
        bool ok;
        try { ok = Host(m.Kind) is { } h && h.WhyNotStartable(m) == null; }
        catch (Exception e) { _log.Error($"{m.Id}: asking whether it can start live failed", e); ok = false; }
        if (_memo) _startable[m.Id] = ok;
        return ok;
    }

    bool HasCopy(string id) => _native.ContainsKey(id) || _foreign.ContainsKey(id);
    bool Running(string id) => _native.TryGetValue(id, out var m) ? m.Enabled : _foreign.TryGetValue(id, out var f) && f.Enabled;
    bool OwnToggle(string id) => _native.TryGetValue(id, out var m) ? m.Instance.CanToggle : _foreign.TryGetValue(id, out var f) && f.CanToggle;

    // As the menu row's switch does.
    void SetEnabled(ModCandidate m, bool on) => Try(m, on ? "enabling" : "disabling", () =>
    {
        if (_native.TryGetValue(m.Id, out var lm)) { if (on) lm.Enable(); else lm.Disable(); }
        else _foreign[m.Id].SetEnabled(on);
    });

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
        var r = StartSet(set);
        _log.Info($"Reloaded {id}: " + string.Join(", ", r.Mods.Select(m => $"{m.Id} {m.State.ToString().ToLowerInvariant()}")));
        return r;
    }

    // Loads each of <set> (load order) fresh under this run's .r<N> names and starts it as at launch; the report and rows follow.
    ReloadOutcome StartSet(IReadOnlyList<Planned> set)
    {
        _startable.Clear(); _kindReasons.Clear(); _switchState.Clear();
        // One map for the whole reload: every copy reloaded earlier under its current name, this reload's set under its new one.
        var n = ++_reloads;
        var renames = new Dictionary<string, string>(_names, Cmp);
        foreach (var p in set)
        {
            try { if (Dll(p.Mod) is { } dll) { var name = AssemblyName.GetAssemblyName(dll).Name!; renames[name] = $"{name}.r{n}"; } }
            catch (Exception) { } // an unreadable file fails when its mod starts
        }

        var ids = new HashSet<string>(set.Select(p => p.Mod.Id), Cmp);
        var off = new HashSet<string>(_off, Cmp);
        off.ExceptWith(ids);
        var notLoaded = new Dictionary<string, ModState>(Cmp);
        foreach (var e in _report.Entries)
            if (e.State != ModState.Loaded && !ids.Contains(e.Mod.Id)) notLoaded.TryAdd(e.Mod.Id, e.State);
        var failed = new List<ModCandidate>();
        var results = new List<(string Id, ModState State, string? Error)>();
        foreach (var p in set)
        {
            var m = p.Mod;
            Restart(m.Id);
            var need = failed.FirstOrDefault(f => m.Requires.Any(d => Cmp.Equals(d.Id, f.Id)));
            var (state, error) = need != null ? (ModState.Failed, $"needs {need.Name}, which failed to reload") : Start(p, renames, notLoaded, off);
            if (state != ModState.Loaded) failed.Add(m);
            _report.Set(m, state, error);
            results.Add((m.Id, state, error));
            // Switched off through its own toggle: a fresh copy starts enabled, so switch it off again.
            if (!IsOn(m.Id) && Running(m.Id) && OwnToggle(m.Id)) SetEnabled(m, false);
        }
        Refresh(ids);
        return new ReloadOutcome(results);
    }

    // Writes the report and rebuilds the rows of <ids> in place.
    void Refresh(ISet<string> ids)
    {
        try { _report.WriteAtomically(_paths.ReportPath); } catch (Exception e) { _log.Error("writing " + _paths.ReportPath + " failed", e); }
        var rows = MenuModel.Build(Loaded, _report, _off.Contains);
        for (var i = 0; i < _rows.Count && i < rows.Count; i++)
            if (ids.Contains(_rows[i].Id)) _rows[i] = rows[i];
    }

    Planned? Find(string id) => _plan.FirstOrDefault(p => Cmp.Equals(p.Mod.Id, id));

    ModState? StateOf(ModCandidate m) => _report.Entries.Where(e => e.Mod.Equals(m)).Select(e => (ModState?)e.State).FirstOrDefault();

    IForeignHost? Host(ModKind k) => k == ModKind.Umm ? _umm?.Value : k == ModKind.Melon ? _melon?.Value : null;

    // The kind's own rule: the host decides for a foreign mod, loaded or failed.
    string? KindReason(ModCandidate m)
    {
        if (m.Kind == ModKind.Native) return null;
        if (_memo && _kindReasons.TryGetValue(m.Id, out var known)) return known;
        var why = HostReason(m);
        if (_memo) _kindReasons[m.Id] = why;
        return why;
    }

    string? HostReason(ModCandidate m)
    {
        // Dependents without a copy are never asked about (Answer); a UMM mod asking for itself after a reload failed it with
        // "needs …" may make the host if no UMM mod ever reached it: once, and it says no.
        return Host(m.Kind) is { } h ? h.WhyNotReloadable(m.Id, _foreign.TryGetValue(m.Id, out var f) ? f : null)
            : "Can't reload: its loader layer is not available";
    }

    // The mod, then each dependent a reload restarts, in load order. Skipped-at-plan and Unsupported mods can't start, and Off ones stay off, so they stay out.
    List<Planned> ReloadSet(Planned m)
    {
        var live = _plan.Where(p => p.SkipReason == null).ToList();
        var deps = new HashSet<string>(LoadOrder.Dependents(m.Mod.Id, live.Select(p => p.Mod).ToList()), Cmp);
        return new[] { m }.Concat(live.Where(p => deps.Contains(p.Mod.Id) && StateOf(p.Mod) is not (null or ModState.Unsupported or ModState.Off))).ToList();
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
        _startable.Clear(); _kindReasons.Clear(); _switchState.Clear();
        Restart(m.Id);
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
        catch (Exception e) { _log.Error($"{m.Id}: {what} failed", LoadedMod.Unwrap(e)); }
    }

    (ModState, string?) Start(Planned p, IReadOnlyDictionary<string, string> renames, Dictionary<string, ModState> notLoaded, ISet<string> off)
    {
        using (CrashGuard.Enter(_paths, p.Mod.Id)) return StartGuarded(p, renames, notLoaded, off);
    }

    (ModState, string?) StartGuarded(Planned p, IReadOnlyDictionary<string, string> renames, Dictionary<string, ModState> notLoaded, ISet<string> off)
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
        var (state, error, native) = NativeLoader.Decide(p, notLoaded, _gameVersion, _log, _store, _umm, _melon, foreign, off);
        if (native != null) _native[m.Id] = native;
        if (foreign.Count > 0) _foreign[m.Id] = foreign[0];
        if (state != ModState.Loaded) _log.Warn($"{m.Id}: {state.ToString().ToLowerInvariant()}: {error}");
        return (state, error);
    }
}
