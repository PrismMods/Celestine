using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Celestine;

/// <summary>How long each mod took to load last launch, for the loading bar's pace. One "seconds id" line per mod.</summary>
internal static class LoadTimes
{
    const float Unknown = 0.4f;  // the first launch: about a mod's average
    const float Least = 0.01f;   // a mod that is off still moves the bar a little

    internal static string PathIn(GamePaths paths) => Path.Combine(paths.LoaderDir, "Cache", "load-times.txt");

    /// <summary>Seconds expected for each id; one not seen before gets the others' average.</summary>
    internal static IReadOnlyList<float> Expect(string path, IReadOnlyList<string> ids)
    {
        var last = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
            foreach (var line in File.ReadAllLines(path))
            {
                var at = line.IndexOf(' ');
                if (at > 0 && float.TryParse(line.Substring(0, at), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0 && s < 600)
                    last[line.Substring(at + 1)] = Math.Max(s, Least);
            }
        var known = ids.Where(last.ContainsKey).Select(i => last[i]).ToList();
        var other = known.Count > 0 ? known.Average() : Unknown;
        return ids.Select(i => last.TryGetValue(i, out var s) ? s : other).ToList();
    }

    internal static void Write(string path, IEnumerable<ModOutcome> outcomes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, string.Concat(outcomes.Select(o => o.Seconds.ToString("0.000", CultureInfo.InvariantCulture) + " " + o.Mod.Id + "\n")));
    }
}
