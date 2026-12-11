namespace Celestine;

/// <summary>A mod run by another loader's layer (UMM): what the runner and the menu need from it.</summary>
public interface IForeignMod
{
    string Id { get; }
    bool Enabled { get; }
    bool CanToggle { get; }
    bool HasGUI { get; }
    void SetEnabled(bool on);
    void OnGUI();
    void OnMenuShown();
    void OnMenuHidden();
    /// <summary>Quit-time save (UMM saves every active mod on quit); a no-op while the menu is open, since closing it saves.</summary>
    void SaveOnQuit();
    void Unload();
}

/// <summary>Loads UMM mods; implemented by CelestineHost in Celestine's UnityModManager.dll.</summary>
public interface IUmmHost
{
    (ModState State, string? Error, IForeignMod? Mod) Load(ModCandidate mod, string? gameVersion);
}
