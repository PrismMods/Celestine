using System;
using System.Reflection;
using HarmonyLib;
using UnityModManagerNet;

namespace Fixtures.UmmMod;

/// <summary>What JALib's bootstraps do: LoadFrom the real code (JALib.dll, each JA mod) out of the mod folder.</summary>
public static class Bootstrap
{
    public static Assembly LoadSibling(string path) => Assembly.LoadFrom(path);
}

public static class Entry
{
    public static string WhereAmI() => Assembly.GetExecutingAssembly().Location;

    public static bool Load(UnityModManager.ModEntry entry)
    {
        entry.OnToggle = (_, value) => value;
        entry.Logger.Log("loaded from " + Assembly.GetExecutingAssembly().Location);
        var active = typeof(UnityModManager.ModEntry).GetField("mActive", BindingFlags.Instance | BindingFlags.NonPublic);
        var harmony = new Harmony("fixture");
        harmony.Patch(typeof(Entry).GetMethod("Load"), new HarmonyMethod(typeof(Entry).GetMethod("Load")));
        return active != null;
    }
}
