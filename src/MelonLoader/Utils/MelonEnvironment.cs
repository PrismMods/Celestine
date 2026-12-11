namespace MelonLoader.Utils;

/// <summary>ML's folders, where ML 0.7.3 keeps them under its base directory (the game root), so existing data carries over.</summary>
public static class MelonEnvironment
{
    public static string MelonBaseDirectory { get; private set; } = "";
    public static string GameRootDirectory { get; private set; } = "";
    public static string ModsDirectory { get; private set; } = "";
    public static string UserDataDirectory { get; private set; } = "";
    public static string UserLibsDirectory { get; private set; } = "";

    internal static void Init(string gameRoot)
    {
        MelonBaseDirectory = GameRootDirectory = gameRoot;
        ModsDirectory = System.IO.Path.Combine(gameRoot, "Mods");
        UserDataDirectory = System.IO.Path.Combine(gameRoot, "UserData");
        UserLibsDirectory = System.IO.Path.Combine(gameRoot, "UserLibs");
    }
}
