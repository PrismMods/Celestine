using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Celestine.Tests;

public enum Mode { Easy, Hard }

public class Sample
{
    [Toggle("Enabled", Tooltip = "turn on")] public bool Enabled = true;
    [Slider("Volume", 0f, 1f, 0.25f)] public float Volume = 0.5f;
    [Slider("Count", 0, 10, 2)] public int Count { get; set; } = 4;
    [Keybind("Key")] public KeyCode Key = KeyCode.F1;
    [Dropdown("Mode")] public Mode Mode = Mode.Easy;
    [Text("Name", MaxLength = 5)] public string Name = "bob";
    [Color("Tint")] public Color Tint = new Color(1f, 0f, 0f, 1f);
    public int Ignored = 7;
    [Toggle("static")] public static bool S;
    [Toggle("ro")] public readonly bool Ro = true;
    [Toggle("getonly")] public bool G { get; } = true;
}

public class SettingsTests
{
    static string TempDir() => Path.Combine(Path.GetTempPath(), "celestine-settings-" + Guid.NewGuid().ToString("N"));

    [Test]
    public void TheLoadingScreen_IsOnByDefault() => Assert.That(new ClientSettings().loadingScreen, Is.True);

    [Test]
    public void TheClientsSettings_AreReadAndNeverWritten()
    {
        var dir = TempDir();
        try
        {
            var c = ClientSettings.Read(new ListLog(), dir);
            Assert.That((c.animationMs, c.detailedLoading, c.openOnStart), Is.EqualTo((150, false, true)), "the client never wrote any");
            Assert.That(File.Exists(Path.Combine(dir, "client.json")), Is.False);
            Directory.CreateDirectory(dir);
            // As Celestine Client writes it (LoaderSettings in its core/).
            File.WriteAllText(Path.Combine(dir, "client.json"), "{\"animationMs\":75,\"loadingScreen\":false,\"detailedLoading\":true,\"openOnStart\":false}");
            c = ClientSettings.Read(new ListLog(), dir);
            Assert.That((c.animationMs, c.loadingScreen, c.detailedLoading, c.openOnStart), Is.EqualTo((75, false, true, false)));
            Assert.That(c.Time(0.25f), Is.EqualTo(0.125f).Within(1e-6f));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Model_lists_fields_in_declaration_order_with_kinds()
    {
        var f = SettingsModel.Of(typeof(Sample));
        Assert.That(f.Select(x => x.Name), Is.EqualTo(new[] { "Enabled", "Volume", "Count", "Key", "Mode", "Name", "Tint" }));
        Assert.That(f.Select(x => x.Kind), Is.EqualTo(new[]
        {
            SettingKind.Toggle, SettingKind.Slider, SettingKind.Slider, SettingKind.Keybind,
            SettingKind.Dropdown, SettingKind.Text, SettingKind.Color,
        }));
        Assert.That(f[0].Label, Is.EqualTo("Enabled"));
        Assert.That(f[0].Tooltip, Is.EqualTo("turn on"));
        Assert.That(f[1].Max, Is.EqualTo(1f));
        Assert.That(f[1].Step, Is.EqualTo(0.25f));
        Assert.That(f[4].Options, Is.EqualTo(new[] { "Easy", "Hard" }));
        var s = new Sample();
        f[1].Set(s, 0.75f);
        Assert.That(f[1].Get(s), Is.EqualTo(0.75f));
    }

    [Test]
    public void TheMenuKeysModifiers_SurviveARestart()
    {
        var dir = TempDir();
        try
        {
            var st = new SettingsStore(dir, new ListLog());
            var cfg = new CelestineSettings { menuKey = UnityEngine.KeyCode.M };
            cfg.menuMods = (UnityEngine.EventModifiers.Shift | UnityEngine.EventModifiers.Alt);
            st.Save("celestine", cfg);
            var back = new SettingsStore(dir, new ListLog()).LoadOrCreate<CelestineSettings>("celestine");
            Assert.That((back.menuKey, back.menuMods), Is.EqualTo((UnityEngine.KeyCode.M, UnityEngine.EventModifiers.Shift | UnityEngine.EventModifiers.Alt)));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void LoadOrCreate_writes_defaults_only_when_the_file_is_missing()
    {
        var dir = TempDir();
        try
        {
            var st = new SettingsStore(dir, new ListLog());
            st.LoadOrCreate<Sample>("c");
            var path = Path.Combine(dir, "c.json");
            Assert.That(File.ReadAllText(path), Does.Contain("Volume"));
            File.WriteAllText(path, "{\"Count\": 8}");
            Assert.That(st.LoadOrCreate<Sample>("c").Count, Is.EqualTo(8));
            Assert.That(File.ReadAllText(path), Is.EqualTo("{\"Count\": 8}"), "an existing file is left alone");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Roundtrip_all_six_kinds()
    {
        var dir = TempDir();
        try
        {
            var st = new SettingsStore(dir, new ListLog());
            var s = new Sample { Enabled = false, Volume = 0.75f, Count = 6, Key = KeyCode.Space, Mode = Mode.Hard, Name = "abc", Tint = new Color(0.2f, 0.4f, 0.6f, 0.8f) };
            string? changedId = null;
            st.Changed += (id, o) => changedId = id;
            st.Save("m", s);
            Assert.That(changedId, Is.EqualTo("m"));
            var j = JObject.Parse(File.ReadAllText(Path.Combine(dir, "m.json")));
            Assert.That((string)j["Tint"]!, Is.EqualTo("#336699CC"));
            Assert.That((string)j["Key"]!, Is.EqualTo("Space"));
            Assert.That((string)j["Mode"]!, Is.EqualTo("Hard"));

            var r = st.Load<Sample>("m");
            Assert.That(r.Enabled, Is.False);
            Assert.That(r.Volume, Is.EqualTo(0.75f));
            Assert.That(r.Count, Is.EqualTo(6));
            Assert.That(r.Key, Is.EqualTo(KeyCode.Space));
            Assert.That(r.Mode, Is.EqualTo(Mode.Hard));
            Assert.That(r.Name, Is.EqualTo("abc"));
            Assert.That(r.Tint.r, Is.EqualTo(0.2f).Within(0.003f));
            Assert.That(r.Tint.a, Is.EqualTo(0.8f).Within(0.003f));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Missing_file_gives_defaults()
    {
        var log = new ListLog();
        var r = new SettingsStore(TempDir(), log).Load<Sample>("nope");
        Assert.That(r.Enabled, Is.True);
        Assert.That(r.Name, Is.EqualTo("bob"));
        Assert.That(log.Lines, Is.Empty);
    }

    [Test]
    public void Corrupt_file_gives_defaults_and_keeps_bad_copy()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "m.json"), "{\"a\":");
            var log = new ListLog();
            var r = new SettingsStore(dir, log).Load<Sample>("m");
            Assert.That(r.Enabled, Is.True);
            Assert.That(r.Count, Is.EqualTo(4));
            Assert.That(File.Exists(Path.Combine(dir, "m.json.bad")), Is.True);
            Assert.That(File.Exists(Path.Combine(dir, "m.json")), Is.False);
            Assert.That(log.Lines.Count(l => l.StartsWith("WARN")), Is.EqualTo(1));
            Assert.That(log.Lines, Has.Count.EqualTo(1));

            // A newer corrupt file replaces the older .bad.
            File.WriteAllText(Path.Combine(dir, "m.json"), "[1,");
            new SettingsStore(dir, new ListLog()).Load<Sample>("m");
            Assert.That(File.ReadAllText(Path.Combine(dir, "m.json.bad")), Is.EqualTo("[1,"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void A_file_in_use_is_neither_moved_nor_overwritten()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "m.json");
            File.WriteAllText(path, "{\"Name\":\"kept\"}");
            var store = new SettingsStore(dir, new ListLog());
            Sample r;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) r = store.Load<Sample>("m");
            Assert.That(r.Name, Is.EqualTo("bob"));
            Assert.That(store.Save("m", r), Is.False);
            Assert.That(File.Exists(path + ".bad"), Is.False);
            Assert.That(File.ReadAllText(path), Does.Contain("kept"));
            store.Load<Sample>("m");
            Assert.That(store.Save("m", r), Is.True, "readable again: saved again");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Slider_clamps_and_snaps()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "a.json"), "{\"Volume\":5,\"Count\":-3}");
            var st = new SettingsStore(dir, new ListLog());
            var a = st.Load<Sample>("a");
            Assert.That(a.Volume, Is.EqualTo(1f));
            Assert.That(a.Count, Is.EqualTo(0));
            File.WriteAllText(Path.Combine(dir, "b.json"), "{\"Volume\":0.4,\"Count\":7}");
            var b = st.Load<Sample>("b");
            Assert.That(b.Volume, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(b.Count, Is.EqualTo(8));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Unknown_enum_name_falls_back_to_default()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "m.json"),
                "{\"Mode\":\"Nightmare\",\"Key\":\"NotAKey\",\"Tint\":\"zzz\",\"Enabled\":\"yes\",\"Extra\":1,\"Name\":\"abcdefgh\"}");
            var log = new ListLog();
            var r = new SettingsStore(dir, log).Load<Sample>("m");
            Assert.That(r.Mode, Is.EqualTo(Mode.Easy));
            Assert.That(r.Key, Is.EqualTo(KeyCode.F1));
            Assert.That(r.Tint.r, Is.EqualTo(1f));
            Assert.That(r.Enabled, Is.True);
            Assert.That(r.Name, Is.EqualTo("abcde"));
            Assert.That(log.Lines.Count(l => l.StartsWith("WARN settings m: field 'Mode'")), Is.EqualTo(1));
            Assert.That(log.Lines.Count(l => l.StartsWith("WARN")), Is.EqualTo(4));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void NativeContextLog_Error_ReachesModErrors()
    {
        var dir = TempDir();
        var inner = new ListLog();
        var d = new Diagnosis(new GamePaths(dir), inner, _ => null, (_, _) => Array.Empty<string>(), () => null);
        ModErrors.Target = d;
        try
        {
            var ctx = new ModContext("m", dir, inner, new SettingsStore(dir, inner));
            ctx.Log.Info("fine");
            ctx.Log.Error("bad", new InvalidOperationException("boom"));
            d.Pump();
            Assert.That(d.ProblemsOf("m").Select(p => p.Text), Is.EqualTo(new[] { "bad" }));
            Assert.That(inner.Lines, Does.Contain("INFO fine"));
        }
        finally { ModErrors.Target = null; if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Invalid_id_chars_are_replaced_and_context_caches()
    {
        var dir = TempDir();
        try
        {
            var st = new SettingsStore(dir, new ListLog());
            st.Save("a/b", new Sample());
            Assert.That(File.Exists(Path.Combine(dir, "a_b.json")), Is.True);

            var ctx = new ModContext("m", dir, new ListLog(), st);
            var s = ctx.Settings<Sample>();
            Assert.That(ctx.Settings<Sample>(), Is.SameAs(s));
            Assert.Throws<InvalidOperationException>(() => ctx.Settings<Other>());
            s.Count = 2;
            ctx.SaveSettings();
            Assert.That((int)JObject.Parse(File.ReadAllText(Path.Combine(dir, "m.json")))["Count"]!, Is.EqualTo(2));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Test]
    public void Set_int_slider_from_float_snaps()
    {
        var f = SettingsModel.Of(typeof(Sample)).First(x => x.Name == "Count");
        var s = new Sample();
        f.Set(s, 3.4f);
        Assert.That(s.Count, Is.EqualTo(4));
        f.Set(s, 99f);
        Assert.That(s.Count, Is.EqualTo(10));
        Assert.Throws<ArgumentException>(() => f.Set(s, "x"));
    }

    [Test]
    public void Set_dropdown_by_name_and_by_index()
    {
        var f = SettingsModel.Of(typeof(Sample)).First(x => x.Name == "Mode");
        var s = new Sample();
        f.Set(s, "Hard");
        Assert.That(s.Mode, Is.EqualTo(Mode.Hard));
        f.Set(s, 0);
        Assert.That(s.Mode, Is.EqualTo(Mode.Easy));
        f.Set(s, Mode.Hard);
        Assert.That(s.Mode, Is.EqualTo(Mode.Hard));
        Assert.Throws<ArgumentException>(() => f.Set(s, 5));
        Assert.Throws<ArgumentException>(() => f.Set(s, "1"));
    }

    [Test]
    public void Set_text_truncates()
    {
        var f = SettingsModel.Of(typeof(Sample)).First(x => x.Name == "Name");
        var s = new Sample();
        f.Set(s, "abcdefgh");
        Assert.That(s.Name, Is.EqualTo("abcde"));
    }

    public class Other { }
}
