namespace Celestine;

/// <summary>Base class for native mods; the entry type in mod.json must derive from it.</summary>
public abstract class Mod
{
    public virtual void OnLoad(ModContext ctx) { }
    public virtual bool CanToggle => false;
    public virtual void OnEnable() { }
    public virtual void OnDisable() { }
    /// <summary>Called once when the game quits.</summary>
    public virtual void OnUnload() { }

    /// <summary>Called after the loader saves this mod's settings from the menu.</summary>
    public virtual void OnSettingsChanged() { }

    /// <summary>Draw extra IMGUI controls under this mod's settings in the Celestine menu (GUILayout only; keep Begin/End calls balanced).</summary>
    public virtual void OnCustomGUI() { }
}
