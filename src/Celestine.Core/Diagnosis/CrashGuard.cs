using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Celestine;

/// <summary>
/// Marks the mod being started in celestine/starting.json. A file still there at the next launch means the game died
/// starting that mod. Best-effort: a file error never stops a load.
/// </summary>
internal static class CrashGuard
{
    static volatile string? _current;

    /// <summary>The mod being started, or null. Read from any thread (log callbacks); never throws.</summary>
    public static string? Current => _current;

    public static IDisposable Enter(GamePaths paths, string modId)
    {
        _current = modId;
        // A plain write: it has to outlive the game, not the computer, and a flush to disk per mod slows the start.
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(paths.StartingPath)!);
            File.WriteAllText(paths.StartingPath, JsonConvert.SerializeObject(new { mod = modId }));
        }
        catch { } // no marker then, so a crash in this mod goes unnoticed; the load matters more
        return new Guard(paths.StartingPath);
    }

    /// <summary>Reads and deletes the marker; the id only if it is one of <paramref name="knownIds"/> (a stale or garbled file switches nothing off).</summary>
    public static string? Recover(GamePaths paths, IEnumerable<string> knownIds)
    {
        string? id = null;
        try
        {
            if (!File.Exists(paths.StartingPath)) return null;
            try { id = (JObject.Parse(File.ReadAllText(paths.StartingPath))["mod"] as JValue)?.Value as string; }
            catch { }
            File.Delete(paths.StartingPath);
        }
        catch { }
        return id != null && knownIds.Contains(id, StringComparer.OrdinalIgnoreCase) ? id : null;
    }

    sealed class Guard : IDisposable
    {
        readonly string _path;
        public Guard(string path) => _path = path;
        public void Dispose()
        {
            _current = null;
            try { File.Delete(_path); } catch { }
        }
    }
}
