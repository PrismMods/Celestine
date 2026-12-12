using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// Lists the Workshop levels Steam has already downloaded when Steam isn't running. The game asks Steam for them
/// (scnCLS.GetLibraryItemDirs), so without Steam it shows only its own Worlds folder. Nothing here contacts Steam.
/// </summary>
internal static class OfflineWorkshop
{
    internal const string Owner = "celestine.offline-workshop";
    const string AppId = "977950";

    static string _gameRoot = "";
    static ILog _log = null!;

    /// <summary>Patches the custom-level screen. False on a game without GetLibraryItemDirs (3.3.x builds the list inside ScanLevels).</summary>
    internal static bool Install(Type scnCLS, string gameRoot, ILog log)
    {
        _gameRoot = gameRoot;
        _log = log;
        if (AccessTools.DeclaredMethod(scnCLS, "GetLibraryItemDirs") is not { } method || AccessTools.DeclaredField(scnCLS, "steamworksAvailable") == null)
        {
            log.Info("Workshop levels without Steam: not available for this game version");
            return false;
        }
        new Harmony(Owner).Patch(method, postfix: new HarmonyMethod(typeof(OfflineWorkshop), nameof(AddItems)));
        log.Info("Workshop levels without Steam: patched scnCLS.GetLibraryItemDirs");
        return true;
    }

    static void AddItems(bool ___steamworksAvailable, List<(string dir, string[]? workshopTags)> __result, MethodBase __originalMethod)
    {
        if (___steamworksAvailable) return;
        try
        {
            var listed = new HashSet<string>(__result.Select(d => Path.GetFileName(d.dir)));
            // Tags are empty, never null: null means a local level, and deleting one of those erases its folder, here Steam's copy.
            __result.AddRange(ItemDirs(_gameRoot).Where(d => listed.Add(Path.GetFileName(d))).Select(d => (d, (string[]?)Array.Empty<string>())));
            // While Worlds is missing the game only creates it and shows no levels at all; this runs before that scan.
            if (__originalMethod.DeclaringType?.GetProperty("localWorldsPath")?.GetValue(null) is string { Length: > 0 } worlds)
                Directory.CreateDirectory(worlds);
        }
        catch (Exception e) { _log.Error("Workshop levels without Steam: " + e.Message, e); }
    }

    /// <summary>Folders of the installed items, from the game's own Steam library. An item Steam no longer counts as installed is left out even if its folder remains.</summary>
    internal static IEnumerable<string> ItemDirs(string gameRoot)
    {
        // <library>/steamapps/common/<game>
        var workshop = Path.GetFullPath(Path.Combine(gameRoot, "..", "..", "workshop"));
        var acf = Path.Combine(workshop, "appworkshop_" + AppId + ".acf");
        if (!File.Exists(acf)) return Array.Empty<string>();
        var installed = Regex.Match(File.ReadAllText(acf), "\"WorkshopItemsInstalled\"\\s*\\{(?:\\s*\"(\\d+)\"\\s*\\{[^}]*\\})*");
        return installed.Groups[1].Captures.Cast<Capture>()
            .Select(id => Path.Combine(workshop, "content", AppId, id.Value))
            .Where(Directory.Exists).ToList();
    }
}
