using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using XmlDocument = System.Xml.XmlDocument;
using XmlElement = System.Xml.XmlElement;
using Newtonsoft.Json;

namespace Celestine;

/// <summary>celestine/mods-off.json: a JSON array of the ids switched off; they stay off across launches.</summary>
internal static class OffList
{
    /// <summary>Missing or unreadable file: empty (all mods on); an unreadable one is logged.</summary>
    public static HashSet<string> Read(string path, ILog log) =>
        !File.Exists(path) ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : TryRead(path, log) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The ids in the file; null (logged) when it can't be read.</summary>
    public static HashSet<string>? TryRead(string path, ILog log)
    {
        try { return new HashSet<string>(JsonConvert.DeserializeObject<string[]>(File.ReadAllText(path)) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) { log.Error("reading " + path, e); return null; }
    }

    /// <summary>
    /// The mods off this launch. Until Celestine has written its own list, that is what the player had off in UMM: the
    /// newest Params.xml of UMMBridge, NeoUMM or UMM itself (<paramref name="managedDir"/> is the game's Managed folder).
    /// </summary>
    public static HashSet<string> AtLaunch(GamePaths paths, string managedDir, ILog log)
    {
        if (File.Exists(paths.OffListPath)) return Read(paths.OffListPath, log);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var umm = new[] { paths.UserLibsDir, Path.Combine(paths.Root, "UnityModManager"), Path.Combine(managedDir, "UnityModManager") }
            .Select(d => Path.Combine(d, "Params.xml")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (umm == null) return set;
        try
        {
            var xml = new XmlDocument { XmlResolver = null };
            xml.Load(umm);
            foreach (XmlElement mod in xml.SelectNodes("/Param/ModParams/Mod")!)
                if (mod.GetAttribute("Id") is { Length: > 0 } id && mod.GetAttribute("Enabled") == "false") set.Add(id);
        }
        catch (Exception e) { log.Warn($"can't read {umm}: {e.Message}; mods that were off in UMM start"); set.Clear(); }
        if (set.Count > 0) log.Info($"off, as in UMM ({umm}): {string.Join(", ", set)}");
        return set;
    }

    public static void Write(string path, IEnumerable<string> ids) =>
        AtomicFile.WriteAllText(path, JsonConvert.SerializeObject(ids.OrderBy(i => i, StringComparer.Ordinal).ToArray(), Formatting.Indented));
}
