using System.Collections.Generic;
using System.Reflection;

namespace Celestine;

/// <summary>A bootstrapper can finish or fail after its entry method returns.</summary>
public interface ISettingsBootstrap
{
    string? SettingsStatus { get; }
}

/// <summary>A mod run by another loader's layer (UMM, ML): what the runner and the menu need from it.</summary>
public interface IForeignMod
{
    string Id { get; }
    bool Enabled { get; }
    bool CanToggle { get; }
    bool HasGUI { get; }
    /// <summary>Where a newer version can be had (UMM: HomePage, never Repository, its update-check JSON; ML: DownloadLink), if the mod says.</summary>
    string? UpdateUrl { get; }
    /// <summary>The mod's own assembly; null when it never loaded.</summary>
    Assembly? Assembly { get; }
    /// <summary>Settings the menu draws for it (ML: its preference entries); empty for UMM, which draws its own.</summary>
    IReadOnlyList<SettingField> Fields { get; }
    void SetEnabled(bool on);
    void OnGUI();
    void OnMenuShown();
    void OnMenuHidden();
    /// <summary>Quit-time save (UMM saves every active mod on quit); a no-op while the menu is open, since closing it saves.</summary>
    void SaveOnQuit();
    void Unload();
}

/// <summary>Loads one other loader's mods: CelestineHost in Celestine's UnityModManager.dll, MelonHost in its MelonLoader.dll.</summary>
public interface IForeignHost
{
    (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion);

    /// <summary>Null when mod <paramref name="id"/> can be reloaded, else why not ("Can't reload: …").</summary>
    /// <param name="mod">Its loaded copy; null when it failed.</param>
    string? WhyNotReloadable(string id, IForeignMod? mod);

    /// <summary>Null when <paramref name="mod"/>, not loaded now, may be loaded live (read from its DLL, not loaded), else why not.</summary>
    string? WhyNotStartable(ModCandidate mod);

    /// <summary>
    /// Saves the mod, calls its shutdown hook and drops everything the host relays for it (reload spec, steps 1-3,
    /// patches aside). Never throws.
    /// </summary>
    void Teardown(IForeignMod mod);
}
