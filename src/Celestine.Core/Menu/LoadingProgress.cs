using System.Collections.Generic;
using System.Linq;

namespace Celestine;

internal enum LoadPhase { Loading, Preparing, Waiting, Opening, Done }
internal enum Scene { Unknown, LevelSelect, Calibration }
internal enum BarTone { Acc, Ok, Warn, Bad }

/// <summary>
/// What the loading screen says (docs/superpowers/specs/2026-12-11-loading-screen-design.md): the line, the bar, the
/// corner, and whether details must stay open. Game startup counts as one step, done before the first frame.
/// </summary>
internal sealed class LoadingProgress
{
    readonly IReadOnlyList<(string Name, string Version)> _planned;
    readonly List<ModOutcome> _outcomes = new();
    readonly GameStartupLog? _game;
    readonly IReadOnlyList<float> _seconds;

    public LoadingProgress(IReadOnlyList<(string Name, string Version)> planned, string? gameVersion, string celestineVersion,
        string? branch, bool branchIsPublic, GameStartupLog? game = null, IReadOnlyList<float>? seconds = null)
    {
        _planned = planned;
        _game = game;
        _seconds = seconds ?? planned.Select(_ => 1f).ToList();
        Corner = $"ADOFAI {gameVersion ?? "?"} · Celestine {celestineVersion}";
        Branch = string.IsNullOrEmpty(branch) || branchIsPublic ? null : " · " + MenuText.T("beta branch \"{0}\"", branch);
    }

    /// <summary>"3.4.0 (r150)": the game's version and its release number, either alone if the other is unknown.</summary>
    public static string? GameLabel(string? version, string? release) =>
        version != null && release != null ? $"{version} (r{release})" : version ?? (release != null ? "r" + release : null);

    public IReadOnlyList<(string Name, string Version)> Planned => _planned;
    public IReadOnlyList<ModOutcome> Outcomes => _outcomes;
    public LoadPhase Phase { get; set; }
    public Scene Target { get; set; }
    public string Corner { get; }
    public string? Branch { get; }

    public void Done(ModOutcome o) => _outcomes.Add(o);

    int N => _planned.Count;
    int Loaded => _outcomes.Count(o => o.State == ModState.Loaded);
    int Failed => _outcomes.Count(o => o.State == ModState.Failed);
    int Skipped => _outcomes.Count(o => o.State is ModState.Skipped or ModState.Unsupported);

    public float Fraction => FractionAt(_outcomes.Count);

    /// <summary>How full the bar is with <paramref name="done"/> mods done, each counting for the time it is expected to take; the game's own startup counts as an average mod.</summary>
    public float FractionAt(int done)
    {
        if (N == 0) return 1f;
        float all = _seconds.Sum(), startup = all / N;
        return (startup + _seconds.Take(done).Sum()) / (startup + all);
    }

    /// <summary>Seconds the mod loading now is expected to take; 0 after the last.</summary>
    public float Expected => _outcomes.Count < N ? _seconds[_outcomes.Count] : 0f;
    public bool Problem => Failed + Skipped > 0;
    public bool ForceDetails => Problem || _game?.HadError == true;
    public BarTone Tone => Phase == LoadPhase.Loading ? BarTone.Acc : Failed > 0 ? BarTone.Bad : Skipped > 0 ? BarTone.Warn : BarTone.Ok;

    /// <summary>The mod loading now, drawn bold in <see cref="Line"/>; null after the last.</summary>
    public string? Current => Phase == LoadPhase.Loading && _outcomes.Count < N ? _planned[_outcomes.Count].Name : null;

    /// <summary>
    /// <see cref="Line"/> in three runs, the middle one drawn bright: the mod loading now, or where the game goes next.
    /// Plain text, so a mod's name is never read as markup.
    /// </summary>
    public (string Before, string Lit, string After) LineParts
    {
        get
        {
            var line = Line;
            if (Current is { } name)
            {
                var k = line.IndexOf(name, System.StringComparison.Ordinal);
                return k < 0 ? (line, "", "") : (line.Substring(0, k), name, line.Substring(k + name.Length));
            }
            if (Phase == LoadPhase.Preparing) return (line, "", "");
            var dot = line.LastIndexOf(" · ", System.StringComparison.Ordinal);
            return dot < 0 ? (line, "", "") : (line.Substring(0, dot + 3), line.Substring(dot + 3), "");
        }
    }

    public string Line
    {
        get
        {
            if (Current is { } name) return MenuText.T("Loading {0} · {1} of {2} mods", name, _outcomes.Count + 1, N);
            if (Phase == LoadPhase.Preparing) return MenuText.T("Preparing menu");
            var head = N == 0 ? MenuText.T("No mods") : !Problem ? MenuText.T("{0} mods loaded", N) : MenuText.T("{0} of {1} mods loaded", Loaded, N);
            if (Skipped > 0) head += " · " + MenuText.T("{0} skipped", Skipped);
            if (Failed > 0) head += " · " + MenuText.T("{0} failed", Failed);
            return head + Target switch
            {
                Scene.LevelSelect => " · " + MenuText.T("Opening level select"),
                Scene.Calibration => " · " + MenuText.T("Opening calibration"),
                _ => " · " + MenuText.T("Starting ADOFAI"),
            };
        }
    }
}
