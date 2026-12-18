using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Celestine;

/// <summary>The words of a compatibility notice, in the menu's language. Pure: names come from the caller.</summary>
internal static class NoticeText
{
    public static (string Title, string Body) Of(Notice n, Func<string, string> nameOf, UpdateHint? hint = null)
    {
        var names = string.Join(", ", n.Mods.Select(nameOf));
        if (n.Crash) return (MenuText.T("{0} was turned off because the game closed while it was starting", names), "");
        if (n.Kind == ProblemKind.Incompatible)
            return (MenuText.T("{0} doesn't work with Celestine", names), MenuText.T("It only accepts official UnityModManager, so Celestine didn't start it."));
        var title = n.Mods.Count == 1 ? MenuText.T("{0} is causing errors", names) : MenuText.T("One of these mods is causing errors: {0}", names);
        return (title, KindLine(n.Kind, n.Detail, hint) + "\n" + Advice(n.Kind, hint));
    }

    /// <summary>What kind of failure it is, in plain words; <paramref name="detail"/> names the missing thing, and Celestine Client's
    /// <paramref name="hint"/> names the game build a game-version problem's mod was made for.</summary>
    public static string KindLine(ProblemKind kind, string detail, UpdateHint? hint = null) => kind switch
    {
        ProblemKind.GameVersion when hint?.Game is { } game => MenuText.T("Made for game {0}", game),
        ProblemKind.GameVersion => MenuText.T("Made for a different game version"),
        ProblemKind.Missing => MenuText.T("Missing something it needs: {0}", detail),
        _ => MenuText.T("Error in the mod"),
    };

    /// <summary>A problem as the player reads it: a conflict names both mods, the rest are <see cref="KindLine"/>.</summary>
    public static string Line(ModProblem p, Func<string, string> nameOf, UpdateHint? hint = null) => p.Kind == ProblemKind.Conflict && p.Candidates.Count >= 2
        ? MenuText.T("{0} and {1} change the same game code ({2})", nameOf(p.Candidates[0]), nameOf(p.Candidates[1]), p.Detail)
        : KindLine(p.Kind, p.Detail, hint);

    /// <summary>One line per kind of problem as the player reads it (same words merged), its advice and total count, first seen first.</summary>
    public static IReadOnlyList<(string Kind, string Advice, int Count, ProblemKind Problem)> Lines(IReadOnlyList<ModProblem> ps, Func<string, string> nameOf, UpdateHint? hint = null) =>
        ps.GroupBy(p => Line(p, nameOf, hint)).Select(g => (g.Key, Advice(g.First().Kind, hint), g.Sum(p => p.Count), g.First().Kind)).ToList();

    /// <summary>The Details fold without a name lookup: mod ids stand for names.</summary>
    public static string Details(IReadOnlyList<ModProblem> ps) => Details(ps, id => id);

    public static string Errors(int n) => n == 1 ? MenuText.T("1 error") : MenuText.T("{0} errors", n);

    /// <summary>A line's count label; a conflict is one fact, not a tally of errors, so it has none.</summary>
    public static string? Count(ProblemKind kind, int n) => kind == ProblemKind.Conflict ? null : Errors(n);

    /// <summary>What the Problems view shows: rebuilt when this changes (a count that only rose just re-labels).</summary>
    public static int Stamp(IReadOnlyList<ModProblem> ps)
    {
        var stamp = (int)MenuText.Current;
        foreach (var p in ps)
        {
            stamp = unchecked(stamp * 31 + (int)p.Kind + (p.Detail?.GetHashCode() ?? 0));
            foreach (var c in p.Candidates) stamp = unchecked(stamp * 31 + c.GetHashCode()); // a conflict's line names its pair
        }
        return stamp;
    }

    /// <summary>The Details text: per problem its detail and text (a conflict: its <see cref="Line"/>), then the top of its stack.</summary>
    public static string Details(IReadOnlyList<ModProblem> ps, Func<string, string> nameOf)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in ps)
        {
            if (sb.Length > 0) sb.Append("\n\n");
            if (p.Kind == ProblemKind.Conflict) sb.Append(Line(p, nameOf));
            else
            {
                if (!p.Text.StartsWith(p.Detail, StringComparison.Ordinal)) sb.Append(p.Detail).Append('\n'); // a mod error's detail is its text's first line
                sb.Append(p.Text); // raw log text, never translated: it is what an author needs to read
            }
            foreach (var line in p.Stack.Split(new[] { '\n' }).Select(l => l.Trim()).Where(l => l.Length > 0).Take(8)) sb.Append('\n').Append(line);
        }
        return sb.ToString();
    }

    public static string Advice(ProblemKind kind, UpdateHint? hint = null) => kind switch
    {
        ProblemKind.GameVersion when hint?.Game != null => hint.Switch && hint.Branch is { } branch
            ? MenuText.T("Switch the game to the {0} branch", branch)
            : MenuText.T(hint.UpdateGame ? "Update the game in Steam" : "Wait for a mod update"),
        ProblemKind.ModError => MenuText.T("Turn it off and tell its author"),
        ProblemKind.Conflict => MenuText.T("These two mods change the same game code; turn one of them off."),
        _ => MenuText.T("Turn it off, or update it if a newer version exists"),
    };
}
