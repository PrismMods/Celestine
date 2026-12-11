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
}
