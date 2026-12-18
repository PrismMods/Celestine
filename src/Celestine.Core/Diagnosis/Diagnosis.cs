using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Celestine;

sealed record ModProblem(ProblemKind Kind, string Detail, string Text, string Stack, int Count, IReadOnlyList<string> Candidates);

/// <summary>A card for the player: these mods (several when the blame is shared) look responsible. Crash: the game died while starting them.</summary>
sealed record Notice(IReadOnlyList<string> Mods, ProblemKind Kind, string Detail, bool Crash);

/// <summary>
/// Turns game errors into per-mod problems and, when one mod keeps failing, a notice. OnLog/ModError (any thread)
/// only enqueue; every lookup, parse and state change happens in <see cref="Pump"/> on the main thread.
/// </summary>
sealed class Diagnosis
{
    internal const int MaxParsed = 1000, MaxProblems = 20;
    const int Burst = 10, BurstSeconds = 10, MaxPendingKeys = 1000;

    sealed class Entry
    {
        public string Text = "", Stack = "";
        public string? Mod, Starting; // Starting: the mod being started when this was logged
        public Exception? Error;
        public Problem? Fixed; // set: skip triage; Sides name the mods to blame
        public (string? Type, string Fallback)[]? Sides; // a conflict's two sides, named after their mods in Pump
        public int Count;
        public readonly List<DateTime> Times = new(); // the last Burst occurrences: all a window needs
    }

    readonly GamePaths _paths;
    readonly ILog _log;
    readonly Func<string, string?> _modOfType;
    readonly Func<string, string, IReadOnlyList<string>> _ownersOf;
    readonly Func<string?> _starting;
    readonly Func<DateTime> _now;

    readonly object _gate = new();
    readonly Dictionary<(string, string), Entry> _queue = new();

    // Main thread only from here.
    readonly Dictionary<(string, string), (Problem Problem, IReadOnlyList<string> Culprits)> _parsed = new();
    readonly Dictionary<string, List<ModProblem>> _problems = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<DateTime>> _windows = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _notified = new(StringComparer.OrdinalIgnoreCase), _ignored = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _failures = new();
    readonly List<Notice> _notices = new(); // not Queue: Unity 2019's Mono has it in System.dll, where no netstandard facade we ship points
    readonly HashSet<string> _muted;

    public Diagnosis(GamePaths paths, ILog log, Func<string, string?> modOfType,
        Func<string, string, IReadOnlyList<string>> ownersOf, Func<string?> starting, Func<DateTime>? now = null)
    {
        _paths = paths; _log = log; _modOfType = modOfType; _ownersOf = ownersOf; _starting = starting;
        _now = now ?? (() => DateTime.UtcNow);
        _muted = OffList.Read(paths.DiagnosisPath, log); // same file shape as mods-off.json; corrupt reads as empty
    }

    internal int ParsedCount => _parsed.Count;

    public Notice? Pending => _notices.Count > 0 ? _notices[0] : null;
    public void Dismiss() { if (_notices.Count > 0) _notices.RemoveAt(0); }

    public void OnLog(string condition, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        Enqueue(null, condition, stack, null);
    }

    public void ModError(string modId, string text, Exception? e) => Enqueue(modId, text, e?.StackTrace ?? "", e);

    /// <summary>Two mods whose changes to one game method can't both work: both are culprits of one problem, never a notice.</summary>
    public void Conflict(string modA, string modB, string method) => Conflict((null, modA), (null, modB), method);

    /// <summary>
    /// <see cref="Conflict(string, string, string)"/> with each side a type's full name, named after its mod in
    /// <see cref="Pump"/> (the lookup walks every mod assembly and isn't thread-safe), else after its fallback.
    /// </summary>
    public void Conflict((string? Type, string Fallback) a, (string? Type, string Fallback) b, string method) =>
        Enqueue($"conflict\0{a.Type}\0{a.Fallback}\0{b.Type}\0{b.Fallback}", method, "", null, // Mod only keys the dedupe; Handle writes the player's Text
            new Problem(ProblemKind.Conflict, method), sides: new[] { a, b });

    void Enqueue(string? mod, string text, string? stack, Exception? e, Problem? fix = null, (string?, string)[]? sides = null)
    {
        try
        {
            stack ??= "";
            var line = stack.IndexOf('\n') is var i and >= 0 ? stack.Substring(0, i) : stack;
            var key = (mod + "\0" + text, line);
            var at = _now();
            string? starting = null;
            try { starting = _starting(); } catch { } // a static read; must stay cheap, this runs on any thread
            lock (_gate)
            {
                if (!_queue.TryGetValue(key, out var en))
                {
                    if (_queue.Count >= MaxPendingKeys) return; // a flood of distinct messages: the first ones say enough
                    _queue[key] = en = new Entry { Text = text, Stack = stack, Mod = mod, Error = e, Fixed = fix, Sides = sides };
                }
                en.Starting ??= starting;
                en.Count++;
                en.Times.Add(at);
                if (en.Times.Count > Burst) en.Times.RemoveAt(0);
            }
        }
        catch { }
    }

    public void Pump()
    {
        try
        {
            KeyValuePair<(string, string), Entry>[] batch;
            lock (_gate) { batch = _queue.ToArray(); _queue.Clear(); }
            if (batch.Length == 0) return;
            foreach (var (key, en) in batch)
            {
                try { Handle(key, en); } catch (Exception e) { LogOnce(e); }
            }
        }
        catch (Exception e) { LogOnce(e); }
    }

    void LogOnce(Exception e)
    {
        try { if (_failures.Add(e.GetType().FullName ?? "")) _log.Error("diagnosis failed", e); } catch { }
    }

    void Handle((string, string) key, Entry en)
    {
        (Problem Problem, IReadOnlyList<string> Culprits) p;
        if (en.Sides is { } sides)
        {
            // Named afresh every time, never cached: a mod whose assembly loads later is named on its next report.
            var mods = sides.Select(s => (s.Type is { } t ? _modOfType(t) : null) ?? s.Fallback).ToArray();
            // One mod on both sides: "turn one of them off" can't help, so no conflict (the bridge's warning stays in the log).
            if (string.Equals(mods[0], mods[1], StringComparison.OrdinalIgnoreCase)) return;
            en.Text = $"{mods[0]} and {mods[1]} change {en.Fixed!.Detail}";
            p = (en.Fixed, mods);
        }
        else if (!_parsed.TryGetValue(key, out p))
        {
            var problem = en.Error != null ? Triage.Classify(en.Error) : Triage.Classify(en.Text);
            var culprits = en.Mod != null ? new[] { en.Mod } : Triage.Culprits(en.Stack, _modOfType, _ownersOf);
            if (_parsed.Count >= MaxParsed) _parsed.Clear(); // a mod with ever-changing text: re-parse on demand
            _parsed[key] = p = (problem, culprits);
        }
        if (p.Culprits.Count == 0) return;
        var silent = p.Problem.Kind == ProblemKind.Conflict; // both mods get the row dot and details, but nothing interrupts the player

        foreach (var mod in p.Culprits)
        {
            if (!_problems.TryGetValue(mod, out var list)) _problems[mod] = list = new();
            // A conflict's row is its pair of mods, either order: one mod can clash with several on one method.
            var i = list.FindIndex(x => x.Kind == p.Problem.Kind && x.Detail == p.Problem.Detail
                && (x.Kind != ProblemKind.Conflict || x.Candidates.All(c => p.Culprits.Contains(c, StringComparer.OrdinalIgnoreCase))));
            if (i < 0 && list.Count < MaxProblems) list.Add(new ModProblem(p.Problem.Kind, p.Problem.Detail, en.Text, en.Stack, en.Count, p.Culprits));
            else
            {
                if (i < 0) i = list.Count - 1; // text that never repeats (a time, a beat): past the cap the last entry counts it
                list[i] = list[i] with { Count = list[i].Count + en.Count };
            }
        }

        if (silent) return;
        var fire = false;
        var eligible = p.Culprits.Where(m => !_muted.Contains(m) && !_ignored.Contains(m) && !_notified.Contains(m)).ToList();
        foreach (var mod in eligible)
        {
            if (!_windows.TryGetValue(mod, out var w)) _windows[mod] = w = new();
            w.AddRange(en.Times);
            w.Sort();
            if (w.Count > Burst) w.RemoveRange(0, w.Count - Burst);
            // A game-version or missing-part break doesn't pass, and can leave the game broken after one error: tell at once.
            if (p.Problem.Kind != ProblemKind.ModError || string.Equals(mod, en.Starting, StringComparison.OrdinalIgnoreCase)
                || (w.Count == Burst && (w[w.Count - 1] - w[0]).TotalSeconds <= BurstSeconds)) fire = true;
        }
        if (!fire) return;
        foreach (var mod in eligible) _notified.Add(mod);
        _notices.Add(new Notice(eligible, p.Problem.Kind, p.Problem.Detail, false));
    }

    /// <summary>How many distinct problems a mod has, without copying them: the row's dot asks every GUI event.</summary>
    public int ProblemCount(string modId) => _problems.TryGetValue(modId, out var l) ? l.Count : 0;

    public IReadOnlyList<ModProblem> ProblemsOf(string modId) =>
        _problems.TryGetValue(modId, out var l) ? l.ToArray() : Array.Empty<ModProblem>();

    /// <summary>The player chose "ignore": no more notices for these mods until <see cref="Reset"/>.</summary>
    public void Ignore(Notice n) { foreach (var m in n.Mods) _ignored.Add(m); }

    public void Mute(IEnumerable<string> mods) { foreach (var m in mods) _muted.Add(m); SaveMuted(); }
    public void Unmute(string mod) { if (_muted.Remove(mod)) SaveMuted(); }
    public bool IsMuted(string mod) => _muted.Contains(mod);

    void SaveMuted()
    {
        try { OffList.Write(_paths.DiagnosisPath, _muted); } catch (Exception e) { _log.Error("writing " + _paths.DiagnosisPath, e); }
    }

    /// <summary>Forgets a mod's problems and flags (not its mute): call when it is switched on or reloaded.</summary>
    public void Reset(string modId)
    {
        _problems.Remove(modId); _windows.Remove(modId); _notified.Remove(modId); _ignored.Remove(modId);
        _parsed.Clear(); // culprits may differ once the mod's assemblies change
    }

    /// <summary>A mod <see cref="NativeLoader.Incompatible"/> lists was found switched on; "Don't ask again" mutes it.</summary>
    public void Incompatible(string modId)
    {
        if (!_muted.Contains(modId)) _notices.Add(new Notice(new[] { modId }, ProblemKind.Incompatible, "", false));
    }

    /// <summary>The game died while this mod was starting (the next launch finds the marker). Muted or not: the guard turned it off.</summary>
    public void Crashed(string modId)
    {
        _notified.Add(modId);
        _notices.Add(new Notice(new[] { modId }, ProblemKind.ModError, "", true));
    }
}
