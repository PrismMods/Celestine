using System.Collections.Generic;

namespace Celestine;

/// <summary>
/// ADOFAI's own startup (ADOStartup.Startup), line by line as it reports them through StartupLog and StartupLogError, up to
/// "ADOStartup done!". It runs in one call before the splash draws, so the loading screen shows it as a finished list.
/// </summary>
internal sealed class GameStartupLog
{
    internal static readonly GameStartupLog Current = new();

    const string Last = "ADOStartup done!";
    readonly List<(string Line, double At, bool Error)> _lines = new();
    bool _done;

    public void Add(string line, double seconds, bool error)
    {
        if (_done) return;
        _lines.Add((line, seconds, error));
        if (line == Last) _done = true;
    }

    /// <summary>No more lines: the splash has started, so ADOFAI's startup is over even if it never said "done".</summary>
    public void Close() => _done = true;

    public IReadOnlyList<(string Line, double Took, bool Error)> Steps
    {
        get
        {
            var r = new List<(string, double, bool)>(_lines.Count);
            for (int i = 0; i < _lines.Count; i++)
                r.Add((_lines[i].Line, i + 1 < _lines.Count ? _lines[i + 1].At - _lines[i].At : 0, _lines[i].Error));
            return r;
        }
    }

    public int Count => _lines.Count;
    public double Total => _lines.Count == 0 ? 0 : _lines[_lines.Count - 1].At - _lines[0].At;
    public bool HadError => _lines.Exists(l => l.Error);
}
