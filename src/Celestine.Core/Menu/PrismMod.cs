using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Celestine;

/// <summary>
/// The Prism mods: the overview has each one's crystal or icon, a button that opens its own menu, and the mod list leaves them
/// out. PrismLib is a library they share, so it stays in the list.
/// </summary>
sealed class PrismMod
{
    /// <summary>
    /// Which of crystals.rgba.z is its own, and its place on the overview (MODS in tools/brand/crystals.py): the main mods'
    /// crystals from red to purple, then the others' outlined icons.
    /// </summary>
    public int Crystal { get; }
    /// <summary>Whether it is one of the main mods; the others are drawn smaller.</summary>
    public bool Main => Crystal < 4;
    readonly string[] _open; // "Namespace.Type.Method", the first one the mod has opens its menu

    PrismMod(int crystal, params string[] open) { Crystal = crystal; _open = open; }

    static readonly PrismMod Facet = new(5, "Facet.Mod.Gallery.Open");
    // Their releases differ: a build with the older panel has UICore.Open, a later one a PrismBridge method.
    // ponytail: a Toggle closes a menu already open behind this one; ask the mod to add Open if that ever shows.
    static readonly Dictionary<string, PrismMod> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Quartz"] = new(0, "Quartz.UI.UICore.Open", "Quartz.UI.UICore.Toggle"),
        ["Topaz"] = new(1, "Topaz.UI.UICore.Open", "Topaz.PrismBridge.OpenMenu", "Topaz.PrismBridge.ToggleMenu"),
        ["Sapphire"] = new(2, "Sapphire.UI.UICore.Open", "Sapphire.PrismBridge.ToggleMenu"),
        ["Amethyst"] = new(3),
        ["CamDisplay"] = new(4, "CamDisplay.PrismBridge.ToggleSettings"),
        ["Facet"] = Facet,
        ["Facet Gallery"] = Facet, // a Melon's id is its name
    };

    public static PrismMod? Of(string id) => Known.TryGetValue(id, out var p) ? p : null;

    /// <summary>Opens the mod's own menu, when one of <paramref name="from"/> has a method known to.</summary>
    public Action? Opener(IEnumerable<Assembly> from)
    {
        var all = from.ToList();
        foreach (var name in _open)
        {
            var dot = name.LastIndexOf('.');
            foreach (var a in all)
            {
                var m = a.GetType(name.Substring(0, dot), false)?.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(x => x.Name == name.Substring(dot + 1) && x.GetParameters().All(p => p.IsOptional));
                if (m != null) return () => m.Invoke(null, m.GetParameters().Select(p => p.DefaultValue).ToArray());
            }
        }
        return null;
    }
}
