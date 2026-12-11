using System;
using System.Collections.Generic;
using System.Linq;

namespace Celestine;

public sealed record Planned(ModCandidate Mod, string? SkipReason);

public static class LoadOrder
{
    /// <summary>Loadable mods first in load order, then skipped mods sorted by id.</summary>
    public static IReadOnlyList<Planned> Plan(IReadOnlyList<ModCandidate> mods)
    {
        var cmp = StringComparer.OrdinalIgnoreCase;
        int n = mods.Count;
        var byId = new Dictionary<string, List<int>>(cmp);
        for (int i = 0; i < n; i++)
        {
            if (!byId.TryGetValue(mods[i].Id, out var l)) byId[mods[i].Id] = l = new();
            l.Add(i);
        }

        var reason = new string?[n];
        for (int i = 0; i < n; i++)
            reason[i] = mods[i].Problem ?? (byId[mods[i].Id].Count > 1 ? "duplicate id" : null);

        // Only a unique, unskipped id can be depended on.
        bool Available(string id, out int idx)
        {
            idx = -1;
            if (!byId.TryGetValue(id, out var l) || l.Count != 1 || reason[l[0]] != null) return false;
            idx = l[0];
            return true;
        }

        var order = new List<int>();
        while (true)
        {
            bool changed;
            do
            {
                changed = false;
                for (int i = 0; i < n; i++)
                {
                    if (reason[i] != null) continue;
                    foreach (var d in mods[i].Requires)
                    {
                        string? r = null;
                        if (!byId.ContainsKey(d.Id)) r = $"missing dependency {d.Id}";
                        else if (!Available(d.Id, out var t)) r = $"needs {d.Id}, which was skipped";
                        else
                        {
                            bool ok;
                            try { ok = d.Range.Satisfies(mods[t].Version); } catch (Exception) { ok = false; }
                            if (!ok) r = $"needs {d.Id} {d.Range}, found {mods[t].Version}";
                        }
                        if (r != null) { reason[i] = r; changed = true; break; }
                    }
                }
            } while (changed);

            // Edges: i comes after each of deps[i]. LoadAfter on a missing or skipped mod is ignored.
            var live = Enumerable.Range(0, n).Where(i => reason[i] == null).ToList();
            var deps = new Dictionary<int, SortedSet<int>>();
            foreach (var i in live)
            {
                var s = new SortedSet<int>();
                foreach (var d in mods[i].Requires) if (Available(d.Id, out var t)) s.Add(t);
                foreach (var id in mods[i].LoadAfter) if (Available(id, out var t) && t != i) s.Add(t);
                deps[i] = s;
            }

            order.Clear();
            var done = new HashSet<int>();
            var left = new List<int>(live);
            while (left.Count > 0)
            {
                var ready = left.Where(i => deps[i].All(done.Contains))
                    .OrderByDescending(i => mods[i].Priority).ThenBy(i => mods[i].Id, cmp).Select(i => (int?)i).FirstOrDefault();
                if (ready == null) break;
                order.Add(ready.Value); done.Add(ready.Value); left.Remove(ready.Value);
            }
            if (left.Count == 0) break;

            // Leftovers are cycle members plus things stuck behind them; skip only true members, then re-run.
            var sorted = left.OrderBy(i => mods[i].Id, cmp).ToList();
            var cyc = new Dictionary<int, string>();
            foreach (var s in sorted)
            {
                if (cyc.ContainsKey(s)) continue;
                var path = FindCycle(s, deps, left, mods, cmp);
                if (path == null) continue;
                var text = "dependency cycle: " + string.Join(" -> ", path.Select(i => mods[i].Id));
                foreach (var i in path) cyc.TryAdd(i, text);
            }
            foreach (var kv in cyc) reason[kv.Key] = kv.Value;
        }

        var result = order.Select(i => new Planned(mods[i], null)).ToList();
        result.AddRange(Enumerable.Range(0, n).Where(i => reason[i] != null)
            .OrderBy(i => mods[i].Id, cmp).ThenBy(i => mods[i].Path, StringComparer.Ordinal)
            .Select(i => new Planned(mods[i], reason[i])));
        return result;
    }

    /// <summary>Every mod whose <c>Requires</c> names <paramref name="id"/>, directly or through another dependent; in the order of <paramref name="mods"/> (load order).</summary>
    public static IReadOnlyList<string> Dependents(string id, IReadOnlyList<ModCandidate> mods)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id };
        bool more;
        do
        {
            more = false;
            foreach (var m in mods)
                if (!found.Contains(m.Id) && m.Requires.Any(d => found.Contains(d.Id))) more = found.Add(m.Id);
        } while (more);
        return mods.Where(m => !m.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && found.Contains(m.Id)).Select(m => m.Id).ToList();
    }

    /// <summary>Every mod <paramref name="id"/> requires, directly or through another requirement; in the order of <paramref name="mods"/> (load order).</summary>
    public static IReadOnlyList<string> Requirements(string id, IReadOnlyList<ModCandidate> mods)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id };
        bool more;
        do
        {
            more = false;
            foreach (var m in mods)
                if (found.Contains(m.Id)) foreach (var d in m.Requires) more |= found.Add(d.Id);
        } while (more);
        return mods.Where(m => !m.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && found.Contains(m.Id)).Select(m => m.Id).ToList();
    }

    /// <summary>Path s, x, ..., s following dependencies (lowest id first), or null if s is not on a cycle.</summary>
    static List<int>? FindCycle(int s, Dictionary<int, SortedSet<int>> deps, List<int> within, IReadOnlyList<ModCandidate> mods, StringComparer cmp)
    {
        var seen = new HashSet<int>();
        var path = new List<int> { s };
        bool Dfs(int cur)
        {
            foreach (var d in deps[cur].Where(within.Contains).OrderBy(i => mods[i].Id, cmp))
            {
                if (d == s) { path.Add(s); return true; }
                if (!seen.Add(d)) continue;
                path.Add(d);
                if (Dfs(d)) return true;
                path.RemoveAt(path.Count - 1);
            }
            return false;
        }
        return Dfs(s) ? path : null;
    }
}
