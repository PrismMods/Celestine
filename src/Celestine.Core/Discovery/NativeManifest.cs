using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Celestine;

internal sealed record NativeEntry(string Assembly, string Type, string? GameVersion);

static class NativeManifest
{
    /// <summary>The loadable entry point, or null when mod.json has no complete 'entry'.</summary>
    internal static NativeEntry? ReadEntry(string modDir)
    {
        var o = JObject.Parse(File.ReadAllText(System.IO.Path.Combine(modDir, "mod.json")));
        var asm = (string?)o["entry"]?["assembly"];
        var type = (string?)o["entry"]?["type"];
        if (string.IsNullOrWhiteSpace(asm) || string.IsNullOrWhiteSpace(type)) return null;
        return new NativeEntry(asm!, type!, (string?)o["gameVersion"]);
    }

    public static ModCandidate Read(string dir)
    {
        var o = JObject.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "mod.json")));
        var id = (string?)o["id"];
        var version = (string?)o["version"];
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("mod.json has no 'id'");
        if (string.IsNullOrWhiteSpace(version)) throw new InvalidDataException("mod.json has no 'version'");
        var requires = (o["requires"] as JObject)?.Properties()
            .Select(p => new Dependency(p.Name, VersionRange.Parse((string?)p.Value))).ToList() ?? new List<Dependency>();
        var after = (o["loadAfter"] as JArray)?.Select(t => (string)t!).ToList() ?? new List<string>();
        return new ModCandidate(id!, (string?)o["name"] ?? id!, version!, (string?)o["author"], ModKind.Native, dir, requires, after, 0, null);
    }
}
