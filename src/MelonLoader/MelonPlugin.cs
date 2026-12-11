namespace MelonLoader;

/// <summary>Present so plugin assemblies bind; MelonHost loads MelonMods only (plugins are Unsupported).</summary>
public abstract class MelonPlugin : MelonBase
{
    protected MelonPlugin() { }

    public virtual void OnPreInitialization() { }
    public virtual void OnApplicationEarlyStart() { }
    public virtual void OnPreModsLoaded() { }
    public virtual void OnApplicationStarted() { }
}
