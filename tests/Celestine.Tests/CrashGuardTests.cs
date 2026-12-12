using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Celestine.Tests;

public class CrashGuardTests
{
    string _root = "";
    GamePaths _paths = null!;

    [SetUp]
    public void SetUp() { _root = Path.Combine(Path.GetTempPath(), "Celestine " + Guid.NewGuid().ToString("N")); _paths = new GamePaths(_root); }

    [TearDown]
    public void TearDown() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Test]
    public void Enter_WritesId_DisposeDeletes()
    {
        var g = CrashGuard.Enter(_paths, "a");
        Assert.That(File.ReadAllText(_paths.StartingPath), Does.Contain("\"mod\"").And.Contain("\"a\""));
        g.Dispose();
        Assert.That(File.Exists(_paths.StartingPath), Is.False);
    }

    [Test]
    public void Current_SetDuringEnter()
    {
        Assert.That(CrashGuard.Current, Is.Null);
        using (CrashGuard.Enter(_paths, "a")) Assert.That(CrashGuard.Current, Is.EqualTo("a"));
        Assert.That(CrashGuard.Current, Is.Null);
    }

    [Test]
    public void Enter_UnwritablePath_StillSetsCurrent()
    {
        Directory.CreateDirectory(_paths.StartingPath); // a directory where the file goes: the write fails
        using (CrashGuard.Enter(_paths, "a")) Assert.That(CrashGuard.Current, Is.EqualTo("a"));
        Assert.That(CrashGuard.Current, Is.Null);
    }

    [Test]
    public void Recover_KnownId_ReturnsAndDeletes()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.StartingPath)!);
        File.WriteAllText(_paths.StartingPath, "{\"mod\":\"a\"}");
        Assert.That(CrashGuard.Recover(_paths, new[] { "a", "b" }), Is.EqualTo("a"));
        Assert.That(File.Exists(_paths.StartingPath), Is.False);
    }

    [TestCase("{\"mod\":\"zzz\"}")]
    [TestCase("not json")]
    [TestCase("{\"mod\":5}")]
    [TestCase("[]")]
    [TestCase("")]
    public void Recover_UnknownOrGarbage_DeletesAndIgnores(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.StartingPath)!);
        File.WriteAllText(_paths.StartingPath, content);
        Assert.That(CrashGuard.Recover(_paths, new[] { "a" }), Is.Null);
        Assert.That(File.Exists(_paths.StartingPath), Is.False);
    }

    [Test]
    public void Recover_NoFile_Null() => Assert.That(CrashGuard.Recover(_paths, new[] { "a" }), Is.Null);

    [Test]
    public void ApplyCrashGuard_SwitchesOff_WritesOffList()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.StartingPath)!);
        File.WriteAllText(_paths.StartingPath, "{\"mod\":\"a\"}");
        var off = new System.Collections.Generic.HashSet<string> { "z" };
        var log = new ListLog();
        Assert.That(Startup.ApplyCrashGuard(_paths, off, new[] { "a" }, log), Is.EqualTo("a"));
        Assert.That(off, Is.EquivalentTo(new[] { "a", "z" }));
        Assert.That(OffList.Read(_paths.OffListPath, log), Is.EquivalentTo(new[] { "a", "z" }));
        Assert.That(log.Lines, Does.Contain("WARN a: the game closed while it was starting; switched off"));
    }
}
