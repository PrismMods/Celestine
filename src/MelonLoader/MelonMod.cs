namespace MelonLoader;

public abstract class MelonMod : MelonBase
{
    protected MelonMod() { }

    public virtual void OnSceneWasLoaded(int buildIndex, string sceneName) { }
    public virtual void OnSceneWasInitialized(int buildIndex, string sceneName) { }
    public virtual void OnSceneWasUnloaded(int buildIndex, string sceneName) { }
}
