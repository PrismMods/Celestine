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
        string? problem = null;
        var requires = new List<Dependency>();
        var req = o["requires"];
        if (req is JObject ro) requires = ro.Properties().Select(p => new Dependency(p.Name, VersionRange.Parse((string?)p.Value))).ToList();
        else if (req != null && req.Type != JTokenType.Null) problem = "mod.json 'requires' must be an object";
        var after = new List<string>();
        var la = o["loadAfter"];
        if (la is JArray arr && arr.All(t => t.Type == JTokenType.String)) after = arr.Select(t => (string)t!).ToList();
        else if (la != null && la.Type != JTokenType.Null) problem ??= "mod.json 'loadAfter' must be an array of strings";
        return new ModCandidate(id!, (string?)o["name"] ?? id!, version!, (string?)o["author"], ModKind.Native, dir, requires, after, 0, problem);
    }
}
