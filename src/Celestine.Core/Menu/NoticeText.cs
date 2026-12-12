using System;
using System.Collections.Generic;
using System.Linq;

namespace Celestine;

/// <summary>The words of a compatibility notice, in the menu's language. Pure: names come from the caller.</summary>
internal static class NoticeText
{
    public static (string Title, string Body) Of(Notice n, Func<string, string> nameOf)
    {
        var names = string.Join(", ", n.Mods.Select(nameOf));
        if (n.Crash) return (MenuText.T("The game closed while {0} was starting, so it's off now", names), "");
        var title = n.Mods.Count == 1 ? MenuText.T("{0} is causing errors", names) : MenuText.T("One of these mods is causing errors: {0}", names);
        return (title, KindLine(n.Kind, n.Detail) + "\n" + Advice(n.Kind));
    }

    /// <summary>What kind of failure it is, in plain words; <paramref name="detail"/> names the missing thing.</summary>
    public static string KindLine(ProblemKind kind, string detail) => kind switch
    {
        ProblemKind.GameVersion => MenuText.T("Made for a different game version"),
        ProblemKind.Missing => MenuText.T("Missing something it needs: {0}", detail),
        _ => MenuText.T("Error in the mod"),
    };

    /// <summary>One line per kind of problem as the player reads it (same words merged), its advice and total count, first seen first.</summary>
    public static IReadOnlyList<(string Kind, string Advice, int Count)> Lines(IReadOnlyList<ModProblem> ps) =>
        ps.GroupBy(p => KindLine(p.Kind, p.Detail)).Select(g => (g.Key, Advice(g.First().Kind), g.Sum(p => p.Count))).ToList();

    public static string Errors(int n) => n == 1 ? MenuText.T("1 error") : MenuText.T("{0} errors", n);

    public static string Advice(ProblemKind kind) => kind == ProblemKind.ModError
        ? MenuText.T("Turn it off and tell its author")
        : MenuText.T("Turn it off, or update it if a newer version exists");
}
