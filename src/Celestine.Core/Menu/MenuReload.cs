using System.Collections.Generic;

namespace Celestine;

/// <summary>The pane's Reload button: whether it is pressable, and the one line under it (reload spec, "The button").</summary>
/// <param name="Reason">Why it is disabled; null when enabled.</param>
/// <param name="AlsoReloads">"Also reloads: A, B" when enabled and the mod has dependents.</param>
internal sealed record ReloadState(bool Enabled, string? Reason, string? AlsoReloads);

static class MenuReload
{
    /// <summary>Shown under the button's line.</summary>
    internal const string Note = "The old copy stays in memory until the game quits.";

    /// <summary>
    /// From a session's answers for one mod: null for no button (its own rule says no, as for UMM, JALib or a skipped
    /// mod); else enabled with its dependents named, or disabled with the reason when a dependent can't follow.
    /// </summary>
    internal static ReloadState? State(ReloadAnswer answer, IReadOnlyList<string> alsoReloads)
    {
        if (answer.Reason == null) return new ReloadState(true, null, alsoReloads.Count == 0 ? null : MenuText.T("Also reloads: {0}", string.Join(", ", alsoReloads)));
        return answer.BlockedBy != null ? new ReloadState(false, answer.Reason, null) : null;
    }
}
