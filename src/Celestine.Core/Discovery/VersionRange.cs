using System;
using System.Collections.Generic;
using System.Linq;

namespace Celestine;

/// <summary>Space-separated comparator list, ANDed: "*", ">=1.2.0 &lt;2.0.0", "=1.0.0".</summary>
public sealed class VersionRange
{
    public static readonly VersionRange Any = new("*", new());

    readonly string _text;
    readonly List<(string Op, Ver V)> _parts;

    VersionRange(string text, List<(string, Ver)> parts) { _text = text; _parts = parts; }

    public static VersionRange Parse(string? text)
    {
        text = (text ?? "").Trim();
        var parts = new List<(string, Ver)>();
        foreach (var tok in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (tok == "*") continue;
            var op = new string(tok.TakeWhile(c => c is '<' or '>' or '=').ToArray());
            if (op == "") op = "=";
            if (op is not (">=" or ">" or "<=" or "<" or "="))
                throw new FormatException($"Bad version range '{text}'");
            parts.Add((op, Ver.Parse(tok.Substring(tok[0] is '<' or '>' or '=' ? op.Length : 0))));
        }
        return new VersionRange(parts.Count == 0 ? "*" : text, parts);
    }

    public bool Satisfies(string version)
    {
        var v = Ver.Parse(version);
        foreach (var (op, r) in _parts)
        {
            int c = v.CompareTo(r);
            if (!(op switch { ">=" => c >= 0, ">" => c > 0, "<=" => c <= 0, "<" => c < 0, _ => c == 0 })) return false;
        }
        return true;
    }

    public override string ToString() => _text;

    /// <summary>True if Satisfies() can compare this version without throwing.</summary>
    public static bool IsValidVersion(string? version)
    {
        try { Ver.Parse(version ?? ""); return true; }
        catch (FormatException) { return false; }
    }

    /// <summary>Semver, or loose numeric parts ("1.0.0.2"); build metadata ignored.</summary>
    readonly struct Ver : IComparable<Ver>
    {
        readonly int[] _nums;
        readonly string[] _pre;

        Ver(int[] nums, string[] pre) { _nums = nums; _pre = pre; }

        public static Ver Parse(string s)
        {
            s = s.Trim().TrimStart(new[] { 'v' });
            int plus = s.IndexOf('+');
            if (plus >= 0) s = s.Substring(0, plus);
            string pre = "";
            int dash = s.IndexOf('-');
            if (dash >= 0) { pre = s.Substring(dash + 1); s = s.Substring(0, dash); }
            var nums = s.Split(new[] { '.' }).Select(p => int.TryParse(p, out var n) ? n : throw new FormatException($"Bad version '{s}'")).ToArray();
            return new Ver(nums, pre == "" ? Array.Empty<string>() : pre.Split(new[] { '.' }));
        }

        public int CompareTo(Ver o)
        {
            for (int i = 0; i < Math.Max(_nums.Length, o._nums.Length); i++)
            {
                int c = (i < _nums.Length ? _nums[i] : 0).CompareTo(i < o._nums.Length ? o._nums[i] : 0);
                if (c != 0) return c;
            }
            if (_pre.Length == 0 || o._pre.Length == 0) return o._pre.Length.CompareTo(_pre.Length) == 0 ? 0 : (_pre.Length == 0 ? 1 : -1);
            for (int i = 0; i < Math.Min(_pre.Length, o._pre.Length); i++)
            {
                bool an = int.TryParse(_pre[i], out var a), bn = int.TryParse(o._pre[i], out var b);
                int c = an && bn ? a.CompareTo(b) : an ? -1 : bn ? 1 : string.CompareOrdinal(_pre[i], o._pre[i]);
                if (c != 0) return c;
            }
            return _pre.Length.CompareTo(o._pre.Length);
        }
    }
}
