namespace Celestine;

/// <summary>Base class for native mods; the entry type in mod.json must derive from it.</summary>
public abstract class Mod
{
    public virtual void OnLoad(ModContext ctx) { }
    public virtual bool CanToggle => false;
    public virtual void OnEnable() { }
    public virtual void OnDisable() { }
    public virtual void OnUnload() { }

    /// <summary>Draw extra IMGUI controls under this mod's settings in the Celestine menu (GUILayout only; keep Begin/End calls balanced).</summary>
    public virtual void OnCustomGUI() { }
}
