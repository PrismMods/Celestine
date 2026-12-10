namespace Doorstop;

/// <summary>Unity Doorstop 4 calls <see cref="Start"/> once, before the game's own assemblies load.</summary>
public static class Entrypoint
{
    // No Harmony, MonoMod or Cecil type may appear here: Startup.Run registers the resolver that finds them.
    public static void Start()
    {
        try { Celestine.Startup.Run(); }
        catch { } // Never throw into Doorstop: the game must still start.
    }
}
