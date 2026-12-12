using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;

namespace Celestine.Tests;

public class OfflineWorkshopTests
{
    /// <summary>The members of the game's scnCLS (3.4.0) that the patch relies on, by the same names and types.</summary>
    sealed class FakeCls
    {
        readonly bool steamworksAvailable;
        public static string? localWorldsPath { get; private set; }
        public readonly List<(string dir, string[]? workshopTags)> FromGame = new();

        public bool Steam => steamworksAvailable;

        public FakeCls(bool steam, string? worlds = null) { steamworksAvailable = steam; localWorldsPath = worlds; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        List<(string dir, string[]? workshopTags)> GetLibraryItemDirs() => FromGame;

        public List<(string dir, string[]? workshopTags)> Scan() => GetLibraryItemDirs();
    }

    sealed class OlderCls { } // 3.3.x: no GetLibraryItemDirs

    string _steamapps = "", _game = "";
    string Item(string id) => Path.Combine(_steamapps, "workshop", "content", "977950", id);

    [SetUp]
    public void SetUp()
    {
        _steamapps = Path.Combine(Path.GetTempPath(), "celestine-workshop-" + Guid.NewGuid().ToString("N"), "steamapps");
        _game = Path.Combine(_steamapps, "common", "A Dance of Fire and Ice");
        Directory.CreateDirectory(_game);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(Path.GetDirectoryName(_steamapps)!, true);

    void Acf(params string[] installed)
    {
        Directory.CreateDirectory(Path.Combine(_steamapps, "workshop"));
        string Block(string id) => $"\t\t\"{id}\"\n\t\t{{\n\t\t\t\"size\"\t\t\"2261443\"\n\t\t\t\"manifest\"\t\t\"4374885621866820632\"\n\t\t}}\n";
        File.WriteAllText(Path.Combine(_steamapps, "workshop", "appworkshop_977950.acf"),
            "\"AppWorkshop\"\n{\n\t\"appid\"\t\t\"977950\"\n\t\"WorkshopItemsInstalled\"\n\t{\n" + string.Concat(installed.Select(Block)) +
            "\t}\n\t\"WorkshopItemDetails\"\n\t{\n" + Block("555") + "\t}\n}\n");
    }

    void Patched(Action<ListLog> body)
    {
        var log = new ListLog();
        Patching.Init(new ListLog());
        Assert.That(OfflineWorkshop.Install(typeof(FakeCls), _game, log), Is.True);
        try { body(log); }
        finally { new Harmony(OfflineWorkshop.Owner).UnpatchSelf(); }
    }

    [Test]
    public void ItemDirs_lists_installed_items_whose_folder_exists()
    {
        Acf("111", "222", "333");
        foreach (var id in new[] { "111", "333", "444", "555" }) Directory.CreateDirectory(Item(id));
        // 222 has no folder; 444 is on disk but not installed (unsubscribed); 555 is only in WorkshopItemDetails.
        Assert.That(OfflineWorkshop.ItemDirs(_game), Is.EqualTo(new[] { Item("111"), Item("333") }));
    }

    [Test]
    public void ItemDirs_is_empty_without_a_Steam_library() => Assert.That(OfflineWorkshop.ItemDirs(_game), Is.Empty);

    [Test]
    public void ItemDirs_is_empty_when_nothing_is_installed()
    {
        Acf();
        Directory.CreateDirectory(Item("555"));
        Assert.That(OfflineWorkshop.ItemDirs(_game), Is.Empty);
    }

    [Test]
    public void Without_Steam_items_join_the_list_with_tags_that_are_not_null()
    {
        Acf("111");
        Directory.CreateDirectory(Item("111"));
        Patched(_ =>
        {
            var cls = new FakeCls(steam: false);
            cls.FromGame.Add(("/worlds/mine", null));
            var r = cls.Scan();
            Assert.That(r.Select(d => d.dir), Is.EqualTo(new[] { "/worlds/mine", Item("111") }));
            // null would make it a local level, and Delete would erase Steam's copy.
            Assert.That(r[1].workshopTags, Is.Not.Null.And.Empty);
        });
    }

    [Test]
    public void A_local_level_of_the_same_folder_name_wins()
    {
        Acf("111");
        Directory.CreateDirectory(Item("111"));
        Patched(_ =>
        {
            var cls = new FakeCls(steam: false);
            cls.FromGame.Add(("/worlds/111", null));
            Assert.That(cls.Scan().Select(d => d.dir), Is.EqualTo(new[] { "/worlds/111" }));
        });
    }

    [Test]
    public void With_Steam_the_list_is_the_games_own()
    {
        Acf("111");
        Directory.CreateDirectory(Item("111"));
        Patched(_ => Assert.That(new FakeCls(steam: true).Scan(), Is.Empty));
    }

    [Test]
    public void Without_Steam_the_Worlds_folder_is_created()
    {
        var worlds = Path.Combine(_game, "Worlds"); // the game skips its first scan when this is missing
        Patched(_ => new FakeCls(steam: false, worlds).Scan());
        Assert.That(Directory.Exists(worlds), Is.True);
    }

    [Test]
    public void A_failure_is_logged_and_the_games_list_stays()
    {
        Patched(log =>
        {
            var cls = new FakeCls(steam: false, Path.Combine(_game, "mono.txt", "Worlds"));
            File.WriteAllText(Path.Combine(_game, "mono.txt"), ""); // Worlds can't be created under a file
            cls.FromGame.Add(("/worlds/mine", null));
            Assert.That(cls.Scan(), Has.Count.EqualTo(1));
            Assert.That(log.Lines, Has.Some.StartsWith("ERROR"));
        });
    }

    [Test]
    public void A_game_without_the_method_is_left_alone()
    {
        var log = new ListLog();
        Assert.That(OfflineWorkshop.Install(typeof(OlderCls), _game, log), Is.False);
        Assert.That(log.Lines, Has.Some.StartsWith("INFO"));
    }
}
