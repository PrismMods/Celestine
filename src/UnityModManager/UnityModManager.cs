using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UnityModManagerNet;

/// <summary>UMM's opt-in to its Reload button: a mod puts it on any class of its assembly (see <see cref="UnityModManager.ModEntry.CanReload"/>).</summary>
[AttributeUsage(AttributeTargets.Class)]
public class EnableReloadingAttribute : Attribute { }

/// <summary>UMM's Reload carries a static field with this over to the new copy's type of the same full name.</summary>
[AttributeUsage(AttributeTargets.Field)]
public class SaveOnReloadAttribute : Attribute { }

/// <summary>
/// Celestine's clean-room stand-in for UMM's manager class: the names, nesting and signatures of the game's
/// UnityModManager.dll that mods bind to, backed by Celestine's loader (see <see cref="Celestine.CelestineHost"/>).
/// </summary>
public partial class UnityModManager
{
    public static readonly List<ModEntry> modEntries = new();

    /// <summary>The UMM version mods see; ModEntry.ManagerVersion is checked against it.</summary>
    public static Version version { get; private set; } = new(0, 33, 4);

    /// <summary>The game's Application.version, set by the host before the first mod loads.</summary>
    public static Version gameVersion { get; internal set; } = new();

    /// <summary>&lt;game root&gt;/Mods, set by the host.</summary>
    public static string modsPath { get; internal set; } = "";

    // JALib reads it by reflection (non-public static get_Params).
    internal static Param Params { get; set; } = new();

    public static ModEntry? FindMod(string id) => modEntries.Find(e => e.Info.Id == id);

    static readonly Regex VersionPrefix = new(@"\d+(\.\d+){0,3}");

    /// <summary>The first dotted number in <paramref name="str"/> ("1.2.3", "v1.2", "1.0.0-beta"); 0.0 when there is none.</summary>
    public static Version ParseVersion(string str)
    {
        var m = VersionPrefix.Match(str ?? "");
        if (!m.Success) return new Version();
        var s = m.Value.Contains(".") ? m.Value : m.Value + ".0";
        try { return new Version(s); }
        catch (OverflowException) { return new Version(); }
    }
}
