using System;
using System.Collections.Generic;
using System.Reflection;
using TinyJson;
using UnityModManagerNet;

namespace Fixtures.UmmMod;

public class FixtureSettings : UnityModManager.ModSettings
{
    public int Count;
    public override void Save(UnityModManager.ModEntry modEntry) => Save(this, modEntry);
}

/// <summary>
/// The Info.json entry (EntryMethod "Fixtures.UmmMod.Main.Load"). Compiled against the game's UnityModManager.dll and run
/// against Celestine's: it touches each UMM member the local mods use, so a member that does not bind fails the load.
/// </summary>
public static class Main
{
    public static readonly List<string> Seen = new();

    public static bool Load(UnityModManager.ModEntry entry)
    {
        entry.OnToggle = (_, on) => { Seen.Add("toggle=" + on); return true; };
        entry.OnGUI = _ => Seen.Add("gui");
        entry.OnShowGUI = _ => Seen.Add("show");
        entry.OnHideGUI = _ => Seen.Add("hide");
        entry.OnSaveGUI = _ => Seen.Add("save");
        entry.OnUnload = _ => { Seen.Add("unload"); return true; };
        entry.OnUpdate = (_, _) => { };
        entry.OnLateUpdate = (_, _) => { };
        entry.OnFixedUpdate = (_, _) => { };
        entry.NewestVersion = entry.Version;

        entry.Logger.Log("main loaded");
        entry.Logger.Error("an error line");
        entry.Logger.LogException(new Exception("mod exception"));
        UnityModManager.Logger.Log("manager line");
        UnityModManager.Logger.LogException(new Exception("manager exception"));

        var settings = UnityModManager.ModSettings.Load<FixtureSettings>(entry);
        settings.Count++;
        settings.Save(entry);

        var info = "{\"Id\":\"parsed\",\"Version\":\"4.5.6\"}".FromJson<UnityModManager.ModInfo>();
        var other = new UnityModManager.ModEntry(info, entry.Path);
        var param = (UnityModManager.Param)typeof(UnityModManager).GetMethod("get_Params", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        foreach (var p in param.ModParams)
            if (p.Id == entry.Info.Id) Seen.Add("param=" + p.Enabled);
        foreach (var e in UnityModManager.modEntries)
            if (e == entry) Seen.Add("listed=" + e.Enabled);

        Seen.Add("id=" + entry.Info.Id);
        Seen.Add("name=" + entry.Info.DisplayName);
        Seen.Add("assembly=" + entry.Info.AssemblyName);
        Seen.Add("home=" + entry.Info.HomePage);
        Seen.Add("version=" + entry.Info.Version + "/" + entry.Version + "/" + entry.NewestVersion);
        Seen.Add("path=" + entry.Path);
        var active = entry.Active;
        entry.Active = active; // binds set_Active; no change
        Seen.Add("active=" + entry.Active);
        Seen.Add("asm=" + (entry.Assembly == typeof(Main).Assembly));
        Seen.Add("mods=" + UnityModManager.modsPath);
        Seen.Add("find=" + (UnityModManager.FindMod(entry.Info.Id) == entry));
        Seen.Add("settings=" + settings.Count + "@" + settings.GetPath(entry));
        Seen.Add("json=" + other.Info.Id + "/" + other.Version);
        return true;
    }
}

public static class ReturnsFalse
{
    public static bool Load(UnityModManager.ModEntry entry) => false;
}

public static class ReturnsFalseSayingWhy
{
    public static bool Load(UnityModManager.ModEntry entry) { entry.Logger.Error("the mod's own reason"); return false; }
}

public static class NoToggle
{
    public static bool Load(UnityModManager.ModEntry entry) => true;
}

public static class ReturnsVoid
{
    public static void Load(UnityModManager.ModEntry entry) => entry.Logger.Log("void entry ran");
}

public static class Throws
{
    public static bool Load(UnityModManager.ModEntry entry) => throw new InvalidOperationException("fixture entry threw");
}
