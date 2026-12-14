using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class DiscoveryTests
{
    string _root = "";
    GamePaths _paths = null!;
    ListLog _log = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "A Dance 얼불춤 " + Guid.NewGuid().ToString("N"));
        _paths = new GamePaths(_root);
        _log = new ListLog();
        Directory.CreateDirectory(_paths.ModsDir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    string Mod(string folder, string file, string json)
    {
        var d = Path.Combine(_paths.ModsDir, folder);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, file), json);
        return d;
    }

    [Test]
    public void Client_link_is_no_mod()
    {
        Mod(Discovery.ClientLinkFolder, "Info.json", """{"Id":"CelestineClientLink","Version":"1.0.0"}""");
        Mod("U", "Info.json", """{"Id":"u","Version":"1.0.0"}""");
        Assert.That(Discovery.Scan(_paths, _log).Select(m => m.Id), Is.EqualTo(new[] { "u" }));
    }

    [Test]
    public void Native_manifest_is_read()
    {
        Mod("N", "mod.json", """
            {"id":"nat","name":"Native Mod","version":"1.2.3","author":"me","gameVersion":"2.9",
             "requires":{"core":">=1.2.0 <2.0.0"},"loadAfter":["x","y"],
             "entry":{"assembly":"X.dll","type":"Ns.Type"},"unknown":1}
            """);
        var m = Discovery.Scan(_paths, _log).Single();
        Assert.That(m.Kind, Is.EqualTo(ModKind.Native));
        Assert.That((m.Id, m.Name, m.Version, m.Author), Is.EqualTo(("nat", "Native Mod", "1.2.3", "me")));
        Assert.That(m.Requires.Single().Id, Is.EqualTo("core"));
        Assert.That(m.Requires.Single().Range.ToString(), Is.EqualTo(">=1.2.0 <2.0.0"));
        Assert.That(m.LoadAfter, Is.EqualTo(new[] { "x", "y" }));
        Assert.That(m.Problem, Is.Null);
    }

    // Startup reads on another thread while the game starts; loading must get the mods and the order it would have read itself.
    [Test]
    public void Read_ahead_gives_the_same_mods_in_dependency_order()
    {
        Mod("A", "mod.json", """{"id":"a","version":"1.0.0","requires":{"b":">=1.0.0"},"entry":{"assembly":"X.dll","type":"T"}}""");
        Mod("B", "mod.json", """{"id":"b","version":"1.0.0","entry":{"assembly":"X.dll","type":"T"}}""");
        Startup.ReadAhead(_paths, _log);
        var ahead = Startup.Mods(_paths, _log);
        var now = Startup.Mods(_paths, _log);
        Assert.That(ahead.Plan.Select(p => p.Mod.Id), Is.EqualTo(new[] { "b", "a" }));
        Assert.That(now.Plan.Select(p => p.Mod.Id), Is.EqualTo(new[] { "b", "a" }));
        Assert.That(ahead.Mods.Select(m => m.Path), Is.EqualTo(now.Mods.Select(m => m.Path)));
    }

    [Test]
    public void Native_entry_and_gameVersion_are_read()
    {
        var d = Mod("N", "mod.json", """{"id":"nat","version":"1.0.0","gameVersion":"2.9","entry":{"assembly":"X.dll","type":"Ns.Type"}}""");
        var e = NativeManifest.ReadEntry(d)!;
        Assert.That((e.Assembly, e.Type, e.GameVersion), Is.EqualTo(("X.dll", "Ns.Type", "2.9")));
    }

    [Test]
    public void Native_without_entry_has_problem()
    {
        var d = Mod("N", "mod.json", """{"id":"nat","version":"1.0.0","entry":{"assembly":"X.dll"}}""");
        Assert.That(NativeManifest.ReadEntry(d), Is.Null);
        Assert.That(Discovery.Scan(_paths, _log).Single().Problem, Is.EqualTo("mod.json has no entry"));
    }

    [Test]
    public void Bad_versions_become_problems_without_throwing()
    {
        Mod("A", "mod.json", """{"id":"a","version":"final","entry":{"assembly":"X.dll","type":"T"}}""");
        Mod("B", "Info.json", """{"Id":"b","Version":"1.0.0a"}""");
        Mod("C", "mod.json", """{"id":"c","version":"20230101123456","entry":{"assembly":"X.dll","type":"T"}}""");
        var r = Discovery.Scan(_paths, _log).ToDictionary(m => m.Id);
        Assert.That(r["a"].Problem, Is.EqualTo("unreadable version 'final'"));
        Assert.That(r["b"].Problem, Is.Null); // UMM reads "1.0.0a" as 1.0.0 (Umm_versions_are_read_like_umm)
        Assert.That(r["c"].Problem, Is.EqualTo("unreadable version '20230101123456'"));
    }

    [Test]
    public void Bad_requirement_range_becomes_problem()
    {
        Mod("N", "mod.json", """{"id":"n","version":"1.0.0","requires":{"core":"~1.2"},"entry":{"assembly":"X.dll","type":"T"}}""");
        Assert.That(Discovery.Scan(_paths, _log).Single().Problem, Is.Not.Null);
    }

    [Test]
    public void Malformed_requires_and_loadAfter_become_problems_naming_the_field()
    {
        Mod("A", "mod.json", """{"id":"a","version":"1.0.0","requires":["core"],"entry":{"assembly":"X.dll","type":"T"}}""");
        Mod("B", "mod.json", """{"id":"b","version":"1.0.0","loadAfter":"x","entry":{"assembly":"X.dll","type":"T"}}""");
        Mod("C", "mod.json", """{"id":"c","version":"1.0.0","loadAfter":["x",1],"entry":{"assembly":"X.dll","type":"T"}}""");
        var r = Discovery.Scan(_paths, _log).ToDictionary(m => m.Id);
        Assert.That(r["a"].Problem, Does.Contain("requires"));
        Assert.That(r["b"].Problem, Does.Contain("loadAfter"));
        Assert.That(r["c"].Problem, Does.Contain("loadAfter"));
    }

    [Test]
    public void Reserved_id_is_a_problem_for_every_kind()
    {
        Mod("A", "mod.json", """{"id":"Celestine","version":"1.0.0","entry":{"assembly":"X.dll","type":"T"}}""");
        Mod("B", "Info.json", """{"Id":"CELESTINE","Version":"1.0.0"}""");
        var r = Discovery.Scan(_paths, _log);
        Assert.That(r.Select(m => m.Problem), Is.EqualTo(new[] { "id is reserved", "id is reserved" }));
    }

    [Test]
    public void ReadEntry_DefaultsAssemblyNameToId()
    {
        var d = Mod("E", "Info.json", """{"Id":"Foo","EntryMethod":"Foo.Main.Load","GameVersion":"2.9","ManagerVersion":"0.27"}""");
        var e = UmmInfo.ReadEntry(d)!;
        Assert.That((e.AssemblyName, e.EntryMethod, e.GameVersion, e.ManagerVersion), Is.EqualTo(("Foo.dll", "Foo.Main.Load", "2.9", "0.27")));
        Assert.That(UmmInfo.ReadEntry(Path.Combine(_root, "nowhere")), Is.Null);
    }

    [Test]
    public void Umm_info_is_read()
    {
        Mod("U", "Info.json", """{"Id":"umm","DisplayName":"Umm Mod","Version":"1.0.0.2","Author":"a","Requirements":["JALib-1.0.2","Other"],"LoadAfter":["z"],"AssemblyName":"U.dll","EntryMethod":"U.Main.Setup"}""");
        var m = Discovery.Scan(_paths, _log).Single();
        Assert.That(m.Kind, Is.EqualTo(ModKind.Umm));
        Assert.That((m.Id, m.Name, m.Version), Is.EqualTo(("umm", "Umm Mod", "1.0.0.2")));
        Assert.That(m.Requires.Select(r => (r.Id, r.Range.ToString())), Is.EqualTo(new[] { ("JALib", ">=1.0.2"), ("Other", "*") }));
        Assert.That(m.LoadAfter, Is.EqualTo(new[] { "z" }));
    }

    [Test]
    public void Umm_versions_are_read_like_umm()
    {
        // UMM cuts at '-' or '+', keeps up to four parts and takes each part's first run of digits; it never refuses a version.
        Mod("J", "Info.json", """{"Id":"JALib","Version":"1.0.0.45 beta45","Requirements":["Base-2.1a"]}""");
        Mod("K", "Info.json", """{"Id":"k","Version":"v3.2-beta+7"}""");
        Mod("L", "Info.json", """{"Id":"l","Version":"final"}""");
        Mod("M", "Info.json", """{"Id":"m","Version":"1.2.3.4.5"}""");
        var r = Discovery.Scan(_paths, _log).ToDictionary(m => m.Id);
        Assert.That(r.Values.Select(m => m.Problem), Is.All.Null);
        Assert.That((r["JALib"].Version, r["k"].Version, r["l"].Version, r["m"].Version), Is.EqualTo(("1.0.0.45", "3.2", "0", "1.2.3.4")));
        Assert.That((r["JALib"].Shown, r["k"].Shown, r["l"].Shown, r["m"].Shown), Is.EqualTo(("1.0.0.45 beta45", "v3.2-beta", "final", "1.2.3.4.5")), "on screen, as the author writes it");
        Assert.That(r["JALib"].Requires.Single().Range.ToString(), Is.EqualTo(">=2.1"));
    }

    [Test]
    public void Melon_dll_is_read_without_loading()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fixtures.Melon.dll"), Path.Combine(_paths.ModsDir, "Fixtures.Melon.dll"));
        var m = Discovery.Scan(_paths, _log).Single();
        Assert.That(m.Kind, Is.EqualTo(ModKind.Melon));
        Assert.That((m.Id, m.Version, m.Author, m.Priority), Is.EqualTo(("FixtureMelon", "1.2.3", "Tester", -5)));
        Assert.That(m.Requires.Select(r => r.Id), Is.EqualTo(new[] { "DepA", "DepB" }));
        Assert.That(m.Requires.All(r => r.Range.ToString() == "*"));
        Assert.That(AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Fixtures.Melon"), Is.False);
    }

    [Test]
    public void Folder_with_both_manifests_is_native_with_warning()
    {
        Mod("B", "mod.json", """{"id":"both","version":"1.0.0"}""");
        Mod("B", "Info.json", """{"Id":"both","Version":"1.0.0"}""");
        var m = Discovery.Scan(_paths, _log).Single();
        Assert.That(m.Kind, Is.EqualTo(ModKind.Native));
        Assert.That(_log.Lines.Any(l => l.StartsWith("WARN")));
    }

    [Test]
    public void Unreadable_manifest_becomes_candidate_with_problem()
    {
        Mod("Bad", "mod.json", "{ not json");
        var m = Discovery.Scan(_paths, _log).Single();
        Assert.That(m.Problem, Is.Not.Null);
        Assert.That(m.Id, Is.EqualTo("Bad"));
    }

    [Test]
    public void Scan_works_under_path_with_spaces_and_hangul()
    {
        Assert.That(_root, Does.Contain(" ").And.Contain("얼불춤"));
        Mod("한글 mod", "mod.json", """{"id":"h","version":"1.0.0"}""");
        var m = Discovery.Scan(_paths, _log).Single();
        Assert.That(m.Id, Is.EqualTo("h"));
        Assert.That(m.Path, Does.EndWith("한글 mod"));
    }

    [TestCase("1.0.0.2", ">=1.0.0", true)]
    [TestCase("2.0.0", ">=1.2.0 <2.0.0", false)]
    [TestCase("2.0.0", "<2.0.0", false)]
    [TestCase("1.2.0-beta.1", ">=1.2.0", false)]
    [TestCase("1.5.0+build7", ">=1.2.0 <2.0.0", true)]
    [TestCase("1.0", "=1.0.0", true)]
    [TestCase("0.0.1", "*", true)]
    public void VersionRange_satisfies(string version, string range, bool expected) =>
        Assert.That(VersionRange.Parse(range).Satisfies(version), Is.EqualTo(expected));

    [Test]
    public void Melon_without_name_gets_file_name_id_and_problem()
    {
        var dll = Path.Combine(_paths.ModsDir, "Nameless.dll");
        using (var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fixtures.Melon.dll")))
        {
            var attr = asm.CustomAttributes.First(a => a.AttributeType.Name == "MelonInfoAttribute");
            attr.ConstructorArguments[1] = new Mono.Cecil.CustomAttributeArgument(attr.ConstructorArguments[1].Type, null);
            asm.Write(dll);
        }
        var m = MelonInfoReader.Read(dll)!;
        Assert.That((m.Id, m.Name, m.Problem), Is.EqualTo(("Nameless", "Nameless", "MelonInfo has no name")));
    }
}
