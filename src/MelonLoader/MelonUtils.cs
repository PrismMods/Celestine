using MelonLoader.Utils;

namespace MelonLoader;

/// <summary>ML's older path names, kept by ML 0.7.3 alongside <see cref="MelonEnvironment"/>.</summary>
public static class MelonUtils
{
    public static string BaseDirectory => MelonEnvironment.MelonBaseDirectory;
    public static string GameDirectory => MelonEnvironment.GameRootDirectory;
    public static string UserDataDirectory => MelonEnvironment.UserDataDirectory;
    public static string UserLibsDirectory => MelonEnvironment.UserLibsDirectory;
}
