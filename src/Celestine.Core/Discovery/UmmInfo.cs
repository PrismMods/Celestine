using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Celestine;

internal record UmmEntry(string AssemblyName, string EntryMethod, string? GameVersion, string? ManagerVersion);

static class UmmInfo
{
    /// <summary>What UMM reads to run a mod; null when Info.json is missing or has no Id.</summary>
    public static UmmEntry? ReadEntry(string dir)
    {
        try
        {
            var o = JObject.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "Info.json")));
            var id = (string?)o["Id"];
            if (string.IsNullOrWhiteSpace(id)) return null;
            var asm = (string?)o["AssemblyName"];
            return new UmmEntry(string.IsNullOrEmpty(asm) ? id + ".dll" : asm!, (string?)o["EntryMethod"] ?? "", (string?)o["GameVersion"], (string?)o["ManagerVersion"]);
        }
        catch (Exception e) when (e is IOException or Newtonsoft.Json.JsonException) { return null; }
    }

    public static ModCandidate Read(string dir)
    {
        var o = JObject.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "Info.json")));
        var id = (string?)o["Id"];
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Info.json has no 'Id'");
        var requires = (o["Requirements"] as JArray)?.Select(t => Requirement((string)t!)).ToList() ?? new List<Dependency>();
        var after = (o["LoadAfter"] as JArray)?.Select(t => (string)t!).ToList() ?? new List<string>();
        var version = (string?)o["Version"] ?? "0.0.0";
        var shown = version.Split(new[] { '+' })[0].Trim(); // what follows a + is the build's, not the version's
        return new ModCandidate(id!, (string?)o["DisplayName"] ?? id!, Version(version), (string?)o["Author"],
            ModKind.Umm, dir, requires, after, 0, null) { Shown = shown.Length > 0 ? shown : Version(version) };
    }

    // "Id" or "Id-1.2.3" (meaning >=1.2.3); ids may themselves contain '-', so split on the last one followed by a digit.
    static Dependency Requirement(string s)
    {
        s = s.Trim();
        int i = s.LastIndexOf('-');
        if (i > 0 && i + 1 < s.Length && char.IsDigit(s[i + 1]))
            return new Dependency(s.Substring(0, i), VersionRange.Parse(">=" + Version(s.Substring(i + 1))));
        return new Dependency(s, VersionRange.Any);
    }

    /// <summary>
    /// A version as UMM reads one (observed in its ParseVersion): cut at the first '-' or '+', up to four '.'-parts,
    /// each part's first run of digits (none, or too big for an int, is 0). It never refuses, so neither do we.
    /// </summary>
    internal static string Version(string s)
    {
        int end = s.IndexOfAny(new[] { '-', '+' });
        if (end >= 0) s = s.Substring(0, end);
        var parts = new List<string>();
        foreach (var part in s.Split(new[] { '.' }).Take(4))
        {
            int i = 0;
            while (i < part.Length && !char.IsDigit(part[i])) i++;
            int j = i;
            while (j < part.Length && char.IsDigit(part[j])) j++;
            parts.Add(int.TryParse(part.Substring(i, j - i), out var n) ? n.ToString() : "0");
        }
        return string.Join(".", parts);
    }
}
