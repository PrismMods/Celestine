using System.IO;

namespace Celestine;

/// <summary>
/// The settings Celestine Client sets (its Loader page), in Settings/client.json. Celestine only reads the file: the
/// menu saves its own settings to celestine.json while the game runs, which would undo what the client wrote there.
/// </summary>
internal sealed class ClientSettings
{
    /// <summary>The animation length every fixed time in the menu and the loading screen is written for.</summary>
    const float Normal = 150f;

    // How long a mod's sub-page takes to slide in, in milliseconds; 0 turns motion off.
    [Slider("Animation", 0, 400, 25)] public int animationMs = (int)Normal;
    // Covers ADOFAI's startup while mods load across frames (LoadingScreen); off loads them in one block.
    [Toggle("Loading screen")] public bool loadingScreen = true;
    // The loading screen opens its details itself, and names the mod it is on; off, it shows "Loading mods 5/14" until Tab.
    [Toggle("Always show detailed loading bar")] public bool detailedLoading;
    // Opens the menu once the warm-up has drawn it, at the splash.
    [Toggle("Open the menu on startup")] public bool openOnStart = true;

    /// <summary>How long a motion of <paramref name="seconds"/> takes at the chosen speed; 0: none.</summary>
    internal float Time(float seconds) => seconds * animationMs / Normal;

    /// <summary>The defaults when the client never wrote the file.</summary>
    internal static ClientSettings Read(ILog log, string? settingsDir = null)
        // Celestine.Core.dll is in the loader's folder, beside Settings/.
        => new SettingsStore(settingsDir ?? Path.Combine(Path.GetDirectoryName(typeof(ClientSettings).Assembly.Location)!, "Settings"), log).Load<ClientSettings>("client");
}
