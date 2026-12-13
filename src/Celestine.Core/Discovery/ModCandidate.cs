using System.Collections.Generic;

namespace Celestine;

public enum ModKind { Native, Umm, Melon }

public sealed record Dependency(string Id, VersionRange Range);

/// <param name="Path">Mod folder (native, UMM) or the .dll (Melon).</param>
/// <param name="Problem">Set when the mod could not be read; it is still listed so it can be reported.</param>
public sealed record ModCandidate(
    string Id, string Name, string Version, string? Author, ModKind Kind, string Path,
    IReadOnlyList<Dependency> Requires, IReadOnlyList<string> LoadAfter, int Priority, string? Problem)
{
    /// <summary>The version as its author writes it, for the screen: a UMM mod's Version is only the numbers UMM reads.</summary>
    public string Shown { get; init; } = Version;
}
