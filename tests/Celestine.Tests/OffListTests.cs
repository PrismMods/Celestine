using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class OffListTests
{
    string _path = "";

    [SetUp] public void SetUp() => _path = Path.Combine(Path.GetTempPath(), "cel-off-" + System.Guid.NewGuid().ToString("N") + ".json");
    [TearDown] public void TearDown() { if (File.Exists(_path)) File.Delete(_path); }

    [Test]
    public void Read_Missing_Empty() => Assert.That(OffList.Read(_path, new ListLog()), Is.Empty);

    [Test]
    public void Read_Malformed_EmptyAndLogsError()
    {
        File.WriteAllText(_path, "{\"a\":1}");
        var log = new ListLog();
        Assert.That(OffList.Read(_path, log), Is.Empty);
        Assert.That(log.Lines.Count(l => l.StartsWith("ERROR")), Is.EqualTo(1));
    }

    [Test]
    public void Write_ThenRead_RoundTrips_CaseInsensitive()
    {
        OffList.Write(_path, new[] { "b", "A" });
        var set = OffList.Read(_path, new ListLog());
        Assert.That(set.Contains("a") && set.Contains("B"), Is.True);
        Assert.That(Newtonsoft.Json.Linq.JToken.Parse(File.ReadAllText(_path)).ToString(Newtonsoft.Json.Formatting.None), Is.EqualTo("[\"A\",\"b\"]"));
    }

    // ---- no off list yet: what was off in UMM stays off ----

    static string Params(params (string Id, bool On)[] mods) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><Param><UIScale>1</UIScale><ModParams>"
        + string.Concat(mods.Select(m => $"<Mod Id=\"{m.Id}\" Enabled=\"{(m.On ? "true" : "false")}\"><Hotkey><keyCode>None</keyCode></Hotkey></Mod>"))
        + "</ModParams></Param>";

    static GamePaths Game(string root, params (string Path, string Text, int AgeMinutes)[] files)
    {
        foreach (var (path, text, age) in files)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
            File.SetLastWriteTimeUtc(full, System.DateTime.UtcNow.AddMinutes(-age));
        }
        return new GamePaths(root);
    }

    static void InTemp(System.Action<string> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "cel-umm-off-" + System.Guid.NewGuid().ToString("N"));
        try { test(root); }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [TestCase("UserLibs/Params.xml")] // UMMBridge
    [TestCase("UnityModManager/Params.xml")] // NeoUMM
    [TestCase("Managed/UnityModManager/Params.xml")] // UMM
    public void AtLaunch_NoOffList_TakesWhatWasOffInUmm(string where) => InTemp(root =>
    {
        var paths = Game(root, (where, Params(("Topaz", true), ("KeyLimiter", false)), 0));
        var log = new ListLog();
        Assert.That(OffList.AtLaunch(paths, Path.Combine(root, "Managed"), log), Is.EquivalentTo(new[] { "KeyLimiter" }));
        Assert.That(log.Lines.Single(), Does.StartWith("INFO").And.Contains("KeyLimiter"));
    });

    [Test]
    public void AtLaunch_SeveralUmmFiles_TheNewestCounts() => InTemp(root =>
    {
        var paths = Game(root, ("UserLibs/Params.xml", Params(("Old", false)), 60), ("UnityModManager/Params.xml", Params(("New", false)), 5));
        Assert.That(OffList.AtLaunch(paths, Path.Combine(root, "Managed"), new ListLog()), Is.EquivalentTo(new[] { "New" }));
    });

    [Test]
    public void AtLaunch_OwnOffList_IgnoresUmm() => InTemp(root =>
    {
        var paths = Game(root, ("UserLibs/Params.xml", Params(("KeyLimiter", false)), 0), ("celestine/mods-off.json", "[]", 0));
        Assert.That(OffList.AtLaunch(paths, Path.Combine(root, "Managed"), new ListLog()), Is.Empty);
    });

    [TestCase("not xml")]
    [TestCase("<Param><ModParams><Mod Enabled=\"false\" /><Mod Id=\"A\" /></ModParams></Param>")]
    public void AtLaunch_OddUmmFile_AllOn(string text) => InTemp(root =>
        Assert.That(OffList.AtLaunch(Game(root, ("UserLibs/Params.xml", text, 0)), Path.Combine(root, "Managed"), new ListLog()), Is.Empty));
}
