using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Newtonsoft.Json;

namespace Celestine;

/// <summary>celestine/mods-off.json: a JSON array of the ids switched off; they stay off across launches.</summary>
internal static class OffList
{
    /// <summary>Missing or unreadable file: empty (all mods on); an unreadable one is logged.</summary>
    public static HashSet<string> Read(string path, ILog log)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return set;
        try { foreach (var id in JsonConvert.DeserializeObject<string[]>(File.ReadAllText(path)) ?? Array.Empty<string>()) set.Add(id); }
        catch (Exception e) { log.Error("reading " + path, e); set.Clear(); }
        return set;
    }

    public static void Write(string path, IEnumerable<string> ids) =>
        AtomicFile.WriteAllText(path, JsonConvert.SerializeObject(ids.OrderBy(i => i, StringComparer.Ordinal).ToArray(), Formatting.Indented));
}
