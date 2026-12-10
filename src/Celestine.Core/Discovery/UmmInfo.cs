using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Celestine;

static class UmmInfo
{
    public static ModCandidate Read(string dir)
    {
        var o = JObject.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "Info.json")));
        var id = (string?)o["Id"];
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Info.json has no 'Id'");
        var requires = (o["Requirements"] as JArray)?.Select(t => Requirement((string)t!)).ToList() ?? new List<Dependency>();
        var after = (o["LoadAfter"] as JArray)?.Select(t => (string)t!).ToList() ?? new List<string>();
        return new ModCandidate(id!, (string?)o["DisplayName"] ?? id!, (string?)o["Version"] ?? "0.0.0", (string?)o["Author"],
            ModKind.Umm, dir, requires, after, 0, null);
    }

    // "Id" or "Id-1.2.3" (meaning >=1.2.3); ids may themselves contain '-', so split on the last one followed by a digit.
    static Dependency Requirement(string s)
    {
        s = s.Trim();
        int i = s.LastIndexOf('-');
        if (i > 0 && i + 1 < s.Length && char.IsDigit(s[i + 1]))
            return new Dependency(s.Substring(0, i), VersionRange.Parse(">=" + s.Substring(i + 1)));
        return new Dependency(s, VersionRange.Any);
    }
}
