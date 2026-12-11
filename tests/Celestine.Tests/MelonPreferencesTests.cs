using System;
using System.IO;
using System.Linq;
using MelonLoader;
using MelonLoader.Preferences;
using NUnit.Framework;
using Tomlet;
using Tomlet.Models;
using UnityEngine;

namespace Celestine.Tests;

public class MelonPreferencesTests
{
    enum Corner { TopLeft, TopRight }

    string _dir = "";
    string _cfg = "";

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "melon-prefs " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _cfg = Path.Combine(_dir, "MelonPreferences.cfg");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "MelonPreferences.cfg"), _cfg);
        MelonPreferences.Reset(_cfg);
        MelonLogger.Sink = new ListLog();
    }

    [TearDown]
    public void TearDown()
    {
        MelonPreferences.Reset();
        Directory.Delete(_dir, true);
    }

    static TomlDocument Read(string path) => new TomlParser().Parse(File.ReadAllText(path));

    [Test]
    public void LoadsMlWrittenFile()
    {
        var cam = MelonPreferences.CreateCategory("CamDisplay");
        Assert.That(cam.CreateEntry("Enabled", false).Value, Is.True);
        Assert.That(cam.CreateEntry("Corner", Corner.TopRight).Value, Is.EqualTo(Corner.TopLeft));
        Assert.That(cam.CreateEntry("Scale", 1f).Value, Is.EqualTo(1.5f));
        Assert.That(cam.CreateEntry("Offset", 0).Value, Is.EqualTo(12));
        Assert.That(cam.CreateEntry("Label", "").Value, Is.EqualTo("cam \"one\""));
        var eer = MelonPreferences.CreateCategory("EnhancedEffectRemover");
        Assert.That(eer.CreateEntry("RemoveBloom", true).Value, Is.False);
        Assert.That(eer.CreateEntry("Strength", 1d).Value, Is.EqualTo(0.25));
        Assert.That(eer.CreateEntry("Keys", new string[0]).Value, Is.EqualTo(new[] { "A", "B" }));
        Assert.That(MelonPreferences.Dirty, Is.False, "nothing was added or changed");
    }

    [Test]
    public void Save_KeepsOtherCategories()
    {
        var before = Read(_cfg);
        var cam = MelonPreferences.CreateCategory("CamDisplay");
        cam.CreateEntry("Enabled", false).Value = false;
        cam.CreateEntry("Offset", 0).Value = 99;
        MelonPreferences.Save();

        var after = Read(_cfg);
        Assert.That(after.GetSubTable("CamDisplay").GetInteger("Offset"), Is.EqualTo(99));
        Assert.That(after.GetSubTable("CamDisplay").GetBoolean("Enabled"), Is.False);
        // Unchanged: keys this run never created, and the categories of mods that are not loaded.
        Assert.That(after.GetSubTable("CamDisplay").GetString("Label"), Is.EqualTo("cam \"one\""));
        Assert.That(after.GetSubTable("CamDisplay").GetFloat("Scale"), Is.EqualTo(1.5f));
        foreach (var name in new[] { "EnhancedEffectRemover", "SomeOtherMod" })
            Assert.That(after.GetSubTable(name).SerializeNonInlineTable(name), Is.EqualTo(before.GetSubTable(name).SerializeNonInlineTable(name)), name);
        Assert.That(after.GetSubTable("SomeOtherMod").GetString("Token"), Is.EqualTo("abc"));
        Assert.That(MelonPreferences.Dirty, Is.False);
    }

    [Test]
    public void NewEntry_GetsDefault_AndIsWritten()
    {
        var c = MelonPreferences.CreateCategory("Fresh");
        var e = c.CreateEntry("Speed", 2.5f, description: "How fast");
        Assert.That(e.Value, Is.EqualTo(2.5f));
        Assert.That(MelonPreferences.Dirty, Is.True);
        c.CreateEntry("Hidden", 7, dont_save_default: true);
        MelonPreferences.Save();

        var t = Read(_cfg).GetSubTable("Fresh");
        Assert.That(t.GetFloat("Speed"), Is.EqualTo(2.5f));
        Assert.That(t.ContainsKey("Hidden"), Is.False, "dont_save_default");
        Assert.That(File.ReadAllText(_cfg), Does.Contain("# How fast"));
        Assert.That(Read(_cfg).GetSubTable("SomeOtherMod").GetInteger("Count"), Is.EqualTo(3));
    }

    [Test]
    public void CreateEntry_Twice_ReturnsTheSameEntry()
    {
        var c = MelonPreferences.CreateCategory("Fresh");
        Assert.That(c.CreateEntry("A", 1), Is.SameAs(c.CreateEntry("A", 5)));
    }

    [Test]
    public void BadFileValue_FallsBackToDefault()
    {
        var e = MelonPreferences.CreateCategory("CamDisplay").CreateEntry("Label", 4);
        Assert.That(e.Value, Is.EqualTo(4));
    }

    [Test]
    public void UnreadableFile_IsKept()
    {
        File.WriteAllText(_cfg, "[oops\nbroken");
        MelonPreferences.Reset(_cfg);
        MelonPreferences.CreateCategory("X").CreateEntry("A", 1);
        MelonPreferences.Save();
        Assert.That(File.ReadAllText(_cfg + ".bad"), Is.EqualTo("[oops\nbroken"));
    }

    [Test]
    public void Fields_MapTypes()
    {
        var c = MelonPreferences.CreateCategory("Map");
        c.CreateEntry("Flag", true, "A flag");
        c.CreateEntry("Count", 3, "Count", validator: new ValueRange<int>(0, 10));
        c.CreateEntry("Ratio", 0.5f, "Ratio", validator: new ValueRange<float>(0f, 1f));
        c.CreateEntry("Wide", 0.5d, "Wide", validator: new ValueRange<double>(0d, 1d));
        c.CreateEntry("Free", 4, "Free int");
        c.CreateEntry("FreeF", 1.25f, "Free float");
        c.CreateEntry("Name", "x", "Name");
        c.CreateEntry("Pick", Corner.TopLeft, "Pick");
        c.CreateEntry("Key", KeyCode.F5, "Key");
        c.CreateEntry("Tint", Color.red, "Tint");
        c.CreateEntry("Nope", new[] { 1 }, "Array");
        c.CreateEntry("Secret", true, "Secret", is_hidden: true);
        MelonPreferences.CreateCategory("Hid", is_hidden: true).CreateEntry("A", true);

        var f = PreferenceFields.Of(typeof(MelonPreferencesTests).Assembly).ToDictionary(x => x.Label);
        Assert.That(f.Keys, Is.EquivalentTo(new[] { "A flag", "Count", "Ratio", "Wide", "Free int", "Free float", "Name", "Pick", "Key", "Tint" }));
        Assert.That(f["A flag"].Kind, Is.EqualTo(SettingKind.Toggle));
        Assert.That(f["Count"], Has.Property("Kind").EqualTo(SettingKind.Slider).And.Property("Min").EqualTo(0f).And.Property("Max").EqualTo(10f).And.Property("Step").EqualTo(1f));
        Assert.That(f["Ratio"], Has.Property("Kind").EqualTo(SettingKind.Slider).And.Property("Step").EqualTo(0f));
        Assert.That(f["Wide"].Kind, Is.EqualTo(SettingKind.Slider));
        Assert.That(f["Free int"].Kind, Is.EqualTo(SettingKind.Text));
        Assert.That(f["Free float"].Kind, Is.EqualTo(SettingKind.Text));
        Assert.That(f["Name"].Kind, Is.EqualTo(SettingKind.Text));
        Assert.That(f["Pick"].Kind, Is.EqualTo(SettingKind.Dropdown));
        Assert.That(f["Pick"].Options, Is.EqualTo(new[] { "TopLeft", "TopRight" }));
        Assert.That(f["Key"].Kind, Is.EqualTo(SettingKind.Keybind));
        Assert.That(f["Tint"].Kind, Is.EqualTo(SettingKind.Color));

        // Get and Set go through the entry: the target is ignored, and Dirty is set.
        MelonPreferences.Save();
        f["A flag"].Set(new object(), false);
        Assert.That(c.GetEntry("Flag")!.BoxedValue, Is.EqualTo(false));
        Assert.That(MelonPreferences.Dirty, Is.True);
        f["Count"].Set(new object(), 99f);
        Assert.That(c.GetEntry("Count")!.BoxedValue, Is.EqualTo(10));
        f["Wide"].Set(new object(), 0.75f);
        Assert.That(c.GetEntry("Wide")!.BoxedValue, Is.EqualTo(0.75d));
        f["Free int"].Set(new object(), "17");
        Assert.That(c.GetEntry("Free")!.BoxedValue, Is.EqualTo(17));
        f["Free int"].Set(new object(), "seventeen");
        Assert.That(c.GetEntry("Free")!.BoxedValue, Is.EqualTo(17), "a bad parse leaves the value");
        Assert.That(f["Free float"].Get(new object()), Is.EqualTo("1.25"));
        f["Free float"].Set(new object(), "2.5");
        Assert.That(c.GetEntry("FreeF")!.BoxedValue, Is.EqualTo(2.5f));
        f["Pick"].Set(new object(), 1);
        Assert.That(c.GetEntry("Pick")!.BoxedValue, Is.EqualTo(Corner.TopRight));
        f["Key"].Set(new object(), KeyCode.G);
        Assert.That(c.GetEntry("Key")!.BoxedValue, Is.EqualTo(KeyCode.G));
        f["Tint"].Set(new object(), Color.blue);
        Assert.That(c.GetEntry("Tint")!.BoxedValue, Is.EqualTo(Color.blue));
    }

    [Test]
    public void EnumsAndColors_RoundTripThroughTheFile()
    {
        var c = MelonPreferences.CreateCategory("Round");
        c.CreateEntry("Pick", Corner.TopLeft).Value = Corner.TopRight;
        c.CreateEntry("Key", KeyCode.F5).Value = KeyCode.G;
        c.CreateEntry("Tint", Color.red).Value = new Color(0.1f, 0.2f, 0.3f, 1f);
        MelonPreferences.Save();

        MelonPreferences.Reset(_cfg);
        var d = MelonPreferences.CreateCategory("Round");
        Assert.That(d.CreateEntry("Pick", Corner.TopLeft).Value, Is.EqualTo(Corner.TopRight));
        Assert.That(d.CreateEntry("Key", KeyCode.F5).Value, Is.EqualTo(KeyCode.G));
        Assert.That(d.CreateEntry("Tint", Color.red).Value, Is.EqualTo(new Color(0.1f, 0.2f, 0.3f, 1f)));
    }

    [TestCase("")]
    [TestCase("  \n\t\n")]
    public void EmptyFile_Works(string content)
    {
        File.WriteAllText(_cfg, content);
        MelonPreferences.Reset(_cfg);
        var log = new ListLog();
        MelonLogger.Sink = log;
        var c = MelonPreferences.CreateCategory("Fresh");
        c.CreateEntry("A", 5).Value = 6;
        MelonPreferences.Save();
        Assert.That(Read(_cfg).GetSubTable("Fresh").GetInteger("A"), Is.EqualTo(6));
        Assert.That(File.Exists(_cfg + ".bad"), Is.False);
        Assert.That(MelonPreferences.Dirty, Is.False);
    }

    [Test]
    public void SaveFailure_IsLoggedAndStaysDirty()
    {
        File.Delete(_cfg);
        Directory.CreateDirectory(_cfg); // a directory where the file goes
        MelonPreferences.Reset(_cfg);
        var log = new ListLog();
        MelonLogger.Sink = log;
        MelonPreferences.CreateCategory("Fresh").CreateEntry("A", 5);
        Assert.DoesNotThrow(MelonPreferences.Save);
        Assert.DoesNotThrow(MelonPreferences.SaveIfDirty);
        Assert.That(MelonPreferences.Dirty, Is.True);
        Assert.That(log.Lines.Any(l => l.Contains("can't save")), Is.True);
    }

    [Test]
    public void UnreadableFile_IsNeverOverwritten()
    {
        var before = File.ReadAllText(_cfg);
        Chmod("000");
        try
        {
            if (CanRead()) Assert.Ignore("can read a 000 file (root?)");
            MelonPreferences.Reset(_cfg);
            var log = new ListLog();
            MelonLogger.Sink = log;
            MelonPreferences.CreateCategory("Fresh").CreateEntry("A", 5);
            MelonPreferences.Save();
            Assert.That(log.Lines.Any(l => l.Contains("can't read")), Is.True);
            Assert.That(File.Exists(_cfg + ".bad"), Is.False);
            Chmod("644");
            Assert.That(File.ReadAllText(_cfg), Is.EqualTo(before), "other mods' categories survive");
        }
        finally { Chmod("644"); }
    }

    bool CanRead() { try { File.ReadAllText(_cfg); return true; } catch { return false; } }

    void Chmod(string mode)
    {
        using var p = System.Diagnostics.Process.Start("chmod", mode + " \"" + _cfg + "\"")!;
        p.WaitForExit();
    }
}
