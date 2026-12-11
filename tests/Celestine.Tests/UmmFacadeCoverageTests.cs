using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Celestine.Tests;

public class UmmFacadeCoverageTests
{
    // The inventory lines are `Type::member` (no parameter types, no static-ness), so a member resolves by declaring type
    // (nesting as '/') and name, public or not, any kind (field, property, method, constructor, nested type).
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static IEnumerable<string> Lines(string md, params string[] sections)
    {
        string? current = null;
        var inBlock = false;
        foreach (var raw in md.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!inBlock && line.StartsWith("## ")) current = line.Substring(3).Trim();
            else if (line.StartsWith("```")) inBlock = !inBlock;
            else if (inBlock && current != null && Array.IndexOf(sections, current) >= 0 && line.Contains("::"))
                yield return line.Replace(" (reflection)", "").Trim();
        }
    }

    [Test]
    public void Facade_CoversInventory()
    {
        var repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../.."));
        var md = File.ReadAllText(Path.Combine(repo, "docs", "umm-inventory.md"));
        var facade = typeof(UnityModManagerNet.UnityModManager).Assembly;

        var lines = Lines(md, "UMM members", "UMM reflection").Distinct().ToList();
        Assert.That(lines, Has.Count.GreaterThan(30), "inventory sections not parsed");

        var missing = new List<string>();
        foreach (var line in lines)
        {
            var at = line.LastIndexOf("::", StringComparison.Ordinal);
            var type = facade.GetType(line.Substring(0, at).Replace('/', '+'));
            var name = line.Substring(at + 2);
            var found = type != null && (name == ".ctor"
                ? type.GetConstructors(All).Length > 0
                : type.GetMember(name, All).Length > 0
                  || (name.StartsWith("get_") || name.StartsWith("set_")) && type.GetProperty(name.Substring(4), All) != null);
            if (!found) missing.Add(line + (type == null ? " (type missing)" : ""));
        }
        Assert.That(missing, Is.Empty, "facade lacks inventory members:\n" + string.Join("\n", missing));
    }
}
