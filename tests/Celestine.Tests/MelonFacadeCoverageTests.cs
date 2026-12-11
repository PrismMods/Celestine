using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Celestine.Tests;

public class MelonFacadeCoverageTests
{
    // Lines are `Type::member` (nesting as '/'); overrides end in " (override)", attribute constructors in " (attribute)".
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static IEnumerable<string> Lines(string md, string section)
    {
        string? current = null;
        var inBlock = false;
        foreach (var raw in md.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!inBlock && line.StartsWith("## ")) current = line.Substring(3).Trim();
            else if (line.StartsWith("```")) inBlock = !inBlock;
            else if (inBlock && current == section && line.Contains("::")) yield return line.Trim();
        }
    }

    [Test]
    public void Facade_CoversInventory()
    {
        var repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../.."));
        var md = File.ReadAllText(Path.Combine(repo, "docs", "ml-inventory.md"));
        var facade = typeof(MelonLoader.MelonMod).Assembly;

        var members = Lines(md, "MelonLoader members").ToList();
        var overrides = Lines(md, "MelonLoader overrides").ToList();
        var attributes = Lines(md, "MelonLoader attributes").ToList();
        Assert.That(members, Has.Count.GreaterThan(25), "inventory sections not parsed");
        Assert.That(overrides, Is.Not.Empty);
        Assert.That(attributes, Is.Not.Empty);

        var missing = new List<string>();
        foreach (var line in members.Concat(overrides).Concat(attributes))
        {
            var bare = line.Replace(" (override)", "").Replace(" (attribute)", "");
            var at = bare.LastIndexOf("::", StringComparison.Ordinal);
            var type = facade.GetType(bare.Substring(0, at).Replace('/', '+'));
            var name = bare.Substring(at + 2);
            bool found;
            if (type == null) found = false;
            // A mod overrides it: a public virtual the type has, declared on it or inherited.
            else if (line.EndsWith(" (override)")) found = type.GetMethods(BindingFlags.Public | BindingFlags.Instance).Any(m => m.Name == name && m.IsVirtual && !m.IsFinal);
            else if (line.EndsWith(" (attribute)")) found = typeof(Attribute).IsAssignableFrom(type) && type.GetConstructors().Length > 0;
            else found = name == ".ctor"
                ? type.GetConstructors(All).Length > 0
                : type.GetMember(name, All).Length > 0
                  || (name.StartsWith("get_") || name.StartsWith("set_")) && type.GetProperty(name.Substring(4), All) != null;
            if (!found) missing.Add(line + (type == null ? " (type missing)" : ""));
        }
        Assert.That(missing, Is.Empty, "facade lacks inventory members:\n" + string.Join("\n", missing));
    }
}
