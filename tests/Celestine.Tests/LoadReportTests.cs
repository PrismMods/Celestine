using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class LoadReportTests
{
    static ModCandidate Mod(string id, ModKind k) =>
        new(id, id + " name", "1.2.3", null, k, "/m/" + id, new Dependency[0], new string[0], 0, null);

    static string TempDir() => Path.Combine(Path.GetTempPath(), "A Dance 얼불춤 " + Guid.NewGuid().ToString("N"));

    [Test]
    public void Report_matches_schema()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "celestine", "load-report.json");
            var r = new LoadReport();
            r.Add(Mod("a", ModKind.Native), ModState.Loaded, null);
            r.Add(Mod("b", ModKind.Umm), ModState.Failed, "boom");
            r.Add(Mod("c", ModKind.Melon), ModState.Skipped, "dup");
            r.Add(Mod("d", ModKind.Native), ModState.Unsupported, "x");
            r.WriteAtomically(path);

            var bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Take(3).ToArray(), Is.Not.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }), "no BOM");
            var j = JObject.Parse(File.ReadAllText(path)); // string, not a parsed date
            var written = (string)JObject.Load(new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None })["written"]!;
            Assert.That((string)j["loader"]!, Is.EqualTo(LoaderInfo.Version.ToString(3)));
            Assert.That(written, Does.Match(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$"));
            var mods = (JArray)j["mods"]!;
            Assert.That(mods.Select(m => (string)m["id"]!), Is.EqualTo(new[] { "a", "b", "c", "d" }));
            Assert.That(mods.Select(m => (string)m["kind"]!), Is.EqualTo(new[] { "native", "umm", "melon", "native" }));
            Assert.That(mods.Select(m => (string)m["state"]!), Is.EqualTo(new[] { "loaded", "failed", "skipped", "unsupported" }));
            Assert.That(mods[0]["error"]!.Type, Is.EqualTo(JTokenType.Null));
            Assert.That((string)mods[1]["error"]!, Is.EqualTo("boom"));
            Assert.That((string)mods[0]["name"]!, Is.EqualTo("a name"));
            Assert.That((string)mods[0]["version"]!, Is.EqualTo("1.2.3"));
            Assert.That((string)mods[0]["path"]!, Is.EqualTo("/m/a"));
            Assert.That(File.Exists(path + ".tmp"), Is.False);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Write_is_atomic_previous_survives_failed_write()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "load-report.json");
            var r = new LoadReport();
            r.Add(Mod("old", ModKind.Native), ModState.Loaded, null);
            r.WriteAtomically(path);
            var before = File.ReadAllText(path);

            Directory.CreateDirectory(path + ".tmp"); // tmp path blocked: the write must throw
            var r2 = new LoadReport();
            r2.Add(Mod("new", ModKind.Umm), ModState.Failed, "e");
            Assert.That(() => r2.WriteAtomically(path), Throws.Exception);

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Assert.That((string)JObject.Parse(before)["mods"]![0]!["id"]!, Is.EqualTo("old"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Write_overwrites_stale_tmp_and_existing_report()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "load-report.json");
            Directory.CreateDirectory(dir);
            File.WriteAllText(path + ".tmp", "garbage");
            var r = new LoadReport();
            r.WriteAtomically(path);
            r.Add(Mod("a", ModKind.Native), ModState.Loaded, null);
            r.WriteAtomically(path);
            Assert.That(JObject.Parse(File.ReadAllText(path))["mods"]!.Count(), Is.EqualTo(1));
            Assert.That(File.Exists(path + ".tmp"), Is.False);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Error_text_is_kept_verbatim_including_newlines()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "r.json");
            var err = "line1\r\nline2\n\t\"quoted\" \\ 얼불춤\0end";
            var r = new LoadReport();
            r.Add(Mod("a", ModKind.Native), ModState.Failed, err);
            r.WriteAtomically(path);
            Assert.That((string)JObject.Parse(File.ReadAllText(path))["mods"]![0]!["error"]!, Is.EqualTo(err));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
