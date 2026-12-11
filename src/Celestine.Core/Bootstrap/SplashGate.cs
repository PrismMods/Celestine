using System;

namespace Celestine;

/// <summary>
/// Holds ADOFAI's splash on its way to the menu (scnSplash.GoToMenu) while the loading screen loads mods, and lets the
/// one held call through once they are loaded. Target is where the game then goes, for the screen's line.
/// </summary>
internal static class SplashGate
{
    static object? _held;

    internal static bool Holding { get; set; }
    /// <summary>The GoToMenu prefix went in: without it nothing can hold the splash, so mods load in one block.</summary>
    internal static bool Installed { get; set; }
    internal static Scene Target { get; set; }

    /// <summary>The GoToMenu prefix: false (skip it) while holding, remembering the splash to call later.</summary>
    internal static bool Prefix(object instance)
    {
        if (!Holding) return true;
        _held = instance;
        return false;
    }

    internal static void Release(Action<object> goToMenu)
    {
        Holding = false;
        var held = _held;
        _held = null;
        if (held != null) goToMenu(held);
    }

    internal static void Reset() { Holding = false; _held = null; Target = Scene.Unknown; }
}
