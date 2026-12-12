using System.IO;
using NUnit.Framework;

namespace Celestine.Tests;

public class UpdateFileTests
{
    string _path = "";

    [SetUp] public void SetUp() => _path = Path.Combine(Path.GetTempPath(), "cel-updates-" + System.Guid.NewGuid().ToString("N") + ".json");
    [TearDown] public void TearDown() { if (File.Exists(_path)) File.Delete(_path); }

    [Test]
    public void UpdateFile_ReadsPinnedShape()
    {
        File.WriteAllText(_path, @"{ ""checked"": ""2026-12-12T21:00:00Z"",
  ""mods"": { ""XPerfect"": { ""update"": ""3.1.0"" },
            ""TUFHelper"": { ""game"": ""3.3.2 r140"", ""branch"": ""public"", ""switch"": true } } }");
        var u = UpdateFile.Read(_path);
        Assert.That(u["XPerfect"], Is.EqualTo(new UpdateHint("3.1.0", null, null, false)));
        Assert.That(u["TUFHelper"], Is.EqualTo(new UpdateHint(null, "3.3.2 r140", "public", true)));
        Assert.That(u.Count, Is.EqualTo(2));
    }

    [Test]
    public void UpdateFile_MissingFile_Empty() => Assert.That(UpdateFile.Read(_path), Is.Empty);

    [TestCase("{\"mods\": {\"A\": {\"update\": \"1")] // half-written
    [TestCase("{\"mods\": [1, 2]}")]
    [TestCase("[]")]
    [TestCase("")]
    [TestCase("not json")]
    public void UpdateFile_Garbled_Empty(string text) // Review Focus 1
    {
        File.WriteAllText(_path, text);
        Assert.That(UpdateFile.Read(_path), Is.Empty);
    }

    [Test]
    public void UpdateFile_WrongTypes_SkipsThoseFields()
    {
        File.WriteAllText(_path, "{\"mods\": {\"A\": {\"update\": 3, \"game\": \"3.3.2 r140\", \"switch\": \"yes\"}, \"B\": 7}}");
        var u = UpdateFile.Read(_path);
        Assert.That(u["A"], Is.EqualTo(new UpdateHint(null, "3.3.2 r140", null, false)));
        Assert.That(u.ContainsKey("B"), Is.False);
    }

    [Test]
    public void UpdateFile_KeysCaseInsensitive() // Review Focus 5
    {
        File.WriteAllText(_path, "{\"mods\": {\"xperfect\": {\"update\": \"3.1.0\"}}}");
        Assert.That(UpdateFile.Read(_path)["XPerfect"].Update, Is.EqualTo("3.1.0"));
    }

    [Test]
    public void UpdateFile_UpdateGame_Read()
    {
        File.WriteAllText(_path, "{\"mods\": {\"A\": {\"game\": \"3.4.0 r150\", \"branch\": \"public\", \"switch\": false, \"updateGame\": true}}}");
        Assert.That(UpdateFile.Read(_path)["A"], Is.EqualTo(new UpdateHint(null, "3.4.0 r150", "public", false, UpdateGame: true)));
        Assert.That(UpdateFile.ForGame(UpdateFile.Read(_path)["A"], "3.4.0 r150").UpdateGame, Is.False);
    }

    [Test]
    public void UpdateFile_Garbled_SaysSoOnce_MissingSaysNothing()
    {
        var log = new System.Collections.Generic.List<string>();
        UpdateFile.Read(_path, log.Add);
        Assert.That(log, Is.Empty);
        foreach (var bad in new[] { "{\"mods\": {\"A\": {\"update\": \"1", "{\"mods\": [1, 2]}" })
        {
            log.Clear();
            File.WriteAllText(_path, bad);
            UpdateFile.Read(_path, log.Add);
            Assert.That(log, Has.Count.EqualTo(1));
            Assert.That(log[0], Does.Contain("updates.json"));
        }
    }

    [Test] // final review I5: a hint written for another game build tells a player on 3.3.2 r140 to switch to it
    public void UpdateFile_GameHintForTheRunningGame_Dropped()
    {
        var h = new UpdateHint("3.1.0", "3.3.2 r140", "public", true);
        Assert.That(UpdateFile.ForGame(h, "3.3.2 r140"), Is.EqualTo(new UpdateHint("3.1.0", null, null, false)));
        Assert.That(UpdateFile.ForGame(h, "3.4.0 r150"), Is.EqualTo(h));
        Assert.That(UpdateFile.ForGame(h, null), Is.EqualTo(h), "an unknown game keeps the hint");
    }
}
