using System;

namespace Celestine;

/// <summary>
/// For a mod that needs the game restarted (PrismLib, after updating mods). Mods find this by reflection, so the type and
/// method names must stay.
/// </summary>
public static class GameRestart
{
    /// <summary>
    /// Quits the game and starts it again with Celestine: through Steam if Steam started this run, else without it.
    /// Null when the restart is under way, else why the game keeps running; never throws. Main thread only.
    /// </summary>
    public static string? Now()
    {
        string? error;
        try { error = Relaunch.Restart(Startup.Paths); }
        catch (Exception e) { error = e.Message; }
        if (error != null) Startup.Log.Error("couldn't restart for a mod: " + error);
        return error;
    }
}
